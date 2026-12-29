using System;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NE.Standard.UI.Icons.Material;
using NE.Standard.UI.Web.Abstractions.Assets;
using NE.Standard.UI.Web.Abstractions.Theming;
using NE.Standard.UI.Web.Icons.Material;
using Xunit;

namespace NE.Test.Standard.UI.Icons;

/// <summary>
/// The pack's answer to a framework glyph mapped onto one of its glyphs (<c>MapUIGlyph</c>): the declarations its own rule for the name
/// sets, for any name the font carries whether or not the application registered it, and nothing for a name it does not draw.
/// </summary>
public sealed class MaterialWebIconPackTests
{
    [Fact]
    public void AnOutlinedTargetIsDeclaredAsThePacksOwnRuleDeclaresIt()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIconStyle.Outlined, MaterialIcons.ContentCopy);

        using ServiceProvider provider = services.BuildServiceProvider();
        var stylesheet = Assert.Single(provider.GetServices<WebAssetDescriptor>(), static asset => asset.Kind == UIWebAssetKind.Css).Content;
        var answer = Declarations(provider.GetRequiredService<IWebIconPack>(), MaterialIcons.Outlined(MaterialIcons.ContentCopy));

        Assert.Contains($".ui-icon-glyph--ms-content-copy-outlined {{ {answer}}}", stylesheet, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-fill: 0;", answer, StringComparison.Ordinal);
    }

    [Fact]
    public void ANameTheApplicationDidNotRegisterIsDrawnFilledOrOutlinedByItsValue()
    {
        IWebIconPack pack = Pack(MaterialIcons.Settings);

        Assert.Equal("--ui-icon-font: \"ui-icons-material\"; --ui-icon-glyph: \"content_copy\"; --ui-icon-fill: 1; ", Declarations(pack, MaterialIcons.ContentCopy));
        Assert.Contains("--ui-icon-fill: 0;", Declarations(pack, MaterialIcons.Outlined(MaterialIcons.ContentCopy)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ms-content-copyz")]
    [InlineData("content-copy")]
    [InlineData("app-copy")]
    public void ANameThePackDoesNotDrawWritesNothing(string icon)
    {
        StringBuilder css = new();

        Assert.False(Pack(MaterialIcons.Settings).TryWriteDeclarations(icon, css));
        Assert.Equal(0, css.Length);
    }

    [Fact]
    public void AnUndefinedStyleFlagIsRefused()
    {
        ServiceCollection services = new();

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => services.AddMaterialWebIcons((MaterialIconStyle)4, MaterialIcons.Settings));
    }

    [Fact]
    public void MappedFrameworkGlyphsAloneBuildFontFaceStylesheetWithoutDirectRegistrations()
    {
        ServiceCollection services = new();
        _ = services.AddSingleton<IWebMappedGlyphs>(new StubMappedGlyphs([MaterialIcons.Outlined(MaterialIcons.ContentCopy)]));
        _ = services.AddMaterialWebIcons();

        using ServiceProvider provider = services.BuildServiceProvider();
        var stylesheet = Assert.Single(provider.GetServices<WebAssetDescriptor>(), static asset => asset.Kind == UIWebAssetKind.Css).Content;

        Assert.NotNull(stylesheet);
        Assert.Contains("@font-face", stylesheet, StringComparison.Ordinal);
        Assert.Contains("font-family: \"ui-icons-material\"", stylesheet, StringComparison.Ordinal);
    }

    [Fact]
    public void MappedGlyphsTrimWhitespaceAndCountDistinctRegisteredGlyphs()
    {
        ServiceCollection services = new();
        _ = services.AddSingleton<IWebMappedGlyphs>(new StubMappedGlyphs([" ms-content-copy ", " ms-content-copy-outlined "]));
        _ = services.AddMaterialWebIcons(MaterialIcons.ContentCopy);

        using ServiceProvider provider = services.BuildServiceProvider();
        var stylesheet = Assert.Single(provider.GetServices<WebAssetDescriptor>(), static asset => asset.Kind == UIWebAssetKind.Css).Content;

        Assert.NotNull(stylesheet);
        Assert.Contains("1 registered glyph(s)", stylesheet, StringComparison.Ordinal);
        Assert.True(provider.GetRequiredService<IWebIconPack>().TryWriteDeclarations(" ms-content-copy ", new StringBuilder()));
    }

    private sealed class StubMappedGlyphs(string[] icons) : IWebMappedGlyphs
    {
        public System.Collections.Generic.IReadOnlyCollection<string> MappedIcons { get; } = icons;
    }

    private static IWebIconPack Pack(params string[] names)
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(names);
        _ = services.AddMaterialWebIcons(names);

        using ServiceProvider provider = services.BuildServiceProvider();

        return Assert.Single(provider.GetServices<IWebIconPack>());
    }

    private static string Declarations(IWebIconPack pack, string icon)
    {
        StringBuilder css = new();

        Assert.True(pack.TryWriteDeclarations(icon, css));

        return css.ToString();
    }
}
