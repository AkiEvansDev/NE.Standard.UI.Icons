namespace DemoApp.Icons;

/// <summary>
/// Material Symbols: every name, in the drawing the selector picks.
/// </summary>
internal sealed class MaterialView : IconsDemoView, IUIViewDefinition
{
    /// <summary>Ids of the fields the gallery's rules name; bound, since a windowed host resolves them server-side.</summary>
    private const string SearchId = "icons-search";
    private const string StyleId = "icons-style";
    private const string SnippetId = "icons-snippet";

    public static string ViewKey => "icons.material";

    protected override string Route => MaterialRoute;

    protected override string Header => "icons-demo.material.title";

    protected override string Description => "icons-demo.material.description";

    /// <summary>The controls and live C# snippet inspector above the gallery, then the gallery filling what is left.</summary>
    protected override IVisualComponent CreateContent()
        => new ContainerComponent()
            .SetPadding(UIThickness.All(24, 4, 24, 24))
            .SetHeight(UILayoutLength.Fill())
            .SetRow(1, UIGridUnit.Auto())
            .AddRow(UIGridUnit.Auto())
            .AddRow(UIGridUnit.Star())
            .AddChild(CreateControls().SetPlacement(1, 1, 24, 1))
            .AddChild(CreateInspector().SetPlacement(1, 2, 24, 1))
            .AddChild(CreateGallery().SetPlacement(1, 3, 24, 1));

    /// <summary>The search box, the drawing selector and the count, wrapping onto a second line where the three do not fit.</summary>
    private static StackPanelComponent CreateControls()
        => new StackPanelComponent()
            .SetOrientation(UIOrientation.Horizontal)
            .SetSpacing(16)
            .SetWrap(true)
            .SetVerticalAlignment(UIAlignment.Center)
            .SetMargin(UIThickness.All(0, 0, 0, 12))
            .AddChild(new TextInputComponent(SearchId)
                .SetSearch("icons-demo.search.placeholder")
                .BindValue<IconsController>(static c => c.Search)
                .SetDebounceMilliseconds(250)
                .SetAppearance(UIInputAppearance.Filled)
                // The whole line on a phone, so its edge meets the tiles' under it.
                .SetWidth(UIResponsive<UILayoutLength>.Create(UILayoutLength.Fill(), sm: UILayoutLength.Absolute(320)))
            )
            .AddChild(new SelectComponent(StyleId)
                .SetAccessibleName("icons-demo.style")
                .SetOptions([
                    new OptionItem { Id = IconsCatalog.FilledStyle, Title = "icons-demo.style.filled" },
                    new OptionItem { Id = IconsCatalog.OutlinedStyle, Title = "icons-demo.style.outlined" }
                ])
                .BindValue<IconsController>(static c => c.Style)
                .OnChange(nameof(IconsController.StyleChanged))
                .SetAppearance(UIInputAppearance.Filled)
                .SetWidth(UILayoutLength.Absolute(160))
            )
            .AddChild(UIText.Caption()
                .Muted()
                .BindTitle<IconsController>(static c => c.Icons.Caption)
                .SetVerticalAlignment(UIAlignment.Center)
            );

