# Decisions

Where Trifora cannot or does not do exactly what Bifora does, and why.
Decided with Massimo on 2026-11-29 unless stated: shortcuts in Total
Commander's style on Windows and Linux, PowerShell as the shell on Windows,
Avalonia's Fluent theme with Bifora's colour themes on top, macOS-only
features left out for now.

## Keyboard shortcuts

On macOS Trifora uses Bifora's keys. On Windows and Linux, the Command key
becomes Control, and where that would clash with a Control shortcut Bifora
already has, or where Total Commander has a key of its own, Total
Commander's is used. The source of truth is `src/Trifora.App/Model/Commands.cs`;
Help → Keyboard Shortcuts (F1) lists the keys of the system it runs on.

| Command | macOS (as Bifora) | Windows and Linux | Why the difference |
| --- | --- | --- | --- |
| Open | ⌘↓, Return | Enter | |
| View | F3 | F3 | |
| Edit | F4 | F4 | |
| Open Folder in Editor | ⌥F4 | Ctrl+Shift+F4 | Alt+F4 closes the window on Windows and Linux |
| Compare Files | ⇧F3 | Shift+F3 | |
| New Folder | F7 | F7 | |
| New File | ⇧F4 | Shift+F4 | |
| Copy / Move / Rename | F5 / F6 / ⇧F6 | F5 / F6 / Shift+F6 | |
| Multi-Rename | ⌃M | Ctrl+M | Total Commander's |
| Make Symbolic Link | ⌃⇧F5 | Ctrl+Shift+F5 | Total Commander's |
| Change Attributes | ⌘I | Alt+Enter | Properties in Explorer, Total Commander and the Linux file managers; Ctrl+I has no meaning there |
| Move to Trash | F8, ⌘⌫ | F8, Del | Del is the key for it on Windows and Linux |
| Delete Permanently | ⇧F8 | Shift+F8, Shift+Del | As in Explorer |
| Copy Path | ⌥⌘C | Ctrl+Shift+C | As "Copy as path" in Windows 11 |
| Copy as Context | ⌥⇧⌘C | Ctrl+Alt+Shift+C | Copy Path with one more modifier, as in Bifora |
| Pack / Unpack | ⌥F5 / ⌥F9 | Alt+F5 / Alt+F9 | The same in Total Commander |
| Enter an archive by its content | ⌃PgDn | Ctrl+PgDn | The same in Total Commander |
| Find Files | ⌘F, ⌥F7 | Alt+F7, Ctrl+F | Alt+F7 is Total Commander's; Ctrl+F is kept for those used to it |
| Search in Files | ⇧⌘F | Ctrl+Shift+F | |
| Compare Folders | ⇧F2 | Shift+F2 | |
| Synchronize Folders | ⌥⌘S | Ctrl+Alt+S | |
| Operations in Progress | ⌥⌘O | Ctrl+Alt+O | |
| Show in Finder / file manager | ⇧⌘R | Ctrl+Shift+R | |
| Copy, Paste files | ⌘C, ⌘V | Ctrl+C, Ctrl+V | In a text field they act on the text |
| Select Group / Deselect Group | ⌘+ / ⌘- | Ctrl++ / Ctrl+- | Keypad +, -, * work everywhere |
| Select All / Deselect All | ⌘A / ⇧⌘A | Ctrl+A / Ctrl+Shift+A | |
| Refresh | ⌘R | Ctrl+R | Total Commander's |
| Quick Filter | ⌥⌘F | Ctrl+S | Total Commander's quick filter |
| Show Hidden Files | ⇧⌘. | Ctrl+H | The key of the Linux file managers; Ctrl+. is not reliable on every layout |
| Sort by name, extension, date, size | ⌃F3–⌃F6 | Ctrl+F3–Ctrl+F6 | The same in Total Commander |
| Calculate Folder Sizes | ⌥⌘↩ | Alt+Shift+Enter | Total Commander's |
| New Tab / Close Tab | ⌘T / ⌘W | Ctrl+T / Ctrl+W | |
| Open Folder in a New Tab | ⌘↩ | Ctrl+↑ | Total Commander's; Ctrl+Enter inserts the name, as in Bifora |
| Close Other Tabs | ⌥⌘W | Ctrl+Shift+W | |
| Reopen Closed Tab | ⇧⌘T | Ctrl+Shift+T | |
| Next / Previous Tab | ⌃⇥ / ⌃⇧⇥ | Ctrl+Tab / Ctrl+Shift+Tab | |
| Swap Panels | ⌘U | Ctrl+U | Total Commander's |
| Target = Source | ⌘E | Ctrl+E | |
| Command Line | ⌘L | Ctrl+L | |
| Insert File Name / Path / Folder | ⌃↩ / ⌃⇧↩ / ⌃P | Ctrl+Enter / Ctrl+Shift+Enter / Ctrl+P | The same in Total Commander |
| Stop Command | ⌃C | Ctrl+Break, Ctrl+C in the command line | Ctrl+C copies files on Windows and Linux; with a command running and nothing selected in the command line, it stops it, as in a terminal |
| Clear Output | ⌘K | Ctrl+K | |
| Show Terminal / Show Command Output | ⌃O / ⌃⇧O | Ctrl+O / Alt+Shift+O | Ctrl+O is the pane the command line writes into, the second key the other one: they swap with Settings → Terminal → Command line, as in Bifora. Ctrl+Shift+O is Documents; Alt+Shift stands for Bifora's Control where that is taken, as for Git (decided 2026-11-29) |
| Terminal or Panels | ⌃⌘O | Alt+O | As proposed in PARITY.md |
| Terminal in the Whole Window | ⌃⌥O | F11 | Alt+Shift+O shows the output; F11 is full screen in Windows Terminal and the Linux terminals |
| Detach Terminal into a Window | ⌃⌥⌘O | Ctrl+Alt+Shift+O | Operations' Ctrl+Alt+O with one more modifier, as in Bifora. Ctrl+Alt is AltGr on Windows: with Shift it types a character on a few layouts (Polish Ó), as Copy as Context's Ctrl+Alt+Shift+C already does |
| Open Terminal Here | ⌥⌘T | Alt+Shift+T | Ctrl+Alt+T opens the system's terminal on many Linux desktops |
| Launch Agent Here | ⌃⌘A | Alt+Shift+A | Next to Open Terminal Here, Alt+Shift+T |
| Repeat Last Project Command | ⌃⌘R | Ctrl+Alt+R | Ctrl+R refreshes, as in Total Commander |
| My Commands 1–9 | ⌃⌥1 – ⌃⌥9 | Alt+Shift+1 – Alt+Shift+9 | Ctrl+Alt is AltGr on Windows, which types characters on many layouts |
| Volumes of the left / right panel | ⌥F1 / ⌥F2 | Alt+F1 / Alt+F2 | Total Commander's |
| Back / Forward | ⌥← / ⌥→ | Alt+← / Alt+→ | |
| Parent Folder | ⌘↑, Backspace | Ctrl+PgUp, Backspace | Total Commander's |
| Home, Desktop, Documents | ⇧⌘H, ⇧⌘D, ⇧⌘O | Ctrl+Shift+H, D, O | |
| Downloads | ⌥⌘L | Ctrl+Shift+L | |
| Applications | ⌥⌘A | — | macOS only |
| Disk Root | ⌘/ | Ctrl+\ | Total Commander's |
| Go to Folder | ⇧⌘G | Ctrl+Shift+G | |
| Go to File | ⌘P | Ctrl+Shift+P | Ctrl+P inserts the folder in the command line, as in Total Commander |
| Connect to SFTP Server | ⌃⌘K | Ctrl+N | Total Commander's New FTP Connection |
| Open Docker Container | — | — | As in Bifora |
| Open a Kubernetes Pod, and Commands → Kubernetes | — | — | As in Bifora |
| Disconnect from Server | — | — | Trifora's own; Total Commander's Ctrl+Shift+F is Search in Files here |
| Recent Folders | ⌥↓ | Alt+↓ | Total Commander's folder history |
| Bookmarks | ⌃D | Ctrl+D | Total Commander's hotlist |
| Add to Bookmarks | ⌘D | Ctrl+Shift+B | Ctrl+D shows the bookmarks; Ctrl+Shift+D goes to the desktop |
| Settings | ⌘, | Ctrl+, | |
| Quit | ⌘Q | Ctrl+Q, Alt+F4 | |
| Keyboard Shortcuts | Help menu | F1 | |
| Trifora Manual | ⇧⌘/ (⌘?) | — | F1 is the list of keys, as Total Commander's help key; the manual has no key |
| Check for Updates… | — (Trifora menu) | — (Help menu) | In the application's menu on macOS, as in Bifora; in Help on Windows and Linux, which have no such menu |
| Git: Stage / Unstage | ⌃S / ⌃U | Alt+Shift+S / Alt+Shift+U | Ctrl+S is the quick filter, Ctrl+U swaps the panels; Ctrl+Shift+U is IBus's Unicode input on Linux |
| Git: Commit… | ⇧⌘K | Ctrl+Shift+K | |
| Git: Status | ⌃T | Alt+Shift+I | Ctrl+T opens a tab, Alt+Shift+T a terminal |
| Git: Show Diff | ⌥F3 | Alt+F3 | |
| Git: Show Changed Files | ⌃G | Alt+Shift+G | As the other Git commands |
| Git: Show History | ⌃L | Alt+Shift+L | Ctrl+L is the command line |

