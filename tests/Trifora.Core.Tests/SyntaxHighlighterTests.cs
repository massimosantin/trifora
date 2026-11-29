namespace Trifora.Core.Tests;

/// <summary>Ported from the Syntax suite of Bifora's ViewerTests.swift.</summary>
public class SyntaxTests
{
    private static List<string> Kinds(string text, SyntaxLanguage language) =>
        SyntaxHighlighter.Tokens(text, language)
            .Select(t => $"{t.Kind.ToString().ToLowerInvariant()}:{text.Substring(t.Location, t.Length)}")
            .ToList();

    [Fact]
    public void Picks_the_language_from_the_name()
    {
        Assert.Equal(SyntaxLanguage.Swift, SyntaxLanguage.ForFile("main.swift"));
        Assert.Equal(SyntaxLanguage.JavaScript, SyntaxLanguage.ForFile("App.TSX"));
        Assert.Equal(SyntaxLanguage.Makefile, SyntaxLanguage.ForFile("Makefile"));
        Assert.Equal(SyntaxLanguage.Shell, SyntaxLanguage.ForFile(".zshrc"));
        Assert.Equal(SyntaxLanguage.Markup, SyntaxLanguage.ForFile("Info.plist"));
        Assert.Equal(SyntaxLanguage.Config, SyntaxLanguage.ForFile(".env.local"));
        Assert.Null(SyntaxLanguage.ForFile("photo.jpg"));
        Assert.Equal(SyntaxLanguage.CSharp, SyntaxLanguage.ForFile("Program.cs"));
        Assert.Equal(SyntaxLanguage.Markup, SyntaxLanguage.ForFile("App.axaml"));
    }

    [Fact]
    public void Colours_code()
    {
        var swift = Kinds("let x = 42 // the answer\nlet s = \"a // b\"", SyntaxLanguage.Swift);
        Assert.Equal(["keyword:let", "number:42", "comment:// the answer", "keyword:let", "string:\"a // b\""], swift);
        Assert.Equal(["comment:/* a\nb */", "keyword:return"], Kinds("/* a\nb */ return", SyntaxLanguage.C));
        Assert.Equal(["preprocessor:#include <stdio.h>", "keyword:int"], Kinds("#include <stdio.h>\nint x;", SyntaxLanguage.C));
        Assert.Equal(["string:\"\"\"one\n\"two\"\n\"\"\""], Kinds("s = \"\"\"one\n\"two\"\n\"\"\"", SyntaxLanguage.Python));
        Assert.Equal(["string:'a\\'b'", "comment:# note"], Kinds("x = 'a\\'b' # note", SyntaxLanguage.Python));
        // Numbers inside names are not numbers; exponents are.
        Assert.Equal(["number:1e-5", "number:0x1F", "number:3.14"], Kinds("var1 = 1e-5 + 0x1F + 3.14", SyntaxLanguage.JavaScript));
        // `$#` in a shell is not a comment.
        Assert.Equal(["comment:# count"], Kinds("echo $# # count", SyntaxLanguage.Shell));
        Assert.Equal(["keyword:SELECT", "keyword:FROM"], Kinds("SELECT name FROM t", SyntaxLanguage.Sql));
        // An unclosed string ends with its line.
        Assert.Equal(["string:\"open", "keyword:return"], Kinds("s = \"open\nreturn", SyntaxLanguage.JavaScript));
    }

    [Fact]
    public void Colours_data()
    {
        Assert.Equal(
            ["attribute:\"name\"", "string:\"Bifora\"", "attribute:\"n\"", "number:2", "attribute:\"ok\"", "keyword:true"],
            Kinds("{\"name\": \"Bifora\", \"n\": 2, \"ok\": true}", SyntaxLanguage.Json));
        Assert.Equal(["attribute:name", "comment:# app", "attribute:list"], Kinds("name: bifora # app\nlist:\n  - one", SyntaxLanguage.Yaml));
        Assert.Equal(["heading:[core]", "attribute:editor"], Kinds("[core]\n\teditor = vim", SyntaxLanguage.Config));
    }

    [Fact]
    public void Colours_markup()
    {
        var xml = Kinds("<!-- c --><key a=\"1\">x</key><br/>", SyntaxLanguage.Markup);
        Assert.Equal(["comment:<!-- c -->", "tag:<key", "attribute:a", "string:\"1\"", "tag:>", "tag:</key", "tag:>", "tag:<br", "tag:/>"], xml);
        Assert.Empty(Kinds("1 < 2", SyntaxLanguage.Markup));
    }

    [Fact]
    public void Colours_Markdown_and_patches()
    {
        Assert.Equal(["heading:# Title", "string:`code`", "string:```\nlet x\n```", "comment:> quote"],
            Kinds("# Title\ntext `code` end\n```\nlet x\n```\n> quote", SyntaxLanguage.Markdown));
        Assert.Equal(["heading:--- a/x", "heading:+++ b/x", "preprocessor:@@ -1 +1 @@", "removed:-old", "added:+new"],
            Kinds("--- a/x\n+++ b/x\n@@ -1 +1 @@\n-old\n+new\n same", SyntaxLanguage.Patch));
        Assert.Equal(["number:12", "number:00", "removed:ERROR", "preprocessor:INFO"],
            Kinds("12:00 ERROR disk full, INFO retry", SyntaxLanguage.Log));
    }

    [Fact]
    public void Kinds_match_the_theme_roles()
    {
        // The viewer colours each kind with the theme's role of the same name.
        foreach (var kind in Enum.GetValues<SyntaxKind>())
        {
            Assert.True(Enum.TryParse<ThemeRole>("Syntax" + kind, out _), kind.ToString());
        }
    }
}
