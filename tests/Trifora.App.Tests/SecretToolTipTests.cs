using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's 12m (secrets): Z-01, the tooltip on the name of a secret.</summary>
public class SecretToolTipTests
{
    [AvaloniaFact]
    public void Z01_a_secret_name_says_why_and_only_with_the_protection_on()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/.env", "KEY=1");
            b.File("left/config.swift", "let key = \"AKIAIOSFODNN7EXAMPLE\"");
            b.File("left/main.swift", "print(1)");
        });
        bench.Left.ShowHidden = true;
        bench.Left.Refresh();
        var window = new MainWindow(bench.Workspace);
        window.Show();
        var list = window.LeftPane.List;
        FileItem Item(string name) => bench.Left.Items.Single(i => i.Name == name);

        Assert.Equal(L("Probabilmente contiene segreti: %@", L("variabili d'ambiente")), list.SecretToolTip(Item(".env")));
        // The panels judge by the name.
        Assert.Null(list.SecretToolTip(Item("config.swift")));
        Assert.Null(list.SecretToolTip(Item("main.swift")));

        list.Palette = new Palette(Theme.System, false, Colors.DodgerBlue) { MarksSecrets = false };
        Assert.Null(list.SecretToolTip(Item(".env")));
        window.Close();
    }
}
