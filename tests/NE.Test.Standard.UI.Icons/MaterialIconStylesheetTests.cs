using System;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NE.Standard.UI.Icons.Material;
using NE.Standard.UI.Web.Abstractions.Assets;
using NE.Standard.UI.Web.Abstractions.Theming;
using NE.Standard.UI.Web.Icons.Material;
using Xunit;

namespace NE.Test.Standard.UI.Icons;

/// <summary>
/// The stylesheet the Material pack builds at startup: a misspelt name fails there, and each rule names the ligature that
/// draws it in the drawings the application registered.
/// </summary>
public sealed partial class MaterialIconStylesheetTests
{
    private const string FontPath = "/_ne/fonts/ui-icons-material.woff2";

    private const string Misspelt = "ms-settingz";

    [Fact]
    public void AnUnknownNameFailsTheStartupNamingIt()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIcons.Settings, Misspelt);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ResolveAssets(services));

        Assert.Contains("'settingz'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANameBesideTheWholeSetIsStillChecked()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIconScope.All);
        _ = services.AddMaterialWebIcons(Misspelt);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ResolveAssets(services));

        Assert.Contains("'settingz'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AKnownNameBuildsTheFontAndTheStylesheet()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIcons.Settings);

        WebAssetDescriptor[] assets = ResolveAssets(services);

        Assert.Contains(assets, asset => asset.Kind == UIWebAssetKind.Font);
        Assert.Contains(assets, asset => asset.Kind == UIWebAssetKind.Css && asset.Content!.Contains(".ui-icon-glyph--ms-settings ", StringComparison.Ordinal));
    }

    /// <summary>The <c>@font-face</c> names the font at the versioned address the page's head preloads, so the face is fetched once.</summary>
    [Fact]
    public void TheStylesheetNamesTheFontAtItsVersionedAddress()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIcons.Settings);

        WebAssetDescriptor[] assets = ResolveAssets(services);
        WebAssetDescriptor font = Assert.Single(assets, asset => asset.Kind == UIWebAssetKind.Font);
        WebAssetDescriptor css = Assert.Single(assets, asset => asset.Kind == UIWebAssetKind.Css);

        Assert.Contains($"src: url(\"{font.ResolveVersionedPublicPath()}\")", css.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLigatureIsTheConstantsValueWithUnderscores()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.ArrowForwardIos));

        Assert.Contains(".ui-icon-glyph--ms-arrow-forward-ios { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-glyph: \"arrow_forward_ios\";", css, StringComparison.Ordinal);
    }

    [Fact]
    public void RetiredAliasesStillBuildAndWriteTheirCodepoints()
    {
#pragma warning disable CS0618
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Backup, MaterialIcons.CropLandscape, MaterialIcons.ModeStandby));
#pragma warning restore CS0618

        Assert.Contains(".ui-icon-glyph--ms-backup { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-glyph: \"\\e864\";", css, StringComparison.Ordinal);
        Assert.Contains(".ui-icon-glyph--ms-crop-landscape { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-glyph: \"\\e3c3\";", css, StringComparison.Ordinal);
        Assert.Contains(".ui-icon-glyph--ms-mode-standby { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-glyph: \"\\f037\";", css, StringComparison.Ordinal);
    }

    [Fact]
    public void ANameWithoutThePrefixNamesTheSameGlyph()
        => Assert.Equal(Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Settings)), Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, "settings")));

    [Fact]
    public void TheFilledDrawingAloneWritesNoOutlinedRule()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Settings));

        Assert.Contains(".ui-icon-glyph--ms-settings { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-fill: 1;", css, StringComparison.Ordinal);
        Assert.DoesNotContain(MaterialIcons.OutlinedSuffix, css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOutlinedDrawingAloneWritesNoFilledRule()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Outlined, MaterialIcons.Settings));

        Assert.Contains(".ui-icon-glyph--ms-settings-outlined { ", css, StringComparison.Ordinal);
        Assert.Contains("--ui-icon-fill: 0;", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".ui-icon-glyph--ms-settings { ", css, StringComparison.Ordinal);
    }

    [Fact]
    public void BothDrawingsWriteARuleEach()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill | MaterialIconStyle.Outlined, MaterialIcons.Settings));

        Assert.Equal(2, GlyphRule().Count(css));
    }

    [Fact]
    public void AnOutlinedValueRegistersItsGlyphInTheOutlinedDrawing()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Outlined(MaterialIcons.Save));

        Assert.Equal("save", Assert.Single(registration.Names));
        Assert.Equal("save", Assert.Single(registration.OutlinedNames));
        Assert.Equal(MaterialIconStyle.Fill, registration.Styles);
        Assert.Contains(".ui-icon-glyph--ms-save-outlined { ", Build(registration), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOutlinedValueLeavesTheNamesBesideItInTheirOwnDrawing()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Settings, MaterialIcons.Outlined(MaterialIcons.Save)));

        Assert.Contains(".ui-icon-glyph--ms-settings { ", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".ui-icon-glyph--ms-settings-outlined { ", css, StringComparison.Ordinal);
        Assert.Equal(1, OutlinedRule().Count(css));
    }

    [Fact]
    public void AnOutlinedValueBesideTheWholeSetWritesOnlyItsOwnOutlinedRule()
    {
        var css = Build(new MaterialIconRegistration().AddEverything(MaterialIconStyle.Fill).Add(MaterialIconStyle.Fill, MaterialIcons.Outlined(MaterialIcons.Save)));

        Assert.Contains(".ui-icon-glyph--ms-save-outlined { ", css, StringComparison.Ordinal);
        Assert.Equal(1, OutlinedRule().Count(css));
        Assert.Equal(MaterialIconsTests.Glyphs().Length + 1, GlyphRule().Count(css));
    }

    [Fact]
    public void AnOutlinedValueNeedsNoStyleOfItsOwn()
    {
        var css = Build(new MaterialIconRegistration().Add(0, MaterialIcons.Outlined(MaterialIcons.Save)));

        Assert.Contains(".ui-icon-glyph--ms-save-outlined { ", css, StringComparison.Ordinal);
        Assert.Equal(1, GlyphRule().Count(css));
    }

    [Fact]
    public void AnOutlinedValueAloneStartsTheHost()
    {
        ServiceCollection services = new();
        _ = services.AddMaterialWebIcons(MaterialIcons.Outlined(MaterialIcons.Save));

        WebAssetDescriptor[] assets = ResolveAssets(services);
        WebAssetDescriptor css = Assert.Single(assets, asset => asset.Kind == UIWebAssetKind.Css);

        Assert.Contains(".ui-icon-glyph--ms-save-outlined ", css.Content!, StringComparison.Ordinal);
        Assert.Equal(1, GlyphRule().Count(css.Content!));
    }

    [Fact]
    public void TheRuleIsTheClassTheIconValueWears()
    {
        var css = Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill | MaterialIconStyle.Outlined, MaterialIcons.ArrowForwardIos));

        Assert.Contains($".{WebIconClassName.FromIconName(MaterialIcons.ArrowForwardIos)} {{ ", css, StringComparison.Ordinal);
        Assert.Contains($".{WebIconClassName.FromIconName(MaterialIcons.Outlined(MaterialIcons.ArrowForwardIos))} {{ ", css, StringComparison.Ordinal);
    }

    [Fact]
    public void ARegistrationWithNoDrawingFails()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().Add(0, MaterialIcons.Settings);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(registration));

        Assert.Contains("without a style", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARegistrationWithNoDrawingFailsBesideAnOutlinedValue()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().Add(0, MaterialIcons.Settings, MaterialIcons.Outlined(MaterialIcons.Save));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(registration));

        Assert.Contains("without a style", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APlainNameWithNoDrawingFailsBesideItsOwnOutlinedValue()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().Add(0, MaterialIcons.Save, MaterialIcons.Outlined(MaterialIcons.Save));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(registration));

        Assert.Contains("without a style", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWholeSetWithNoDrawingFailsBesideAnOutlinedValue()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().AddEverything(0).Add(0, MaterialIcons.Outlined(MaterialIcons.Save));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(registration));

        Assert.Contains("without a style", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARegistrationWithNoGlyphFails()
    {
        MaterialIconRegistration registration = new MaterialIconRegistration().Add(MaterialIconStyle.Fill);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build(registration));

        Assert.Contains("without any glyphs", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWholeSetWritesOneRulePerGlyph()
    {
        var css = Build(new MaterialIconRegistration().AddEverything(MaterialIconStyle.Fill));

        Assert.Equal(MaterialIconsTests.Glyphs().Length, GlyphRule().Count(css));
    }

    [Fact]
    public void TheFontFaceNamesTheFontPath()
        => Assert.Contains($"src: url(\"{FontPath}\") format(\"woff2\")", Build(new MaterialIconRegistration().Add(MaterialIconStyle.Fill, MaterialIcons.Settings)), StringComparison.Ordinal);

    private static string Build(MaterialIconRegistration registration)
        => MaterialIconStylesheet.Build(registration, FontPath);

    private static WebAssetDescriptor[] ResolveAssets(ServiceCollection services)
    {
        using ServiceProvider provider = services.BuildServiceProvider();

        return [.. provider.GetServices<WebAssetDescriptor>()];
    }

    [GeneratedRegex(@"^\.ui-icon-glyph--ms-", RegexOptions.Multiline)]
    private static partial Regex GlyphRule();

    [GeneratedRegex(@"^\.ui-icon-glyph--ms-[a-z0-9-]+-outlined \{", RegexOptions.Multiline)]
    private static partial Regex OutlinedRule();
}