In the viewer, on macOS Bifora's keys: F3, Esc or ⌘W close it, ⌘1 – ⌘3
change the mode, ⌘F finds, ⌘G and ⇧⌘G find again, ⌘L goes to a line, ⌘R
reads the file again, ⌘+ ⌘- ⌘0 change the size of the text. On Windows and
Linux, as Total Commander's Lister: F3 and Shift+F3 find the next and the
previous match, Ctrl+G goes to a line, Esc or Ctrl+W close it; the rest
with Ctrl. Compare Files goes from one difference to the next with ⌘↓ ⌘↑
(Ctrl+↓ Ctrl+↑).

A file dropped on a panel is copied; it is moved with ⌘ held on macOS, as
in the Finder, and with Shift held on Windows and Linux, as in Explorer
and the Linux file managers.

Keys of the file list, the same everywhere as in Bifora: Return, Backspace,
Tab, Space, Insert, Shift+↑/↓, Home, End, Page Up/Down, keypad +, -, *;
Control+click (Command+click on macOS) marks with the mouse.

Mac keyboards have no Insert key: in a Windows or Linux virtual machine on
a Mac, map one in the keyboard settings of Parallels or UTM, or use
Shift+↓, which marks too.

## Other differences

- **The shell.** macOS and Linux: the shell of `$SHELL` (zsh, bash or fish)
  with the user's configuration, as Bifora runs zsh. Windows: PowerShell 7
  when installed (in Program Files, a preview included, or from the
  Microsoft Store, winget, Scoop or as a .NET tool, found on the PATH or
  among the app aliases), otherwise Windows PowerShell; cmd.exe can be chosen in
  Settings → Terminal. Errors arrive in order with the output on macOS and
  Linux; on Windows they may arrive a little out of order.
