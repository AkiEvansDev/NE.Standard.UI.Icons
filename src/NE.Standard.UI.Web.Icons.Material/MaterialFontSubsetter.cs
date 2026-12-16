using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace NE.Standard.UI.Web.Icons.Material;

/// <summary>
/// Subsets the embedded <c>ui-icons-material.woff2</c> font at startup directly in WOFF2 space to only the ASCII ligature characters,
/// registered Material glyph outlines (filled, outlined, or both), and any mapped framework glyph targets.
/// </summary>
internal static class MaterialFontSubsetter
{
    internal const string ResourceName = "NE.Standard.UI.Web.Icons.Material.Client.dist.ui-icons-material.woff2";

    private const int GlyfTagIndex = 10;
    private const int LocaTagIndex = 11;
    private const int CmapTagIndex = 0;
    private const int HmtxTagIndex = 3;
    private const int MaxpTagIndex = 4;
    private const int GsubTagIndex = 28;
    private const int CustomTagIndex = 63;
    private const int MaxCachedSubsets = 64;

    private static readonly Lazy<MaterialFontTemplate> Template = new(LoadTemplate);
    private static readonly ConcurrentDictionary<string, byte[]> CachedSubsets = new(StringComparer.Ordinal);

    public static byte[]? TrySubset(MaterialIconRegistration registration, IReadOnlyCollection<string>? mappedIcons)
    {
        ArgumentNullException.ThrowIfNull(registration);

        if (registration.IncludesEverything)
            return null;

        SortedDictionary<string, GlyphStyleNeed> needed = CollectNeededGlyphs(registration, mappedIcons);

        if (needed.Count is 0 or > 1500)
            return null;

        var cacheKey = BuildCacheKey(needed);

        if (CachedSubsets.TryGetValue(cacheKey, out var cached))
            return cached;

        var built = BuildSubset(Template.Value, needed);

        if (CachedSubsets.Count >= MaxCachedSubsets)
            CachedSubsets.Clear();

        return CachedSubsets.GetOrAdd(cacheKey, built);
    }

    private static SortedDictionary<string, GlyphStyleNeed> CollectNeededGlyphs(MaterialIconRegistration registration, IReadOnlyCollection<string>? mappedIcons)
    {
        SortedDictionary<string, GlyphStyleNeed> needed = [with(StringComparer.Ordinal)];
        var defaultFill = registration.Styles.HasFlag(MaterialIconStyle.Fill);
        var defaultOutlined = registration.Styles.HasFlag(MaterialIconStyle.Outlined);

        foreach (var name in registration.Names)
        {
            if (!MaterialIconNames.Contains(name))
                continue;

            var wantFill = defaultFill;
            var wantOutlined = defaultOutlined || registration.OutlinedNames.Contains(name);

            if (!wantFill && !wantOutlined)
                continue;

            MergeNeed(needed, name, wantOutlined, wantFill);
        }

        if (mappedIcons is not null)
        {
            foreach (var rawIcon in mappedIcons)
            {
                if (string.IsNullOrWhiteSpace(rawIcon) || !rawIcon.StartsWith(MaterialIconNames.Prefix, StringComparison.Ordinal))
                    continue;

                var normalized = MaterialIconRegistration.Normalize(rawIcon.Trim(), out var outlined);

                if (!MaterialIconNames.Contains(normalized))
                    continue;

                MergeNeed(needed, normalized, wantOutlined: outlined, wantFill: !outlined);
            }
        }

        return needed;
    }

    private static void MergeNeed(SortedDictionary<string, GlyphStyleNeed> map, string name, bool wantOutlined, bool wantFill)
    {
        _ = map.TryGetValue(name, out GlyphStyleNeed existing);
        map[name] = new GlyphStyleNeed(existing.Outlined || wantOutlined, existing.Filled || wantFill);
    }

    private static string BuildCacheKey(SortedDictionary<string, GlyphStyleNeed> needed)
    {
        StringBuilder builder = new(needed.Count * 16);

        foreach (KeyValuePair<string, GlyphStyleNeed> pair in needed)
        {
            _ = builder
                .Append(pair.Key)
                .Append(':')
                .Append(pair.Value.Outlined ? 'O' : '-')
                .Append(pair.Value.Filled ? 'F' : '-')
                .Append(';');
        }

        return builder.ToString();
    }

