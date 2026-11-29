using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

public class ThemesTests
{
    [Fact]
    public void Reads_and_writes_colours()
    {
        var navy = ThemeColor.Components("#000080")!.Value;
        Assert.Equal((0.0, 0.0, 1.0), (navy.Red, navy.Green, navy.Alpha));
        Assert.Equal(128.0 / 255, navy.Blue, 4);
        var half = ThemeColor.Components("#FF000080")!.Value;
        Assert.Equal(1, half.Red);
        Assert.Equal(128.0 / 255, half.Alpha, 4);
        Assert.Equal(0xCC / 255.0, ThemeColor.Components("#abc")!.Value.Blue);
        Assert.Null(ThemeColor.Components("blue"));
        Assert.Null(ThemeColor.Components("#12345"));
        Assert.Equal("#FF8000", ThemeColor.Hex(1, 0.5, 0));
        Assert.Equal("#00000080", ThemeColor.Hex(0, 0, 0, 0.5));
        Assert.Null(new ThemeColor("#FFFFFF", null).Value(dark: true));
    }

    [Fact]
    public void Ready_made_themes()
    {
        Assert.Equal(["system", "classic", "solarized", "contrast"], Theme.BuiltIn.Select(t => t.Id));
        Assert.Empty(Theme.System.Colors);
        Assert.Empty(Theme.System.Files);
        foreach (var theme in Theme.BuiltIn)
        {
            Assert.True(theme.IsBuiltIn);
            foreach (var (role, color) in theme.Colors)
            {
                Assert.NotNull(ThemeRoles.FromKey(role));
                Assert.True(color.Light is null || ThemeColor.Components(color.Light) is not null);
                Assert.True(color.Dark is null || ThemeColor.Components(color.Dark) is not null);
            }
        }
        foreach (var theme in new[] { Theme.Classic, Theme.Solarized, Theme.Contrast })
        {
            Assert.All(Enum.GetValues<ThemeRole>(), role => Assert.NotNull(theme.Color(role)));
        }
        Assert.Equal("panelBackground", ThemeRole.PanelBackground.Key());
        Assert.Equal(ThemeRoleGroup.Syntax, ThemeRole.SyntaxKeyword.Group());
        Assert.Equal(ThemeRoleGroup.Panels, ThemeRole.Cursor.Group());
        Assert.Equal(ThemeRoleGroup.Git, ThemeRole.GitConflict.Group());
    }

    [Fact]
    public void Colours_names_by_kind()
    {
        var theme = Theme.Classic;
        Assert.Equal(ThemeColor.Of("#FF55FF"), theme.FileColor("photos.ZIP", false));
        Assert.Equal(ThemeColor.Of("#55FF55"), theme.FileColor("build.sh", false));
        Assert.Equal(ThemeColor.Of("#55FF55"), theme.FileColor("Makefile", false));
        Assert.Null(theme.FileColor("notes.txt", false));
        Assert.Null(theme.FileColor("backup.zip", true));
        Assert.Null(Theme.System.FileColor("a.zip", false));
    }

    [Fact]
    public void Keeps_and_imports_themes()
    {
        var mine = (Theme.Classic with { Id = "mine", Name = "Mine" })
            .WithColor(ThemeRole.Text, new ThemeColor("#112233", null))
            .WithColor(ThemeRole.Folder, new ThemeColor(null, null));
        Assert.Null(mine.Color(ThemeRole.Folder));
        Assert.False(mine.IsBuiltIn);
        var json = ThemeLibrary.Encode([mine]);
        var back = Assert.Single(ThemeLibrary.Decode(json));
        Assert.Equal(mine.Colors, back.Colors);
        Assert.Equal(mine.Files, back.Files);
        Assert.Empty(ThemeLibrary.Decode("nonsense"));

        const string file = """
            {"id": "classic", "name": " ", "files": [{"patterns": "*.md", "color": {"light": "#00F"}}, {"patterns": " ", "color": {}}],
             "colors": {"text": {"light": "#000000", "dark": "pink"}, "sparkles": {"light": "#FFFFFF"}, "marked": {"light": "x"}}}
            """;
        var imported = ThemeLibrary.Import(file, "new")!;
        Assert.Equal("new", imported.Id);
        Assert.Equal(L("Tema importato"), imported.Name);
        Assert.Equal(new Dictionary<string, ThemeColor> { ["text"] = new("#000000", null) }, imported.Colors);
        Assert.Single(imported.Files);
        Assert.NotNull(imported.FileColor("README.md", false));
        Assert.Null(ThemeLibrary.Import("[]", "x"));
        Assert.Equal("Mine", ThemeLibrary.Import(ThemeLibrary.Encode([mine]), "y")?.Name);

        Assert.Equal("Mine 2", ThemeLibrary.UniqueName("Mine", [mine]));
        Assert.Equal("Other", ThemeLibrary.UniqueName("Other", [mine]));
    }

    [Fact]
    public void Reads_a_theme_exported_by_Bifora()
    {
        const string bifora = """
            [{"colors":{"folder":{"dark":"#FFFFFF","light":"#FFFFFF"},"panelBackground":{"dark":"#000080","light":"#000080"}},
              "files":[{"color":{"dark":"#FF55FF","light":"#FF55FF"},"patterns":"*.zip"}],"id":"x","name":"Blu"}]
            """;
        var theme = ThemeLibrary.Import(bifora, "t")!;
        Assert.Equal("Blu", theme.Name);
        Assert.Equal(ThemeColor.Of("#000080"), theme.Color(ThemeRole.PanelBackground));
        Assert.NotNull(theme.FileColor("a.zip", false));
    }
}
