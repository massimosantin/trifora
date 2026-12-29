# Parity with Bifora

Bifora (the native macOS app, Swift and AppKit) leads; Trifora follows.
The two apps share no code: they share the specification, Bifora's
`TESTING.md`, referred to here by section title and test ID as they are
written there (IDs repeat across sections, so always give both).

**Reference:** Bifora `b9ead02` (after 0.8.4, 2026-12-28). When a feature lands in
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
- **Wave 2, done:** archives, find files, viewer and comparison of files,
  comparing and synchronizing folders, multi-rename, search in files,
  checksums, disk space, change attributes, extra columns, drag and drop,
  operations in the background.
- **Wave 3, done:** Git, SFTP, Docker, agents (MCP), project and
  personal commands, Copy as Context, editor integration, secrets, Go to
  File, Launch Agent Here, the `trifora` command (Bifora's `bifora`).
- **Wave 4, done (decided 2026-11-29):** what is left of Bifora,
  plus releasing Trifora. Updates with Velopack (Bifora's Sparkle, 12l3)
  and the packages of the three systems; Help's manual, What's New,
  GitHub and Report a Problem; cloud drives and network servers in the
  locations dropdown, Connect to Server; the administrator's password for
  owner and group; folders given by the system (macOS's Dock and
  `open -a`, Windows' and Linux's Open With); the tooltip on secret names;
  Customize Toolbar, with the buttons of waves 2 and 3; the four pages of
  Appearance with a colour picker; tens of thousands of files and long
  sessions measured and made fluid.
- **Wave 5, done, in review (2026-11-29):** Bifora from `4bc1ec3` to
  `769b777` (0.6.5 and 0.6.6), as listed in "Bifora 0.6.5 and 0.6.6" below.
- **Wave 6, done (2026-11-30):** Bifora from `769b777` to `a01620b`, as
  listed in "Bifora 0.6.7 and archives that change" below, with a fix of
  Trifora's own asked for by the user: leaving an archive found inside
  another goes back into that one, and its temporary copy is deleted.
- **Wave 7, done (2026-11-30):** Bifora from `a01620b` to `5fbff10`
  (0.6.8, 0.6.9 and 0.7.0), as listed in "Bifora 0.6.8 – 0.7.0:
  Kubernetes" below. `5fbff10` only adds Bifora's `docs/spec`.
- **Wave 8, done (2026-12-01):** Bifora from `5fbff10` to `05d756b`
  (0.7.1 and 0.7.2), as listed in "Bifora 0.7.1 and 0.7.2" below.
- **Wave 9, done (2026-12-01):** Bifora from `05d756b` to `b9abea3`
  (0.7.3), as listed in "Bifora 0.7.3" below.
- **Wave 10, done (2026-12-02):** Bifora from `b9abea3` to `75145c0`
  (0.7.4), as listed in "Bifora 0.7.4" below.
- **Wave 11, done on macOS and Linux (2026-12-02):** Bifora from `75145c0`
  to `ae69a1e` (0.7.5 and 0.7.6), as listed in "Bifora 0.7.5 and 0.7.6"
  below. The states Windows gives to cloud files are not tried yet on a
  real cloud folder.
- **Wave 12, done (2026-12-03; on Windows 2026-12-06):** Bifora from `ae69a1e`
  to `cedf61a` (0.7.7, 0.7.8 and 0.7.9), as listed in "Bifora 0.7.7 to
  0.7.9" below.
- **Wave 13, done (2026-12-03; on Windows 2026-12-06):** Bifora from `cedf61a`
  to `5e17f05` (0.7.10 and 0.7.11), as listed in "Bifora 0.7.10 and 0.7.11"
  below.
- **Wave 14, done (2026-12-11):** Bifora from `5e17f05` to `1dea837`
  (0.7.12 to 0.7.16), as listed in "Bifora 0.7.12 to 0.7.16" below. WebDAV
  and the shares of a real server were not tried by hand on any system.
- **Wave 15, done (2026-12-17):** Bifora from `1dea837` to `1a0358e`
  (0.7.17 to 0.8.0), as listed in "Bifora 0.7.17 to 0.8.0" below.
  Tested on macOS and Windows; the Linux VM has no git, so its git tests
  are skipped there.
- **Wave 16, done (2026-12-18):** Bifora from `1a0358e` to `34fc4f7`
  (0.8.1), as listed in "Bifora 0.8.1" below.
  Tested on macOS and Windows; the Linux VM has no git.
- **Wave 17, done (2026-12-22):** Bifora from `34fc4f7` to `c52da7f`
  (0.8.2), as listed in "Bifora 0.8.2" below.
  Tested on macOS, Windows and Linux; the Linux VM has no git, so its git
  tests are skipped there.
- **Wave 18, done (2026-12-22):** Bifora from `c52da7f` to `d5d674d`
  (0.8.3), as listed in "Bifora 0.8.3" below.
- **Wave 19, done (2026-12-29):** Bifora from `d5d674d` to `b9ead02`
  (0.8.4), as listed in "Bifora 0.8.4" below.
  Tested on macOS and Linux; not on Windows yet.
- **n/a for now:** Spotlight, Finder tags, the Dock menu, Quick Look,
  Keychain, Sparkle (Trifora updates with Velopack), the search field of
  macOS's Help menu (H-06).

## Wave 1, by section of TESTING.md

Status as of 2026-11-29. "Tested" names the automated tests that cover a
case; everything else was checked by hand on macOS or not yet on Windows
and Linux (see the notes).

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 1. Launch and layout | L-01 – L-04 | done | Window, divider and toolbar restored; long paths cut at their start |
| 2. Navigation | N-01 – N-06, N-08 – N-13 | done | Tested: N-02, N-03, N-05, N-09, N-10, N-11, N-12. N-07 (app bundles), N-14 – N-17 (Dock, Finder, new window): n/a |
| 3. Marking files | M-01 – M-07 | done | Tested: all. Ctrl+click on Windows and Linux |
| 4. Sorting and hidden files | V-01 – V-09 | done | Tested: V-01 – V-03, V-05 – V-08. V-09: in an archive the extra columns stay empty; the history of Git opens in a window (see DECISIONS.md) |
| 5. File operations | F-01 – F-12, F-14 – F-21 | partial | Tested: F-01 – F-07a, F-09, F-10. F-18a, F-18b done. F-20: no extended attributes, ACLs or flags (see DECISIONS.md). F-13 (Quick Look): n/a; F3 opens Trifora's viewer |
| 6. Tabs and saved state | T-01 – T-10 | done | Tested: T-01 – T-06 (T-01 with the + after the tabs too, as in Bifora, since 2026-12-11), reordering. T-09, T-10 by mouse only |
| 7. Locations dropdown | D-01 – D-08 | done | Volumes with free space, favourites, cloud drives and the network of each system (wave 4). Tested: D-01, D-04, D-06, D-08; D-07 (logging in to a real server) by hand |
| 8. Command line | C-01 – C-15 | done | Tested: C-01, C-03 – C-07, C-09. PowerShell on Windows; C-11 opens the terminal of the settings |
| 9. Toolbar | B-01 – B-04 | done | Tested: B-01 – B-03. Customize Toolbar is a window of Trifora's own, with Bifora's 49 buttons and three more (wave 4) |
| 12l4. Themes and fonts | TH-01 – TH-13 | done | Tested: all. Bifora's four pages with their previews and colour wells (wave 4) |
| 12s. Menus and help | H-01 – H-05 | done | A test checks no two commands share a key. H-03: the README on GitHub, there is no PDF manual. H-06: n/a |
| 12t. Right-click menus | R-01, R-02, R-04, R-06, R-07, R-09 | done | With Git, Copy as Context, Launch Agent Here and My Commands (wave 3); the Git submenu checked by hand |
| 12u. Quick filter | Q-01 – Q-05 | done | Tested: Q-01, Q-02, Q-04 |
| 12v. Recent folders | V-01 – V-03 | done | Tested: V-01 |
| 13. Bookmarks | K-01 – K-07 | done | Tested: K-02 |
| 14. Settings | P-01 – P-15 | done | P-09 – P-13: the choice of terminal on each system (wave 3), tested with a made-up computer of each system. P-14, P-15 (columns) done |
| 15. Localisation | I-01 – I-03 | done | Texts and keys taken from Bifora's `Localizable.strings`; a test checks every text has its English. I-04, I-05: n/a |
| 16. Robustness | R-01 – R-07 | done | Tested: R-01 (30,000 files; 50,000 list in about 120 ms and sort in about 55 ms on the Mac), R-07 (watchers, windows, tabs and Git monitors let go). On Linux the panels watch with inotify directly: see DECISIONS.md |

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
| 12c. Viewer and comparison of files | V-01 – V-09, C-01 – C-05 | done | Tested: V-01, V-02, V-04, V-05, V-07, V-09 (archive), C-01, C-03, C-04 (line endings), C-05. Pictures open in the viewer; F3 and F4 differ: see DECISIONS.md. V-09 for commits: through the history of Git |
| 12g. Multi-rename | M-01 – M-06 | done | Tested: all |
| 12h. Search in Files | T-01 – T-05 | done | Tested in the core; F3 on a result opens the viewer at its line |
| 12i. Checksums and utilities | K-01 – K-05 | done | Tested: all. Make Executable is dimmed on Windows |
| 12n. Disk space | D-01 – D-07 | done | Tested: D-01 – D-06. Clean Up leaves out the folders Git keeps files in (wave 3) |
| 12x. Change attributes | A-01 – A-08 | done | Tested: all (A-08 with the password asked by macOS or pkexec, simulated). Finder tags: n/a; on Windows no owner or group |

## Wave 3, by section of TESTING.md

Status as of 2026-11-29. As for wave 2: "Tested" names the cases the
automated tests cover. Run on macOS, Windows and Linux; tests that need
git, sshd or docker skip where these are missing (Linux VM: no git;
Windows: no sshd for the test server).

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 12d. Recent changes and worktrees | R-01 – R-04, W-01 – W-05 | done | Tested: W-01, W-02, R-01, R-03 |
| 12e. Copy as Context | X-01 – X-05 | done | Tested: all (X-04 in the core) |
| 12f. Editor | E-00 – E-06 | done | Tested: E-02 – E-05. E-00: the agent's settings are on a page of their own. Editors of each system: see DECISIONS.md |
| 12j. Go to File | J-01 – J-04 | done | Tested: J-01 – J-03. A window of its own rather than a panel over the window |
| 12k. Launch Agent Here | A-01 – A-03 | done | Tested: A-01, A-02, in the terminal of the settings |
| 12l. SFTP panels | F-01 – F-11 | done | Tested: F-01 – F-09, against a throwaway sshd on macOS and Linux. SSH.NET; no ssh-agent, ProxyJump or Keychain: see DECISIONS.md |
| 12l2. Docker containers | DK-01 – DK-08 | done | Tested: DK-01 – DK-07, with Podman on macOS; skipped without docker or podman |
| 12m. Secrets | Z-01 – Z-05 | done | Tested: all |
| 12o. Agents (MCP) | P-01 – P-09 | done | Tested: all (P-09 with a launcher made up for the test). Windows' socket and `.cmd` checked by the tests only |
| 12p. Project commands | J-01 – J-05 | done | Tested: all. "In the Terminal" is a submenu, not Option held down |
| 12q. Your own commands | U-01 – U-07 | done | Tested: U-01 – U-06; U-07 by the commands dimmed in archives |
| 12r. Command line | L-01 – L-08 | done | Tested: L-01 – L-05, L-07 (and `open -a` tried for real on macOS). L-06: the Trifora used last, not the one in front |
| 12z. Compare with a branch or commit | B-01 – B-05 | done | Tested: B-01 – B-03 |
| 12za. Resolve a merge conflict | MC-01 – MC-07 | done | Tested: MC-01 – MC-04 |
| 17. Git | G-01 – G-63 | done | Tested: most of G-01 – G-59 in the app, more in the core. G-31, G-33: the history is a window. No Git buttons on the toolbar yet |

## Wave 4, by section of TESTING.md

Status as of 2026-11-29: the sections wave 4 finished are in the tables
above; this one is new.

| Section | Tests | Status | Notes |
| --- | --- | --- | --- |
| 12l3. Automatic updates | U-01 – U-07 | partial | Velopack instead of Sparkle. Tested: U-01, U-02, U-04 – U-06 with a local feed. U-03: Velopack has no signature of its own. U-07: 0.1.0 published for the three systems on the repository, public since 2026-11-29 |

## Bifora 0.6.5 and 0.6.6 (wave 5)

Bifora `4bc1ec3..769b777`, 11 commits, read and built on 2026-11-29.
Tested on macOS, Windows and Linux; what each row became is in the
Status column, the choices in DECISIONS.md.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Servers with no SFTP, through their shell (`SSHShell.swift`, `RemoteFileSystem.swift`) | Core "Servers without SFTP"; 12l F-10 | done | With SSH.NET: when the SFTP subsystem is refused, the same connection runs `ls`, `cat`, `mkdir`, `mv`, `rm` through exec channels (no master connection to share); dates in UTC, names quoted for `sh`, what the login shell prints left out; "No SFTP, through the shell" in the status line. Tests against the throwaway sshd started with no `Subsystem sftp` |
| Saved servers in a window of their own (`SavedServers.swift`, `ServersWindow.swift`) | Core "Saved servers"; 12l F-11 | done | Bifora's JSON (name, group, user, port, folder, key, notes), the SFTP Servers window on Connect to SFTP Server (⌃⌘K; Ctrl+N elsewhere), New, Edit, Duplicate, Delete, the dropdown listing them by name. The password: in each system's own store — macOS's Keychain, Windows' Credential Manager, the Secret Service on Linux (through D-Bus, Tmds.DBus already shipped) — which changes the decision "no Remember" in DECISIONS.md |
| The command line on the panel's server or container (`RemoteCommand.swift`, `Docker.swift`, `RemoteLaunch.swift`) | Core "Terminal on servers"; 12l F-12; 12t T-10 | done | In the output mode: the line to `sh` in the panel's folder over the panel's SSH.NET connection (exec), or `docker exec -i … sh -s`; a `cd` moves the panel; a server that offers only SFTP dims the line with "This server offers only SFTP: no commands" |
| A real terminal under the panels (`EmbeddedTerminal.swift`, `TerminalShell.swift`; SwiftTerm, MIT) | Core "Terminal shell"; 12t T-01 – T-09 | done | The largest piece. A terminal control for Avalonia over a pseudo-terminal (ConPTY on Windows, forkpty on macOS and Linux): candidates with permissive licences are Porta.Pty or MiniPty for the PTY and AgentSpace.Avalonia.XTerm, Terminal.Avalonia or Exclr8.Terminal for the screen — to be tried first, before choosing. The shell kept open: zsh with Bifora's ZDOTDIR on macOS, the user's shell on Linux (bash's `PROMPT_COMMAND`, zsh's `precmd`), PowerShell on Windows (a `prompt` that writes OSC 7); a `cd` there moves the panel, moving the panel types a `cd` at the prompt (the foreground process group on Unix; OSC 133 prompt marks on Windows, where ConPTY gives no process group). A running program takes the keyboard and gives it back at the prompt. On a server the shell is an SSH.NET shell stream with a pty; in a container `docker exec -it` in a local PTY. Detach into a window, the whole window, the bar's buttons |
| Where the command line runs: terminal or output (`Preferences.swift`, `MainMenu.swift`, `Toolbar.swift`) | 12t T-10, T-07; 17 G-37 | done | Settings → Terminal → Command line, the terminal by default as in Bifora. Ctrl+O shows the pane the command line writes into and Ctrl+Shift+O the other (the menus swap their keys, the toolbar button follows); project and personal commands and git keep the output pane. Keys proposed for Windows and Linux, to record in DECISIONS.md: terminal or panels Alt+O (Bifora ⌃⌘O), whole window Alt+Shift+O (⌃⌥O), detach Ctrl+Alt+Shift+O (⌃⌥⌘O) |
| Acknowledgements (`THIRD-PARTY-NOTICES.md`, `HelpMenu.swift`) | — | done | A `THIRD-PARTY-NOTICES.md` with the notice of every package Trifora ships (made from the licence check's list) and Solarized's, inside the packages; Help → Acknowledgements opens it laid out in the viewer, else on GitHub |
| Markdown wraps whatever Wrap says (`ViewerWindow.swift`) | 12c | done | Trifora has a cousin of the bug: the laid-out page scrolls sideways and is 900 wide at most, so in a narrow viewer paragraphs do not wrap to the window. Lay it out to the viewer's width |
| The output follows its end when hidden or small | 8 | done | Trifora scrolls to the end on every line and on showing the pane; to confirm with a test and keep it from following while the user reads back |
| Manual (`docs/manual`) | — | n/a | Trifora has no manual yet; Help opens the README |

As built: the terminal is Iciclecreek.Avalonia.Terminal (its screen,
over XTerm.NET) on Porta.Pty (ConPTY, forkpty), chosen after trying
seven screens and three pseudo-terminals; on a server it is an SSH.NET
shell stream over the panel's connection. Passwords of saved servers go
to macOS's Keychain (the same items as Bifora's), Windows' Credential
Manager or the Secret Service. Not checked by hand yet: dead keys and
input methods in the terminal (T-05), fish, the secret stores of Windows
and Linux beyond the tests. Windows and Linux keys differ from the plan:
Show Command Output is Alt+Shift+O (Ctrl+Shift+O is Go to Documents),
the whole window F11.

## Bifora 0.6.7 and archives that change (wave 6)

Bifora `769b777..a01620b`, read and built on 2026-11-30.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Copy into archives, move out of them and delete inside them (`ArchiveEdit.swift`, `MainWindowController.swift`) | Core "Archives"; 10 A-07 – A-09 (the new ones) | done | `ArchiveEdit` in Trifora.Core: the archive taken out next to itself, changed, packed again in its format (a protected zip with its password) and put in place only when complete. F5 and F6 into an archive in the other panel (proposed as the destination), Ctrl+V and drops add to it, asking before replacing; F8 and Shift+F8 inside delete for good after saying so; F6 inside moves out, removing only what reached its place. Renaming, new folders and files, editing and packing inside stay refused, as do .7z, .tar.xz and .rar (read only in Trifora) and copies of archives found in archives. Tested: the core on zip, tar, .tar.gz, .tar.bz2 and .tar.zst; A-07, A-08, A-09, drops and paste |
| Packing one folder keeps its whole name (`MainWindowController.swift`) | 10 A-06 (the new one) | done | Trifora already proposed `Nuwa.Lindale.App.zip` |
| A folder named like an application is a folder unless it is a bundle (`FileItem.swift` `PackageCheck`) | 2 N-07 | n/a | Trifora has no packages: such folders were always folders. On macOS its icon is the Finder's folder unless the folder has a bundle's layout (`MacFileIcons`) |
| Leaving an archive found in an archive (Trifora's own) | 10 A-09 (the old one) | done | Bifora too shows the copy and leaves it to its temporary folder. In Trifora `NestedArchives` remembers where each copy was found: going up from it goes back into the outer archive with the cursor on it, Back to a copy deleted since does too, a tab saved there is saved as the outer archive, and the copy is deleted as soon as no tab shows it (all of them when Trifora closes) |

## Bifora 0.6.8 – 0.7.0: Kubernetes (wave 7)

Bifora `a01620b..5fbff10`, read on 2026-11-30. Tested on macOS, Windows
and Linux with a `kubectl` played by a shell script (`FakeKubectl`): its
`exec` runs the command on the files of the test, so listings, copies
with `cat`, renames and deletes are real; contexts, pods, logs,
kustomize, diff, apply and port-forward answer as kubectl does. Not on
Windows, which has no `sh` for the script. No real cluster was used.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Return on an archive of a server enters a copy; `..` goes back to the server folder (`3160c09`) | 10 A-10 | done | `NestedArchives` keeps the server folder as the origin of the copy: up from its top, Back into it once deleted and a tab saved there all go back to the server with the cursor on the archive; the header shows the archive's address on the server; the copy can only be read and is deleted once no tab shows it. Tested with a pod as the server |
| Settings → Containers: Docker and Podman (on), Kubernetes pods (off), production contexts `*prod*` (`6f341af`) | 12l5 K-01 | done | What is off is not in the locations dropdown nor in Go |
| The pods of kubectl's current context in the locations dropdown, one item per container; Go → Open a Kubernetes Pod (`6f341af`) | 12l5 K-02, K-07 | done | A dialog with context, pod, container and folder; the pods are read again when the context changes |
| A pod as a remote file system: `ls` in UTC, `cat` both ways with dates and permissions, `mkdir`, `mv`, `rm` through `kubectl exec` (`6f341af`) | Core "Kubernetes"; 12l5 K-03, K-06 | done | `KubernetesConnection` in Trifora.Core. Addresses as Bifora's `k8s://pod/path?context=…&namespace=…&container=…`, the query after the path; the header shows `k8s://context/namespace/pod/container:path`. kubectl is found in the PATH of the login shell (macOS and Linux) and where Homebrew, Docker Desktop, Rancher Desktop, OrbStack, snap, winget, Chocolatey and Scoop put it, looked for off the UI thread |
| Terminal, command line and Open Terminal Here as `kubectl exec -it` (`6f341af`) | 12l5 K-05 | done | The built-in terminal runs it in a pseudo-terminal, as `docker exec`. Not tried on a real cluster |
| Production contexts: the panel's bar red, every write asks first (`6f341af`) | 12l5 K-04 | done | Copy or move in, move out, New Folder, Rename, Delete, F4 |
| Remote rows take their icons from the name, not this disk (`6f341af`) | — | done | Trifora already did |
| Commands → Kubernetes: Container Log followed in the viewer, Previous Container Log (`56ed52b`) | Core "Kubernetes tools"; 12l5 K-08, K-09 | done | Closing the viewer, or Trifora, stops kubectl |
| ConfigMaps and Secrets as read-only folders, a Secret's values decoded (`56ed52b`) | 12l5 K-10 | done | `KubeConfigDataConnection`; the status line says Read only, the command line is dimmed |
| Render with Kustomize and Helm, Compare with the Cluster, Apply to the Cluster (`56ed52b`) | 12l5 K-11 | done | Apply asks naming the context, again in production, and runs in the output pane |
| Port-forwards, until stopped or until Bifora quits (`56ed52b`) | 12l5 K-12 | done | Listed in Commands → Kubernetes → Running Port-forwards, each with an item that stops it: Trifora has no Dock menu |
| Recent folders show remote ones by their readable address (`56ed52b`) | — | done | |
| A specification of Bifora in `docs/spec` (`5fbff10`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.1 and 0.7.2 (wave 8)

Bifora `5fbff10..05d756b`, read on 2026-12-01. Most of it is Bifora's
specification (`docs/spec`), its manuals and its test plan, whose case IDs
were renumbered (Archives now from A-1, the terminal 12k2): the IDs cited
above are those of before.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Stage in the right-click menu of the Git Status window asks about secrets first (`bc73d27`) | 12g G-58 | done | As Stage in the Git menu. Tested |
| Run and Run in Terminal dimmed where no command runs: a server with only SFTP, ConfigMaps and Secrets (`bc73d27`) | 12k2 | done | Tested on ConfigMaps and Secrets |
| The user's commands running in the background end when the app quits, with what they started (`bc73d27`) | Core "Shell"; CMD-34 | done | Trifora's `Terminate` already ends the whole tree at once; the workspace now keeps the background commands and ends them when it closes. Tested |
| File → Open as Archive: any file entered as an archive, a message on one that is not, on servers and in containers through a copy (`e4d0e84`) | 10 A-10 | done | Shift+Cmd+Down on macOS, Ctrl+Page Down everywhere. Trifora has no packages, so the item is always Open as Archive. Files are told by their first bytes: zip, 7z, rar and now plain tar too. Tested, also on a pod |
| `--help` names `k8s://` (`11ad378`) | — | done | And `trifora k8s://…` now passes the address on, which it did not |
| Synchronize Folders: Return shows the row, Cmd+Return synchronizes (`428d07b`) | 12b Y-06, Y-09 | done | Return already showed the row in Trifora; Cmd+Return (Ctrl+Enter on Windows and Linux) now synchronizes after the question, with a tooltip. Tested |
| Comments, specification, manuals, test plan (`cb85725`, `11ad378`, `92e55ed`, `05d756b`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.3 (wave 9)

Bifora `05d756b..b9abea3`, read on 2026-12-01.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| A value cut short by its column shows whole under the mouse, in the panels and the other lists; the fixed tooltips of kind, tags and link target are gone, a broken link still says so (`33ea628`) | 4 V-10 | done | A tooltip, not text drawn over the cell (see DECISIONS.md). In the panels the list measures the cell under the mouse; elsewhere every text cut with an ellipsis gets it, and a transparent background so that Avalonia finds it under the mouse (the tooltips cells already had, such as a name's path in Checksums, now show too). A cut name keeps the secret or recent note below it. Shortcuts and bookmarks now cut long lines too. Trifora never had the fixed tooltips. Tested |
| Manuals, version, appcast (`38a5db5`, `08bc4d9`, `b9abea3`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.4 (wave 10)

Bifora `b9abea3..75145c0`, read on 2026-12-02.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| The bookmarks menu offers Rename “name”… for the bookmark of the folder shown; with Option held every bookmark is its own Rename item; an empty name gives back the folder's (`69d2409`) | 13 BM-01, BM-08 | done | Avalonia menus have no items that change while Option is held: the star clicked with Alt held opens the menu with a Rename item for each bookmark (Ctrl+D always opens the usual one). Tested |
| Holding the mouse button still on a row for 0.8 seconds opens its name in a field over the row, the base name selected; Return renames as Shift+F6, on servers too; Esc or a click elsewhere cancels; not on `..`, in an archive or a history (`e8802ed`) | 5 F-22 | done | The same delay and tremble (4 points). Trifora's git history is a window, not a panel; ConfigMaps and Secrets, read-only, open no field either. Tested, also on an SFTP server |
| Manuals, specification, version, appcast (`6407e99`, `75145c0`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.5 and 0.7.6 (wave 11)

Bifora `75145c0..ae69a1e`, read on 2026-12-02.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| A tab on a bookmarked folder has the name of the bookmark, unless turned off in Settings → Bookmarks; its tooltip shows the path (`e386c22`) | 13 BM-10 | done | `Workspace.TabTitle`; the bar is made again when a title changes |
| Rename in Settings → Bookmarks edits the name in its row (`e386c22`) | 13 BM-09 | done | A field in the row of the list: Return or a click elsewhere keeps, Esc leaves. The Name and Path fields under the list stay |
| A cloud or a tick on the icons of the files of cloud folders, words in the tooltip of the icon, following downloads every two seconds; off in Settings → Appearance (`97b0e08`) | 4 V-11, V-12, V-13 | done on macOS, not tried on Windows, n/a on Linux | macOS as Bifora (`SF_DATALESS`, iCloud's own answer for Desktop and Documents). Windows from the recall attributes, inside the folders of the services registered with Windows. Drawn by Trifora instead of SF Symbols (see DECISIONS.md) |
| Manuals, specification, versions, appcast (`ab278bb`, `09f3099`, `67474f6`, `5fb0220`, `ae69a1e`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.7 to 0.7.9 (wave 12)

Bifora `ae69a1e..cedf61a`, read on 2026-12-03.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| A link to a folder is entered under its own path, and Backspace goes back to it; searches, Go to File, comparison, disk space, secrets, Copy as Context and uploads work when they start from a link; links inside folders are still not followed (`5ba83bd`) | 2 N-18 | done | .NET lists the folder behind a link by itself: what changed is the path entered (Trifora went to where the link leads), the volume that disk space and Clean Up compare with, and a link inside a git repository, which git lists as one file (Bifora's `838bbf3`, wave 13). Tested |
| A link to an application is launched (`5ba83bd`) | 2 N-18 | n/a | No packages in Trifora |
| A link to a folder moved to a server with something left behind loses none of the files behind it; all sent, only the link goes to the Trash (`41b426c`) | — | done | `Workspace.TrashSources`. Tested on an SFTP server |
| Each cloud drive once, without the links beside it; the account only where a service has more than one (`64f8775`) | 7 D-04 | done | On the three systems (see DECISIONS.md). Tested |
| A tab on the folder of a cloud drive has the name of the drive, unless its bookmark was given another name (`fba89b7`) | 7 D-04 | done | `Workspace.TabTitle`, from the drives the dropdown knows, on the three systems. Tested |
| Specification, versions, appcast (`b5707af`, `535cb42`, `2b2d992`, `cba647e`, `ae5bd43`, `5620eea`, `92e9681`, `dcb14d2`, `ec65377`, `a0d0bb9`, `cedf61a`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.10 and 0.7.11 (wave 13)

Bifora `cedf61a..5e17f05`, read on 2026-12-03.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| In a git repository, Copy as Context and Search in Files on a link (or below one) that leads out of it read the folder the link leads to; one that stays in it is still listed by git (`838bbf3`) | Core "Linked folders" | done | Links that lead out were done with wave 12. Search in Files now lists through git the links that stay in, so what git ignores stays out there too, under the path of the link. Tested |
| Space marks and moves down, measuring the folder it marked (`7d81397`) | 3 M-01 | done | Tested |
| What can be laid out is told in the core (`FormattedKind`, `defada3`) | Core "Viewer and comparison of files" | done | `PrettyFormat.KindOf`, for the viewer. Tested |
| The quick view: files laid out, Text and Formatted, right-click item, line numbers, following the settings (`defada3`) | 12w QV-06 – QV-10, 12t RM-01 | n/a | Trifora has no quick view in the other panel |
| Specification, versions, appcast (`98620ef`, `76cff8b`, `0fb384a`, `1727d86`, `6ccde81`, `10054c1`, `5e17f05`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.12 to 0.7.16 (wave 14)

Bifora `5e17f05..1dea837`, read on 2026-12-11.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| An SMB server of the network opens a submenu of its shares, read without a password; a server that wants a login says so, and Connect… leaves it to the system (`1835712`) | 7 D-06, Core "Places" | done | macOS `smbutil view -N`, Linux `gio mount` as a guest then `gio list`; Windows lists no servers. Bonjour names with spaces now parse. Tested with a platform of the test's own |
| Connect to Server mounts an `http`/`https` address (`webdav`, `davs`…) as WebDAV; the address of a SharePoint library from the browser becomes its folder; a failure on SharePoint Online points to OneDrive; an address already encoded is not encoded twice (`7615019`) | 7 D-08, Core "Places" | done | See DECISIONS.md for each system. Tested with commands of the test's own; no real WebDAV server |
| Connect to Server offers the last ten addresses, completes what is typed, Remove from List (`34d4b0f`) | 7 D-08 | done | An `AutoCompleteBox`, see DECISIONS.md. Tested |
| Delete (and Backspace) takes a host of `~/.ssh/config` off the SFTP Servers list and the dropdown, without touching the file (`34d4b0f`) | 12l, spec REM-32 | done | Tested |
| Settings → For Developers → File access: whether the app has Full Disk Access, and a button to that list of System Settings (`34d4b0f`) | — | done | macOS only. Not tried by hand |
| The app signed with Bifora's own certificate (`34d4b0f`) | — | n/a | Trifora's packages are made by Velopack |
| A drag that starts on a marked file carries all the marked ones, each an item of its own, and the picture shows how many (`c870dbe`, `a847603`) | 11 DD-04 | done | Trifora already dragged every marked file as an item of its own, and one not marked alone. The picture under the pointer is the system's: Avalonia draws none of its own |
| Specification, manual, versions, appcast (`724ed62`, `1a4aab8`, `c3c3459`, `ac2deef`, `ebc3b7a`, `7ed2be0`, `7eea7a2`, `928a1dd`, `7940cca`, `12067a7`, `8d8a10b`, `c49e6e0`, `26aecba`, `c1d26a8`, `1dea837`) | — | n/a | Documentation of Bifora's |

## Bifora 0.7.17 to 0.8.0 (wave 15)

Bifora `1dea837..1a0358e`, read on 2026-12-17.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| A file that still holds conflict markers is neither staged nor committed; a merge with everything resolved is completed by its commit, even when nothing differs; Status says so (`46e9dc3`) | 12za MC-08, MC-09 | done | Tested |
| The git features are off until turned on in Settings → For Developers: menu, toolbar buttons, keys, states in the panels (`10fe39d`) | 17 G-10 | done | Who used Trifora before keeps them on, see DECISIONS.md. The Git page is gone, its settings are in For Developers. Tested |
| Discard Changes, from the panel and the Status window (`c6928a2`) | 17 G-64 – G-66 | done | Tested with a trash of the test's own; see DECISIONS.md |
| Amend the last commit, with a warning when a remote has it (`c6928a2`) | 17 G-67, G-68 | done | Tested |
| Continue and Abort a merge, rebase, cherry-pick or revert, named in the menu (`c6928a2`) | 12za MC-10 – MC-12 | done | Tested |
| Merge a branch into the current one; the history of another branch (`a69a93e`) | 17 G-70, G-74 | done | Tested |
| Tags: new, history, push, delete (`a69a93e`) | 17 G-75, G-76 | done | Tested |
| From a commit of the history: new branch, new tag, cherry-pick, revert, copy its hash or message (`a69a93e`) | 17 G-71 – G-73 | done | In the right click of the history window, see DECISIONS.md. Tested, but for the two copies |
| Stop Tracking, also offered by Add to .gitignore (`a69a93e`) | 17 G-56, G-69 | done | Tested |
| The settings window wide enough for every section; For Developers in four pages (`2b47801`) | 12f E-00 | n/a | Trifora lists its sections down the side, and For Developers is one page |
| Glossary, specification, manual, versions, appcast (`11d5068`, `76618d0`, `7c247a0`, `f9a32f5`, `678250c`, `134f572`, `3b144d3`, `bd4a176`, `505bdb2`, `dd58a14`, `a640146`, `522e1cf`, `1a0358e`) | — | n/a | Documentation of Bifora's |

## Bifora 0.8.1 (wave 16)

Bifora `1a0358e..34fc4f7`, read on 2026-12-18.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Show Authors of the Lines (Blame): each line of a file with the commit that last changed it; a click shows what else that commit changed (`791e311`) | 17 G-77 | done | Tested, but for the tooltip |
| Open on the Remote's Website: a file, a folder or a commit, on GitHub, GitLab, Bitbucket or Gitea, never with the credentials of the remote's address (`791e311`) | 17 G-78, G-79, 12t RM-08 | done | For a commit, in the right click of the history window. Tested |
| Stash Chosen Files, in the Stash list and in the right click (`791e311`) | 17 G-80, 12t RM-01 | done | Tested |
| Glossary, specification, manual, version, appcast (`9571771`, `ce61fb5`, `34fc4f7`) | — | n/a | Documentation of Bifora's |

## Bifora 0.8.2 (wave 17)

Bifora `34fc4f7..c52da7f`, read on 2026-12-22.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| Security: no git command runs in a repository whose own configuration, or that of a submodule, makes git run commands, until the user accepts them; Go to File, the searches, Copy as Context and Clean Up Build Folders do without git there (`ca21c14`, `93a93f6`) | 17 G-81 | done | `GitTrust.cs`. Go to File and Copy as Context started git on their own: now they go through the same check. Tested |
| Security: the folder of the ssh connections in `/tmp` must be this user's alone (`ca21c14`) | — | n/a | Trifora has no such folder: SSH.NET keeps its connections in the process, and passwords never go through a script |
| Glossary, specification, manual, version, appcast (`9654dae`, `b3a66cc`, `990cebd`, `c52da7f`) | — | n/a | Documentation of Bifora's |

## Bifora 0.8.3 (wave 18)

Bifora `c52da7f..d5d674d`, read on 2026-12-22.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| The locations dropdown and the star have two colours of the theme, and Settings → Appearance → Header chooses how they are told from the tabs: Plain, Soft colours (at first), Full colours, Separate area, Tabs joined to the path, Star in the path bar (`1f898e7`) | 12l4 TH-10 – TH-13 | done | `PaneView.Header.cs`. The same six looks and colours. With the System theme, whose path bar is a line, joined tabs give that bar the background of the lists (see DECISIONS.md). TH-13: no quick view in Trifora. Tested; every look seen in light and dark |
| Specification, manual, version, appcast (`1f898e7`, `a73dd8d`, `4f54d06`, `d5d674d`) | — | n/a | Documentation of Bifora's |

## Bifora 0.8.4 (wave 19)

Bifora `d5d674d..b9ead02`, read on 2026-12-29.

| Bifora change | TESTING.md | In Trifora | How |
| --- | --- | --- | --- |
| New Folder with a name already taken says so, here and on servers, in containers and in pods (`63e6b64`) | 5 F-07a, SF-04 | done | Here it did nothing for a folder; elsewhere the server's or mkdir's own words came out. Tested, but for a real container |
| Renaming a folder to the name of another no longer merges the two (`63e6b64`) | 5 F-07a | done | Trifora merged them too. Tested |
| Renaming on an SFTP server to a name already taken no longer replaces the file there (`63e6b64`) | SF-04 | done | Trifora already refused it; now a test checks that the file stays as it was |
| Specification, manual, version, appcast (`63e6b64`, `185be6d`, `31f5573`, `b9ead02`) | — | n/a | Documentation of Bifora's |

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
| `ShellCommand.swift` | `Trifora.Core/Shell.cs`, `TerminalApps.cs` | 1, 3 | done | zsh, bash, fish, PowerShell, cmd. The choice of terminal came with wave 3 |
| `Places.swift` | `Trifora.Platform` (`Volumes`, `Favourites`, `CloudDrives`, `Network`, `ServerConnector`) | 1, 4 | done | |
| `CloudFiles.swift` | `Trifora.Core/CloudFiles.cs`, `Trifora.Platform` (`CloudDrives`, `MacCloud`, `WindowsCloud`) | 11 | done | Windows not tried on a real cloud folder |
| `Themes.swift` | `Trifora.Core/Themes.cs` | 1 | done | Same JSON as Bifora |
| `FileColumns.swift` | `Trifora.Core/FileColumns.cs` | 2 | done | |
| `FileDetails.swift` | `Trifora.Core/FileDetails.cs`, `UnixNative.cs`, `WindowsNative.cs` | 2 | done | Owner and group as Windows gives them |
| `Archive.swift` | `Trifora.Core/Archive.cs` | 2 | done | SharpZipLib, SharpCompress and .NET's tar instead of `/usr/bin/tar` |
| `FileSearch.swift`, `TextSearch.swift` | `Trifora.Core/FileSearch.cs`, `TextSearch.cs` | 2 | done | |
| `TextDecoding.swift`, `LineIndex.swift`, `SyntaxHighlighter.swift`, `Markdown.swift`, `PrettyFormat.swift` | `Trifora.Core/TextDecoding.cs`, `LineIndex.cs`, `FileReader.cs`, `SyntaxHighlighter.cs`, `Markdown*.cs`, `PrettyFormat.cs`, `PropertyLists.cs` | 2 | done | Markdown and property lists read by Trifora's own code, checked against Foundation on thousands of files |
| `TextDiff.swift`, `DirectoryComparison.swift`, `DirectorySync.swift` | `Trifora.Core/TextDiff.cs`, `DirectoryComparison.cs`, `DirectorySync.cs` | 2 | done | Myers' algorithm: where two alignments are equally short, it may choose another |
| `MultiRename.swift`, `Checksums.swift`, `DiskUsage.swift`, `Attributes.swift` | `Trifora.Core/MultiRename.cs`, `Checksums.cs`, `DiskUsage.cs`, `Attributes.cs` | 2 | done | |
| `FuzzyMatch.swift` | `Trifora.Core/FuzzyMatch.cs`, `ProjectFiles.cs` | 3 | done | Go to File |
| `Git.swift`, `MergeConflicts.swift`, `RecentChanges.swift` | `Trifora.Core/Git.cs`, `MergeConflicts.cs`, `RecentChanges.cs` | 3 | done | The `git` of the PATH; Bifora's places of git on macOS |
| `SFTP.swift`, `RemoteFileSystem.swift`, `Docker.swift` | `Trifora.Core/RemoteLocation.cs`, `RemoteFileSystem.cs`, `SshConfig.cs`, `Sftp.cs`, `Docker.cs` | 3 | done | SSH.NET instead of macOS's ssh and sftp: see DECISIONS.md |
| `Kubernetes.swift`, `KubernetesTools.swift` | `Trifora.Core/Kubernetes.cs`, `KubernetesTools.cs` | 7 | done | |
| `MCP.swift`, `Agents.swift`, `ContextExport.swift` | `Trifora.Core/MCP.cs`, `McpSocket.cs`, `Agents.cs`, `ContextExport.cs` | 3 | done | A Unix domain socket on the three systems |
| `ProjectCommands.swift`, `UserCommands.swift`, `Editors.swift` | `Trifora.Core/ProjectCommands.cs`, `UserCommands.cs`, `Editors.cs`, `TerminalApps.cs`, `Programs.cs` | 3 | done | Editors and terminals of each system |
| `Secrets.swift` | `Trifora.Core/SecretNames.cs`, `Secrets.cs` | 1, 3 | done | |
| `LaunchArguments.swift`, `CommandLineTool.swift` | `Trifora.Core/LaunchArguments.cs`, `CommandLineTool.cs` | 3 | done | The `trifora` command: a link on macOS and Linux, a `.cmd` on Windows |
| `Spotlight.swift` | | | n/a | |
| `Updates.swift` (Sparkle) | `Trifora.App/Model/Updates.cs` (Velopack) | 4 | done | Packages by `Scripts/release.sh` |

## Decisions that differ from Bifora

Kept in [DECISIONS.md](DECISIONS.md): keyboard shortcuts on Windows and
Linux, and any behaviour that cannot be the same on the three systems.

## Shared test fixtures

Planned: a set of fixtures (archives, folder trees with tricky names,
copy conflicts) with the results expected by both test suites, so that the
same input gives the same answer in Bifora and in Trifora.
