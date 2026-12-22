using System.Collections.Concurrent;
using System.Globalization;

namespace Trifora.Core;

/// <summary>
/// The commands a repository would have git run. A repository that came in a
/// zip or on a stick brings its <c>.git/config</c>, and <c>safe.directory</c>
/// does not stop it: its files are the user's. <see cref="Run"/> asks here
/// before every command, so that nothing that uses git can forget to.
/// </summary>
/// <remarks>Ported from Bifora's <c>GitTrust.swift</c>.</remarks>
public static partial class Git
{
    /// <summary>The settings the user accepted, one a line, by the real path of the repository.</summary>
    private static readonly ConcurrentDictionary<string, string> Trusted = new(StringComparer.Ordinal);

    /// <summary>The last reading of each repository.</summary>
    private static readonly ConcurrentDictionary<string, TrustInspection> Inspected = new(StringComparer.Ordinal);

    /// <summary>The user accepted <paramref name="settings"/> (<see cref="GitException.Settings"/>, a line each) for the repository at <paramref name="root"/>; others ask again.</summary>
    public static void Trust(string root, string settings) => Trusted[TransferPlan.RealPath(root)] = settings;

    private static void RequireTrust(string directory)
    {
        var root = Locate(directory)?.Root ?? directory;
        var risky = RiskyConfiguration(root);
        // A folder inside may itself be a bare repository, which git prefers.
        if (!Paths.Same(root, directory))
        {
            risky = [.. risky, .. RiskyConfiguration(directory).Where(setting => !risky.Contains(setting))];
        }
        if (risky.Count > 0
            && !(Trusted.TryGetValue(TransferPlan.RealPath(root), out var accepted) && accepted == string.Join('\n', risky)))
        {
            throw new GitException(root, risky);
        }
    }

    /// <summary>
    /// The settings of the repository's own configuration, and of its
    /// submodules', that make git run a command, as <c>key=value</c> (with the
    /// folder first for a submodule); empty when there are none, and outside a
    /// repository. Read again only when a file they come from changed.
    /// </summary>
    internal static IReadOnlyList<string> RiskyConfiguration(string root)
    {
        if (Inspected.TryGetValue(root, out var known) && known.IsCurrent)
        {
            return known.Risky;
        }
        var inspection = new TrustInspection();
        inspection.Visit(root, "");
        if (inspection.IsComplete)
        {
            Inspected[root] = inspection;
        }
        else
        {
            Inspected.TryRemove(root, out _);
        }
        return inspection.Risky;
    }

    /// <summary>
    /// Whether a setting names a command that git would run for something
    /// Trifora does. Hooks are not here: they run for what the user does, as
    /// in a terminal.
    /// </summary>
    internal static bool RunsCommand(string key, string value)
    {
        var parts = key.ToLowerInvariant().Split('.');
        if (parts.Length < 2 || value.Length == 0)
        {
            return false;
        }
        var name = parts[^1];
        var named = parts.Length >= 3;
        return parts[0] switch
        {
            // A boolean asks for the daemon of git itself; anything else is a command.
            "core" when name == "fsmonitor" => value.ToLowerInvariant() is not ("true" or "false" or "yes" or "no" or "on" or "off")
                && !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
            // Not only for a fetch: in a partial clone, reading the state fetches what is missing.
            "core" => name is "sshcommand" or "gitproxy" or "askpass" or "alternaterefscommand",
            "filter" => named && name is "clean" or "smudge" or "process",
            "diff" => named ? name is "textconv" or "command" : name == "external",
            "merge" => named && name == "driver",
            // The history runs it, with log.showSignature.
            "gpg" => name is "program" or "defaultkeycommand",
            "credential" => name == "helper",
            "remote" => named && name is "uploadpack" or "receivepack" or "vcs",
            // They let the address of a remote be a command (ext::).
            "protocol" => key.ToLowerInvariant() is "protocol.allow" or "protocol.ext.allow" && !value.Equals("never", StringComparison.OrdinalIgnoreCase),
            "submodule" => named && name == "update" && value.StartsWith('!'),
            "sequence" => name == "editor",
            _ => false,
        };
    }

    /// <summary>One reading of the configuration of a repository and of its submodules.</summary>
    private sealed class TrustInspection
    {
        /// <summary>The files the answer depends on, as they were before reading them.</summary>
        private readonly Dictionary<string, FileStamp?> _stamps = new(StringComparer.Ordinal);
        private readonly HashSet<(string, string?)> _seen = [];

        public List<string> Risky { get; } = [];

