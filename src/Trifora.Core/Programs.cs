namespace Trifora.Core;

/// <summary>The three systems Trifora runs on, for what differs between them: editors, terminals.</summary>
public enum HostSystem { MacOS, Windows, Linux }

public static class Hosts
{
    /// <summary>The system Trifora is running on.</summary>
    public static HostSystem Current { get; } =
        OperatingSystem.IsWindows() ? HostSystem.Windows : OperatingSystem.IsMacOS() ? HostSystem.MacOS : HostSystem.Linux;
}

/// <summary>A program to start, with its arguments, without waiting for it.</summary>
/// <param name="NewConsole">Started through the system's shell, in a console window of its own (Windows).</param>
public sealed record ProgramStart(string Program, IReadOnlyList<string> Arguments, string? WorkingDirectory = null, bool NewConsole = false)
{
    public bool Equals(ProgramStart? other) =>
        other is not null && Program == other.Program && Arguments.SequenceEqual(other.Arguments)
        && WorkingDirectory == other.WorkingDirectory && NewConsole == other.NewConsole;

    public override int GetHashCode() => HashCode.Combine(Program, Arguments.Count, WorkingDirectory, NewConsole);

    public override string ToString() => Program + " " + string.Join(' ', Arguments.Select(ShellQuote.Posix));
}

/// <summary>
/// Finds programs: on the PATH, at the places installers put them
/// (<c>%LOCALAPPDATA%\Programs</c>, <c>/opt</c>, flatpak's exports), and
/// applications in the folders of macOS. Everything it looks at is given to
/// it, so that the tests can describe a computer of each system.
/// </summary>
public sealed class ProgramLocator(
    HostSystem system,
    string? searchPath,
    Func<string, string?> environment,
    Func<string, bool> fileExists,
    Func<string, bool> directoryExists,
    Func<string, IEnumerable<string>> subdirectories,
    string home)
{
    public HostSystem System { get; } = system;
    public string Home { get; } = home;

    /// <summary>The locator of this computer.</summary>
    public static ProgramLocator ForThisComputer() => new(
        Hosts.Current, Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable, File.Exists, Directory.Exists,
        folder =>
        {
            try
            {
                return Directory.EnumerateDirectories(folder).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return [];
            }
        },
        Paths.Home);

    private char Separator => System == HostSystem.Windows ? '\\' : '/';

    private string Combine(string folder, string name) =>
        folder.EndsWith(Separator) || folder.EndsWith('/') ? folder + name : folder + Separator + name;

    public bool FileExists(string path) => fileExists(path);

    /// <summary>A program on the PATH, by name; on Windows only programs (.exe), not scripts, which mangle their arguments.</summary>
    public string? OnPath(string name)
    {
        var separator = System == HostSystem.Windows ? ';' : ':';
        foreach (var folder in (searchPath ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Combine(folder.Trim('"'), name);
            if (System == HostSystem.Windows)
            {
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    candidate += ".exe";
                }
            }
            if (fileExists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>
    /// The first existing file a pattern names: <c>%VARIABLE%</c> and a leading
    /// <c>~</c> are expanded, and a component with <c>*</c> stands for the
    /// folders it matches, the last in order first (the newest version).
    /// </summary>
    public string? Expand(string pattern)
    {
        var text = pattern;
        if (text.StartsWith('~'))
        {
            text = Home + text[1..];
        }
        while (text.IndexOf('%', StringComparison.Ordinal) is var start and >= 0 && text.IndexOf('%', start + 1) is var end and > 0)
        {
            var value = environment(text[(start + 1)..end]);
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }
            text = text[..start] + value + text[(end + 1)..];
        }
        var parts = text.Split(['/', '\\']);
        return Walk(parts[0].Length == 0 ? Separator.ToString() : parts[0], parts, 1);
    }

    private string? Walk(string folder, string[] parts, int index)
    {
        if (index == parts.Length)
        {
            return fileExists(folder) ? folder : null;
        }
        var part = parts[index];
        if (part.Length == 0)
        {
            return Walk(folder, parts, index + 1);
        }
        if (!part.Contains('*', StringComparison.Ordinal))
        {
            return Walk(Combine(folder, part), parts, index + 1);
        }
        var star = part.IndexOf('*', StringComparison.Ordinal);
        var (prefix, suffix) = (part[..star], part[(star + 1)..]);
        var matches = subdirectories(folder)
            .Select(d => d.TrimEnd('/', '\\'))
            .Select(d => d[(d.LastIndexOfAny(['/', '\\']) + 1)..])
            .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && n.Length >= part.Length - 1)
            .OrderDescending(StringComparer.OrdinalIgnoreCase);
        foreach (var name in matches)
        {
            if (Walk(Combine(folder, name), parts, index + 1) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    /// <summary>An application of macOS by the name of its bundle, in the folders the Finder lists.</summary>
    public string? MacApplication(string bundle)
    {
        foreach (var folder in new[] { "/Applications", Combine(Home, "Applications"), "/System/Applications", "/Applications/Utilities", "/System/Applications/Utilities", "/Applications/Setapp" })
        {
            var candidate = Combine(folder, bundle);
            if (directoryExists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}
