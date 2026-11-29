# Parity with Bifora

Bifora (the native macOS app, Swift and AppKit) leads; Trifora follows.
The two apps share no code: they share the specification, which lives in
Bifora's `TESTING.md`.

This table tracks what Trifora has ported. When a feature lands in Bifora,
add a row here with the Bifora commit it refers to. When a feature is born in
Trifora, write its specification in Bifora's `TESTING.md` first.

**Status:** done · partial · todo · n/a (does not apply to Trifora)

| Area | Bifora source | Trifora | Status | Bifora commit | Notes |
| --- | --- | --- | --- | --- | --- |
| File model | `BiforaCore/FileItem.swift` | `Trifora.Core/FileItem.cs` | partial | 05ce673 | No packages (`.app` bundles): macOS only |
| Directory listing and sorting | `BiforaCore/DirectoryLoader.swift` | `Trifora.Core/DirectoryListing.cs` | partial | 05ce673 | `Wildcard` not ported yet |
| Formatting of sizes and dates | `BiforaCore/Formatting.swift` | | todo | | |
| Copy, move, delete, rename | `BiforaCore/FileOperation.swift`, `TransferPlan.swift` | | todo | | Trash differs per system |
| Archives | `BiforaCore/Archive.swift` | | todo | | SharpCompress instead of `/usr/bin/tar` |
| Find files | `BiforaCore/FileSearch.swift` | | todo | | |
| Command line | `BiforaCore/ShellCommand.swift` | `Trifora.Platform` (`ShellInfo`) | todo | | PowerShell on Windows |
| Locations (volumes, cloud, network) | `BiforaCore/Places.swift` | | todo | | Different on each system |
| Bookmarks | `BiforaCore/Bookmarks.swift` | | todo | | |
| Localisation (English, Italian) | `BiforaCore/Localization.swift` | | todo | | `.resx` |
| Panels, tabs, keyboard | `Bifora/PanelViewController.swift`, `PaneController.swift` | `Trifora.App` (placeholder) | todo | | First: the panel prototype |
| Settings | `Bifora/Settings.swift`, `Preferences.swift` | | todo | | |
| Toolbar and function keys | `Bifora/Toolbar.swift` | | todo | | |

## Shared test fixtures

Planned: a set of fixtures (archives, folder trees with tricky names,
copy conflicts) with the results expected by both test suites, so that the
same input gives the same answer in Bifora and in Trifora.