- **Stopping a command** ends it and everything it started at once, rather
  than Bifora's Ctrl+C, then hang up, then kill.
- **The trash.** macOS: the Finder's Trash. Windows: the Recycle Bin, only
  on fixed drives; on network and removable drives Trifora asks before
  deleting for good, as Bifora does where there is no Trash. Linux: the
  FreeDesktop.org trash, which GNOME, KDE and the others share; on another
  disk, the trash at its top.
- **Copies** keep contents, dates and permissions (the attributes on
  Windows). Not kept, unlike Bifora: extended attributes, ACLs and file
  system flags.
- **Icons** in the list are each system's, as Bifora shows the Finder's
  (`IFileIcons` in Trifora.Platform): the Finder's from `NSWorkspace` on
  macOS; File Explorer's from `SHGetFileInfo` on Windows; on Linux the
  type from shared-mime-info's patterns (or the file's first bytes, when
  the name says nothing) and its icon in the desktop's icon theme, looked
  up as the freedesktop.org specification says, SVGs drawn by the
  system's gdk-pixbuf when it is there (called, not shipped: Svg.Skia
  needs another SkiaSharp than Avalonia's, and Svg.Custom is MS-PL).
  Files share an icon by kind; applications, shortcuts, drives and the
  usual folders have their own. They are found on one background thread
  and kept (`FileIconCache`); until one arrives, or when the system has
  none, Trifora draws its folder or sheet.
- **The toolbar's icons** are Lucide's (ISC; the icons it took from
  Feather are MIT), in place of Bifora's SF Symbols, which Apple lets only
  its own systems show. Chosen by the user over Fluent UI System Icons,
  Phosphor and Tabler, compared on the toolbar: its thin lines are the
  closest to SF Symbols. Each button names its icon, the counterpart of
  Bifora's symbol; the SVGs are in `src/Trifora.App/Assets/Icons` with
  Lucide's licence, drawn a little thinner than Lucide's 2 units, in the
  colour of the button's text. Adding one is copying its SVG from
  `lucide-static`.
- **Settings** lists its sections down the side, each with its icon (the
  counterpart of Bifora's SF Symbol) and the page's title above it, as the
  settings of Windows 11 and of macOS do. Bifora shows them as a toolbar
  of icons, the way of macOS's own Settings windows; in Trifora eleven
  tabs fell off the edge of the window, and a side list has room for all
  of them on every system and in every language.
- **The areas of the main window** are told apart as modern applications
  do, where Bifora has macOS's own window chrome: the file lists on their
  own background, the controls around them (panel headers, status lines,
  command line, function keys) on a grey a shade off it, the toolbar on a
  deeper grey with flat buttons of its colour, which show only under the
  pointer, pressed or on, and a thin line where two areas meet. Chosen by
  the user over lines alone and over panels drawn as cards; the colours,
  for the light and the dark theme, are in `App.axaml`.
- **Windows 11's look.** (2026-12-06, chosen by the user over the title
  bar with Mica and tabs and over a command bar as File Explorer's.) The
  active panel is told by a line of the accent under its path, the other's
  path dimmed, where Bifora has a coloured bar; a theme that gives the bar
  its own colour keeps it, since that colour is part of the theme. With the
  header's look "Tabs joined to the path" the bar needs a colour for the
  selected tab to join: without one of the theme's it has that of the file
  lists, and keeps the line. The row
  under the cursor has rounded corners and, in the active panel, a bar of
  its colour on the left instead of a frame, in every theme. The function
  keys are flat, as the toolbar's buttons. On Windows 11 the font is Segoe
  UI Variable; Windows 10, which lacks it, keeps Segoe UI.
- **F3** opens Trifora's viewer for every file, pictures included (in
  its Formatted mode): Quick Look is macOS only, so there is no choice
  between the two as in Bifora's settings. F4 in the viewer, in Compare
  Files and on a result of Search in Files opens the file in the editor of
  the settings at the line, when the editor takes one (see "The editor"
  below); the system's text editor, used until one is chosen, opens it at
  its start.
- **The viewer's text** is drawn by AvaloniaEdit (MIT), as Bifora's is by
  AppKit's text view: its find bar is AvaloniaEdit's. Syntax colours, line
  numbers, wrapping, size of the text, the hexadecimal view, large files a
  line at a time, Follow and the laid-out formats are as in Bifora.
  Markdown is read by Trifora's own parser, written to give the blocks
  Foundation gives Bifora; property lists too.
- **Archives.** Read: zip (also protected, ZipCrypto and AES), tar with
  gzip, bzip2, xz, lzip or zstd, 7z and rar. Written: zip (with a password,
  AES-256), tar, .tar.gz, .tar.bz2, .tar.lz and .tar.zst; .tar.xz and .7z
  only read, since no permissively licensed .NET library writes them.
  Bifora uses `/usr/bin/tar`, which differs in the formats it writes.
  What an archive holds changes as in Bifora (`ArchiveEdit`): files copied
  or moved into it, deleted in it, moved out of it, the archive packed again
  in its format and replaced only when complete. So the archives Trifora
  changes are those it writes; .7z and .tar.xz, which Bifora changes, stay
  read-only here.
- **Archives inside archives** are entered through a copy in the temporary
  folder, as in Bifora; unlike Bifora, leaving the copy goes back into the
  outer archive rather than to the temporary folder, and the copy is
  deleted once no tab shows it (`NestedArchives`). Such a copy is never
  changed: changing it would change nothing. An archive of a server or a
  container is entered the same way, as in Bifora (0.6.9): `..` goes back
  to the server's folder.
