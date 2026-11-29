using System.Text.Json;
using System.Text.RegularExpressions;

namespace Trifora.Core;

/// <summary>
/// A command a project offers: a script of package.json, a target of a
/// Makefile, a recipe of a justfile, <c>swift test</c>, <c>cargo build</c>…
/// </summary>
/// <param name="Title">What the menu shows: the name of the script or target.</param>
/// <param name="Command">The line given to the shell.</param>
/// <param name="Directory">Where it runs: the folder of the project file.</param>
/// <param name="Detail">What it does, when the file says: the body of a script, a comment.</param>
public sealed record ProjectCommand(string Title, string Command, string Directory, string? Detail = null);

/// <summary>The commands of one project file.</summary>
/// <param name="Source">The file they come from, as "package.json" or "Makefile".</param>
/// <param name="Tool">The tool that runs them, as "pnpm" or "make".</param>
public sealed record ProjectCommandGroup(string Source, string Tool, string Directory, IReadOnlyList<ProjectCommand> Commands);

/// <summary>Finds the commands of the projects a folder belongs to.</summary>
/// <remarks>
/// Ported from Bifora's <c>ProjectCommands.swift</c>. Names in the commands
/// are quoted for the shell that will run them (<paramref name="quote"/>
/// arguments, POSIX quoting unless told otherwise).
/// </remarks>
public static partial class ProjectCommands
{
    /// <summary>The top of the git repository a folder is in: the nearest folder above it with <c>.git</c>; null outside one.</summary>
    public static string? RepositoryRoot(string folder)
    {
        string? current;
        try
        {
            current = Paths.Standardize(folder);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        while (current is not null)
        {
            var git = Path.Combine(current, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                return current;
            }
            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    /// <summary>
    /// The groups of <paramref name="folder"/> and of the folders above it, up
    /// to the top of its repository (<paramref name="root"/>), nearest first;
    /// without a repository, those of <paramref name="folder"/> only.
    /// </summary>
    public static IReadOnlyList<ProjectCommandGroup> Groups(string folder, string? root, Func<string, string>? quote = null)
    {
        var result = new List<ProjectCommandGroup>();
        var current = Paths.Standardize(folder);
        var top = root is null ? current : Paths.Standardize(root);
        while (true)
        {
            result.AddRange(GroupsIn(current, top, quote));
            if (Paths.Same(current, top) || !Paths.IsInside(current, top) || Paths.Parent(current) is not { } parent)
            {
                break;
            }
            current = parent;
        }
        return result;
    }

    private static readonly string[] MakefileNames = ["GNUmakefile", "makefile", "Makefile"];
    private static readonly string[] JustfileNames = ["justfile", "Justfile", ".justfile"];

    /// <summary>The groups of the project files in one folder.</summary>
    public static IReadOnlyList<ProjectCommandGroup> GroupsIn(string folder, string? lockSearchTop = null, Func<string, string>? quote = null)
    {
        quote ??= ShellQuote.Posix;
        HashSet<string> names;
        try
        {
            names = Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)!).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
        string? Text(string name)
        {
            try
            {
                var info = new FileInfo(Path.Combine(folder, name));
                return info.Exists && info.Length < 4 << 20 ? File.ReadAllText(info.FullName) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        var found = new List<ProjectCommandGroup>();
        void Add(string source, string tool, IEnumerable<ProjectCommand> commands)
        {
            var list = commands.ToList();
            if (list.Count > 0)
            {
                found.Add(new ProjectCommandGroup(source, tool, folder, list));
            }
        }
        ProjectCommand Plain(string title, string command) => new(title, command, folder);

        if (names.Contains("package.json") && Text("package.json") is { } json)
        {
            var manager = PackageManager(json, folder, lockSearchTop ?? folder);
            Add("package.json", manager, OrderedObject("scripts", json).Select(s => new ProjectCommand(s.Name, manager + " run " + quote(s.Name), folder, s.Value)));
        }
        foreach (var name in new[] { "deno.json", "deno.jsonc" })
        {
            if (names.Contains(name) && Text(name) is { } deno)
            {
                Add(name, "deno", OrderedObject("tasks", deno).Select(t => new ProjectCommand(t.Name, "deno task " + quote(t.Name), folder, t.Value)));
            }
        }
        if (MakefileNames.FirstOrDefault(names.Contains) is { } makeName && Text(makeName) is { } makefile)
        {
            Add(makeName, "make", MakeTargets(makefile).Select(t => new ProjectCommand(t.Name, "make " + quote(t.Name), folder, t.Comment)));
        }
        if (JustfileNames.FirstOrDefault(names.Contains) is { } justName && Text(justName) is { } justfile)
        {
            Add(justName, "just", JustRecipes(justfile).Select(r => new ProjectCommand(r.Name, "just " + quote(r.Name), folder, r.Comment)));
        }
        if (names.Contains("Package.swift"))
        {
            List<ProjectCommand> commands = [Plain("build", "swift build"), Plain("test", "swift test"), Plain("build (release)", "swift build -c release")];
            var executables = SwiftExecutables(Text("Package.swift") ?? "");
            if (executables.Count == 1)
            {
                commands.Add(Plain("run", "swift run"));
            }
            else
            {
                commands.AddRange(executables.Select(e => Plain("run " + e, "swift run " + quote(e))));
            }
            Add("Package.swift", "swift", commands);
        }
        if (names.Contains("Cargo.toml"))
        {
            Add("Cargo.toml", "cargo", [Plain("build", "cargo build"), Plain("check", "cargo check"), Plain("test", "cargo test"), Plain("run", "cargo run")]);
        }
        if (names.Contains("go.mod"))
        {
            List<ProjectCommand> commands = [Plain("build", "go build ./..."), Plain("test", "go test ./..."), Plain("vet", "go vet ./...")];
            if (names.Contains("main.go"))
            {
                commands.Add(Plain("run", "go run ."));
            }
            Add("go.mod", "go", commands);
        }
        static string Extension(string name) => Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        var projects = names.Where(n => Extension(n) is "csproj" or "fsproj" or "vbproj").Order(StringComparer.Ordinal).ToList();
        var solutions = names.Where(n => Extension(n) is "sln" or "slnx").Order(StringComparer.Ordinal).ToList();
        if (projects.Concat(solutions).FirstOrDefault() is { } dotnetSource)
        {
            List<ProjectCommand> commands = [Plain("build", "dotnet build"), Plain("test", "dotnet test")];
            if (projects.Count > 0)
            {
                commands.Add(Plain("run", "dotnet run"));
            }
            // With more than one, dotnet needs to be told which.
            if (projects.Count + solutions.Count > 1)
            {
                commands =
                [
                    .. solutions.Concat(projects).SelectMany(file => new[]
                    {
                        Plain("build " + file, "dotnet build " + quote(file)), Plain("test " + file, "dotnet test " + quote(file)),
                    }),
                    .. projects.Select(p => Plain("run " + p, "dotnet run --project " + quote(p))),
                ];
            }
            Add(dotnetSource, "dotnet", commands);
        }
        return found;
    }

    // package.json

    private static JsonDocumentOptions JsonOptions => new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>npm, pnpm, yarn or bun: as <c>packageManager</c> says, else by the lock file here or in a folder above, up to <paramref name="top"/>.</summary>
    internal static string PackageManager(string json, string folder, string top)
    {
        try
        {
            using var document = JsonDocument.Parse(json, JsonOptions);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("packageManager", out var declared) && declared.ValueKind == JsonValueKind.String
                && declared.GetString()!.Split('@')[0] is "npm" or "pnpm" or "yarn" or "bun")
            {
                return declared.GetString()!.Split('@')[0];
            }
        }
        catch (JsonException)
        {
        }
        var current = Paths.Standardize(folder);
        while (true)
        {
            bool Has(string name) => File.Exists(Path.Combine(current, name));
            if (Has("pnpm-lock.yaml"))
            {
                return "pnpm";
            }
            if (Has("yarn.lock"))
            {
                return "yarn";
            }
            if (Has("bun.lockb") || Has("bun.lock"))
            {
                return "bun";
            }
            if (Has("package-lock.json"))
            {
                return "npm";
            }
            if (Paths.Same(current, top) || !Paths.IsInside(current, top) || Paths.Parent(current) is not { } parent)
            {
                return "npm";
            }
            current = parent;
        }
    }

    /// <summary>The string members of the object <paramref name="key"/> at the top of a JSON text, in the order they are written.</summary>
    internal static IReadOnlyList<(string Name, string Value)> OrderedObject(string key, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, JsonOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(key, out var members) || members.ValueKind != JsonValueKind.Object)
            {
                return [];
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return members.EnumerateObject()
                .Where(m => m.Value.ValueKind == JsonValueKind.String && seen.Add(m.Name))
                .Select(m => (m.Name, m.Value.GetString()!))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Makefile and justfile

    [GeneratedRegex(@"^([A-Za-z0-9_][A-Za-z0-9_./+-]*(?:[ \t]+[A-Za-z0-9_][A-Za-z0-9_./+-]*)*)[ \t]*::?(?![=:])(.*)$")]
    private static partial Regex MakeRule();

    [GeneratedRegex(@"^@?([A-Za-z][A-Za-z0-9_-]*)((?:[ \t]+[^:]*)?)[ \t]*:(?!=)")]
    private static partial Regex JustRecipe();

    [GeneratedRegex(@"\.(?:executableTarget|executable)\s*\(\s*name:\s*""([^""]+)""")]
    private static partial Regex SwiftExecutable();

    private static string[] Lines(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

    /// <summary>
    /// The targets a Makefile names, in order, with the <c>## comment</c> on
    /// their line when there is one; special targets, patterns and variables left out.
    /// </summary>
    internal static IReadOnlyList<(string Name, string? Comment)> MakeTargets(string text)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string, string?)>();
        foreach (var line in Lines(text))
        {
            if (line.Length == 0 || line[0] is '\t' or ' ' or '#')
            {
                continue;
            }
            var match = MakeRule().Match(line);
            if (!match.Success)
            {
                continue;
            }
            var rest = match.Groups[2].Value;
            // `name: VAR = value` is a variable for a target, not a rule.
            if (rest.Contains('=', StringComparison.Ordinal) && !rest.Contains("##", StringComparison.Ordinal))
            {
                continue;
            }
            var hashes = rest.IndexOf("##", StringComparison.Ordinal);
            var comment = hashes >= 0 ? rest[(hashes + 2)..].Trim() : null;
            foreach (var name in match.Groups[1].Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!name.StartsWith('.') && seen.Add(name))
                {
                    result.Add((name, string.IsNullOrEmpty(comment) ? null : comment));
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The recipes of a justfile that can run without arguments, with the
    /// comment written above them; private ones (<c>_name</c>, <c>[private]</c>) left out.
    /// </summary>
    internal static IReadOnlyList<(string Name, string? Comment)> JustRecipes(string text)
    {
        string[] keywords = ["set", "alias", "export", "import", "mod"];
        var result = new List<(string, string?)>();
        string? comment = null;
        var isPrivate = false;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith('#'))
            {
                comment = line.TrimStart('#').Trim();
                continue;
            }
            if (line.StartsWith('['))
            {
                if (line.Contains("private", StringComparison.Ordinal))
                {
                    isPrivate = true;
                }
                continue;
            }
            var startsALine = line.Length > 0 && !char.IsWhiteSpace(line[0]);
            if (startsALine)
            {
                var match = JustRecipe().Match(line);
                var name = match.Groups[1].Value;
                // Every parameter needs a default, or the recipe asks for arguments.
                if (match.Success && !keywords.Contains(name) && !isPrivate
                    && match.Groups[2].Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).All(p => p.Contains('=', StringComparison.Ordinal) || p.StartsWith('*')))
                {
                    result.Add((name, string.IsNullOrEmpty(comment) ? null : comment));
                }
                comment = null;
                isPrivate = false;
            }
        }
        return result;
    }

    // Package.swift

    /// <summary>The executables a Package.swift declares, by name.</summary>
    internal static IReadOnlyList<string> SwiftExecutables(string text)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return SwiftExecutable().Matches(text).Select(m => m.Groups[1].Value).Where(seen.Add).ToList();
    }
}
