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

- **Wave 1, done:** a usable orthodox file manager. Panels and tabs,
  navigation, marking, sorting and hidden files, file operations F5–F8,
  command line, toolbar and function-key bar, menus, settings (formats,
  language, terminal, themes and fonts), English and Italian, bookmarks,
  recent folders, quick filter, volumes and favourites.
- **Wave 2, done, in review:** archives, find files, viewer and comparison of files,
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
| 4. Sorting and hidden files | V-01 – V-09 | done | Tested: V-01 – V-03, V-05 – V-08. V-09: in an archive the extra columns stay empty; histories come with Git (wave 3) |
| 5. File operations | F-01 – F-12, F-14 – F-21 | partial | Tested: F-01 – F-07, F-09, F-10. F-18a, F-18b done. F-20: no extended attributes, ACLs or flags (see DECISIONS.md). F-13 (Quick Look): n/a; F3 opens Trifora's viewer |
| 6. Tabs and saved state | T-01 – T-10 | done | Tested: T-01 – T-06, reordering. T-09, T-10 by mouse only |
| 7. Locations dropdown | D-01 – D-03, D-05 | done | Volumes with free space, favourites. D-04 (cloud), D-06 – D-08 (network): later |
| 8. Command line | C-01 – C-15 | done | Tested: C-01, C-03 – C-07, C-09. PowerShell on Windows; C-11 opens Terminal, Windows Terminal or the desktop's terminal |
| 9. Toolbar | B-01, B-02, B-04 | done | B-03 (Customize Toolbar): n/a |
| 12l4. Themes and fonts | TH-01 – TH-09 | partial | Themes, light/dark, duplicate, rename, delete, rules, import, export, fonts. Colours as #RRGGBB, one page instead of four |
| 12s. Menus and help | H-01, H-02, H-04 | done | Menus hold the commands of waves 1 and 2. H-03, H-05, H-06: later |
| 12t. Right-click menus | R-01, R-02, R-04, R-06, R-07, R-09 | partial | Without the items of wave 3 (Git, Copy as Context, My Commands) |
| 12u. Quick filter | Q-01 – Q-05 | done | Tested: Q-01, Q-02, Q-04 |
| 12v. Recent folders | V-01 – V-03 | done | Tested: V-01 |
| 13. Bookmarks | K-01 – K-07 | done | Tested: K-02 |
| 14. Settings | P-01 – P-08, P-09 – P-13 | partial | P-01 – P-08 done. The terminal is the system's (Terminal, Windows Terminal, GNOME/KDE): no choice of terminal yet. P-14, P-15 (columns) done |
| 15. Localisation | I-01 – I-03 | done | Texts and keys taken from Bifora's `Localizable.strings`; a test checks every text has its English. I-04, I-05: n/a |
| 16. Robustness | R-01 – R-07 | partial | R-02, R-03, R-05, R-06 done; R-01 (tens of thousands of files) and R-07 (long sessions) not measured yet |

## Wave 2, by section of TESTING.md

