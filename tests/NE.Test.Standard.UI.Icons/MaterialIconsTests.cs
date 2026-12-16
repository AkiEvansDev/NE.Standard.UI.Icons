using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NE.Standard.UI.Icons.Material;
using NE.Standard.UI.Web.Icons.Material;
using Xunit;

namespace NE.Test.Standard.UI.Icons;

/// <summary>
/// The names package and the font the web package embeds: one prefixed constant per glyph, as many as the README says, and a
/// font that is really there, as heavy as the README says.
/// </summary>
public sealed class MaterialIconsTests
{
    private const string FontResource = "NE.Standard.UI.Web.Icons.Material.Client.dist.ui-icons-material.woff2";

    [Fact]
    public void EveryGlyphCarriesThePrefix()
        => Assert.All(Glyphs(), glyph => Assert.StartsWith("ms-", glyph, StringComparison.Ordinal));

    [Fact]
    public void TheGlyphsAreDistinct()
    {
        var glyphs = Glyphs();

        Assert.Equal(glyphs.Length, glyphs.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void TheSetHoldsTheNumberTheReadmeStates()
    {
        var readme = File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "README.md"));
        NumberFormatInfo spaced = new() { NumberGroupSeparator = " " };

        Assert.Contains($"| {Glyphs().Length.ToString("N0", spaced)} |", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFontWeighsWhatTheReadmeStates()
    {
        var readme = File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "README.md"));
        using Stream? font = typeof(MaterialWebIconExtensions).Assembly.GetManifestResourceStream(FontResource);

        Assert.NotNull(font);

        // Rounded as the generator prints it (toFixed(0)), so its console line and the README agree.
        var kilobytes = Math.Round(font.Length / 1024.0, MidpointRounding.AwayFromZero);

        Assert.Contains($"assembly (`{kilobytes.ToString(CultureInfo.InvariantCulture)} KB`)", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFontIsEmbedded()
    {
        using Stream? font = typeof(MaterialWebIconExtensions).Assembly.GetManifestResourceStream(FontResource);

        Assert.NotNull(font);
        Assert.True(font.Length > 0);

        // Every woff2 file opens with this signature.
        var signature = new byte[4];
        font.ReadExactly(signature);
        Assert.Equal("wOF2"u8.ToArray(), signature);
    }

    /// <summary>Every glyph constant's value, the suffix constant left out since it names no glyph.</summary>
    internal static string[] Glyphs()
        => [.. typeof(MaterialIcons)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.Name != nameof(MaterialIcons.OutlinedSuffix))
            .Select(field => (string)field.GetRawConstantValue()!)];
}
