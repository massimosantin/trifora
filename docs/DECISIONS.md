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
| Show Output / Clear Output | ⌃O / ⌘K | Ctrl+O / Ctrl+K | |
| Open Terminal Here | ⌥⌘T | Alt+Shift+T | Ctrl+Alt+T opens the system's terminal on many Linux desktops |
| Launch Agent Here | ⌃⌘A | Alt+Shift+A | Next to Open Terminal Here, Alt+Shift+T |
| Volumes of the left / right panel | ⌥F1 / ⌥F2 | Alt+F1 / Alt+F2 | Total Commander's |
| Back / Forward | ⌥← / ⌥→ | Alt+← / Alt+→ | |
| Parent Folder | ⌘↑, Backspace | Ctrl+PgUp, Backspace | Total Commander's |
| Home, Desktop, Documents | ⇧⌘H, ⇧⌘D, ⇧⌘O | Ctrl+Shift+H, D, O | |
| Downloads | ⌥⌘L | Ctrl+Shift+L | |
| Applications | ⌥⌘A | — | macOS only |
| Disk Root | ⌘/ | Ctrl+\ | Total Commander's |
| Go to Folder | ⇧⌘G | Ctrl+Shift+G | |
| Recent Folders | ⌥↓ | Alt+↓ | Total Commander's folder history |
| Bookmarks | ⌃D | Ctrl+D | Total Commander's hotlist |
| Add to Bookmarks | ⌘D | Ctrl+Shift+B | Ctrl+D shows the bookmarks; Ctrl+Shift+D goes to the desktop |
| Settings | ⌘, | Ctrl+, | |
| Quit | ⌘Q | Ctrl+Q, Alt+F4 | |
| Keyboard Shortcuts | Help menu | F1 | |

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
  when installed, otherwise Windows PowerShell; cmd.exe can be chosen in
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
- **Icons** in the list are drawn by Trifora, the same on every system:
  the icons of each system's files are not reachable alike on the three.
- **F3** opens Trifora's viewer for every file, pictures included (in
  its Formatted mode): Quick Look is macOS only, so there is no choice
  between the two as in Bifora's settings. F4 in the viewer and in Compare
  Files opens the file in the editor at its start, not at the line.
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
- **The system beep** is the system's on macOS and Windows; on Linux it
  plays the desktop's bell sound when `canberra-gtk-play` is there.
- **Themes and colours** are edited as `#RRGGBB` values, without a colour
  picker, on one Appearance page instead of Bifora's four.
- **Volumes**: the startup disk and `/Volumes` on macOS; drives on Windows;
  `/`, `/media`, `/run/media` and `/mnt` on Linux. Cloud drives and network
  servers come later.
- **The tools.** Multi-Rename and Change Attributes are modal windows
  where Bifora has sheets. Clean Up Build Folders does not look for files Git keeps in a build
  folder, so such a folder is listed and ticked like the others; Xcode's
  DerivedData is offered on macOS only. Make Executable or Not is dimmed on
  Windows, which has no executable bit. Make Symbolic Link on Windows needs
  Developer Mode or an administrator, otherwise it shows the error. Change
  Attributes edits the permission bits and the octal digits on macOS and
  Linux, the read-only, hidden, system and archive attributes on Windows;
  dates are typed as `yyyy-MM-dd HH:mm:ss`; the date of creation cannot be
  changed on Linux; giving files to another user or to a group one is not
  in shows the error in the window, rather than asking for an
  administrator's password as Bifora does on macOS. Finder tags are left out.
- **Agents (MCP).** The same seven tools and schemas as Bifora, under the
  name `trifora`, so the two apps can be registered side by side. The way
  between `Trifora --mcp` and the app is a Unix domain socket, never TCP:
  `/tmp/trifora-mcp-<uid>/socket` on macOS and Linux, in a folder of mode
  0700, the user of the other end checked (`getpeereid` on macOS,
  `SO_PEERCRED` on Linux); `%LOCALAPPDATA%\Trifora\mcp\socket` on Windows
  10 and later, a folder only the user can open. The settings page is
  Settings → Agents rather than For Developers → Editor and Agent. Remote
  addresses (`sftp://`, `docker://`) are refused by show_path until SFTP
  and Docker are there.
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
  Folders dropped on the Dock icon or given to `open -a` are not handled yet.
- **Copy as Context** writes paths with `/` on every system, as git does,
  and finds the files of a repository with a plain `git ls-files` until
  Trifora has its Git core. Bifora asks before files with secrets go to a
  language model; that comes with the port of `Secrets.swift`. What was
  left out is listed in the notice, not in a tooltip.
- **Launch Agent Here** runs the agent in the system's terminal (Terminal,
  Windows Terminal or PowerShell, the desktop's terminal), since Trifora
  has no choice of terminal yet.
