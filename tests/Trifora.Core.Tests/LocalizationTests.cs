using System.Text.RegularExpressions;
using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

[Collection(nameof(SharedLanguage))]
public class LocalizationTests
{
    [Fact]
    public void Picks_the_language()
    {
        Assert.Equal("it", Localization.Resolve("it", ["en-US"]));
        Assert.Equal("en", Localization.Resolve("en", ["it-IT"]));
        Assert.Equal("it", Localization.Resolve("system", ["it-IT", "en-US"]));
        Assert.Equal("en", Localization.Resolve(null, ["de-DE", "en-GB", "it"]));
        Assert.Equal("en", Localization.Resolve("system", ["fr-FR", "de"]));
        Assert.Equal("it", Localization.Resolve("klingon", ["it_IT"]));
        Assert.Equal("en", Localization.Resolve(null, []));
    }

    [Fact]
    public void Untranslated_text_shows_as_written()
    {
        Localization.Use("it");
        Assert.Equal("Testo che nessuno ha tradotto", L("Testo che nessuno ha tradotto"));
        Assert.Equal("uno di 3", L("%@ di %d", "uno", 3));
    }

    [Fact]
    public void Uses_Bifora_translations()
    {
        Localization.Use("en");
        try
        {
            Assert.Equal("12 bytes", L("%@ byte", "12"));
            Assert.Equal("x (copy)", L("%@ (copia)", "x"));
        }
        finally
        {
            Localization.Use("it");
        }
    }

    [Fact]
    public void Formats_with_positions()
    {
        Assert.Equal("b a 100%", Printf.Format("%2$@ %1$@ 100%%", ["a", "b"]));
        Assert.Equal("7 files", Printf.Format("%ld files", [7L]));
        Assert.Equal(["%@", "%@", "%d"], Printf.Specifiers("%2$@ %d %1$@"));
    }

    [Fact]
    public void Reads_strings_files()
    {
        var parsed = StringsFile.Parse("""
            /* comment */
            "a" = "A";
            // line comment
            "with \"quotes\"\n" = "B\tC";
            """).ToList();
        Assert.Equal([("a", "A"), ("with \"quotes\"\n", "B\tC")], parsed);
    }

    /// <summary>
    /// Every text the code shows must have an English translation, taking
    /// the same arguments.
    /// </summary>
    [Fact]
    public void Every_text_is_translated_into_English()
    {
        var root = RepositoryRoot();
        var english = new Dictionary<string, string>();
        var resources = Path.Combine(root, "src", "Trifora.Core", "Resources");
        foreach (var file in new[] { Path.Combine(resources, "en.strings") }.Concat(Directory.GetFiles(resources, "en.trifora*.strings")))
        {
            foreach (var (key, value) in StringsFile.Parse(File.ReadAllText(file)))
            {
                english[key] = value;
            }
        }

        var call = new Regex("""\bL\(\s*"((?:[^"\\]|\\.)*)"[,)]""");
        var keys = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }
            foreach (Match match in call.Matches(File.ReadAllText(file)))
            {
                keys.Add(Regex.Unescape(match.Groups[1].Value));
            }
        }

        Assert.NotEmpty(keys);
        var missing = keys.Where(k => !english.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "No English translation: " + string.Join(" | ", missing));
        var mismatched = keys.Where(k => english.TryGetValue(k, out var v) && !Printf.Specifiers(v).SequenceEqual(Printf.Specifiers(k))).ToList();
        Assert.True(mismatched.Count == 0, "Different arguments in the translation: " + string.Join(" | ", mismatched));
    }

    internal static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Trifora.slnx")))
            {
                return dir.FullName;
            }
        }
        throw new InvalidOperationException("Repository root not found");
    }
}

/// <summary>Tests that change the language of the process must not run in parallel.</summary>
[CollectionDefinition(nameof(SharedLanguage), DisableParallelization = true)]
public class SharedLanguage;
