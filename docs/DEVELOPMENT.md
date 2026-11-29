# Developing Trifora on a Mac

Day-to-day work happens on the Mac: macOS is one of Trifora's three systems,
so `dotnet run` and the debugger work natively. Windows and Linux run in
virtual machines (Parallels or UTM) and are used to check, not to develop.

## On the Mac

- .NET SDK 10 (the version is pinned in [`global.json`](../global.json)).
- An IDE with Avalonia support: JetBrains Rider (free for non-commercial use)
  or VS Code with the Avalonia and C# extensions.

```bash
dotnet build
dotnet test
dotnet run --project src/Trifora.App
```

## The virtual machines

- **Windows 11 on ARM** in Parallels (supported by Microsoft on Parallels).
  Also try a `win-x64` build from time to time: it runs under emulation.
- **Ubuntu on ARM** in UTM or Parallels. Later, a second distribution with
  KDE (Fedora KDE, Kubuntu): desktops differ in themes, reserved shortcuts
  and Wayland/X11.
- Take a **clean snapshot** of each VM to try installers as a new user would.
- **Keyboard:** Mac keyboards have no Insert key, and VMs often catch the
  function keys. Map Insert in Parallels' keyboard profiles, or keep a PC USB
  keyboard to connect to the VM.

### Quick check: publish from the Mac, launch in the VM

No SDK needed in the VM. Share a folder with the VMs, copy
[`Scripts/vm.env.example`](../Scripts/vm.env.example) to `Scripts/vm.env`,
set `TRIFORA_VM_SHARE`, then:

```bash
Scripts/publish-vm.sh
```

It writes self-contained builds for `win-arm64` and `linux-arm64` to the
shared folder. Don't build *inside* the shared folder: it is slow, and the
`bin` and `obj` folders of different systems get in each other's way.

### Tests on all three systems

Install the .NET 10 SDK and an SSH server in each VM (Windows: Settings →
System → Optional features → OpenSSH Server; Ubuntu:
`sudo apt install openssh-server`), set up key-based login from the Mac, and
fill `TRIFORA_WINDOWS_SSH` and `TRIFORA_LINUX_SSH` in `Scripts/vm.env`. Then:

```bash
Scripts/test-all.sh
```

It runs `dotnet test` on the Mac, copies the working tree to each VM
(uncommitted changes included) and runs the tests there.

### Debugging in a VM

Clone the repository inside the VM and open it with Rider or VS Code there.

### Trifora in the Linux menu and in Open With

Until the packages install it, the menu entry
[`Packaging/linux/trifora.desktop`](../Packaging/linux/trifora.desktop) is
put in place by hand, in the VM:

```bash
mkdir -p ~/.local/share/applications
sed "s|^Exec=Trifora|Exec=$HOME/trifora/Trifora|; s|^TryExec=Trifora|TryExec=$HOME/trifora/Trifora|" \
  Packaging/linux/trifora.desktop > ~/.local/share/applications/trifora.desktop
update-desktop-database ~/.local/share/applications
```

with `~/trifora` the folder of the build (`Scripts/publish-vm.sh` writes it).
Trifora is then in the menu and among the applications of Open With for
folders; a folder opened with it goes to the Trifora running, in a new tab.
`xdg-mime default trifora.desktop inode/directory` would make it the file
manager of the desktop: not to be done unasked.

## Continuous integration

GitHub Actions ([`ci.yml`](../.github/workflows/ci.yml)) builds and tests on
macOS, Windows and Linux, and checks the licences of shipped packages. The
runners for Windows and Linux are x64, so together with the ARM VMs both
architectures are covered.

## Releases and updates

```bash
RELEASE_NOTES=notes.md Scripts/release.sh 0.2.0    # all six runtimes
Scripts/release.sh 0.2.0 osx-arm64 win-x64         # only these
```

It builds self-contained copies and packs them with Velopack's `vpk` (a
local tool: `dotnet tool restore`) into `releases/`, one channel per
runtime: the `.nupkg` the updates download, `releases.<rid>.json`, an
installer and a portable zip. It refuses a version already there and
uploads nothing; at the end it prints the `vpk upload github` lines. Keep
`releases/` between versions: vpk makes the small delta packages from the
previous one. macOS packages are made on a Mac; Windows ones anywhere
(signed only on Windows); Linux AppImages need `mksquashfs`. No
certificates yet: the head of the script lists the variables that pass
them to vpk for signing and notarization.

Updates read the GitHub releases of the repository, which is private for
now: see "Updates and packages" in [DECISIONS.md](DECISIONS.md). To try an
update without GitHub, as Bifora's TESTING.md does with a local appcast:

```bash
TRIFORA_RELEASES_DIR=/tmp/feed Scripts/release.sh 0.1.0 osx-arm64
cp /tmp/feed/Trifora-osx-arm64-Portable.zip /tmp/old.zip    # the copy to install
TRIFORA_RELEASES_DIR=/tmp/feed Scripts/release.sh 0.2.0 osx-arm64
# unzip /tmp/old.zip, then start it with
TRIFORA_UPDATES_FEED=/tmp/feed Trifora.app/Contents/MacOS/Trifora
```

On macOS Velopack logs to `~/Library/Logs/velopack_Trifora.log`; a check
that fails in the background is also written to standard error. The icon:
`Scripts/make-icons.sh` after changing `Packaging/AppIcon.svg`.

## Following Bifora

See [PARITY.md](PARITY.md). Porting order:

1. The panel prototype: a virtualized list of 20,000 files with cursor,
   Insert/Space marking and smooth scrolling, tried on all three systems.
2. BiforaCore, file by file, with its tests.
3. The platform layer: trash, volumes, shell, opening files.
4. The user interface, following the order of Bifora's `TESTING.md`.
5. Packages with Velopack, and signing.
