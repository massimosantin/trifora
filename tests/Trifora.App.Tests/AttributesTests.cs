using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's A-01 – A-07, with its setup, on the workspace; without Finder tags.</summary>
public class AttributesTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/notes.txt", "notes");
        b.File("left/app.ts", "app");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(b.PathOf("left/notes.txt"), (UnixFileMode)0b110_100_100);
            File.SetUnixFileMode(b.PathOf("left/app.ts"), (UnixFileMode)0b110_000_000);
        }
    });

    private static async Task<AttributesSession> Open(Bench bench, params string[] names)
    {
        foreach (var name in names)
        {
            bench.Left.SetCursor(name);
            bench.Left.ToggleMark(bench.Left.Cursor, 0);
        }
        await bench.Workspace.Execute(CommandId.ChangeAttributes);
        return bench.Workspace.AttributesSession!;
    }

    [AvaloniaFact]
    public async Task A01_A02_the_grid_shows_what_the_files_share_and_only_what_changes_is_applied()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var bench = Make();
        var session = await Open(bench, "notes.txt", "app.ts");
        Assert.Equal(L("Attributi di %d elementi", 2), session.Title);
        Assert.False(session.ModifiedOn);
        Assert.False(session.CreatedOn);
        Assert.True(session.Bits[0x100]);
        Assert.True(session.Bits[0x80]);
        Assert.False(session.Bits[0x40]);
        Assert.Null(session.Bits[0x20]);
        // Group and others read differ (644 and 600).
        Assert.Equal("6??", session.Octal);

        session.Bits[0x40] = true;
        session.Bits[0x4] = false;
        Assert.Equal("7?0", session.Octal);
        Assert.True(session.Apply());
        Assert.Equal((UnixFileMode)0b111_100_000, File.GetUnixFileMode(bench.PathOf("left/notes.txt")));
        Assert.Equal((UnixFileMode)0b111_000_000, File.GetUnixFileMode(bench.PathOf("left/app.ts")));
    }

    [AvaloniaFact]
    public async Task Octal_digits_tick_the_boxes()
    {
        using var bench = Make();
        var session = await Open(bench, "notes.txt");
        Assert.False(session.SetOctal("79"));
        Assert.True(session.SetOctal("750"));
        Assert.Equal("750", session.Octal);
        Assert.True(session.Bits[0x8]);
        Assert.False(session.Bits[0x4]);
    }

    [AvaloniaFact]
    public async Task A03_a_date_is_written_and_now_ticks_both()
    {
        using var bench = Make();
        var session = await Open(bench, "notes.txt");
        var date = new DateTime(2023, 11, 14, 12, 0, 0, DateTimeKind.Local);
        session.ModifiedOn = true;
        session.Modified = date;
        Assert.True(session.Apply());
        Assert.Equal(date, File.GetLastWriteTime(bench.PathOf("left/notes.txt")));
        Assert.Null(session.Error);

        session.SetNow();
        Assert.True(session.ModifiedOn);
        Assert.Equal(AttributesSession.CanSetCreated, session.CreatedOn);
        Assert.True(DateTime.Now - session.Modified < TimeSpan.FromMinutes(1));
    }

    [AvaloniaFact]
    public async Task A04_the_change_reaches_what_a_folder_holds()
    {
        using var bench = new Bench(b => b.File("left/folder/inner/deep.txt", "deep"));
        var session = await Open(bench, "folder");
        Assert.True(session.HasFolders);
        var date = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local);
        session.ModifiedOn = true;
        session.Modified = date;
        session.Recursive = true;
        Assert.True(session.Apply());
        Assert.Equal(date, File.GetLastWriteTime(bench.PathOf("left/folder/inner/deep.txt")));
        Assert.Equal(date, Directory.GetLastWriteTime(bench.PathOf("left/folder")));
    }

    [AvaloniaFact]
    public async Task A05_an_error_is_shown_and_the_window_stays()
    {
        using var bench = Make();
        var session = await Open(bench, "notes.txt");
        File.Delete(bench.PathOf("left/notes.txt"));
        session.ModifiedOn = true;
        Assert.False(session.Apply());
        Assert.NotNull(session.Error);
    }

    [AvaloniaFact]
    public async Task A06_A07_files_in_different_groups_and_a_group_of_ones_own()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var groups = Account.CurrentGroupIds().Distinct().ToList();
        using var bench = Make();
        var first = ChangeAttributes.Shared([bench.PathOf("left/notes.txt")]).Group!.Value;
        var second = groups.FirstOrDefault(g => g != first, first);
        if (second == first)
        {
            // Only one group: nothing to tell apart.
            return;
        }
        ChangeAttributes.Apply(new AttributeChange { Group = second }, [bench.PathOf("left/app.ts")]);
        var session = await Open(bench, "notes.txt", "app.ts");
        Assert.Equal(Account.CurrentUserId, session.Shared.Owner);
        Assert.Null(session.Shared.Group);
        Assert.Null(session.Group);
        Assert.Null(session.Change().Group);

        session.Group = second;
        Assert.True(session.Apply());
        Assert.Equal(second, ChangeAttributes.Shared([bench.PathOf("left/notes.txt"), bench.PathOf("left/app.ts")]).Group);
    }

    [AvaloniaFact]
    public async Task On_windows_the_attributes_change()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        using var bench = Make();
        var session = await Open(bench, "notes.txt");
        Assert.False(session.Flags[FileAttributes.ReadOnly]);
        session.Flags[FileAttributes.ReadOnly] = true;
        Assert.True(session.Apply());
        Assert.True(File.GetAttributes(bench.PathOf("left/notes.txt")).HasFlag(FileAttributes.ReadOnly));
        File.SetAttributes(bench.PathOf("left/notes.txt"), FileAttributes.Normal);
    }
}
