using System;
using Microsoft.Extensions.DependencyInjection;
using NE.Standard.UI.Web.Abstractions.Assets;
using NE.Standard.UI.Web.Abstractions.Theming;

namespace NE.Standard.UI.Web.Icons.Material;

/// <summary>
/// Asks for the whole set rather than naming glyphs.
/// </summary>
public enum MaterialIconScope
{
    /// <summary>Every glyph the pack knows — over half a megabyte of stylesheet per drawing.</summary>
    All
}

/// <summary>Registers the Material Symbols pack with a web host.</summary>
public static class MaterialWebIconExtensions
{
    private const string FontKey = "ui-icons-material.woff2";

    private const string FontPath = "/_ne/fonts/ui-icons-material.woff2";

    /// <summary>
    /// Serves the named Material glyphs; each feature may call it, and the pack builds one stylesheet from all.
    /// </summary>
    public static IServiceCollection AddMaterialWebIcons(this IServiceCollection services, MaterialIconStyle style, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = Register(services).Add(style, names);

        return services;
    }

    /// <inheritdoc cref="AddMaterialWebIcons(IServiceCollection, MaterialIconStyle, string[])"/>
    public static IServiceCollection AddMaterialWebIcons(this IServiceCollection services, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = Register(services).Add(names);

        return services;
    }

    /// <summary>
    /// Serves the whole set — for a gallery, or when icon names come from data and can't be named at
    /// registration time.
    /// </summary>
    public static IServiceCollection AddMaterialWebIcons(this IServiceCollection services, MaterialIconScope scope, MaterialIconStyle style = MaterialIconStyle.Fill)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = scope == MaterialIconScope.All
            ? Register(services).AddEverything(style)
            : throw new ArgumentOutOfRangeException(nameof(scope));

        return services;
    }

    /// <summary>
    /// One registration and two assets however many times the application calls in — the font, and the
    /// stylesheet that reaches it.
    /// </summary>
    private static MaterialIconRegistration Register(IServiceCollection services)
    {
        MaterialIconRegistration registration = WebPackageRegistration.GetOrAdd(services, static () => new MaterialIconRegistration(), out var added);

        if (!added)
            return registration;

        _ = services.AddSingleton(provider => new MaterialFontHolder(BuildFontDescriptor(registration, provider.GetService<IWebMappedGlyphs>()?.MappedIcons)));
        _ = services.AddSingleton(static provider => provider.GetRequiredService<MaterialFontHolder>().Font);

        // What a framework glyph mapped onto one of the pack's (MapUIGlyph) is drawn by.
        _ = services.AddSingleton<IWebIconPack>(new MaterialWebIconPack());

        // A factory, so the stylesheet is written after every AddMaterialWebIcons call has had its say rather
        // than at the first.
        _ = services.AddSingleton(provider => new WebAssetDescriptor
        {
            Key = "ui-icons-material.css",
            Kind = UIWebAssetKind.Css,
            SourceKind = UIWebAssetSourceKind.Content,
            Source = "material-symbols-rounded",
            Content = MaterialIconStylesheet.Build(registration, provider.GetRequiredService<MaterialFontHolder>().Font.ResolveVersionedPublicPath(), provider.GetService<IWebMappedGlyphs>()?.MappedIcons),
            PublicPath = "/_ne/css/ui-icons-material.css",
            Order = 101
        });

        return registration;
    }

    private static WebAssetDescriptor BuildFontDescriptor(MaterialIconRegistration registration, System.Collections.Generic.IReadOnlyCollection<string>? mappedIcons)
    {
        if (MaterialFontSubsetter.TrySubset(registration, mappedIcons) is { } subsetBytes)
        {
            return new WebAssetDescriptor
            {
                Key = FontKey,
                Kind = UIWebAssetKind.Font,
                SourceKind = UIWebAssetSourceKind.Content,
                Source = MaterialFontSubsetter.ResourceName,
                ContentBytes = subsetBytes,
                PublicPath = FontPath,
                Order = 100,
                PreloadMarker = "ui-icon-glyph--ms-"
            };
        }

        // The font is its own asset, not a data URI in the stylesheet: base64 grows it by a third, and it could not be
        // cached apart from rules that change with every registration.
        return new WebAssetDescriptor
        {
            Key = FontKey,
            Kind = UIWebAssetKind.Font,
            SourceKind = UIWebAssetSourceKind.EmbeddedResource,
            Source = MaterialFontSubsetter.ResourceName,
            ResourceAssemblyName = typeof(MaterialWebIconExtensions).Assembly.GetName().Name,
            PublicPath = FontPath,
            Order = 100,
            PreloadMarker = "ui-icon-glyph--ms-"
        };
    }

    private sealed record MaterialFontHolder(WebAssetDescriptor Font);
}
