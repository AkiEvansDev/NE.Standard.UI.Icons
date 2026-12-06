# Changelog — Icons

Each section below becomes the GitHub release body for that tag (`v<version>` in `NE.Standard.UI.Icons`) and is removed from this file after the release is cut.

## 2.16.0

- Sets `PreloadMarker` (`ui-icon-glyph--ms-`) on `ui-icons-material.woff2` so routes that render no Material glyph skip preloading the `387 KB` font while keeping `@font-face` active for dynamically pushed icons, and builds on the framework's 2.16.0 release.