        /// <summary>False when the answer also depends on files that are not in the stamps.</summary>
        public bool IsComplete { get; private set; } = true;

        public bool IsCurrent => _stamps.All(stamp => FileStamp.Of(stamp.Key) == stamp.Value);

        public void Visit(string directory, string name)
        {
            Stamp(System.IO.Path.Join(directory, ".git"));
            // Nothing here reads more than the configuration and the index.
            ToolResult Ask(params string[] arguments) => Launch(["-c", "core.fsmonitor=false", .. arguments], directory, lazyFetch: false);
            string? PathOf(string option)
            {
                const string absolute = "--path-format=absolute";
                var result = Ask("rev-parse", absolute, option);
                if (result.Status != 0)
                {
                    return null;
                }
                var path = result.Text.TrimEnd('\n');
                if (path.StartsWith(absolute + "\n", StringComparison.Ordinal))
                {
                    // A git before 2.31 repeats the option, and the path may not be absolute.
                    IsComplete = false;
                    path = path[(absolute.Length + 1)..];
                }
                return path;
            }
            // Not a repository, or one that git refuses: it has nothing to run.
            if (PathOf("--git-dir") is not { } own || PathOf("--git-common-dir") is not { } common)
            {
                IsComplete = false;
                return;
            }
            var top = PathOf("--show-toplevel");
            if (!_seen.Add((own, top)))
            {
                return;
            }
            foreach (var file in (string[])[own + "/index", own + "/commondir", own + "/config.worktree", common + "/config"])
            {
                Stamp(file);
            }

            var list = Ask("config", "--list", "--show-scope", "-z");
            if (list.Status != 0)
            {
                throw Failure(list);
            }
            // Records ended by NUL, in pairs: the scope, then "key\nvalue".
            var fields = list.Text.Split('\0');
            for (var index = 0; index + 1 < fields.Length; index += 2)
            {
                // What the user set in ~/.gitconfig (git-lfs, for one) is theirs.
                if (fields[index] is not ("local" or "worktree"))
                {
                    continue;
                }
                var entry = fields[index + 1].Split('\n', 2);
                var value = entry.Length > 1 ? entry[1] : "";
                if (entry[0].StartsWith("include", StringComparison.Ordinal))
                {
                    IsComplete = false;
                }
                if (RunsCommand(entry[0], value))
                {
                    Risky.Add((name.Length == 0 ? "" : name + ": ") + entry[0] + "=" + value);
                }
            }

            // A bare repository has no submodules.
            if (top is null)
            {
                return;
            }
            // From the index, as git does: `git submodule` stops at one that is not in .gitmodules.
            var listed = Ask("ls-files", "--stage", "-z");
            if (listed.Status != 0)
            {
                throw Failure(listed);
            }
            foreach (var record in listed.Text.Split('\0').Where(r => r.StartsWith("160000 ", StringComparison.Ordinal)))
            {
                var path = record[(record.IndexOf('\t', StringComparison.Ordinal) + 1)..];
                if (path.Contains('\uFFFD', StringComparison.Ordinal))
                {
                    // Git would enter it and .NET cannot name it: not checked, so not used.
                    throw new GitException(GitErrorKind.Failed, "submodule '" + path + "': the name is not valid UTF-8");
                }
                var folder = FullPath(top, path);
                var marker = System.IO.Path.Join(folder, ".git");
                Stamp(marker);
                // Without .git it is not checked out, and git does not enter it.
                if (System.IO.Path.Exists(marker))
                {
                    Visit(folder, name.Length == 0 ? path : name + "/" + path);
                }
            }
        }

        private void Stamp(string path)
        {
            if (!_stamps.ContainsKey(path))
            {
                _stamps[path] = FileStamp.Of(path);
            }
        }
    }

    /// <summary>What changes in a file when it is written or replaced.</summary>
    private readonly record struct FileStamp(long Inode, long Size, DateTime? Modified, DateTime? Changed)
    {
        public static FileStamp? Of(string path)
        {
            if (!OperatingSystem.IsWindows())
            {
                var status = UnixNative.LStat(path);
                if (status is { IsSymlink: true })
                {
                    status = UnixNative.LStat(TransferPlan.RealPath(path));
                }
                return status is { } s ? new FileStamp(s.Inode, s.Size, s.Modified, s.Changed) : null;
            }
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (info.LinkTarget is not null)
            {
                path = TransferPlan.RealPath(path);
                info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            }
            return info.Exists ? new FileStamp(0, info is FileInfo file ? file.Length : 0, info.LastWriteTimeUtc, info.CreationTimeUtc) : null;
        }
    }
}
