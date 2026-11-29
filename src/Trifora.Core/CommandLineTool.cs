using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>A file that is not Trifora's link (or shim) is already there under the name.</summary>
public sealed class CommandLineToolException : IOException
{
    public CommandLineToolException()
    {
    }

    public CommandLineToolException(string path) : base(L("C'è già un file che non è un collegamento: %@", path))
    {
        Path = path;
    }

    public CommandLineToolException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public string? Path { get; }
}

/// <summary>
/// The <c>trifora</c> command, in a folder of the PATH. On macOS and Linux a
/// symbolic link to the program, as Bifora makes; on Windows, where links
/// need Developer Mode, a <c>trifora.cmd</c> that starts the program with
/// <c>--cli</c> and the arguments.
/// </summary>
/// <remarks>Ported from Bifora's <c>CommandLineTool.swift</c>.</remarks>
public static class CommandLineTool
{
    public const string Name = "trifora";

    /// <summary>The second line of the Windows shim, by which Trifora knows its own.</summary>
    private const string ShimMarker = "rem Trifora's command: trifora --help";

    public static string FileName(bool windows) => windows ? Name + ".cmd" : Name;

    private static string[] Entries(string path, bool windows) =>
        [.. path.Split(windows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Length > 1 ? e.TrimEnd('/', '\\') : e).Where(e => e.Length > 0)];

    private static string Join(string folder, string name, bool windows) =>
        folder.TrimEnd('/', '\\') + (windows ? "\\" : "/") + name;

    /// <summary>
    /// The folders of <paramref name="path"/> (a PATH) where the command can
    /// go, the usual ones first: those in the home folder, then Homebrew's,
    /// then <c>/usr/local/bin</c> (on Windows the folder of the app aliases),
    /// then the other folders of the home.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string path, string home, Func<string, bool> isWritable, bool windows, string? localAppData = null)
    {
        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var entries = Entries(path, windows);
        string[] preferred = windows
            ? [Join(home, ".local\\bin", true), Join(home, "bin", true), .. localAppData is null ? Array.Empty<string>() : [Join(localAppData, "Microsoft\\WindowsApps", true)]]
            : [home + "/.local/bin", home + "/bin", "/opt/homebrew/bin", "/usr/local/bin"];
        var result = preferred.Where(p => entries.Contains(p, StringComparer.FromComparison(comparison)) && isWritable(p)).ToList();
        var inHome = home.TrimEnd('/', '\\') + (windows ? "\\" : "/");
        foreach (var entry in entries)
        {
            if (entry.StartsWith(inHome, comparison) && !result.Contains(entry, StringComparer.FromComparison(comparison)) && isWritable(entry))
            {
                result.Add(entry);
            }
        }
        return result;
    }

    /// <summary>Whether <paramref name="folder"/> is one of the folders of <paramref name="path"/>.</summary>
    public static bool InPath(string folder, string path, bool windows) =>
        Entries(path, windows).Contains(folder.TrimEnd('/', '\\'), windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>The first <c>trifora</c> of <paramref name="path"/>, and the program it leads to when it is Trifora's (null otherwise).</summary>
    public static (string Link, string? Target)? Installed(string path, bool windows)
    {
        foreach (var entry in Entries(path, windows))
        {
            var link = System.IO.Path.Join(entry, FileName(windows));
            var info = new FileInfo(link);
            if (info.LinkTarget is { } destination)
            {
                var absolute = System.IO.Path.IsPathRooted(destination) ? destination : System.IO.Path.Combine(entry, destination);
                return (link, Paths.Standardize(absolute));
            }
            if (!info.Exists)
            {
                continue;
            }
            if (!windows)
            {
                return (link, null);
            }
            try
            {
                return (link, ShimTarget(File.ReadAllText(link)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return (link, null);
            }
        }
        return null;
    }

    /// <summary>The text of <c>trifora.cmd</c>: the program, with <c>--cli</c> and the arguments; the exit code passed on.</summary>
    public static string Shim(string executable) =>
        $"@echo off\r\n{ShimMarker}\r\n\"{executable}\" {LaunchArguments.CommandMarker} %*\r\nexit /b %ERRORLEVEL%\r\n";

    /// <summary>The program a shim starts, when it is Trifora's.</summary>
    public static string? ShimTarget(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count < 3 || lines[1] != ShimMarker || !lines[2].StartsWith('"'))
        {
            return null;
        }
        var end = lines[2].IndexOf('"', 1);
        return end > 1 ? lines[2][1..end] : null;
    }

    /// <summary>
    /// Makes the command in <paramref name="folder"/> lead to
    /// <paramref name="executable"/>, in place of one of Trifora's that was
    /// there; a file of someone else's there is left alone. Returns its path.
    /// </summary>
    public static string Install(string executable, string folder, bool windows)
    {
        var link = System.IO.Path.Join(folder, FileName(windows));
        var info = new FileInfo(link);
        if (info.LinkTarget is not null)
        {
            info.Delete();
        }
        else if (info.Exists)
        {
            if (!windows || ShimTarget(File.ReadAllText(link)) is null)
            {
                throw new CommandLineToolException(link);
            }
        }
        if (windows)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(link, Shim(executable));
        }
        else
        {
            File.CreateSymbolicLink(link, executable);
        }
        return link;
    }
}
