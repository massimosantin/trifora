# Parity with Bifora

Bifora (the native macOS app, Swift and AppKit) leads; Trifora follows.
The two apps share no code: they share the specification, Bifora's
`TESTING.md`, referred to here by section title and test ID as they are
written there (IDs repeat across sections, so always give both).

**Reference:** Bifora `4bc1ec3` (2026-11-29). When a feature lands in
Bifora, add or update its row with the new commit.

**Status:** done · partial · todo · later (outside the current wave) ·
n/a (macOS only, excluded for now)

## Waves

Decided on 2026-11-29:

- **Wave 1, in progress:** a usable orthodox file manager. Panels and tabs,
  navigation, marking, sorting and hidden files, file operations F5–F8,
  command line, toolbar and function-key bar, menus, settings (formats,
  language, terminal, themes and fonts), English and Italian, bookmarks,
  recent folders, quick filter, volumes and favourites.
- **Wave 2, later:** archives, find files, viewer and comparison of files,
  comparing and synchronizing folders, multi-rename, search in files,
  checksums, disk space, change attributes, extra columns, drag and drop,
  operations in the background.
- **Wave 3, later:** Git, SFTP, Docker, agents (MCP), project and personal
  commands, Copy as Context, editor integration, secrets, Go to File,
  Launch Agent Here, the `bifora` command.
- **n/a for now:** Spotlight, Finder tags, the Dock menu, Quick Look,
  Keychain, Sparkle (Trifora will update with Velopack), Customize Toolbar.

## Wave 1, by section of TESTING.md

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 1. Launch and layout | L-01 – L-04 | todo | |
| 2. Navigation | N-01 – N-06, N-08 – N-13 | todo | N-07 (app bundles), N-14 – N-17 (Dock, Finder, new window): n/a |
| 3. Marking files | M-01 – M-07 | todo | Cmd+click becomes Ctrl+click |
| 4. Sorting and hidden files | V-01 – V-04 | todo | V-05 – V-09 (choice of columns): wave 2 |
| 5. File operations | F-01 – F-12, F-14 – F-21 | todo | F-13 (Quick Look): n/a, F3 waits for the viewer (wave 2). F-16 "Show in Finder" becomes Show in Explorer / the file manager |
| 6. Tabs and saved state | T-01 – T-10 | todo | |
| 7. Locations dropdown | D-01 – D-03, D-05 | todo | Volumes are drives on Windows, mounts on Linux. D-04 (cloud), D-06 – D-08 (network): later |
| 8. Command line | C-01 – C-15 | todo | PowerShell on Windows (cmd.exe in the settings); C-11 opens Windows Terminal or the desktop's terminal |
| 9. Toolbar | B-01, B-02, B-04 | todo | B-03 (Customize Toolbar): n/a |
| 12l4. Themes and fonts | TH-01 – TH-09 | todo | On top of Avalonia's Fluent theme |
| 12s. Menus and help | H-01, H-02, H-04 | todo | Menus hold only wave-1 commands. H-03, H-05, H-06: later |
| 12t. Right-click menus | R-01, R-02, R-04, R-06, R-07 | todo | Only the wave-1 items of each menu |
| 12u. Quick filter | Q-01 – Q-05 | todo | |
| 12v. Recent folders | V-01 – V-03 | todo | |
| 13. Bookmarks | K-01 – K-07 | todo | |
| 14. Settings | P-01 – P-08, P-09 – P-13 | todo | Terminals of each system; P-14, P-15 (columns): wave 2 |
| 15. Localisation | I-01 – I-03 | todo | Texts and keys taken from Bifora's `Localizable.strings`. I-04, I-05: n/a |
| 16. Robustness | R-01 – R-07 | todo | |

## Core, by file of BiforaCore

| Bifora file | Trifora | Wave | Status | Notes |
| --- | --- | --- | --- | --- |
| `FileItem.swift` | `Trifora.Core/FileItem.cs` | 1 | partial | No packages (`.app`): macOS only |
| `DirectoryLoader.swift` | `Trifora.Core/DirectoryListing.cs` | 1 | partial | `Wildcard`, `QuickFilter`, folder sizes still to port |
| `Formatting.swift` | | 1 | todo | |
| `Localization.swift` | | 1 | todo | |
| `Bookmarks.swift` (with `FolderHistory`) | | 1 | todo | |
| `TransferPlan.swift` | | 1 | todo | |
| `FileOperation.swift` | | 1 | todo | Trash and copy differ per system |
| `ShellCommand.swift` | `Trifora.Platform` (`ShellInfo`) | 1 | partial | |
| `Places.swift` | | 1 | todo | Volumes and favourites only |
| `Themes.swift` | | 1 | todo | |
| `FileColumns.swift` | | 1 | todo | Name, extension, size and date in wave 1 |
| `FileDetails.swift` | | 2 | later | |
| `Archive.swift` | | 2 | later | SharpCompress instead of `/usr/bin/tar` |
| `FileSearch.swift`, `TextSearch.swift` | | 2 | later | |
| `TextDecoding.swift`, `LineIndex.swift`, `SyntaxHighlighter.swift`, `Markdown.swift`, `PrettyFormat.swift` | | 2 | later | Viewer |
| `TextDiff.swift`, `DirectoryComparison.swift`, `DirectorySync.swift` | | 2 | later | |
| `MultiRename.swift`, `Checksums.swift`, `DiskUsage.swift`, `Attributes.swift` | | 2 | later | |
| `FuzzyMatch.swift` | | 3 | later | Go to File |
| `Git.swift`, `MergeConflicts.swift`, `RecentChanges.swift` | | 3 | later | |
| `SFTP.swift`, `RemoteFileSystem.swift`, `Docker.swift` | | 3 | later | |
| `MCP.swift`, `Agents.swift`, `ContextExport.swift` | | 3 | later | |
| `ProjectCommands.swift`, `UserCommands.swift`, `Editors.swift`, `Secrets.swift` | | 3 | later | |
| `LaunchArguments.swift`, `CommandLineTool.swift` | | 3 | later | The `bifora` command |
| `Spotlight.swift` | | | n/a | |

## Decisions that differ from Bifora

Kept in [DECISIONS.md](DECISIONS.md): keyboard shortcuts on Windows and
Linux, and any behaviour that cannot be the same on the three systems.

## Shared test fixtures

Planned: a set of fixtures (archives, folder trees with tricky names,
copy conflicts) with the results expected by both test suites, so that the
same input gives the same answer in Bifora and in Trifora.