- **Kubernetes** (decided 2026-11-30, wave 7) as in Bifora 0.7.0, with
  these differences. kubectl and helm are looked for in the PATH of the
  login shell on macOS and Linux (read once, off the UI thread, as Bifora
  does), and also where snap, `~/.local/bin`, winget, Chocolatey and Scoop
  put them; on Windows programs get the user's own PATH and KUBECONFIG.
  An address keeps the pod's context, namespace and container in a query
  after the path, its values encoded, so that an EKS ARN with `:` and `/`
  comes back as it was. Bifora lists the port-forwards in the Dock menu;
  Trifora, which has none, in Commands → Kubernetes → Running
  Port-forwards. Logs and the outputs of kustomize, helm and diff go to
  `Trifora/k8s-logs` and `Trifora/k8s` in the system's temporary folder
  (Bifora: its Caches folder). The production bar is the red of macOS's
  system red on the three systems.
- **The system beep** is the system's on macOS and Windows; on Linux it
  plays the desktop's bell sound when `canberra-gtk-play` is there.
- **Themes and colours** are edited on Bifora's four pages of Appearance
  (Theme, Colours, Name Colours, Fonts), each with its preview. Bifora's
  colour wells are Avalonia's colour picker (MIT), with the value written
  beside each one to read and type, `#RRGGBB` or `#RRGGBBAA`; ↺ goes back to
  the colour of the system Trifora runs on rather than to macOS's.
- **Customize Toolbar** is a window of Trifora's own, the same on the three
  systems, where Bifora has the sheet macOS gives every toolbar: the
  buttons not on the toolbar on one side, the toolbar's in order on the
  other, moved with buttons, a double click or a drag. The buttons show
  glyphs rather than SF Symbols, and no labels under them. Trifora adds
  three buttons of its own to Bifora's list: Quick Filter, Go to File and
  Settings.
- **Volumes**: the startup disk and `/Volumes` on macOS; drives on Windows;
  `/`, `/media`, `/run/media` and `/mnt` on Linux. Cloud drives and servers:
  the next point.
- **Cloud drives and the network** (decided 2026-11-29). The dropdown has
  Bifora's sections, Volumes, Cloud, Favourites, Network, then SFTP and
  Containers, and names the cloud drive or the share the panel is in rather
  than the disk under it. Cloud: on macOS as Bifora, iCloud Drive and the
  folders of `~/Library/CloudStorage`; on Windows iCloud Drive
  (`%USERPROFILE%\iCloudDrive`), OneDrive (the variables `OneDrive`,
  `OneDriveConsumer`, `OneDriveCommercial`), Dropbox (the folders of its
  `info.json`) and the drive Google Drive for desktop makes (by its label);
  on Linux Dropbox (`~/.dropbox/info.json`, else `~/Dropbox`), the Google
  Drive and OneDrive accounts GNOME mounts with gvfs, and rclone's mounts.
  Network, the servers found when the list opens, shown the next time it
  opens: on macOS Bonjour's SMB servers (`dns-sd -B`, a few seconds), this
  Mac left out; on Linux the SMB servers of gvfs's `network:///` (`gio
  list`), and the shares mounted by gvfs, which the volumes do not list; on
  Windows the shares it reconnects as network drives (`HKCU\Network`) and
  those of the folders visited lately; no browsing of the network
  (NetBIOS is gone from Windows 11). Connect to Server…, only in the
  dropdown as in Bifora (no key), takes `smb://server/share`,
  `server/share` and `\\server\share` alike, an `sftp://` address too, and
  refuses nonsense with a beep. Connecting, the system asks for the
  password in its own window and Trifora never sees it: on macOS, as
  Bifora, the address is opened (`open smb://…`) and the volume that mounts
  is shown; on Windows the share's own path (`\\server\share`), and when
  it cannot be reached `WNetAddConnection2` asks for a name and a password
  (no `net use` with passwords); on Linux `gio mount`, and when it wants a
  password the file manager is given the address, asks for it and mounts;
  the panel then goes to `/run/user/<uid>/gvfs/smb-share:server=…,share=…`.
  Windows and Linux connect to SMB, and need the share: a server of the
  list without one opens Connect to Server with the server written. An SMB
  server found on the network opens a submenu of its shares, read without
  a password when it is first pointed at: `smbutil view -N` on macOS, as
  Bifora; on Linux `gio mount` of the server as a guest, then `gio list`;
  Windows lists no servers, only shares, so it has none. An `http://` or
  `https://` address (also `webdav://`, `davs://`) is a WebDAV folder,
  never opened in the browser: on macOS AppleScript's `mount volume`, where
  Bifora calls `NetFSMountURLAsync`; on Windows `WNetAddConnection2` with
  the address, the WebClient service mounting it, and the panel goes to
  `\\server@SSL\folder`; on Linux `gio mount davs://…`, the file manager
  asking when a password is wanted. Connect to Server keeps the last ten
  addresses (updated 2026-12-11): typing completes from them and an empty
  field lists them all, where Bifora's field has a button that opens the
  list.
