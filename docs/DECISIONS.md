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
| Edit | F4 | F4 | |
| New Folder | F7 | F7 | |
| New File | ⇧F4 | Shift+F4 | |
| Copy / Move / Rename | F5 / F6 / ⇧F6 | F5 / F6 / Shift+F6 | |
| Multi-Rename | ⌃M | Ctrl+M | Total Commander's |
| Make Symbolic Link | ⌃⇧F5 | Ctrl+Shift+F5 | Total Commander's |
| Change Attributes | ⌘I | Alt+Enter | Properties in Explorer, Total Commander and the Linux file managers; Ctrl+I has no meaning there |
| Move to Trash | F8, ⌘⌫ | F8, Del | Del is the key for it on Windows and Linux |
| Delete Permanently | ⇧F8 | Shift+F8, Shift+Del | As in Explorer |
| Copy Path | ⌥⌘C | Ctrl+Shift+C | As "Copy as path" in Windows 11 |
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
- **F3** is dimmed until the viewer comes with wave 2; Quick Look is
  macOS only.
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
