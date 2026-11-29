namespace Trifora.Core.Tests;

/// <summary>Bifora's UserCommandsTests.swift.</summary>
[Collection(nameof(SharedLanguage))]
public class UserCommandsTests
{
    private readonly UserCommandContext _context = new(
        ["/w/a b.txt", "/w/c.swift"], "/w/a b.txt", "/w", "/backup/it's", "/backup/it's/old.txt", "/w");

    private string Expand(string template) => UserCommandTemplate.Expand(template, _context);

    private static UserCommandException.Reason Fails(Action action) => Assert.Throws<UserCommandException>(action).Kind;

    [Fact]
    public void Fills_every_placeholder()
    {
        Assert.Equal("code '/w/a b.txt' /w/c.swift", Expand("code {files}"));
        Assert.Equal("cp '/w/a b.txt' '/backup/it'\\''s'", Expand("cp {file} {other}"));
        Assert.Equal("echo 'a b.txt' 'a b' txt", Expand("echo {name} {base} {ext}"));
        Assert.Equal("cd /w && git -C /w status", Expand("cd {dir} && git -C {repo} status"));
        Assert.Equal("diff '/w/a b.txt' '/backup/it'\\''s/old.txt'", Expand("diff {file} {otherFile}"));
        Assert.Equal("awk '{print $1}' '/w/a b.txt'", Expand("awk '{{print $1}}' {file}"));
        Assert.Equal("no placeholders", Expand("no placeholders"));
        Assert.Equal("open {", Expand("open {"));
    }

    [Fact]
    public void Quotes_for_the_shell_of_the_command_line()
    {
        Assert.Equal("code '/w/a b.txt' /w/c.swift", UserCommandTemplate.Expand("code {files}", _context, ShellQuote.PowerShell));
        Assert.Equal("copy \"/w/a b.txt\" \"/backup/it's\"", UserCommandTemplate.Expand("copy {file} {other}", _context, ShellQuote.Cmd));
    }

    [Fact]
    public void Asks_each_question_once()
    {
        var asked = new List<string>();
        var line = UserCommandTemplate.Expand("tar czf {ask:Archive name}.tgz {files} && echo {ask:Archive name}", _context, ask: question =>
        {
            asked.Add(question);
            return "my files";
        });
        Assert.Equal("tar czf 'my files'.tgz '/w/a b.txt' /w/c.swift && echo 'my files'", line);
        Assert.Equal(["Archive name"], asked);
        Assert.Equal(UserCommandException.Reason.Cancelled, Fails(() => UserCommandTemplate.Expand("x {ask:Why}", _context, ask: _ => null)));
    }

    [Fact]
    public void Says_what_is_missing_or_wrong()
    {
        var bare = new UserCommandContext([], null, "/w");
        Assert.Equal(UserCommandException.Reason.NothingFor, Fails(() => UserCommandTemplate.Expand("ls {files}", bare)));
        Assert.Equal("other", Assert.Throws<UserCommandException>(() => UserCommandTemplate.Expand("ls {other}", bare)).Placeholder);
        Assert.Equal("repo", Assert.Throws<UserCommandException>(() => UserCommandTemplate.Expand("ls {repo}", bare)).Placeholder);
        var unknown = Assert.Throws<UserCommandException>(() => Expand("ls {fiels}"));
        Assert.Equal((UserCommandException.Reason.UnknownPlaceholder, "fiels"), (unknown.Kind, unknown.Placeholder));
        Assert.Equal("Segnaposto sconosciuto: {fiels}", unknown.Message);
        Assert.Equal(["fiels", "nope"], UserCommandTemplate.UnknownPlaceholders("a {fiels} {files} {ask:x} {{lit}} {nope}"));
        // A dotfile has no extension.
        var dotfile = new UserCommandContext(["/w/.env"], "/w/.env", "/w");
        Assert.Equal(".env|''", UserCommandTemplate.Expand("{base}|{ext}", dotfile));
    }

    [Fact]
    public void Keeps_the_list_as_JSON()
    {
        List<UserCommand> list =
        [
            new("Open", "code {files}"),
            new("Sync", "rsync -av {files} {other}", UserCommandMode.Terminal, AsksFirst: true),
        ];
        Assert.Equal(list, UserCommand.Decode(UserCommand.Encode(list)));
        Assert.Empty(UserCommand.Decode(null));
        Assert.Empty(UserCommand.Decode("garbage"));
        // The same JSON as Bifora's.
        var bifora = """[{"name":"Sync","command":"rsync -av {files} {other}","mode":"terminal","asksFirst":true}]""";
        Assert.Equal([list[1]], UserCommand.Decode(bifora));
        Assert.Contains("\"mode\": \"terminal\"", UserCommand.Encode(list), StringComparison.Ordinal);
    }

    [Fact]
    public void Saves_and_loads_the_file()
    {
        using var box = new Sandbox();
        var file = box.PathOf("settings/commands.json");
        Assert.Empty(UserCommand.Load(file));
        UserCommand.Save([new UserCommand("Echo", "echo {files}", UserCommandMode.Background)], file);
        Assert.Equal([new UserCommand("Echo", "echo {files}", UserCommandMode.Background)], UserCommand.Load(file));
    }
}
