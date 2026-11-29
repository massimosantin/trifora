using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's 12x (change attributes): A-08, the administrator's password, asked by a runner of the test's own.</summary>
public class AdministratorPasswordTests
{
    [AvaloniaFact]
    public async Task A08_the_owner_needs_an_administrator_and_cancelling_applies_the_rest()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no owner to give in Change Attributes.");
            return;
        }
        Assert.SkipWhen(Account.CurrentUserId == 0, "Run as root, nothing needs an administrator.");
        using var bench = new Bench(b => b.File("left/notes.txt", "notes"));
        File.SetUnixFileMode(bench.PathOf("left/notes.txt"), (UnixFileMode)0b110_100_100);
        bench.Left.SetCursor("notes.txt");
        await bench.Workspace.Execute(CommandId.ChangeAttributes);
        var session = bench.Workspace.AttributesSession!;
        var asked = new List<string>();
        var answer = new ProcessResult(1, "", "0:120: execution error: User canceled. (-128)\n");
        session.AdministratorRunner = (program, arguments, _, _) =>
        {
            asked.Add(string.Join(' ', [program, .. arguments]));
            return Task.FromResult(answer);
        };
        session.Platform = PlatformKind.MacOS;
        session.Owner = 0;
        session.Bits[0x40] = true;

        Assert.False(session.Apply());
        Assert.Equal(L("Proprietario e gruppo non cambiati: %@", L("annullato")), session.Error);
        Assert.Equal((UnixFileMode)0b111_100_100, File.GetUnixFileMode(bench.PathOf("left/notes.txt")));
        var command = Assert.Single(asked);
        Assert.StartsWith("/usr/bin/osascript -e do shell script \"/usr/sbin/chown -h 0 -- " + bench.PathOf("left/notes.txt"), command, StringComparison.Ordinal);
        Assert.Contains(L("Trifora deve cambiare proprietario o gruppo di %@.", "«notes.txt»"), command, StringComparison.Ordinal);

        // Linux: pkexec; with the password given, the window closes.
        asked.Clear();
        session.Platform = PlatformKind.Linux;
        answer = new ProcessResult(0, "", "");
        Assert.True(session.Apply());
        Assert.Null(session.Error);
        Assert.StartsWith("pkexec ", Assert.Single(asked), StringComparison.Ordinal);
        Assert.EndsWith("chown -h 0 -- " + bench.PathOf("left/notes.txt"), asked[0], StringComparison.Ordinal);
    }
}