    private static SurfaceComponent CreateInspector()
        => new SurfaceComponent()
            .SetSurface(UISurfaceStyle.Surface)
            .SetPadding(UIThickness.All(14, 10, 14, 10))
            .SetMargin(UIThickness.All(0, 0, 0, 12))
            .SetContent(UILayout.Ends(
                UILayout.Row(14,
                    new IconComponent().BindIcon<IconsController>(static c => c.SelectedGlyph).SetSize(UISize.Small),
                    new IconComponent().BindIcon<IconsController>(static c => c.SelectedGlyph).SetSize(UISize.Medium).SetColor(UIThemeColor.Primary),
                    new IconComponent().BindIcon<IconsController>(static c => c.SelectedGlyph).SetSize(UISize.Large).SetColor(UIThemeColor.FromStyle(UIColorStyle.Success)),
                    new IconComponent().BindIcon<IconsController>(static c => c.SelectedGlyph).SetWidth(UILayoutLength.Absolute(32)).SetColor(UIThemeColor.FromStyle(UIColorStyle.Warning)),
                    new BadgeComponent().SetVariant(UIBadgeVariant.Primary).BindIcon<IconsController>(static c => c.SelectedGlyph).SetTitle("icons-demo.pick-hint")
                ).SetWrap(true),
                new TextInputComponent(SnippetId)
                    .SetAccessibleName("icons-demo.snippet")
                    .SetAppearance(UIInputAppearance.Filled)
                    .SetSize(UISize.Small)
                    .SetIsReadOnly(true)
                    .SetWidth(UIResponsive<UILayoutLength>.Create(UILayoutLength.Fill(), sm: UILayoutLength.Absolute(340)))
                    .BindValue<IconsController>(static c => c.SelectedSnippet)
                    .AddTrailingAction(new ButtonComponent()
                        .SetVariant(UIButtonVariant.Ghost)
                        .SetSize(UISize.Small)
                        .SetIcon(MaterialIcons.Outlined(MaterialIcons.ContentCopy))
                        .SetTooltip("icons-demo.copy")
                        .InteractOn(EventNames.Click, CopyToClipboardEffect.ValueOf(SnippetId))
                    )
            ));

    /// <summary>The windowed gallery: a hundred tiles at a time, the search and the drawing resolved on the server.</summary>
    private static ItemsViewComponent CreateGallery()
        => new ItemsViewComponent()
            .SetAccessibleName("icons-demo.material.title")
            .BindSource<IconsController>(static c => c.Icons)
            .SetWindowSize(IconsController.WindowSize)
            .SetLayoutType(UIItemsLayoutType.Wrap)
            .FilterBy<IconItem>(SearchId, IInputComponent.ValueProperty, static item => item.Name)
            .VerticalScrollOnly()
            .SetSpacing(12)
            .SetHeight(UILayoutLength.Fill())
            .SetTemplate(CreateTile())
            .ConfigureDefaultEmptyTemplate(empty => empty.SetTitle("icons-demo.empty"))
            .FilterBy<IconItem>(StyleId, IInputComponent.ValueProperty, static item => item.Style, UIComparisonOperator.Equal);

    private static SurfaceComponent CreateTile()
        => new SurfaceComponent()
            .SetClickable(true)
            .OnClick(nameof(IconsController.SelectIcon), UIAction.ArgCurrentItemKey("id"))
            .SetPadding(UIThickness.Uniform(12))
            .SetBorderThickness(UIThickness.Uniform(1))
            .SetBorderRadius(UICornerRadius.Uniform(8))
            .SetContent(UILayout.Stack(8)
                .SetHorizontalAlignment(UIAlignment.Center)
                .AddChild(new IconComponent()
                    .BindIcon<IconItem>(static item => item.Glyph, UIBindingScope.Relative)
                    .SetSize(UISize.Large)
                )
                // Paragraphs, which wrap: a name or a value cut behind an ellipsis could not be read whole, and it is what an author copies.
                .AddChild(new ParagraphComponent()
                    .BindDescription<IconItem>(static item => item.Name, UIBindingScope.Relative)
                    .SetDescriptionType(UITextAppearance.Caption)
                    // In the tile's ink, over the muted value: a description is muted by default.
                    .SetDescriptionColor(UIThemeColor.OnSurface)
                    .SetTextAlignment(UITextAlignment.Center)
                )
                // Written out rather than in a tooltip, so the value is there for a keyboard, a touch and a reader too.
                .AddChild(new ParagraphComponent()
                    .BindDescription<IconItem>(static item => item.Glyph, UIBindingScope.Relative)
                    .SetDescriptionType(UITextAppearance.Caption)
                    .SetTextAlignment(UITextAlignment.Center)
                )
            )
            // Six to a line on a wide screen rather than eight: at an eighth a name's caption broke mid-word, and it cannot break at its
            // case boundaries without a character that would travel with the name when an author copies it.
            .SetPlacement(1, 1, 12, 1, sm: UIGridPlacement.At(1, 1, 6, 1), xl: UIGridPlacement.At(1, 1, 4, 1));
}