    private static byte[] BuildSubset(MaterialFontTemplate template, SortedDictionary<string, GlyphStyleNeed> needed)
    {
        List<ushort> keptOldGids = [with(64 + (needed.Count * 2))];
        Dictionary<ushort, ushort> charToNewGid = [];

        // Slot 0 is always `.notdef`.
        keptOldGids.Add(0);

        // Allocate consecutive new GIDs for ASCII ligature characters (' ', '0'..'9', '_', 'a'..'z') so cmap stays tiny idDelta segments.
        AddAsciiRange(template, keptOldGids, charToNewGid, ' ', ' ');
        AddAsciiRange(template, keptOldGids, charToNewGid, '0', '9');
        AddAsciiRange(template, keptOldGids, charToNewGid, '_', '_');
        AddAsciiRange(template, keptOldGids, charToNewGid, 'a', 'z');

        List<(ushort Codepoint, ushort NewGid)> retiredSegments = [];
        List<LigatureRule> ligatures = [with(needed.Count)];
        List<ushort> pairedOutlinedNewGids = [];

        foreach (KeyValuePair<string, GlyphStyleNeed> entry in needed)
        {
            if (TryResolveRetiredCodepoint(entry.Key, out var retiredCodepoint))
            {
                if (!template.CodepointToOldGid.TryGetValue(retiredCodepoint, out var oldRetiredOutlined))
                    continue;

                var targetGid = AllocateIconGlyphs(template, keptOldGids, pairedOutlinedNewGids, oldRetiredOutlined, entry.Value);
                retiredSegments.Add((retiredCodepoint, targetGid));
                continue;
            }

            var ligatureText = entry.Key.Replace('-', '_');

            if (!template.LigatureToOldOutlinedGid.TryGetValue(ligatureText, out var oldOutlinedGid))
                continue;

            var ligatureTargetNewGid = AllocateIconGlyphs(template, keptOldGids, pairedOutlinedNewGids, oldOutlinedGid, entry.Value);
            var components = new ushort[ligatureText.Length];
            var valid = true;

            for (var i = 0; i < ligatureText.Length; i++)
            {
                if (!charToNewGid.TryGetValue(ligatureText[i], out var charGid))
                {
                    valid = false;
                    break;
                }

                components[i] = charGid;
            }

            if (valid)
                ligatures.Add(new LigatureRule(ligatureText, components, ligatureTargetNewGid));
        }

        pairedOutlinedNewGids.Sort();
        retiredSegments.Sort(static (left, right) => left.Codepoint.CompareTo(right.Codepoint));

        var newNumGlyphs = keptOldGids.Count;
        var newGlyf = BuildTransformedGlyf(template, keptOldGids);
        var newHmtx = BuildHmtx(template, keptOldGids);
        var newMaxp = BuildMaxp(template.MaxpBytes, (ushort)newNumGlyphs);
        var newCmap = BuildCmap(charToNewGid, retiredSegments);
        var newGsub = BuildGsub(template.FeatureVariationsBytes, ligatures, pairedOutlinedNewGids);

        return PackWoff2(template.Entries, newNumGlyphs, newGlyf, newHmtx, newMaxp, newCmap, newGsub);
    }

    private static void AddAsciiRange(MaterialFontTemplate template, List<ushort> keptOldGids, Dictionary<ushort, ushort> charToNewGid, char start, char end)
    {
        for (ushort code = start; code <= end; code++)
        {
            var oldGid = template.CodepointToOldGid.TryGetValue(code, out var found) ? found : (ushort)0;
            var newGid = (ushort)keptOldGids.Count;
            keptOldGids.Add(oldGid);
            charToNewGid[code] = newGid;
        }
    }

    private static bool TryResolveRetiredCodepoint(string name, out ushort codepoint)
    {
        switch (name)
        {
            case "backup":
                codepoint = 0xE864;
                return true;
            case "crop-landscape":
                codepoint = 0xE3C3;
                return true;
            case "mode-standby":
                codepoint = 0xF037;
                return true;
            default:
                codepoint = 0;
                return false;
        }
    }

    private static ushort AllocateIconGlyphs(MaterialFontTemplate template, List<ushort> keptOldGids, List<ushort> pairedOutlinedNewGids, ushort oldOutlinedGid, GlyphStyleNeed need)
    {
        var hasFilledVariant = template.FilledVariantBaseOldGids.Contains(oldOutlinedGid) && oldOutlinedGid + 1 < template.Glyphs.Length;
        var oldFilledGid = hasFilledVariant ? (ushort)(oldOutlinedGid + 1) : oldOutlinedGid;

        if (need.Outlined && need.Filled && hasFilledVariant)
        {
            var newOutlined = (ushort)keptOldGids.Count;
            keptOldGids.Add(oldOutlinedGid);
            keptOldGids.Add(oldFilledGid);
            pairedOutlinedNewGids.Add(newOutlined);
            return newOutlined;
        }

        if (need.Filled)
        {
            var newFilled = (ushort)keptOldGids.Count;
            keptOldGids.Add(oldFilledGid);
            return newFilled;
        }

        var onlyOutlined = (ushort)keptOldGids.Count;
        keptOldGids.Add(oldOutlinedGid);
        return onlyOutlined;
    }