- **The tools.** Multi-Rename and Change Attributes are modal windows
  where Bifora has sheets. Xcode's DerivedData is offered on macOS only. Make Executable or Not is dimmed on
  Windows, which has no executable bit. Make Symbolic Link on Windows needs
  Developer Mode or an administrator, otherwise it shows the error. Change
  Attributes edits the permission bits and the octal digits on macOS and
  Linux, the read-only, hidden, system and archive attributes on Windows;
  dates are typed as `yyyy-MM-dd HH:mm:ss`; the date of creation cannot be
  changed on Linux; giving files to another user or to a group one is not
  in asks for an administrator's password, as Bifora does, in the system's
  window: on macOS `chown` through `osascript … with administrator
  privileges`, on Linux through `pkexec` and the desktop's polkit agent;
  the rest is applied first, and when the password is cancelled the window
  says "Owner and group not changed: cancelled". On Windows Change
  Attributes has no owner and group. Finder tags are left out.
- **Agents (MCP).** The same seven tools and schemas as Bifora, under the
  name `trifora`, so the two apps can be registered side by side. The way
  between `Trifora --mcp` and the app is a Unix domain socket, never TCP:
  `/tmp/trifora-mcp-<uid>/socket` on macOS and Linux, in a folder of mode
  0700, the user of the other end checked (`getpeereid` on macOS,
  `SO_PEERCRED` on Linux); `%LOCALAPPDATA%\Trifora\mcp\socket` on Windows
  10 and later, a folder only the user can open. The settings page is
  Settings → Agents rather than For Developers → Editor and Agent. Given an
  address (`sftp://`, `docker://`), show_path and the `trifora` command
  connect the panel as the command line does.
- **The `trifora` command.** macOS and Linux: a symbolic link to the
  program, as Bifora makes, in a folder of the login shell's PATH; on
  Linux `~/.local/bin` is offered also when the PATH does not have it, with
  the line to add it. Windows: a `trifora.cmd` that starts `Trifora.exe
  --cli` with the arguments (links need Developer Mode), in a folder of
  the PATH or in `%LOCALAPPDATA%\Trifora\bin`, with the PowerShell line
  that adds that folder to the user's PATH. The command picks the Trifora
  whose window was active last (Bifora first asks macOS which app is in
  front), and opens a new one, not tied to the terminal, when none runs:
  through LaunchServices for an app bundle, `setsid` or `nohup` otherwise.
  Folders dropped on the Dock icon or given to `open -a Trifora` arrive as
  Avalonia's file activation and open each in a new tab of the active
  panel, as with the command; `Packaging/Info.plist` declares folders
  among its document types (`CFBundleDocumentTypes` with
  `LSItemContentTypes` `public.folder`, role Viewer, rank None) so that
  the Dock takes them. On Windows and Linux a folder given to the program
  (Open With, the `%F` of `Packaging/linux/trifora.desktop`) is the
  command's first argument, and goes to the Trifora running.
- **Copy as Context** writes paths with `/` on every system, as git does,
  and finds the files of a repository with `git ls-files`. As in Bifora,
  it asks before files with secrets go to a language model, offering to
  leave them out. What was left out is listed in the notice, not in a
  tooltip.
- **Launch Agent Here** runs the agent in the terminal of the settings, as
  Open Terminal Here does.
- **The editor** of F4 is chosen in Settings → For Developers, as in
  Bifora; the agent's part of that page comes with the agents. Trifora
  knows where each editor is installed on each system (the folders of
  macOS; `%LOCALAPPDATA%\Programs`, `%ProgramFiles%` and the PATH on
  Windows, only `.exe` programs, since `.cmd` scripts mangle their
  arguments; the PATH, `/opt`, snap, flatpak and JetBrains Toolbox on
  Linux) and tells it the line as it expects: on macOS as Bifora does (a
  `vscode://` URL for Visual Studio Code, Cursor, VSCodium, Windsurf,
  TextMate's and BBEdit's URLs, `xed`, Zed's and Sublime Text's own tools,
  `--line` for the JetBrains IDEs); elsewhere `-g file:line` (the editors
  made from Visual Studio Code), `file:line` (Sublime Text, Zed),
  `--line N` (JetBrains, Kate, KWrite), `+N` (gedit, gVim), `-nN`
  (Notepad++). Xcode, TextMate, BBEdit, Nova, CotEditor and TextEdit are
  macOS only; Notepad++ is Windows only; gedit, GNOME Text Editor, KWrite
  and Mousepad Linux only. GNOME Text Editor and Mousepad are given the
  file only. Another application can be chosen with Other Application…:
  it gets the files, without lines.
- **The terminal** of Open Terminal Here, Run in a Terminal and the
  commands sent to the terminal is chosen in Settings → Terminal. macOS:
  Bifora's (Terminal, iTerm2, Ghostty, kitty, WezTerm, Alacritty), given a
  `.command` script. Windows: Windows Terminal (the default when it is
  installed), the console window, WezTerm, Alacritty, given the shell of
  the command line with `-NoExit` (`/k` for cmd). Linux: GNOME Terminal,
  Konsole, Xfce Terminal, Ptyxis, GNOME Console, Tilix, kitty, Alacritty,
  WezTerm, foot, x-terminal-emulator, xterm, given a script that goes to
  the folder, runs the command in the user's shell with its configuration
  and leaves it open; the default is the desktop's own (Konsole on KDE,
  Xfce Terminal on Xfce), else the first one installed. Another
  application gets the script with `-e` on Linux, the shell's arguments on
  Windows, the script to open on macOS.
- **Project commands** run in the terminal from a submenu "In the
  Terminal" at the end of each project file's section, instead of holding
  Option: menus on Windows and Linux have no alternate items.
- **Your own commands** are kept in `commands.json` in the settings folder,
  with Bifora's JSON (name, command, mode, asksFirst), so that a list can be
  copied between the two apps. Values are quoted for the shell of the
  command line: PowerShell's quotes on Windows. The examples Add offers on
  Windows are those that work there (Visual Studio Code, `fc.exe`).
