# Dependencies

Everything that ships with Trifora must carry a permissive open-source
licence, with no conditions beyond keeping the copyright notice:

**MIT, BSD-2-Clause, BSD-3-Clause, Apache-2.0, ISC, Zlib, 0BSD, Unlicense.**

Not allowed: GPL, LGPL, AGPL, MPL and other copyleft licences; "source
available" and dual commercial licences; packages that need a paid licence
for some users.

Test-only packages (under `tests/`) never reach users, but follow the same
rule whenever there is a choice.

## How it is enforced

- All versions live in [`Directory.Packages.props`](../Directory.Packages.props).
- `dotnet run Scripts/check-licenses.cs` reads the licence of every package
  the projects under `src/` pull in, transitive ones included, and fails on
  anything not in the list above. CI runs it on every push.
- A package whose licence is a file instead of an SPDX expression fails
  until someone reads the file and adds it, with the reason, to the
  `reviewed` list in the script.
- `dotnet run Scripts/make-notices.cs` writes
  [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md), the notices of
  every package shipped, which goes inside the packages and opens from
  Help → Acknowledgements (as Bifora's). Run it after adding or updating a
  package.

## Packages in use

| Package | Licence | Why |
| --- | --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent | MIT | User interface on the three systems |
| CommunityToolkit.Mvvm | MIT | Observable properties and commands |
| xunit.v3 (tests) | Apache-2.0 | Tests. Kept on 3.x until Avalonia.Headless.XUnit supports 4.x |
| Avalonia.Headless.XUnit (tests) | MIT | UI tests without a screen |
| SSH.NET | MIT | SFTP panels on the three systems: SSH and SFTP in .NET, without the ssh of the system |
| Velopack | MIT | Automatic updates on the three systems (Bifora's Sparkle); no dependencies on .NET 10 |
| Avalonia.Controls.ColorPicker | MIT | The colour wells of Settings → Appearance |
| Tmds.DBus.Protocol | MIT | The passwords of servers in the Secret Service of Linux desktops, over D-Bus. Already shipped with Avalonia; referenced by `Trifora.Platform` at the version Avalonia brings |

SSH.NET brings BouncyCastle.Cryptography (MIT) and
Microsoft.Extensions.Logging.Abstractions (MIT).

Velopack's packages are made by its `vpk` tool (MIT), a local tool pinned in
[`.config/dotnet-tools.json`](../.config/dotnet-tools.json); it is not
shipped, but it puts Velopack's updater (`Update.exe`, `UpdateMac`,
`UpdateNix`, MIT, written in Rust) into every package.

Avalonia brings SkiaSharp, HarfBuzzSharp, Tmds.DBus.Protocol, MicroCom
(all MIT) and ANGLE for Windows (BSD-3-Clause).

Avalonia also brings `Avalonia.BuildServices` (MIT), which sends anonymous
build telemetry. To turn it off, set `AVALONIA_TELEMETRY_OPTOUT=1` in the
environment.

## Packages to avoid

Checked in November 2026. Licences change: check again before adding anything.

| Package | Why not |
| --- | --- |
| Avalonia.Controls.TreeDataGrid 11.2 and later | Requires an Avalonia Accelerate licence |
| AvaloniaUI.DiagnosticsSupport (developer tools in the Avalonia templates) | Not under an open-source licence |
| FluentAssertions 8 and later | Commercial licence (Xceed) |
| MediatR, AutoMapper (current versions) | Dual RPL-1.5 / commercial |
| MassTransit 9 and later | Commercial |
| SixLabors.ImageSharp | Six Labors Split Licence, not permissive |
| 7-Zip libraries | LGPL |

Usual replacements: Avalonia's `DataGrid` or a custom virtualized list instead
of TreeDataGrid; xUnit's own assertions or Shouldly (BSD-3-Clause) instead of
FluentAssertions; SkiaSharp (already present) for images; SharpCompress (MIT)
for archives.
