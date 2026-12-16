using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NE.Standard.UI.Icons.Material;
using NE.Standard.UI.Web.Abstractions.Assets;
using NE.Standard.UI.Web.Abstractions.Theming;
using NE.Standard.UI.Web.Icons.Material;
using Xunit;

namespace NE.Test.Standard.UI.Icons;

/// <summary>
/// Verifies startup WOFF2 subsetting of <c>ui-icons-material.woff2</c> for registered Material glyphs and <c>MapUIGlyph</c> targets.
/// </summary>
public sealed class MaterialFontSubsetterTests
{
    [Fact]
    public void NamedIconsProduceValidSubsettedWoff2DramaticallySmallerThanFullFont()
    {
        ServiceCollection subsetServices = new();
        _ = subsetServices.AddMaterialWebIcons(
            MaterialIconStyle.Fill | MaterialIconStyle.Outlined,
            MaterialIcons.Settings,
            MaterialIcons.Search,
            MaterialIcons.ArrowForward,
            MaterialIcons.ArrowForwardIos,
            MaterialIcons.ContentCopy
        );

        ServiceCollection fullServices = new();
        _ = fullServices.AddMaterialWebIcons(MaterialIconScope.All);

        var subsetBytes = ReadFontBytes(subsetServices, out WebAssetDescriptor subsetFont);
        var fullBytes = ReadFontBytes(fullServices, out WebAssetDescriptor fullFont);

        Assert.Equal("wOF2", Encoding.ASCII.GetString(subsetBytes, 0, 4));
        Assert.Equal(0, subsetBytes.Length % 4);
        Assert.Equal((uint)subsetBytes.Length, BinaryPrimitives.ReadUInt32BigEndian(subsetBytes.AsSpan(8, 4)));
        Assert.True(subsetBytes.Length < 16 * 1024, $"Expected subset WOFF2 (< 16 KB), got {subsetBytes.Length} bytes.");
        Assert.True(fullBytes.Length > 300 * 1024, $"Expected full WOFF2 (> 300 KB), got {fullBytes.Length} bytes.");
        Assert.NotEqual(subsetFont.ResolveVersion(), fullFont.ResolveVersion());
    }

    [Fact]
    public void MappedFrameworkGlyphChangesSubsetEvenWhenUnlistedInAddMaterialWebIcons()
    {
        ServiceCollection plainServices = new();
        _ = plainServices.AddMaterialWebIcons(MaterialIcons.Settings);

        ServiceCollection mappedServices = new();
        _ = mappedServices.AddMaterialWebIcons(MaterialIcons.Settings);
        _ = mappedServices.AddSingleton<IWebMappedGlyphs>(new StubMappedGlyphs([MaterialIcons.Outlined(MaterialIcons.Delete)]));

        var plainBytes = ReadFontBytes(plainServices, out WebAssetDescriptor plainFont);
        var mappedBytes = ReadFontBytes(mappedServices, out WebAssetDescriptor mappedFont);

        Assert.True(mappedBytes.Length > plainBytes.Length);
        Assert.NotEqual(plainFont.ResolveVersion(), mappedFont.ResolveVersion());
    }

    private static byte[] ReadFontBytes(IServiceCollection services, out WebAssetDescriptor font)
    {
        using ServiceProvider provider = services.BuildServiceProvider();
        font = Assert.Single(provider.GetServices<WebAssetDescriptor>(), static asset => asset.Kind == UIWebAssetKind.Font);

        using Stream stream = font.Open();
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed class StubMappedGlyphs(IReadOnlyCollection<string> icons) : IWebMappedGlyphs
    {
        public IReadOnlyCollection<string> MappedIcons => icons;
    }
}