- **Secrets**: the question comes, as in Bifora, before packing files,
  copying them as context, sending them to a server and staging them in git
  (`Workspace.AskAboutSecrets`). The name of a secret has its colour also
  when the file is hidden (`.env`), and a tooltip that says why, as in
  Bifora; neither when the protection is off.
- **Go to File** is a small window of its own over the main one, which
  closes when it loses the keyboard, where Bifora has a panel floating
  over its window. In a repository it lists the files `git ls-files` gives
  (git from the PATH; on macOS not the stand-in of `/usr/bin` unless the
  developer tools are installed), else it walks the folder.
- **Git.** Trifora runs the `git` on the PATH (`git.exe` on Windows; on
  macOS first Bifora's places: the developer tools in use, Homebrew,
  `/usr/local`, never the `/usr/bin` stub). Without git the Git column and
  the menu are simply not there or dimmed. The state follows the files
  through a FileSystemWatcher where Bifora has FSEvents; on Linux, past the
  limit of inotify watches, it follows the refreshes of the panels and the
  commands. The panels watch their folder through `FolderWatcher`: a
  FileSystemWatcher on macOS and Windows, inotify itself on Linux, because
  .NET's FileSystemWatcher keeps its inotify instance open for good when
  the folder it watched is deleted before it is disposed, and a user has
  128 of them: a long session that saw folders go would stop seeing
  changes. The history of a repository (Ctrl+L, Alt+Shift+L) opens in a
  window of its own rather than in a panel: Return opens a commit as a
  folder in the panel beside, Option+F3 (Alt+F3) shows its differences;
  ".." at the top of a commit goes to the folder of the archives, not back
  to the history (Back does). A new repository's `.gitignore` leaves out
  `.DS_Store` on macOS, `Thumbs.db` and `desktop.ini` on Windows,
  `.directory` on Linux. View → Highlight Changes from Now keeps its title
  and is ticked while a moment is marked. Not yet: the Git buttons of the
  toolbar.
- **Git from 0.7.17 to 0.8.0.** (2026-12-17, wave 15.) The git features
  are off until turned on in Settings → For Developers, as in Bifora. Who
  already used Trifora keeps them: the setting is saved under its old name,
  `ShowsGitStatus`, which was on. Discard Changes sends the files to the
  trash as they are, as Bifora does, but the trash of Windows does not say
  where a file went, so it could not be taken back if git then refused:
  the files are first copied to a temporary folder, and put back from
  there. New files go to the trash only once git has done its part, unless
  they are in the way of one that comes back. The history is a window here,
  so New Branch, New Tag, Cherry-Pick and Revert are in the right click on
  a commit there, and Bifora's menu Commit under the Cursor is missing.