Status as of 2026-11-29. "Tested" names the cases the automated tests
cover, in `tests/Trifora.App.Tests` and, for the core, the suites ported
from Bifora's. Checked on macOS; Windows and Linux are checked at the end
of the wave in their virtual machines.

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 10. Archives | A-01 – A-17 | done | Tested: the core with Bifora's fixtures, entering and leaving, F5 out of an archive, read-only, Alt+F5, passwords asked again and remembered, Ctrl+PgDn, tabs inside an archive, damaged archives. Formats differ: see DECISIONS.md |
| 10b. Operations in the background | B-01 – B-09 | done | Tested: B-01 – B-04 |
| 11. Drag and drop | G-01 – G-06 | done | Tested: G-01 – G-03, G-06 (what a drop does). Dragging to and from other applications by hand on macOS only so far |
| 12. Find files | S-01 – S-14 | done | Tested: S-10 – S-13, and the search itself in the core |
| 12b. Comparing and synchronizing folders | Y-01 – Y-10 | done | Tested: Y-01 – Y-03, and comparison and sync in the core |
| 12c. Viewer and comparison of files | V-01 – V-09, C-01 – C-05 | done | Tested: V-01, V-02, V-04, V-05, V-07, V-09 (archive), C-01, C-03, C-04 (line endings), C-05. Pictures open in the viewer; F3 and F4 differ: see DECISIONS.md. V-09 for commits: wave 3 |
| 12g. Multi-rename | M-01 – M-06 | done | Tested: all |
| 12h. Search in Files | T-01 – T-05 | done | Tested in the core; F3 on a result opens the viewer at its line |
| 12i. Checksums and utilities | K-01 – K-05 | done | Tested: all. Make Executable is dimmed on Windows |
| 12n. Disk space | D-01 – D-07 | done | Tested: D-01 – D-06. Clean Up does not look at what Git keeps |
| 12x. Change attributes | A-01 – A-08 | partial | Tested: A-01 – A-07. A-08 (administrator's password): no; Finder tags: n/a |

## Core, by file of BiforaCore

| Bifora file | Trifora | Wave | Status | Notes |
| --- | --- | --- | --- | --- |
| `FileItem.swift` | `Trifora.Core/FileItem.cs` | 1 | done | No packages (`.app`): macOS only |
| `DirectoryLoader.swift` | `Trifora.Core/DirectoryListing.cs`, `Matching.cs` | 1 | done | |
| `Formatting.swift` | `Trifora.Core/Formatting.cs` | 1 | done | Bifora's date patterns are translated to .NET's |
| `Localization.swift` | `Trifora.Core/Localization.cs` | 1 | done | |
| `Bookmarks.swift` (with `FolderHistory`) | `Trifora.Core/Bookmarks.cs` | 1 | done | |
| `TransferPlan.swift` | `Trifora.Core/TransferPlan.cs` | 1 | done | |
| `FileOperation.swift` | `Trifora.Core/FileOperation.cs`, `FileNode.cs` | 1 | done | Trash in `Trifora.Platform`; no extended attributes |
| `ShellCommand.swift` | `Trifora.Core/Shell.cs` | 1 | done | zsh, bash, fish, PowerShell, cmd. `TerminalApp` (choice of terminal): later |
| `Places.swift` | `Trifora.Platform` (`Volumes`, `Favourites`) | 1 | partial | Volumes and favourites; cloud and network later |
| `Themes.swift` | `Trifora.Core/Themes.cs` | 1 | done | Same JSON as Bifora |
| `FileColumns.swift` | `Trifora.Core/FileColumns.cs` | 2 | done | |
| `FileDetails.swift` | `Trifora.Core/FileDetails.cs`, `UnixNative.cs`, `WindowsNative.cs` | 2 | done | Owner and group as Windows gives them |
| `Archive.swift` | `Trifora.Core/Archive.cs` | 2 | done | SharpZipLib, SharpCompress and .NET's tar instead of `/usr/bin/tar` |
| `FileSearch.swift`, `TextSearch.swift` | `Trifora.Core/FileSearch.cs`, `TextSearch.cs` | 2 | done | |
| `TextDecoding.swift`, `LineIndex.swift`, `SyntaxHighlighter.swift`, `Markdown.swift`, `PrettyFormat.swift` | `Trifora.Core/TextDecoding.cs`, `LineIndex.cs`, `FileReader.cs`, `SyntaxHighlighter.cs`, `Markdown*.cs`, `PrettyFormat.cs`, `PropertyLists.cs` | 2 | done | Markdown and property lists read by Trifora's own code, checked against Foundation on thousands of files |
| `TextDiff.swift`, `DirectoryComparison.swift`, `DirectorySync.swift` | `Trifora.Core/TextDiff.cs`, `DirectoryComparison.cs`, `DirectorySync.cs` | 2 | done | Myers' algorithm: where two alignments are equally short, it may choose another |
| `MultiRename.swift`, `Checksums.swift`, `DiskUsage.swift`, `Attributes.swift` | `Trifora.Core/MultiRename.cs`, `Checksums.cs`, `DiskUsage.cs`, `Attributes.cs` | 2 | done | |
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
