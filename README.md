<p align="center">
  <img src="Packaging/AppIcon.svg" width="240" alt="A Venetian Gothic trifora drawn as an architect's elevation: three arched lights divided by two slender columns, the middle one taller, with construction lines and dimensions">
</p>

# Trifora

Trifora is an [orthodox file manager](https://en.wikipedia.org/wiki/File_manager#Orthodox_file_managers)
for macOS, Windows and Linux: two file panels side by side, a command line
under them, and every operation within reach of the keyboard.

It is the cross-platform port of [Bifora](https://github.com/massimosantin/bifora),
the native macOS app: the same file manager, written again in C# with .NET 10
and Avalonia so that it runs on the three systems. Some of its features are
designed with developers in mind — a viewer for source code, Git in the
panels, the commands of a project, tools for AI agents — but none of them is
needed to use it.

Like Bifora, it draws on the orthodox file managers that came before it —
Norton Commander, Total Commander, Midnight Commander, FAR Manager and
others — and follows Total Commander most closely. On Windows and Linux its
keys are Total Commander's where Bifora's would clash with the system; on
macOS they are Bifora's.

![The Trifora window on Ubuntu: two file panels side by side, two files marked in red in the left one, a command line and a row of function keys underneath](docs/images/main-window-linux.png)

## The name

A *trifora* is a window divided into three lights by two slender columns,
the larger sister of the *bifora* that gives Bifora its name. Both are
signatures of Romanesque and Gothic architecture, and of Venice above all.

Trifora still has two panels. Its three lights are the three systems it runs on.

The icon is drawn as Bifora's is, the way an architect would set out a
Venetian Gothic window on squared paper, with its axes and the measure of
its lights: three of them where Bifora has two, the middle one taller.

## Bifora and Trifora

Bifora leads; Trifora is its port. Bifora is the native macOS app, written
in Swift with AppKit, and every feature is designed and built there first.
Trifora then brings it, in C# with .NET 10 and Avalonia, to Windows and
Linux. The two apps share no code: they share the specification, which is
Bifora's. [docs/PARITY.md](docs/PARITY.md) tracks what has been ported, and
[docs/DECISIONS.md](docs/DECISIONS.md) where Trifora has to differ and why.

Everything Bifora does is in Trifora, except what only macOS can give:
Spotlight, Quick Look and the quick view in the other panel, Finder tags and
the Dock icon's menu. On the Mac, Bifora is the one to use.

## Features

Keys are given for Windows and Linux; on macOS they are Bifora's (often Cmd
where Windows and Linux have Ctrl). Help → Keyboard Shortcuts (F1) lists
those of the system Trifora runs on.

- **Two panels with tabs.** Each tab keeps its own folder, cursor, selection,
  sort order and history. The + after the tabs, or Ctrl+T (⌘T on macOS),
  opens one more on the same folder. Drag a tab along its bar to reorder the tabs, or
  onto the other panel's to move it there (with Alt, to copy it). Tabs,
  folders and window layout are restored at the next launch.
- **Keyboard first.** F3 view, F4 edit, F5 copy, F6 move, F7 new folder, F8
  or Del to the trash (the Recycle Bin on Windows, the desktop's trash on
  Linux; where there is none, as on network drives, it asks before
  deleting for good); Insert and Space to mark files; `+`, `-`, `*` on the
  keypad to mark by pattern.
- **Command line and terminal.** The command line types into a real
  terminal under the panels (Ctrl+O; the whole window with F11): your own
  shell, kept open — zsh, bash or fish on macOS and Linux, PowerShell 7 (or
  Windows PowerShell, or cmd) on Windows — where `vi`, `top` or `less`
  work. The terminal can be detached into a window of its own
  (Ctrl+Alt+Shift+O). A `cd` in the shell moves the panel, and moving the
  panel takes the shell along; a program that keeps running gets the
  keyboard and gives it back when it ends. Ctrl+Enter inserts the file under
  the cursor. On an SFTP server or in a container the command runs there,
  in the panel's folder. Shift+Enter runs the command in a terminal window
  instead: Windows Terminal, GNOME Terminal, Konsole, kitty, WezTerm,
  Alacritty and others, or the one chosen in the settings. In Settings →
  Terminal the command line can instead run each line on its own, its
  output and exit code in a pane of output.
- **Archives.** Zip, tar (with gzip, bzip2, xz, lzip or zstd), 7z and rar
  open like folders. Pack with Alt+F5, unpack with Alt+F9. Zips protected by
  a password open too: Trifora asks for it once and remembers it until it
  quits; File → Archive → Pack with Password makes a zip encrypted with
  AES-256. Files can be copied or moved into a zip or tar archive open in
  the other panel (F5, F6, paste, drag), deleted inside it (F8) and moved
  out of it (F6): the archive is packed again, and replaced only when
  complete. An archive inside an archive opens too; leaving it goes back
  where it was.
- **Operations in the background.** Copy, move, pack and unpack can start in
  the background (the "In Background" button, or Alt+Enter, in their
  prompt), and an operation already running can be sent there from its
  progress window. They run side by side while the window stays usable;
  Operations in Progress (Ctrl+Alt+O) lists them with their progress and a
  button to stop each one.
- **Columns of your choice.** Besides name, extension, size and date, each
  panel can show the dates of creation, last opening, last change of
  attributes and addition to the folder, the kind, permissions as in `ls -l`
  or in octal (the attributes on Windows), owner and group, where a link
  points, the space taken on disk and hard links. The left and right panels
  have their own columns: right-click a column header, or choose them in the
  settings.
- **Compare and synchronize folders.** Shift+F2 marks in each panel the
  files the other one lacks and the newer of two with the same name, ready
  to be copied across. Synchronize Folders (Ctrl+Alt+S) compares the two
  folders down through their subfolders (by date and size, or byte by
  byte), proposes for every file a copy in either direction or a deletion,
  lets each one be changed, then does it all: both ways, one way, or
  mirroring one folder onto the other.
- **Find files** (Alt+F7). By name or wildcard, contained text, size and
  date. Results can become the content of a panel, to copy, move or pack
  them together.
- **Locations** (Alt+F1, Alt+F2). A dropdown per panel with volumes, cloud
  drives (iCloud Drive, OneDrive, Dropbox, Google Drive…), favourite folders
  and the file servers on the local network, each with its shares; Connect
  to Server opens an SMB share or a WebDAV folder (SharePoint too), the
  system asking for the password, and keeps the last ten addresses.
- **SFTP panels.** A panel can show a folder of a server (Go → Connect to
  SFTP Server, Ctrl+N, or the SFTP section of the locations dropdown, with
  the hosts of `~/.ssh/config`). The SFTP Servers window keeps servers under
  a name, in groups, each with its user, port, start folder, its own SSH key
  if it needs one, notes, and its password kept by the system: the Keychain
  on macOS, the Credential Manager on Windows, the keyring on Linux. Trifora
  speaks SSH itself, the same on the three systems: keys and
  `~/.ssh/config` work as in the terminal, but not the ssh agent nor
  ProxyJump. F5 and F6 copy and move both ways (and between two servers)
  file by file, asking about each file that is there already. F4 opens a
  file of the server in your editor and sends each save back. A server that
  offers `ssh` but no SFTP (a router, a NAS) is worked with through its
  shell instead, with nothing to install.
- **Docker containers.** A panel can show the files of a running container
  of Docker or Podman, `docker://container/folder` (Go → Open Docker
  Container, or the Containers section of the locations dropdown). It works
  like an SFTP panel: F5 and F6 both ways, F3, F4 with each save sent back,
  F7, Shift+F6, F8. Return on an archive of a server or a container enters
  a copy of it, and `..` goes back to the server's folder.
- **Kubernetes pods** (Settings → Containers, off unless turned on). The
  files of a container of a running pod open in a panel,
  `k8s://context/namespace/pod/container`, from the Kubernetes section of
  the locations dropdown or Go → Open a Kubernetes Pod: copies both ways
  with `cat` through `kubectl exec` (no `tar` needed), F3, F4, F7,
  Shift+F6, F8, and the terminal under the panels as `kubectl exec -it` in
  the container. It uses your `kubectl` and `~/.kube/config`. On a context
  named as production (`*prod*` unless changed) the panel's bar is red and
  every write asks first. Commands → Kubernetes shows a container's log in
  the viewer as it grows (or the previous one, of a crash), the ConfigMaps
  and Secrets of a namespace as read-only folders, renders Kustomize and
  Helm, compares manifests with the cluster, applies them after a
  question, and runs port-forwards until stopped.
- **Quick filter** (Ctrl+S, as in Total Commander). A field above the list:
  what you type keeps only the names that contain it (or match it, with `*`
  and `?`), and the status line says how many are hidden.
- **Change attributes** (Alt+Enter). The dates, the permission bits (owner,
  group, others, with the octal value), the owner and the group on macOS and
  Linux; the read-only, hidden, system and archive attributes on Windows.
  For folders, what they hold too if asked. Giving files to another user
  asks for an administrator's password in the system's own window.
- **Recent folders** (Alt+Down) and **bookmarks** (Ctrl+D; Ctrl+Shift+B adds
  the folder shown), shared by both panels and kept between launches.
- **Git at a glance.** The git features are off until you turn them on in
  Settings → For Developers. Then, inside a repository, the panel shows the
  branch next to the path, with the commits to push and to pull, and a
  column with the state of every file: modified, staged, untracked, in
  conflict. Folders with changes inside are marked, ignored files are
  dimmed, and everything follows the repository as it changes.
- **Git from the menu.** Status in a window (Alt+Shift+I); stage and
  unstage the marked files (Alt+Shift+S, Alt+Shift+U), show what changed as
  a coloured patch (Alt+F3), list every changed file (Alt+Shift+G), commit
  (Ctrl+Shift+K) or amend the last commit. Discard changes: the files go to
  the trash as they were. Create or clone a repository, add files to
  `.gitignore`, stop tracking them; fetch, pull and push; switch, create,
  merge and delete branches; stash every change or those of the chosen
  files; tags; add and remove remotes; list and make worktrees. A merge or a
  rebase that stopped is continued or aborted. A file, a folder or a commit
  opens on the website of the remote (GitHub, GitLab, Bitbucket, Gitea).
- **Repositories you did not make.** The settings inside a repository, for
  example one from a zip, can make git run commands, even just to read its
  state. Trifora lists them and asks before using git there; without a yes it
  does not.
- **History, branches and conflicts.** The history of the repository, of a
  folder or of a file opens in a window (Alt+Shift+L): Enter opens a commit
  as a folder, its files as they were, and Alt+F3 shows what it changed; a
  right click makes a branch or a tag there, applies the commit to the
  current branch (cherry-pick) or undoes it (revert). Blame shows who last
  changed each line of a file, and a click on the commit what else it changed.
  Compare with Branch or Commit lists the files that differ from a branch,
  a tag or a commit and opens the folder as it was there in the other
  panel. Resolve Conflict shows one conflict at a time, ours and theirs side
  by side, and builds the resulting file.
- **The viewer** (F3): source code with colours and line numbers, any file
  in hexadecimal, JSON and property lists laid out, Markdown shown as it
  reads, pictures, logs of any size opened at once and followed as they
  grow, as with `tail -f`. Compare Files (Shift+F3) shows two files side by
  side, the lines that changed lined up and the changed words marked. Files
  changed lately can get a yellow background, or those changed since View →
  Highlight Changes from Now, to see at a glance what a build or an agent
  has touched.
- **Copy as Context** (Ctrl+Alt+Shift+C) puts the marked files on the
  clipboard with their paths, in Markdown or in `<document>` tags, ready to
  paste into a chat with a language model; folders bring the files git does
  not ignore, binary files stay out, and the status line says about how many
  tokens it makes.
- **Launch Agent Here** (Alt+Shift+A): Claude Code, Codex, Gemini CLI,
  Aider, OpenCode or any command chosen in the settings, started in the
  terminal of choice, in the folder of the panel or at the top of its
  repository.
- **Go to File** (Ctrl+Shift+P), as the quick open of an editor: a few
  letters of the name find any file of the repository the panel is in (or
  of its folder outside one).
- **Search in Files** (Ctrl+Shift+F): a text, a whole word or a regular
  expression looked for line by line, as `grep` does; files git ignores are
  skipped. Results come grouped by file with the lines around them; F4 opens
  the editor at the line, F3 the viewer there.
- **Multi-Rename** (Ctrl+M), as in Total Commander: masks for the name and
  the extension (`[N]`, `[N2-5]`, `[E]`, a counter `[C]`, the folder `[P]`,
  the date), search and replace with regular expressions, and capitals. A
  preview shows every new name and the conflicts in red before anything is
  touched, and the renaming can be undone.
- **Checksums and small tools.** Tools → Checksums computes MD5, SHA-1,
  SHA-256 and SHA-512, compares them with a value pasted in, saves them as
  `shasum` does, and checks the files listed in a `SHA256SUMS` file. Make
  Symbolic Link (Ctrl+Shift+F5); Make Executable or Not on macOS and Linux.
- **Secrets kept in.** Files such as `.env`, private keys, certificates and
  credentials have their name in purple; before they are copied as context,
  sent to a server, packed or staged in git, Trifora asks first, and in
  small files it also recognises keys and tokens of AWS, GitHub, OpenAI,
  Anthropic, Slack, Google and Stripe.
- **Your own commands.** Settings → Commands keeps commands of your own,
  with placeholders filled in from the panels: `{files}`, `{file}`,
  `{name}`, `{base}`, `{ext}`, `{dir}`, `{other}`, `{otherFile}`, `{repo}`,
  and `{ask:Question}` for a value asked when it runs; each is quoted for
  the shell. The first nine are on Alt+Shift+1…9. The list is the same JSON
  as Bifora's, so it can be copied between the two.
- **Project commands.** Commands → Project Commands lists the scripts of
  `package.json`, the tasks of `deno.json`, the targets of a Makefile, the
  recipes of a justfile, and build, test and run for .NET, Swift, Cargo and
  Go projects. Ctrl+Alt+R runs the last one again.
- **Trifora for agents (MCP).** Turn on Settings → Agents, then add Trifora
  to your agent with the command the button there copies (for Claude Code,
  `claude mcp add --scope user trifora -- <path of Trifora> --mcp`). The
  agent can ask which files you have selected and which folders the panels
  show, and show you things: a folder, files marked, a list of the files it
  changed, a file in the viewer at a line, two files compared. It cannot
  change, move or delete anything.
- **Disk space.** Calculate Folder Sizes (Alt+Shift+Enter) measures every
  folder of the panel. Tools → What Takes Space shows what a folder holds,
  largest first. Tools → Clean Up Build Folders finds what tools make again
  by themselves (`node_modules`, `bin` and `obj`, `target`, `.venv`…) and
  moves the ticked ones to the trash; a folder where git keeps files is left
  alone.
- **Your editor.** Visual Studio Code, Cursor, Zed, Sublime Text, a
  JetBrains IDE, Notepad++, Kate, gedit or any other application for F4,
  which opens the marked files in it, at the line from the viewer and from
  Search in Files; Ctrl+Shift+F4 opens the folder (or the repository you are
  in) as a project.
- **Drag and drop** between the panels and with other apps: a drop copies,
  with Shift held it moves.
- **Customisable toolbar**, and a clickable row of function keys: a right
  click on one lists what it does with Shift, Alt and Ctrl, and while Shift
  or Alt is held the buttons show and run those commands.
- **Automatic updates.** Help → Check for Updates (on macOS, in the Trifora
  menu), and by itself at launch: a new version is shown with its notes,
  downloaded and installed. Settings → Updates turns the automatic checks
  and installs on and off.
- **Themes and fonts.** Settings → Appearance chooses light, dark or as the
  system, a theme of colours (System, Classic Blue, Solarized, High
  Contrast, or your own, exported and imported as JSON, the same as
  Bifora's), colours for names by kind, the fonts of the panels, of the
  command line and of the viewer, and one of six looks for the header, which
  tell the locations dropdown and the bookmarks star from the tabs.
- **English and Italian**, chosen in the settings independently of the formats
  of dates, numbers and file sizes.

## Installing

Download from the [latest release](https://github.com/massimosantin/trifora/releases/latest)
the package of your system and processor (`x64` for Intel and AMD, `arm64`
for ARM). The packages are not signed yet, so each system warns at the
first launch.

- **Windows 10 and 11:** `Trifora-win-x64-Setup.exe` installs Trifora for
  your user, with no administrator's rights. If SmartScreen stops it,
  choose **More info → Run anyway**. The `Portable.zip` runs without
  installing, but does not update itself.
- **Linux:** `Trifora-linux-x64.AppImage`. Make it executable and start it:

  ```bash
  chmod +x Trifora-linux-x64.AppImage
  ./Trifora-linux-x64.AppImage
  ```

- **macOS 14 or later:** `Trifora-osx-arm64-Setup.pkg` (Apple silicon) or
  `Trifora-osx-x64-Setup.pkg` (Intel). If macOS blocks it, go to System
  Settings → Privacy & Security and choose **Open Anyway**. On the Mac,
  though, Bifora is the native app.

From then on Trifora updates itself. For the `trifora` command in the
terminal, choose Settings → Agents → Install the trifora Command.

## From the command line

```bash
trifora -l                 # the current folder in a new tab on the left
trifora -r ~/projects      # a folder in a new tab on the right
trifora notes.txt          # its folder in a new tab of the active panel, the cursor on it
trifora -s -l ..           # the left tab shown moves there instead
trifora --view Program.cs:42
trifora --compare old.txt new.txt
```

The request goes to the Trifora used last; when none is running, Trifora
opens with it. `trifora --help` lists the options. Folders given to Trifora
by the system (Open With on Windows and Linux, the Dock on macOS) open in
new tabs too.

## Main keys

| Windows and Linux | Action | macOS |
| --- | --- | --- |
| Tab | Switch panel | Tab |
| Enter / Backspace | Open / go to the parent folder | Return / Backspace |
| Space, Insert | Mark the file under the cursor and move down | Space |
| F3, F4 | View, edit | F3, F4 |
| Shift+F3 | Compare two files side by side | ⇧F3 |
| F5, F6, Shift+F6 | Copy, move, rename | F5, F6, ⇧F6 |
| Ctrl+M | Multi-rename | ⌃M |
| F7, F8, Shift+F8 | New folder, move to the trash, delete permanently | F7, F8, ⇧F8 |
| Alt+F5, Alt+F9 | Pack, unpack | ⌥F5, ⌥F9 |
| Alt+F7 | Find files | ⌘F |
| Ctrl+Shift+F | Search in Files | ⇧⌘F |
| Ctrl+Shift+P | Go to File | ⌘P |
| Shift+F2, Ctrl+Alt+S | Compare the two panels, synchronize their folders | ⇧F2, ⌥⌘S |
| Ctrl+S | Quick filter | ⌥⌘F |
| Ctrl+H | Show hidden files | ⇧⌘. |
| Ctrl+D, Ctrl+Shift+B | Bookmarks, bookmark this folder | ⌃D, ⌘D |
| Alt+Down | Recent folders | ⌥↓ |
| Ctrl+T, Ctrl+W, Ctrl+Tab | New tab, close tab, next tab | ⌘T, ⌘W, ⌃⇥ |
| Alt+F1, Alt+F2 | Locations of the left and right panel | ⌥F1, ⌥F2 |
| Ctrl+N | Connect to an SFTP server | ⌃⌘K |
| Alt+Enter | Change attributes | ⌘I |
| Ctrl+Alt+Shift+C | Copy as context for a language model | ⌥⇧⌘C |
| Alt+Shift+I, Alt+Shift+L | Git: status, history | ⌃T, ⌃L |
| Ctrl+Shift+K | Git: commit | ⇧⌘K |
| Ctrl+L, Ctrl+Enter | Command line, insert the file name into it | ⌘L, ⌃Return |
| Ctrl+O, F11 | Terminal under the panels, in the whole window | ⌃O, ⌃⌥O |
| Shift+Enter | Run the command in a terminal window | ⇧Return |
| Alt+Shift+T, Alt+Shift+A | Open a terminal, launch the agent here | ⌥⌘T, ⌃⌘A |
| Ctrl+, | Settings | ⌘, |
| F1 | Keyboard shortcuts | Help menu |

Every command is also in the menus, with its shortcut; the full list and
the reasons for each difference are in [docs/DECISIONS.md](docs/DECISIONS.md).

## Layout

| Folder | Content |
| --- | --- |
| `src/Trifora.Core` | File system model and operations, no UI, no platform branches |
| `src/Trifora.Platform` | What differs between the three systems: shell, trash, volumes… |
| `src/Trifora.App` | The Avalonia application |
| `tests/` | xUnit tests for each project; UI tests run headless |
| `Packaging/` | The icon (`AppIcon.svg` is the drawing), macOS's `Info.plist`, Linux's desktop file |
| `Scripts/` | Licence check, notices, builds for the VMs, tests on all three systems, releases |
| `docs/` | Development guide, dependencies policy, parity with Bifora, decisions |

## Building

```bash
dotnet build
dotnet test
dotnet run --project src/Trifora.App
```

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for the Windows and Linux
virtual machines, and [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md) for which
packages may be used: only permissive open-source licences.
`Scripts/release.sh <version>` builds the packages of the three systems
with Velopack.

## How it was made

Trifora was created with **Claude Opus 5.5**, a model by Anthropic,
working through Claude Code. The code, the tests, the translations, the
icon and this documentation were written by the model in conversation with
the author, who chose what to build and how it should behave.

## Status

This is a young project; the [releases](https://github.com/massimosantin/trifora/releases)
list what each version added. Every change is tested on macOS, Windows and
Linux, but much of the interaction with a real mouse and keyboard has still
to be checked by hand.

## Disclaimer

Trifora is provided "as is", without warranty of any kind. It is a program
that copies, moves, overwrites and deletes files, and it has not been tested
exhaustively: use it at your own risk and keep backups of anything that
matters.

The author accepts no responsibility or liability for how the program works
or fails to work, nor for any loss of data or other damage arising from its
use. The full terms are in the [licence](LICENSE).

## Licence

Released under the [MIT License](LICENSE). Trifora is made with .NET,
Avalonia, AvaloniaEdit, SSH.NET, Velopack and other packages under
permissive licences; its toolbar icons are [Lucide](https://lucide.dev)'s
(ISC), and the Solarized theme uses the colours of Ethan Schoonover's
Solarized (MIT). Their notices are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), and in the app under
Help → Acknowledgements.

Norton Commander, Total Commander and the other products named above are
trademarks of their respective owners. They are cited only to describe the
tradition this program belongs to; Trifora is not affiliated with any of them.