- **SFTP and containers.** (Decided 2026-11-29.) Bifora drives the ssh and
  sftp of macOS through a master connection (ControlMaster), which the
  OpenSSH of Windows does not have. Trifora talks SSH and SFTP itself with
  SSH.NET (MIT), the same on the three systems. It reads `~/.ssh/config` as
  ssh does for Host (with patterns), HostName, User, Port, IdentityFile,
  UserKnownHostsFile, StrictHostKeyChecking, HostKeyAlias and Include;
  Match blocks are not followed, ProxyJump and ProxyCommand are not
  supported, nor are the ssh agent and host certificates. Keys without a
  passphrase are tried first (those named, else `id_ed25519`, `id_ecdsa`,
  `id_rsa`), then each one with a passphrase, then a password, asked only
  when the server wants it. The server's key is checked against
  `~/.ssh/known_hosts` (plain, `[host]:port` and hashed names); a new one is
  shown with its fingerprint and, once accepted, added to the file as ssh
  does; a changed one is refused. Passwords and passphrases are kept in
  memory until Trifora quits or Disconnect. (Changed 2026-11-29, wave 5.)
  A password can also be kept, as in Bifora, in each system's own store:
  the Keychain on macOS (internet passwords for SSH, the same items Bifora
  keeps), the Credential Manager on Windows (generic credentials named
  "Trifora SFTP: user@host:port"), the Secret Service on Linux over D-Bus
  (GNOME Keyring, KWallet, KeePassXC); where none answers the password is
  "not kept" and the box is not offered. The password prompt has
  "Remember in the Keychain" ("in the Credential Manager", "in the
  keyring"), kept once the server has accepted it; a kept password is
  tried after the keys and before asking; the editor of a saved server
  says whether one is kept without reading it, and can forget or replace
  it. Passphrases are never kept, nor is anything in Trifora's files.
  Copies show their progress within each file too. Before
  files go to a server, those that may hold secrets are named, by their
  names or the keys and tokens in small files, as Bifora does. Containers are
  reached through the `docker` or `podman` found in PATH or where Docker
  Desktop, OrbStack, Rancher Desktop, Podman and Homebrew put them
  (`C:\Program Files\Docker` and `C:\Program Files\RedHat\Podman` on
  Windows); without either the Containers section is not there. Trifora
  adds Disconnect from Server, which closes the connection and brings the
  panel back to its last local folder, and takes `sftp://` and `docker://`
  addresses in Go to Folder and on the command line (alone or after `cd`).
  As in Bifora, F5 and F6 with a server on a side ask to confirm the copy
  into the other panel's folder rather than for a destination to type.
  (Changed 2026-11-29, wave 5.) A line typed with a server or a container in
  the active panel runs there, as in Bifora's output mode: `sh` in the
  panel's folder, over an exec channel of the server's SSH connection (or
  `docker exec -i … sh -s`), output and errors in the output pane, and a
  `cd` moves the panel. A server that offers only SFTP takes no commands:
  the command line is dimmed, "This server offers only SFTP: no commands",
  until the active panel is elsewhere; whether a server takes commands is
  learnt in the background once it shows its files, on a second SSH
  connection that asks nothing (one that would ask again stays unknown
  until a command is run). Shift+Return and Open Terminal Here (Alt+Shift+T)
  open `ssh -t` (or `docker exec -it`) in the system's terminal, in the
  panel's folder; the built-in terminal can open an interactive shell with
  a pty over the same connection (`SftpConnection.OpenShell`).
  For SMB servers and Connect to Server see "Cloud drives and the network".
- **Servers with no SFTP, saved servers.** (Decided 2026-11-29, wave 5.) A
  server that lets SSH in but refuses the SFTP subsystem is worked with
  through its shell, as Bifora does, with the same login: SSH.NET's exec
  channels run `sh` with `ls`, `cat`, `mkdir`, `mv` and `rm` (there is no
  master connection to share, so the shell has an SSH connection of its
  own, opened with what the SFTP one was given). Connect to SFTP Server
  (⌃⌘K; Ctrl+N on Windows and Linux) opens the SFTP Servers window instead
  of asking for an address. In it Return connects, Esc closes; the buttons
  have no keys of their own. Saved servers are kept in `servers.json` in
  Trifora's settings folder, in Bifora's JSON; a server's own key is tried
  before the others.
- **A value cut short** by its column shows whole in a tooltip while the
  mouse rests on it. Bifora, through AppKit, draws it over the cell in the
  same colour, as the Finder does; Avalonia has no such thing on the three
  systems. In the panels a cut name keeps the secret or recent note on the
  line below it.
- **Renaming bookmarks from the menu, all of them.** Bifora's bookmarks
  menu turns every bookmark into Rename “name”… while Option is held, as
  macOS menus do. Avalonia's menus cannot change while open, so in Trifora
  the star clicked with Alt held opens the menu with those items instead.
- **Marks of the cloud.** (2026-12-02, wave 11.) On macOS the state of a
  file is the one Bifora reads. On Windows it comes from the attributes
  `RECALL_ON_OPEN` and `RECALL_ON_DATA_ACCESS`, and only inside the folders
  cloud services register with Windows (`SyncRootManager` in the registry):
  elsewhere the same attributes are used by other services, and Google
  Drive's own drive, which does not register, would show every file as
  here. Linux has nothing that tells, so there are no marks and no option.
  The cloud and the tick are Trifora's own drawings: SF Symbols may be used
  only on Apple's systems. A panel reads the state of a row when it first
  draws it, then every two seconds for the rows in view, not at each
  drawing.
- **Names of cloud drives.** (2026-12-03, wave 12.) Bifora's rules (each
  drive once, the account only where a service has more than one, the name
  of the drive on the tabs of its folder) hold on Windows and Linux too. So
  a work OneDrive, alone, is "OneDrive", and the only Google account of
  GNOME is "Google Drive"; rclone keeps the name of its remote, which is all
  that tells one from another.
## The terminal under the panels

Decided on 2026-11-29 (wave 5), after trying the candidates in a scratch app
on macOS and their pseudo-terminals in the Windows and Linux machines.

- **The libraries.** The screen is Iciclecreek.Avalonia.Terminal (MIT, by the
  author of XTerm.NET and Porta.Pty, kept up to date with Avalonia 12), its
  pseudo-terminal Porta.Pty (MIT): forkpty through a small native library on
  macOS and Linux, ConPTY on Windows with Windows Terminal's out-of-band
  `conpty.dll`. Colours, 256 and true colour, wide and combined characters,
  emoji, vi, top and resizing worked on the Mac; zsh, bash, PowerShell 7 and
  cmd with their reports of the folder in the machines. Not chosen:
  SvcSystems.UI.Terminal (MIT, the same emulator, good, but leaves the
  pseudo-terminal, the reports and Windows' input records to the host);
  MTerminal.Avalonia.Terminal (a fork of Iciclecreek's on older versions);
  Terminal.Avalonia, AgentSpace.Avalonia.XTerm and Exclr8.Terminal (their
  repositories are gone, so the licence text cannot be read);
  Devolutions.Terminal.Control (12 MB, fonts under the OFL); MiniPty (MIT,
  good, but the screen needs Porta.Pty's connections).
- **The shell** is the one of the command line, kept open with the user's
  configuration and Trifora's report of the folder: zsh on a `ZDOTDIR` of
  Trifora's that reads the user's files in order, as Bifora's; bash on a
  startup file that reads the user's (`/etc/profile` and the first login
  file on macOS, `/etc/bash.bashrc` and `~/.bashrc` elsewhere) and adds to
  `PROMPT_COMMAND`; fish with an `--init-command`; another shell (`sh`)
  runs without reports, so a `cd` there does not move the panel. Windows:
  PowerShell's own `prompt`, wrapped after the profile, writes the folder as
  OSC 9;9 and the OSC 133 marks, and Return marks the start of a command;
  cmd.exe gets a `PROMPT` that does the same. The startup files live in
  `terminal` in the settings folder.
- **Whether the shell waits at its prompt** (to type a `cd` when the panel
  moves, to give the keyboard to a program and take it back): on macOS and
  Linux, as in Bifora, the foreground process group of its terminal, read
  from the process (`proc_pidinfo` on macOS, `/proc` on Linux), since
  Porta.Pty does not expose its descriptor for `tcgetpgrp`; on Windows,
  where ConPTY has no process groups, the last OSC 133 mark is the prompt
  and no line went since. The `cd` typed: ` builtin cd -- '…'` after Ctrl+U
  in the POSIX shells, ` Set-Location -LiteralPath '…'` in PowerShell,
  ` cd /d "…"` in cmd.
- **Keys in the terminal.** macOS as Bifora: every key without Command is
  the program's, the menu keys included, and Option types its character
  (Option is not Meta); a dead key is left to the input method. Windows and
  Linux, as their terminals: every key is the program's but Trifora's
  commands on Ctrl+Shift with a letter or digit (Ctrl+Shift+C, V and A copy,
  paste and select in the terminal) and Alt+F4. On every system, unlike
  Bifora, the terminal's own keys (Terminal or Panels, the whole window,
  detach, the other pane) reach Trifora from inside the terminal too, so the
  key that zoomed it brings it back; Ctrl+O at an idle prompt goes back to
  the panels, in a program it is the program's (nano's Write Out).
