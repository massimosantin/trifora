# Trifora

Trifora is the cross-platform sibling of Bifora, an
[orthodox file manager](https://en.wikipedia.org/wiki/File_manager#Orthodox_file_managers):
two file panels side by side, a command line under
them, and every operation within reach of the keyboard. It runs on macOS,
Windows and Linux.

**Status: wave 1 in progress.** A usable orthodox file manager: two
panels with tabs, the keys of Bifora (and of Total Commander on Windows and
Linux), copy, move, rename, trash and delete, the command line, bookmarks,
recent folders, the quick filter, themes and settings, in English and
Italian. See [docs/PARITY.md](docs/PARITY.md) for what is there and what is
still to come.

## The name

A *trifora* is a window divided into three lights by two slender columns,
the larger sister of the *bifora* that gives Bifora its name. Both are
signatures of Romanesque and Gothic architecture, and of Venice above all.

Trifora still has two panels. Its three lights are the three systems it runs on.

## Bifora and Trifora

Bifora is the native macOS app, written in Swift with AppKit, and leads
development. Trifora follows it in C# with .NET 10 and Avalonia, so that the
same file manager is available on Windows and Linux. The two apps share no
code: they share the specification. Features born in Trifora may later move
to Bifora. [docs/PARITY.md](docs/PARITY.md) tracks what has been ported.

On the Mac, Bifora is the one to use.

## Layout

| Folder | Content |
| --- | --- |
| `src/Trifora.Core` | File system model and operations, no UI, no platform branches |
| `src/Trifora.Platform` | What differs between the three systems: shell, trash, volumes… |
| `src/Trifora.App` | The Avalonia application |
| `tests/` | xUnit tests for each project; UI tests run headless |
| `Scripts/` | Licence check, builds for the VMs, tests on all three systems |
| `docs/` | Development guide, dependencies policy, parity with Bifora |

## Building

```bash
dotnet build
dotnet test
dotnet run --project src/Trifora.App
```

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for the Windows and Linux
virtual machines, and [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md) for which
packages may be used: only permissive open-source licences.

## Licence

[MIT](LICENSE).