    private static byte[] BuildTransformedGlyf(MaterialFontTemplate template, List<ushort> keptOldGids)
    {
        var count = keptOldGids.Count;
        var nContourLen = count * 2;
        var nPointsLen = 0;
        var flagLen = 0;
        var glyphLen = 0;

        for (var i = 0; i < count; i++)
        {
            GlyphRecord glyph = template.Glyphs[keptOldGids[i]];
            nPointsLen += glyph.NPoints.Length;
            flagLen += glyph.Flags.Length;
            glyphLen += glyph.Glyph.Length;
        }

        var bboxLen = ((count + 31) >> 5) * 4;
        var output = new byte[36 + nContourLen + nPointsLen + flagLen + glyphLen + bboxLen];
        Span<byte> header = output.AsSpan(0, 36);

        BinaryPrimitives.WriteUInt16BigEndian(header[0..2], 0);
        BinaryPrimitives.WriteUInt16BigEndian(header[2..4], 0);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..6], (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(header[6..8], 1);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..12], (uint)nContourLen);
        BinaryPrimitives.WriteUInt32BigEndian(header[12..16], (uint)nPointsLen);
        BinaryPrimitives.WriteUInt32BigEndian(header[16..20], (uint)flagLen);
        BinaryPrimitives.WriteUInt32BigEndian(header[20..24], (uint)glyphLen);
        BinaryPrimitives.WriteUInt32BigEndian(header[24..28], 0);
        BinaryPrimitives.WriteUInt32BigEndian(header[28..32], (uint)bboxLen);
        BinaryPrimitives.WriteUInt32BigEndian(header[32..36], 0);

        var ncPos = 36;
        var npPos = ncPos + nContourLen;
        var flPos = npPos + nPointsLen;
        var glPos = flPos + flagLen;

        for (var i = 0; i < count; i++)
        {
            GlyphRecord glyph = template.Glyphs[keptOldGids[i]];

            BinaryPrimitives.WriteInt16BigEndian(output.AsSpan(ncPos, 2), glyph.NContours);
            ncPos += 2;

            if (glyph.NPoints.Length > 0)
            {
                glyph.NPoints.Span.CopyTo(output.AsSpan(npPos, glyph.NPoints.Length));
                npPos += glyph.NPoints.Length;
            }

            if (glyph.Flags.Length > 0)
            {
                glyph.Flags.Span.CopyTo(output.AsSpan(flPos, glyph.Flags.Length));
                flPos += glyph.Flags.Length;
            }

            if (glyph.Glyph.Length > 0)
            {
                glyph.Glyph.Span.CopyTo(output.AsSpan(glPos, glyph.Glyph.Length));
                glPos += glyph.Glyph.Length;
            }
        }

        return output;
    }

    private static byte[] BuildHmtx(MaterialFontTemplate template, List<ushort> keptOldGids)
    {
        var count = keptOldGids.Count;
        var hmtx = new byte[4 + ((count - 1) * 2)];

        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(0, 2), template.AdvanceWidth);
        BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(2, 2), template.Glyphs[keptOldGids[0]].LeftSideBearing);

        for (var i = 1; i < count; i++)
            BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(4 + ((i - 1) * 2), 2), template.Glyphs[keptOldGids[i]].LeftSideBearing);

        return hmtx;
    }

    private static byte[] BuildMaxp(ReadOnlyMemory<byte> templateMaxp, ushort numGlyphs)
    {
        var copy = templateMaxp.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(4, 2), numGlyphs);
        return copy;
    }

    private static byte[] BuildCmap(Dictionary<ushort, ushort> charToNewGid, List<(ushort Codepoint, ushort NewGid)> retiredSegments)
    {
        List<(ushort Start, ushort End, short Delta)> segments =
        [
            (' ', ' ', (short)(charToNewGid[' '] - ' ')),
            ('0', '9', (short)(charToNewGid['0'] - '0')),
            ('_', '_', (short)(charToNewGid['_'] - '_')),
            ('a', 'z', (short)(charToNewGid['a'] - 'a'))
        ];

        for (var i = 0; i < retiredSegments.Count; i++)
        {
            (var code, var gid) = retiredSegments[i];
            segments.Add((code, code, (short)(gid - code)));
        }

        segments.Add((0xFFFF, 0xFFFF, 1));

        var segCount = segments.Count;
        var segCountX2 = (ushort)(segCount * 2);
        var highestPowerOf2 = 1;
        var entrySelector = 0;

        while (highestPowerOf2 * 2 <= segCount)
        {
            highestPowerOf2 *= 2;
            entrySelector++;
        }

        var searchRange = (ushort)(2 * highestPowerOf2);
        var rangeShift = (ushort)(segCountX2 - searchRange);
        var subtableLen = 16 + (segCount * 8);
        var cmap = new byte[20 + subtableLen];
        Span<byte> span = cmap;

        // cmap header with two encoding records ((0, 3) Unicode BMP and (3, 1) Windows Unicode BMP) sharing one Format 4 subtable.
        BinaryPrimitives.WriteUInt16BigEndian(span[0..2], 0);
        BinaryPrimitives.WriteUInt16BigEndian(span[2..4], 2);
        BinaryPrimitives.WriteUInt16BigEndian(span[4..6], 0);
        BinaryPrimitives.WriteUInt16BigEndian(span[6..8], 3);
        BinaryPrimitives.WriteUInt32BigEndian(span[8..12], 20);
        BinaryPrimitives.WriteUInt16BigEndian(span[12..14], 3);
        BinaryPrimitives.WriteUInt16BigEndian(span[14..16], 1);
        BinaryPrimitives.WriteUInt32BigEndian(span[16..20], 20);

        Span<byte> sub = span[20..];
        BinaryPrimitives.WriteUInt16BigEndian(sub[0..2], 4);
        BinaryPrimitives.WriteUInt16BigEndian(sub[2..4], (ushort)subtableLen);
        BinaryPrimitives.WriteUInt16BigEndian(sub[4..6], 0);
        BinaryPrimitives.WriteUInt16BigEndian(sub[6..8], segCountX2);
        BinaryPrimitives.WriteUInt16BigEndian(sub[8..10], searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(sub[10..12], (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(sub[12..14], rangeShift);

        var endPos = 14;
        var startPos = 16 + (segCount * 2);
        var deltaPos = 16 + (segCount * 4);

        for (var i = 0; i < segCount; i++)
        {
            (var start, var end, var delta) = segments[i];
            BinaryPrimitives.WriteUInt16BigEndian(sub.Slice(endPos + (i * 2), 2), end);
            BinaryPrimitives.WriteUInt16BigEndian(sub.Slice(startPos + (i * 2), 2), start);
            BinaryPrimitives.WriteInt16BigEndian(sub.Slice(deltaPos + (i * 2), 2), delta);
        }

        return cmap;
    }

    private static byte[] BuildGsub(ReadOnlyMemory<byte> featureVariations, List<LigatureRule> ligatures, List<ushort> pairedOutlinedNewGids)
    {
        // Fixed ScriptList (`DFLT` + `latn` -> LangSys referencing features 0 and 1) and FeatureList (`rclt`, `rlig` -> Lookup 0).
        ReadOnlySpan<byte> scriptList =
        [
            0x00, 0x02,
            0x44, 0x46, 0x4C, 0x54, 0x00, 0x0E,
            0x6C, 0x61, 0x74, 0x6E, 0x00, 0x0E,
            0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0xFF, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01
        ];
        ReadOnlySpan<byte> featureList =
        [
            0x00, 0x02,
            0x72, 0x63, 0x6C, 0x74, 0x00, 0x0E,
            0x72, 0x6C, 0x69, 0x67, 0x00, 0x14,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00
        ];

        var lookup0Subtable = BuildLigatureSubtable(ligatures);
        var lookup1Subtable = BuildSingleSubstSubtable(pairedOutlinedNewGids);

        // Lookup 0 and Lookup 1 each use Type 7 Extension Substitution (8 bytes) so subtable offsets are 32-bit cleanly at any size.
        const int headerLen = 14;
        var scriptOff = headerLen;
        var featureOff = scriptOff + scriptList.Length;
        var lookupListOff = featureOff + featureList.Length;

        const int lookupListHeaderLen = 6;
        const int lookupHeaderPlusExtLen = 8 + 8;
        var lookup0Off = lookupListOff + lookupListHeaderLen;
        var lookup1Off = lookup0Off + lookupHeaderPlusExtLen + lookup0Subtable.Length;
        var featVarOff = lookup1Off + lookupHeaderPlusExtLen + lookup1Subtable.Length;

        var gsub = new byte[featVarOff + featureVariations.Length];
        Span<byte> span = gsub;

        BinaryPrimitives.WriteUInt16BigEndian(span[0..2], 1);
        BinaryPrimitives.WriteUInt16BigEndian(span[2..4], 1);
        BinaryPrimitives.WriteUInt16BigEndian(span[4..6], (ushort)scriptOff);
        BinaryPrimitives.WriteUInt16BigEndian(span[6..8], (ushort)featureOff);
        BinaryPrimitives.WriteUInt16BigEndian(span[8..10], (ushort)lookupListOff);
        BinaryPrimitives.WriteUInt32BigEndian(span[10..14], (uint)featVarOff);

        scriptList.CopyTo(span.Slice(scriptOff, scriptList.Length));
        featureList.CopyTo(span.Slice(featureOff, featureList.Length));

        // LookupList (2 lookups: Lookup 0 = Ligature via Extension, Lookup 1 = Single via Extension).
        Span<byte> ll = span[lookupListOff..];
        BinaryPrimitives.WriteUInt16BigEndian(ll[0..2], 2);
        BinaryPrimitives.WriteUInt16BigEndian(ll[2..4], (ushort)(lookup0Off - lookupListOff));
        BinaryPrimitives.WriteUInt16BigEndian(ll[4..6], (ushort)(lookup1Off - lookupListOff));

        WriteExtensionLookup(span[lookup0Off..], innerLookupType: 4, lookup0Subtable);
        WriteExtensionLookup(span[lookup1Off..], innerLookupType: 1, lookup1Subtable);

        featureVariations.Span.CopyTo(span.Slice(featVarOff, featureVariations.Length));
        return gsub;
    }

    private static void WriteExtensionLookup(Span<byte> destination, ushort innerLookupType, byte[] subtable)
    {
        // Lookup table (8 bytes): lookupType = 7 (Extension), lookupFlag = 0, subTableCount = 1, subtableOffset = 8.
        BinaryPrimitives.WriteUInt16BigEndian(destination[0..2], 7);
        BinaryPrimitives.WriteUInt16BigEndian(destination[2..4], 0);
        BinaryPrimitives.WriteUInt16BigEndian(destination[4..6], 1);
        BinaryPrimitives.WriteUInt16BigEndian(destination[6..8], 8);

        // ExtensionSubstFormat1 (8 bytes): substFormat = 1, extensionLookupType = innerLookupType, extensionOffset = 8.
        BinaryPrimitives.WriteUInt16BigEndian(destination[8..10], 1);
        BinaryPrimitives.WriteUInt16BigEndian(destination[10..12], innerLookupType);
        BinaryPrimitives.WriteUInt32BigEndian(destination[12..16], 8);

        subtable.CopyTo(destination.Slice(16, subtable.Length));
    }

    private static byte[] BuildLigatureSubtable(List<LigatureRule> ligatures)
    {
        SortedDictionary<ushort, List<LigatureRule>> byFirstGlyph = [];

        for (var i = 0; i < ligatures.Count; i++)
        {
            LigatureRule rule = ligatures[i];
            var first = rule.Components[0];

            if (!byFirstGlyph.TryGetValue(first, out List<LigatureRule>? group))
            {
                group = [];
                byFirstGlyph.Add(first, group);
            }

            group.Add(rule);
        }

        var setCount = byFirstGlyph.Count;
        var firstGlyphs = new ushort[setCount];
        var setBuffers = new byte[setCount][];
        var index = 0;
        var setsTotalBytes = 0;

        foreach (KeyValuePair<ushort, List<LigatureRule>> pair in byFirstGlyph)
        {
            firstGlyphs[index] = pair.Key;
            List<LigatureRule> rules = pair.Value;

            // Longest ligature first so e.g. `arrow_forward_ios` matches ahead of `arrow_forward`.
            rules.Sort(static (left, right) =>
            {
                var lengthComparison = right.Components.Length.CompareTo(left.Components.Length);
                return lengthComparison != 0 ? lengthComparison : string.CompareOrdinal(left.Name, right.Name);
            });

            var setHeaderLen = 2 + (rules.Count * 2);
            var rulesBytes = 0;

            for (var r = 0; r < rules.Count; r++)
                rulesBytes += 4 + ((rules[r].Components.Length - 1) * 2);

            var setBuf = new byte[setHeaderLen + rulesBytes];
            BinaryPrimitives.WriteUInt16BigEndian(setBuf.AsSpan(0, 2), (ushort)rules.Count);

            var ruleCursor = setHeaderLen;

            for (var r = 0; r < rules.Count; r++)
            {
                LigatureRule rule = rules[r];
                BinaryPrimitives.WriteUInt16BigEndian(setBuf.AsSpan(2 + (r * 2), 2), (ushort)ruleCursor);
                BinaryPrimitives.WriteUInt16BigEndian(setBuf.AsSpan(ruleCursor, 2), rule.TargetGlyphId);
                BinaryPrimitives.WriteUInt16BigEndian(setBuf.AsSpan(ruleCursor + 2, 2), (ushort)rule.Components.Length);

                for (var c = 1; c < rule.Components.Length; c++)
                    BinaryPrimitives.WriteUInt16BigEndian(setBuf.AsSpan(ruleCursor + 4 + ((c - 1) * 2), 2), rule.Components[c]);

                ruleCursor += 4 + ((rule.Components.Length - 1) * 2);
            }

            setBuffers[index] = setBuf;
            setsTotalBytes += setBuf.Length;
            index++;
        }

        var coverage = BuildCoverageFormat1(firstGlyphs);
        var headerLen = 6 + (setCount * 2);
        var coverageOff = headerLen;
        var setsStartOff = coverageOff + coverage.Length;
        var subtable = new byte[setsStartOff + setsTotalBytes];

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(2, 2), (ushort)coverageOff);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(4, 2), (ushort)setCount);
        coverage.CopyTo(subtable.AsSpan(coverageOff, coverage.Length));

        var setCursor = setsStartOff;

        for (var i = 0; i < setCount; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(6 + (i * 2), 2), (ushort)setCursor);
            setBuffers[i].CopyTo(subtable.AsSpan(setCursor, setBuffers[i].Length));
            setCursor += setBuffers[i].Length;
        }

        return subtable;
    }

    private static byte[] BuildSingleSubstSubtable(List<ushort> pairedOutlinedNewGids)
    {
        var glyphs = pairedOutlinedNewGids.ToArray();
        var coverage = BuildCoverageFormat1(glyphs);
        var subtable = new byte[6 + coverage.Length];

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(2, 2), 6);
        BinaryPrimitives.WriteInt16BigEndian(subtable.AsSpan(4, 2), 1);
        coverage.CopyTo(subtable.AsSpan(6, coverage.Length));

        return subtable;
    }

    private static byte[] BuildCoverageFormat1(ushort[] sortedGlyphs)
    {
        var coverage = new byte[4 + (sortedGlyphs.Length * 2)];
        BinaryPrimitives.WriteUInt16BigEndian(coverage.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(coverage.AsSpan(2, 2), (ushort)sortedGlyphs.Length);

        for (var i = 0; i < sortedGlyphs.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(coverage.AsSpan(4 + (i * 2), 2), sortedGlyphs[i]);

        return coverage;
    }

    private static byte[] PackWoff2(Woff2TableEntry[] entries, int newNumGlyphs, byte[] newGlyf, byte[] newHmtx, byte[] newMaxp, byte[] newCmap, byte[] newGsub)
    {
        using MemoryStream directory = new(128);
        using MemoryStream uncompressed = new(newGlyf.Length + 4096);
        var totalSfntSize = 12 + (entries.Length * 16);

        for (var i = 0; i < entries.Length; i++)
        {
            Woff2TableEntry entry = entries[i];
            ReadOnlyMemory<byte> payload = entry.Bytes;
            var origLen = entry.OrigLength;
            var xformLen = entry.TransformLength;

            switch (entry.TagIndex)
            {
                case GlyfTagIndex:
                    payload = newGlyf;
                    xformLen = newGlyf.Length;
                    origLen = (newGlyf.Length * 3) + (newNumGlyphs * 64);
                    break;
                case LocaTagIndex:
                    payload = ReadOnlyMemory<byte>.Empty;
                    xformLen = 0;
                    origLen = (newNumGlyphs + 1) * 4;
                    break;
                case HmtxTagIndex:
                    payload = newHmtx;
                    origLen = xformLen = newHmtx.Length;
                    break;
                case MaxpTagIndex:
                    payload = newMaxp;
                    origLen = xformLen = newMaxp.Length;
                    break;
                case CmapTagIndex:
                    payload = newCmap;
                    origLen = xformLen = newCmap.Length;
                    break;
                case GsubTagIndex:
                    payload = newGsub;
                    origLen = xformLen = newGsub.Length;
                    break;
                default:
                    break;
            }

            directory.WriteByte(entry.Flags);

            if (entry.TagIndex == CustomTagIndex && entry.CustomTag is { } tagBytes)
                directory.Write(tagBytes);

            WriteUIntBase128(directory, (uint)origLen);

            if (entry.HasExplicitTransformLength)
                WriteUIntBase128(directory, (uint)xformLen);

            if (!payload.IsEmpty)
                uncompressed.Write(payload.Span);

            totalSfntSize += (origLen + 3) & ~3;
        }

        byte[] compressed;
        using (MemoryStream compressedStream = new())
        {
            using (BrotliStream brotli = new(compressedStream, CompressionLevel.Optimal, leaveOpen: true))
                brotli.Write(uncompressed.GetBuffer(), 0, (int)uncompressed.Length);

            compressed = compressedStream.ToArray();
        }

        // WOFF2 §3.2 requires the file length to be 4-byte aligned with up to three trailing zero bytes.
        var dirBytes = directory.ToArray();
        var totalWoff2Len = (48 + dirBytes.Length + compressed.Length + 3) & ~3;
        var output = new byte[totalWoff2Len];
        Span<byte> header = output.AsSpan(0, 48);

        header[0] = (byte)'w';
        header[1] = (byte)'O';
        header[2] = (byte)'F';
        header[3] = (byte)'2';
        BinaryPrimitives.WriteUInt32BigEndian(header[4..8], 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..12], (uint)totalWoff2Len);
        BinaryPrimitives.WriteUInt16BigEndian(header[12..14], (ushort)entries.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header[16..20], (uint)totalSfntSize);
        BinaryPrimitives.WriteUInt32BigEndian(header[20..24], (uint)compressed.Length);
        BinaryPrimitives.WriteUInt16BigEndian(header[24..26], 1);

        dirBytes.CopyTo(output.AsSpan(48, dirBytes.Length));
        compressed.CopyTo(output.AsSpan(48 + dirBytes.Length, compressed.Length));
        return output;
    }

    private static void WriteUIntBase128(Stream target, uint value)
    {
        Span<byte> temp = stackalloc byte[5];
        var len = 0;

        do
        {
            temp[4 - len] = (byte)(value & 0x7F);
            value >>= 7;
            len++;
        }
        while (value > 0);

        for (var i = 5 - len; i < 4; i++)
            temp[i] |= 0x80;

        target.Write(temp[(5 - len)..5]);
    }

    private static MaterialFontTemplate LoadTemplate()
    {
        Assembly assembly = typeof(MaterialFontSubsetter).Assembly;
        byte[] raw;

        using (Stream stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded Material font resource '{ResourceName}' was not found."))
        using (MemoryStream copy = new())
        {
            stream.CopyTo(copy);
            raw = copy.ToArray();
        }

        ReadOnlySpan<byte> rawSpan = raw;
        var numTables = BinaryPrimitives.ReadUInt16BigEndian(rawSpan[12..14]);
        var compressedLen = (int)BinaryPrimitives.ReadUInt32BigEndian(rawSpan[20..24]);
        var pos = 48;
        Woff2TableEntry[] entries = new Woff2TableEntry[numTables];

        for (var i = 0; i < numTables; i++)
        {
            var flags = rawSpan[pos++];
            var tagIndex = flags & 0x3F;
            var xformVersion = (flags >> 6) & 0x03;
            byte[]? customTag = null;

            if (tagIndex == CustomTagIndex)
            {
                customTag = rawSpan.Slice(pos, 4).ToArray();
                pos += 4;
            }

            var origLen = (int)ReadUIntBase128(rawSpan, ref pos);
            var hasExplicitXform = tagIndex is GlyfTagIndex or LocaTagIndex ? xformVersion == 0 : xformVersion != 0;
            var xformLen = hasExplicitXform ? (int)ReadUIntBase128(rawSpan, ref pos) : origLen;

            entries[i] = new Woff2TableEntry(flags, tagIndex, customTag, origLen, xformLen, hasExplicitXform);
        }

        byte[] decompressed;
        using (MemoryStream compIn = new(raw, pos, compressedLen, writable: false))
        using (BrotliStream brotli = new(compIn, CompressionMode.Decompress))
        using (MemoryStream decompOut = new())
        {
            brotli.CopyTo(decompOut);
            decompressed = decompOut.ToArray();
        }

        var offset = 0;
        ReadOnlyMemory<byte> glyfMem = default;
        ReadOnlyMemory<byte> hmtxMem = default;
        ReadOnlyMemory<byte> maxpMem = default;
        ReadOnlyMemory<byte> cmapMem = default;
        ReadOnlyMemory<byte> gsubMem = default;

        for (var i = 0; i < entries.Length; i++)
        {
            ReadOnlyMemory<byte> slice = decompressed.AsMemory(offset, entries[i].TransformLength);
            offset += entries[i].TransformLength;
            entries[i] = entries[i] with { Bytes = slice };

            switch (entries[i].TagIndex)
            {
                case GlyfTagIndex:
                    glyfMem = slice;
                    break;
                case HmtxTagIndex:
                    hmtxMem = slice;
                    break;
                case MaxpTagIndex:
                    maxpMem = slice;
                    break;
                case CmapTagIndex:
                    cmapMem = slice;
                    break;
                case GsubTagIndex:
                    gsubMem = slice;
                    break;
                default:
                    break;
            }
        }

        (var advanceWidth, GlyphRecord[] glyphs) = ParseTransformedGlyfAndHmtx(glyfMem, hmtxMem);
        FrozenDictionary<ushort, ushort> codepointMap = ParseCmapFormat4(cmapMem.Span);
        (FrozenDictionary<string, ushort> ligatureMap, FrozenSet<ushort> filledPairs, ReadOnlyMemory<byte> featureVariations) = ParseGsub(gsubMem, codepointMap);

        return new MaterialFontTemplate(entries, glyphs, advanceWidth, maxpMem, codepointMap, ligatureMap, filledPairs, featureVariations);
    }

    private static uint ReadUIntBase128(ReadOnlySpan<byte> buffer, ref int pos)
    {
        uint result = 0;

        for (var i = 0; i < 5; i++)
        {
            var next = buffer[pos++];
            result = (result << 7) | (uint)(next & 0x7F);

            if ((next & 0x80) == 0)
                return result;
        }

        return result;
    }

    private static (ushort AdvanceWidth, GlyphRecord[] Glyphs) ParseTransformedGlyfAndHmtx(ReadOnlyMemory<byte> glyf, ReadOnlyMemory<byte> hmtx)
    {
        ReadOnlySpan<byte> g = glyf.Span;
        ReadOnlySpan<byte> h = hmtx.Span;
        var numGlyphs = BinaryPrimitives.ReadUInt16BigEndian(g[4..6]);
        var lenNC = (int)BinaryPrimitives.ReadUInt32BigEndian(g[8..12]);
        var lenNP = (int)BinaryPrimitives.ReadUInt32BigEndian(g[12..16]);
        var lenFL = (int)BinaryPrimitives.ReadUInt32BigEndian(g[16..20]);

        var oNC = 36;
        var oNP = oNC + lenNC;
        var oFL = oNP + lenNP;
        var oGL = oFL + lenFL;

        var advanceWidth = BinaryPrimitives.ReadUInt16BigEndian(h[0..2]);
        GlyphRecord[] records = new GlyphRecord[numGlyphs];

        for (var i = 0; i < numGlyphs; i++)
        {
            var nContours = BinaryPrimitives.ReadInt16BigEndian(g.Slice(oNC, 2));
            oNC += 2;

            var npStart = oNP;
            var flStart = oFL;
            var glStart = oGL;

            if (nContours > 0)
            {
                var totalPoints = 0;

                for (var c = 0; c < nContours; c++)
                    totalPoints += Read255UInt16(g, ref oNP);

                for (var p = 0; p < totalPoints; p++)
                {
                    var flag = g[oFL++] & 0x7F;
                    oGL += flag < 84 ? 1 : flag < 120 ? 2 : flag < 124 ? 3 : 4;
                }

                _ = Read255UInt16(g, ref oGL);
            }

            var lsb = BinaryPrimitives.ReadInt16BigEndian(h.Slice(i == 0 ? 2 : 4 + ((i - 1) * 2), 2));
            records[i] = new GlyphRecord(
                nContours,
                glyf[npStart..oNP],
                glyf[flStart..oFL],
                glyf[glStart..oGL],
                lsb
            );
        }

        return (advanceWidth, records);
    }

    private static int Read255UInt16(ReadOnlySpan<byte> buffer, ref int pos)
    {
        var code = buffer[pos++];

        if (code == 253)
        {
            var value = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(pos, 2));
            pos += 2;
            return value;
        }

        if (code == 255)
            return 253 + buffer[pos++];

        if (code == 254)
            return 506 + buffer[pos++];

        return code;
    }

    private static FrozenDictionary<ushort, ushort> ParseCmapFormat4(ReadOnlySpan<byte> cmap)
    {
        var subOff = (int)BinaryPrimitives.ReadUInt32BigEndian(cmap[8..12]);
        ReadOnlySpan<byte> sub = cmap[subOff..];
        var segCount = BinaryPrimitives.ReadUInt16BigEndian(sub[6..8]) / 2;
        Dictionary<ushort, ushort> map = [];

        for (var i = 0; i < segCount; i++)
        {
            var endCode = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(14 + (i * 2), 2));
            var startCode = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(16 + (segCount * 2) + (i * 2), 2));
            var delta = BinaryPrimitives.ReadInt16BigEndian(sub.Slice(16 + (segCount * 4) + (i * 2), 2));
            var rangeOff = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(16 + (segCount * 6) + (i * 2), 2));

            if (startCode == 0xFFFF)
                break;

            for (int code = startCode; code <= endCode; code++)
            {
                ushort gid;

                if (rangeOff == 0)
                {
                    gid = (ushort)((code + delta) & 0xFFFF);
                }
                else
                {
                    var idxOff = 16 + (segCount * 6) + (i * 2) + rangeOff + ((code - startCode) * 2);
                    gid = BinaryPrimitives.ReadUInt16BigEndian(sub.Slice(idxOff, 2));

                    if (gid != 0)
                        gid = (ushort)((gid + delta) & 0xFFFF);
                }

                if (gid != 0)
                    map[(ushort)code] = gid;
            }
        }

        return map.ToFrozenDictionary();
    }

    private static (FrozenDictionary<string, ushort> Ligatures, FrozenSet<ushort> FilledPairs, ReadOnlyMemory<byte> FeatureVariations) ParseGsub(ReadOnlyMemory<byte> gsubMem, FrozenDictionary<ushort, ushort> codepointToGid)
    {
        ReadOnlySpan<byte> gsub = gsubMem.Span;
        Dictionary<ushort, char> gidToChar = [];

        foreach (KeyValuePair<ushort, ushort> pair in codepointToGid)
        {
            if (pair.Key <= 0x7F)
                gidToChar[pair.Value] = (char)pair.Key;
        }

        var lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gsub[8..10]);
        var featVarOff = (int)BinaryPrimitives.ReadUInt32BigEndian(gsub[10..14]);
        ReadOnlyMemory<byte> featureVariations = gsubMem[featVarOff..];

        // Lookup 0: Ligature substitution subtables (wrapped in Extension Type 7).
        var lookup0Off = lookupListOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookupListOff + 2, 2));
        var l0Type = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookup0Off, 2));
        var l0SubCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookup0Off + 4, 2));
        Dictionary<string, ushort> ligatures = [with(StringComparer.Ordinal)];
        Span<char> charScratch = stackalloc char[128];

        for (var s = 0; s < l0SubCount; s++)
        {
            var subOff = lookup0Off + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookup0Off + 6 + (s * 2), 2));

            if (l0Type == 7)
                subOff += (int)BinaryPrimitives.ReadUInt32BigEndian(gsub.Slice(subOff + 4, 4));

            var covOff = subOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 2, 2));
            var coveredFirstGlyphs = ParseCoverage(gsub[covOff..]);
            var setCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 4, 2));

            for (var i = 0; i < setCount && i < coveredFirstGlyphs.Length; i++)
            {
                if (!gidToChar.TryGetValue(coveredFirstGlyphs[i], out var firstChar))
                    continue;

                var setOff = subOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 6 + (i * 2), 2));
                var ligCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(setOff, 2));

                for (var l = 0; l < ligCount; l++)
                {
                    var ligOff = setOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(setOff + 2 + (l * 2), 2));
                    var targetGid = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff, 2));
                    var compCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 2, 2));

                    if (compCount == 0)
                        continue;

                    Span<char> chars = compCount <= charScratch.Length ? charScratch[..compCount] : new char[compCount];
                    chars[0] = firstChar;
                    var allAscii = true;

                    for (var c = 1; c < compCount; c++)
                    {
                        var compGid = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 4 + ((c - 1) * 2), 2));

                        if (!gidToChar.TryGetValue(compGid, out var ch))
                        {
                            allAscii = false;
                            break;
                        }

                        chars[c] = ch;
                    }

                    if (allAscii)
                        _ = ligatures.TryAdd(new string(chars), targetGid);
                }
            }
        }

        // Lookup 1: Single substitution coverage of outlined base GIDs that step +1 to their filled GID under FILL=1.
        var lookup1Off = lookupListOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookupListOff + 4, 2));
        var l1Type = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookup1Off, 2));
        var l1SubOff = lookup1Off + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookup1Off + 6, 2));

        if (l1Type == 7)
            l1SubOff += (int)BinaryPrimitives.ReadUInt32BigEndian(gsub.Slice(l1SubOff + 4, 4));

        var l1CovOff = l1SubOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(l1SubOff + 2, 2));
        FrozenSet<ushort> filledPairs = ParseCoverage(gsub[l1CovOff..]).ToFrozenSet();

        return (ligatures.ToFrozenDictionary(StringComparer.Ordinal), filledPairs, featureVariations);
    }

    private static ushort[] ParseCoverage(ReadOnlySpan<byte> coverage)
    {
        var format = BinaryPrimitives.ReadUInt16BigEndian(coverage[0..2]);

        if (format == 1)
        {
            var count = BinaryPrimitives.ReadUInt16BigEndian(coverage[2..4]);
            var result = new ushort[count];

            for (var i = 0; i < count; i++)
                result[i] = BinaryPrimitives.ReadUInt16BigEndian(coverage.Slice(4 + (i * 2), 2));

            return result;
        }

        var rangeCount = BinaryPrimitives.ReadUInt16BigEndian(coverage[2..4]);
        List<ushort> list = [];

        for (var r = 0; r < rangeCount; r++)
        {
            var start = BinaryPrimitives.ReadUInt16BigEndian(coverage.Slice(4 + (r * 6), 2));
            var end = BinaryPrimitives.ReadUInt16BigEndian(coverage.Slice(6 + (r * 6), 2));

            for (int gid = start; gid <= end; gid++)
                list.Add((ushort)gid);
        }

        return [.. list];
    }

    private readonly record struct GlyphStyleNeed(bool Outlined, bool Filled);

    private readonly record struct LigatureRule(string Name, ushort[] Components, ushort TargetGlyphId);

    private readonly record struct Woff2TableEntry(byte Flags, int TagIndex, byte[]? CustomTag, int OrigLength, int TransformLength, bool HasExplicitTransformLength)
    {
        public ReadOnlyMemory<byte> Bytes { get; init; }
    }

    private readonly record struct GlyphRecord(short NContours, ReadOnlyMemory<byte> NPoints, ReadOnlyMemory<byte> Flags, ReadOnlyMemory<byte> Glyph, short LeftSideBearing);

    private sealed record MaterialFontTemplate(
        Woff2TableEntry[] Entries,
        GlyphRecord[] Glyphs,
        ushort AdvanceWidth,
        ReadOnlyMemory<byte> MaxpBytes,
        FrozenDictionary<ushort, ushort> CodepointToOldGid,
        FrozenDictionary<string, ushort> LigatureToOldOutlinedGid,
        FrozenSet<ushort> FilledVariantBaseOldGids,
        ReadOnlyMemory<byte> FeatureVariationsBytes
    );
}
