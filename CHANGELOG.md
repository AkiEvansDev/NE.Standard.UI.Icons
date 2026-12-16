# Changelog — Icons

Each section below becomes the GitHub release body for that tag (`v<version>` in `NE.Standard.UI.Icons`) and is removed from this file after the release is cut.

## 2.21.0

### Added

- Startup WOFF2 font subsetting (`MaterialFontSubsetter`) for named `AddMaterialWebIcons(...)` registrations, subsetting `ui-icons-material.woff2` in WOFF2 space down to registered glyphs plus any `MapUIGlyph` targets (`IWebMappedGlyphs`), while `MaterialIconScope.All` serves the full embedded font.

### Changed

- Upgraded `DemoApp.Icons` and moved `NE.Test.Standard.UI.Icons` into the public slice mirror.
- Built on the framework's 2.21.0 release.