- **On servers and in containers.** In a container the terminal is `docker
  exec -it -w <folder> <name>` (or podman) in a pseudo-terminal here, bash
  when there is one, one per container. On an SFTP server it is to be an
  SSH.NET shell stream with a terminal over the panel's connection
  (`Workspace.SshTerminal`, `SshShellBackend`): until the servers' work
  gives that connection, the terminal of a server panel is this computer's
  shell in the home folder, as the command line's commands were.

## Updates and packages

Decided on 2026-11-29, with one question left open (the feed, below).

- **Velopack instead of Sparkle.** Velopack (MIT) updates Trifora on the
  three systems: `VelopackApp.Run()` is the first line of `Main`, so that
  its installer and updater can start Trifora for their hooks; it never
  installs an update at start (`SetAutoApplyOnStartup(false)`), so
  `Trifora --mcp` and the `trifora` command are never held up or restarted.
  Only a copy installed from a package updates itself; elsewhere (`dotnet
  run`, the tests) Check for Updates is dimmed and Settings → Updates says
  why (U-01).
- **How it behaves**, as Bifora's Sparkle where it can: with "Check
  automatically" on (the default) Trifora reads the list of versions when
  it starts. A newer version is shown in a window with its number, its
  notes and Install and Relaunch; with "Download and install updates
  automatically" on (off by default, and only with the first) it is
  downloaded in the background and installed when Trifora quits, without
  opening it again. Check for Updates… says "You're up to date" or shows
  the window; errors are told only when the check was asked for. Velopack
  checks each package against the SHA-256 in the list; unlike Sparkle's
  EdDSA signature, that list comes from the same place as the packages,
  so the trust is GitHub's HTTPS and, once there are certificates, the
  code signatures of the packages.
- **The feed** (decided by Massimo on 2026-11-29): the GitHub releases of
  the repository `massimosantin/trifora` (`Updates.Repository` in
  `src/Trifora.App/Model/Updates.cs`, the one place that names it; the
  Help menu uses it too), public since 2026-11-29, so every copy reads
  them without a token. `TRIFORA_UPDATES_TOKEN` can still give one, should
  GitHub's limit on requests without a token ever matter; no token is ever
  put in the program. `TRIFORA_UPDATES_FEED` reads a local folder of packages
  made by `Scripts/release.sh` instead of GitHub, for trying.
- **Publishing a version**: `Scripts/release.sh <version>`, a tag
  `v<version>`, and `gh release create v<version> releases/*` with the
  notes. 0.1.0 was published so on 2026-11-29, for the three systems; the
  Linux AppImages need `mksquashfs` (`brew install squashfs` on the Mac).
- **Channels**: one per system and processor (`osx-arm64`, `osx-x64`,
  `win-arm64`, `win-x64`, `linux-arm64`, `linux-x64`), so each copy finds
  its own packages in the same release.
- **Packages**: `Scripts/release.sh <version>` builds them with `vpk`
  (pinned in `.config/dotnet-tools.json`) into `releases/`, refuses a
  version already built, and uploads nothing. macOS: an `.app` with
  `Packaging/Info.plist` (bundle id `com.massimosantin.trifora`), a `.pkg`
  installer and a portable zip, made only on a Mac. Windows: `Setup.exe`
  and a portable zip, which vpk makes on the Mac too, unsigned. Linux: an
  AppImage, which needs `mksquashfs` (`squashfs-tools`; `brew install
  squashfs` on a Mac). Not signed or notarized yet: there are no
  certificates; the script passes them to vpk when the environment names
  them (see the script's head).
- **The icon** (`Packaging/AppIcon.svg`) is a trifora drawn as Bifora's
  icon draws a bifora: the same tile, grid, wall, cornice, columns, glass
  and construction lines, three lights where Bifora has two, the middle
  one taller so that the three read apart at 16 and 32 pixels, and a
  roundel over each column. `Scripts/make-icons.sh` makes the `.icns`,
  `.ico` and `.png` from it; the `.png` is built into the program for the
  windows' icon, the `.ico` into `Trifora.exe`.
- **Help menu.** Trifora Manual opens the README on GitHub: there is no
  manual of Trifora yet, PDF or otherwise. What's New in This Version opens
  the release `v<version>`, Trifora on GitHub the repository, Report a
  Problem a new issue with Trifora's version and the system's name, version
  and processor at the end of its text (nothing about the user). All four
  open in the browser through the system (`open`, the shell, `xdg-open`).
  While the repository is private, they open only for those who can see it.
