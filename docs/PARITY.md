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

Status as of 2026-11-29. "Tested" names the automated tests that cover a
case; everything else was checked by hand on macOS or not yet on Windows
and Linux (see the notes).

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 1. Launch and layout | L-01 – L-04 | done | Window, divider and toolbar restored; long paths cut at their start |
| 2. Navigation | N-01 – N-06, N-08 – N-13 | done | Tested: N-02, N-03, N-05, N-09, N-10, N-11, N-12. N-07 (app bundles), N-14 – N-17 (Dock, Finder, new window): n/a |
| 3. Marking files | M-01 – M-07 | done | Tested: all. Ctrl+click on Windows and Linux |
| 4. Sorting and hidden files | V-01 – V-04 | done | Tested: V-01 – V-03. V-05 – V-09 (choice of columns): wave 2 |
| 5. File operations | F-01 – F-12, F-14 – F-21 | partial | Tested: F-01 – F-07, F-09, F-10. F-18a, F-18b done. F-20: no extended attributes, ACLs or flags (see DECISIONS.md). F-13 (Quick Look): n/a; F3 waits for the viewer (wave 2) |
| 6. Tabs and saved state | T-01 – T-10 | done | Tested: T-01 – T-06, reordering. T-09, T-10 by mouse only |
| 7. Locations dropdown | D-01 – D-03, D-05 | done | Volumes with free space, favourites. D-04 (cloud), D-06 – D-08 (network): later |
| 8. Command line | C-01 – C-15 | done | Tested: C-01, C-03 – C-07, C-09. PowerShell on Windows; C-11 opens Terminal, Windows Terminal or the desktop's terminal |
| 9. Toolbar | B-01, B-02, B-04 | done | B-03 (Customize Toolbar): n/a |
| 12l4. Themes and fonts | TH-01 – TH-09 | partial | Themes, light/dark, duplicate, rename, delete, rules, import, export, fonts. Colours as #RRGGBB, one page instead of four |
| 12s. Menus and help | H-01, H-02, H-04 | done | Menus hold only wave-1 commands. H-03, H-05, H-06: later |
| 12t. Right-click menus | R-01, R-02, R-04, R-06, R-07 | partial | Only the wave-1 items of each menu |
| 12u. Quick filter | Q-01 – Q-05 | done | Tested: Q-01, Q-02, Q-04 |
| 12v. Recent folders | V-01 – V-03 | done | Tested: V-01 |
| 13. Bookmarks | K-01 – K-07 | done | Tested: K-02 |
| 14. Settings | P-01 – P-08, P-09 – P-13 | partial | P-01 – P-08 done. The terminal is the system's (Terminal, Windows Terminal, GNOME/KDE): no choice of terminal yet. P-14, P-15 (columns): wave 2 |
| 15. Localisation | I-01 – I-03 | done | Texts and keys taken from Bifora's `Localizable.strings`; a test checks every text has its English. I-04, I-05: n/a |
| 16. Robustness | R-01 – R-07 | partial | R-02, R-03, R-05, R-06 done; R-01 (tens of thousands of files) and R-07 (long sessions) not measured yet |

## Core, by file of BiforaCore

| Bifora file | Trifora | Wave | Status | Notes |
| --- | --- | --- | --- | --- |
| `FileItem.swift` | `Trifora.Core/FileItem.cs` | 1 | done | No packages (`.app`): macOS only |
| `DirectoryLoader.swift` | `Trifora.Core/DirectoryListing.cs`, `Matching.cs` | 1 | done | Extra columns' details: wave 2 |
| `Formatting.swift` | `Trifora.Core/Formatting.cs` | 1 | done | Bifora's date patterns are translated to .NET's |
| `Localization.swift` | `Trifora.Core/Localization.cs` | 1 | done | |
| `Bookmarks.swift` (with `FolderHistory`) | `Trifora.Core/Bookmarks.cs` | 1 | done | |
| `TransferPlan.swift` | `Trifora.Core/TransferPlan.cs` | 1 | done | |
| `FileOperation.swift` | `Trifora.Core/FileOperation.cs`, `FileNode.cs` | 1 | done | Trash in `Trifora.Platform`; no extended attributes |
| `ShellCommand.swift` | `Trifora.Core/Shell.cs` | 1 | done | zsh, bash, fish, PowerShell, cmd. `TerminalApp` (choice of terminal): later |
| `Places.swift` | `Trifora.Platform` (`Volumes`, `Favourites`) | 1 | partial | Volumes and favourites; cloud and network later |
| `Themes.swift` | `Trifora.Core/Themes.cs` | 1 | done | Same JSON as Bifora |
| `FileColumns.swift` | | 2 | later | Name, extension, size and date are fixed in wave 1 |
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
| `ProjectCommands.swift`, `UserCommands.swift`, `Editors.swift` | | 3 | later | |
| `Secrets.swift` | `Trifora.Core/SecretNames.cs` | 1, 3 | partial | Names only, for their colour; contents in wave 3 |
| `LaunchArguments.swift`, `CommandLineTool.swift` | | 3 | later | The `bifora` command |
| `Spotlight.swift` | | | n/a | |

## Decisions that differ from Bifora

Kept in [DECISIONS.md](DECISIONS.md): keyboard shortcuts on Windows and
Linux, and any behaviour that cannot be the same on the three systems.

## Shared test fixtures

Planned: a set of fixtures (archives, folder trees with tricky names,
copy conflicts) with the results expected by both test suites, so that the
same input gives the same answer in Bifora and in Trifora.
