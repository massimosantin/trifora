using System.Globalization;
using System.Text;
using Renci.SshNet.Common;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// The scripts sent to a server that has no SFTP, only a shell. They are for
/// <c>sh</c>, as POSIX writes it, so that bash, dash, zsh and BusyBox all run
/// them; the server needs <c>ls</c>, <c>cat</c>, <c>mkdir</c>, <c>mv</c> and <c>rm</c>.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>ShellScript</c> in <c>SSHShell.swift</c>. The login
/// shell of the user (which may be fish or csh) only ever reads fixed
/// commands: the scripts, and every name in them, reach <c>sh</c> as what it
/// is given to read.
/// </remarks>
public static class ShellScript
{
    /// <summary>What the exec channel runs for a script: <c>sh</c> reading it from its input.</summary>
    public const string Command = "sh -s";

    internal const string ProbeAnswer = "TRIFORA-SHELL-OK";

    /// <summary>Whether there is an <c>sh</c> to talk to.</summary>
    internal const string ProbeCommand = "sh -c 'echo " + ProbeAnswer + "'";

    /// <summary>Written before what a script answers: whatever the files of the login shell print on starting comes before it and is left out.</summary>
    public const string Marker = "\u0001TRIFORA-DATA\u0001";

    private const string PrintMarker = @"printf '\001TRIFORA-DATA\001'";

    /// <summary><paramref name="text"/> between single quotes, as sh reads it whatever it holds.</summary>
    public static string Quote(string text) => "'" + text.Replace("'", @"'\''", StringComparison.Ordinal) + "'";

    private static string Words(IEnumerable<string> paths) => string.Join(' ', paths.Select(Quote));

    /// <summary>Every script: English messages, dates in UTC (read back as such, so they are right whatever the zone of the server), then the marker.</summary>
    internal static string Script(string body) => "LC_ALL=C; export LC_ALL; TZ=UTC0; export TZ\n" + PrintMarker + "\n" + body + "\n";

    public static string List(string path) => Script("exec ls -lan -- " + Quote(path));

    /// <summary>Folders that cannot be read make it end with 1; the rest is there.</summary>
    public static string Tree(string root) => Script("exec ls -lanR -- " + Quote(root));

    /// <summary>The file or folder itself, links followed.</summary>
    public static string Facts(string path) => Script("exec ls -lndL -- " + Quote(path));

    public static string Home { get; } = Script("pwd");

    public static string MakeDirectory(string path) => Script("exec mkdir -- " + Quote(path));

    public static string MakeFolders(IEnumerable<string> paths) => Script("exec mkdir -p -- " + Words(paths));

    /// <summary>Ends with 3, having done nothing, when the new name is taken: mv would put it inside a folder of that name.</summary>
    public static string Rename(string from, string to) =>
        Script($"if [ -e {Quote(to)} ] || [ -h {Quote(to)} ]; then exit 3; fi\nexec mv -- {Quote(from)} {Quote(to)}");

    public static string Remove(string path) => Script("exec rm -rf -- " + Quote(path));

    public static string RemoveFiles(IEnumerable<string> paths) => Script("exec rm -f -- " + Words(paths));

    /// <summary>Folders that still hold something stay, with no error.</summary>
    public static string RemoveFolders(IEnumerable<string> paths) => Script("rmdir -- " + Words(paths) + " 2>/dev/null\nexit 0");

    /// <summary>A file's bytes, after the marker and one letter: <c>x</c> when it can be run, <c>-</c> when not.</summary>
    public static string Download(string path) =>
        Script($"if [ -x {Quote(path)} ]; then printf x; else printf -; fi\nexec cat -- {Quote(path)}");

    /// <summary>
    /// What the exec channel runs for an upload: it reads three lines (the
    /// path, the permissions in octal, the date as <c>touch -t</c> takes it,
    /// in UTC) and then the bytes of the file, to the end.
    /// </summary>
    public const string UploadCommand = "sh -c '"
        + @"IFS= read -r p || exit 1; IFS= read -r m; IFS= read -r t; "
        + @"cat > ""$p"" || exit 1; chmod ""$m"" ""$p"" 2>/dev/null; TZ=UTC0 touch -t ""$t"" ""$p"" 2>/dev/null; exit 0"
        + "'";

    /// <summary>The lines an upload begins with; null for a path with a line break, which they cannot carry.</summary>
    public static string? UploadHeader(string path, int permissions, DateTime? modified)
    {
        if (path.Contains('\n', StringComparison.Ordinal) || path.Contains('\r', StringComparison.Ordinal))
        {
            return null;
        }
        var date = modified is { } when ? when.ToUniversalTime().ToString("yyyyMMddHHmm.ss", CultureInfo.InvariantCulture) : "";
        return path + "\n" + Convert.ToString(permissions & 0b111_111_111_111, 8) + "\n" + date + "\n";
    }

    /// <summary>What a script wrote after the marker; all of it when there is none.</summary>
    public static string Answer(string output)
    {
        var at = output.IndexOf(Marker, StringComparison.Ordinal);
        return at < 0 ? output : output[(at + Marker.Length)..];
    }

    /// <summary>Reads the bytes of a download as they come: what is before the marker is dropped, the letter after it kept apart.</summary>
    public sealed class DownloadReader
    {
        private static readonly byte[] MarkerBytes = Encoding.UTF8.GetBytes(Marker);
        private byte[] _pending = [];
        private bool _started;

        public bool FoundMarker { get; private set; }

        public bool Executable { get; private set; }

        /// <summary>The bytes of the file in <paramref name="chunk"/>.</summary>
        public ReadOnlySpan<byte> Take(ReadOnlySpan<byte> chunk)
        {
            if (_started)
            {
                return chunk;
            }
            _pending = [.. _pending, .. chunk];
            if (!FoundMarker)
            {
                var at = _pending.AsSpan().IndexOf(MarkerBytes);
                if (at < 0)
                {
                    // The marker may be split between two chunks.
                    if (_pending.Length >= MarkerBytes.Length)
                    {
                        _pending = _pending[^(MarkerBytes.Length - 1)..];
                    }
                    return [];
                }
                FoundMarker = true;
                _pending = _pending[(at + MarkerBytes.Length)..];
            }
            if (_pending.Length == 0)
            {
                return [];
            }
            Executable = _pending[0] == (byte)'x';
            _started = true;
            var rest = _pending[1..];
            _pending = [];
            return rest;
        }
    }
}

/// <summary>
/// The files of a server that has no SFTP, through its shell: what the
/// connection does when <see cref="Transport"/> is <see cref="SshTransport.Shell"/>.
/// </summary>
/// <remarks>Ported from the <c>SFTPConnection</c> extension of Bifora's <c>SSHShell.swift</c>, with exec channels of SSH.NET instead of ssh through a master connection.</remarks>
public sealed partial class SftpConnection
{
    private const int ProgressStep = 1 << 20;

    /// <summary>How a command on the server ended: its status (null when the server gave none), what it wrote (unless it went to a callback), its errors.</summary>
    internal sealed record ExecResult(int? Status, byte[] Output, string Errors);

    /// <summary>A piece of what a command writes, as it comes.</summary>
    internal delegate void BytesReceived(ReadOnlySpan<byte> chunk);

    /// <summary>
    /// Runs <paramref name="command"/> on the server through an exec channel:
    /// <paramref name="feed"/> writes its input (closed after it), what it writes
    /// goes to <paramref name="onData"/> as it comes, or into the result.
    /// </summary>
    internal ExecResult Exec(string command, Action<Stream>? feed, BytesReceived? onData, TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        var ssh = ShellClient();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token, cancel);
        SshCommandHandle? handle = null;
        try
        {
            handle = new SshCommandHandle(ssh.CreateCommand(command, Encoding.UTF8));
            var run = handle.Command;
            if (timeout is { } limit)
            {
                run.CommandTimeout = limit;
            }
            var running = run.ExecuteAsync(linked.Token);
            var errors = Task.Run(() =>
            {
                using var reader = new StreamReader(run.ExtendedOutputStream, Encoding.UTF8);
                return reader.ReadToEnd();
            });
            var feeding = Task.Run(() =>
            {
                try
                {
                    using var input = run.CreateInputStream();
                    feed?.Invoke(input);
                }
                catch (Exception e) when (e is SshException or ObjectDisposedException or IOException or InvalidOperationException)
                {
                    // The command stopped reading: how it ended says why.
                }
            }, CancellationToken.None);
            var kept = onData is null ? new MemoryStream() : null;
            var buffer = new byte[81920];
            int read;
            while ((read = run.OutputStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (kept is not null)
                {
                    kept.Write(buffer, 0, read);
                }
                else
                {
                    onData!(buffer.AsSpan(0, read));
                }
            }
            running.GetAwaiter().GetResult();
            feeding.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            return new ExecResult(run.ExitStatus, kept?.ToArray() ?? [], errors.Wait(TimeSpan.FromSeconds(30), CancellationToken.None) ? errors.Result : "");
        }
        catch (Exception e) when (e is not RemoteException)
        {
            throw Translate(e is AggregateException { InnerException: { } inner } ? inner : e, null);
        }
        finally
        {
            handle?.Dispose();
        }
    }

    /// <summary>A command of SSH.NET, closed once done with (its channel with it).</summary>
    private sealed class SshCommandHandle(Renci.SshNet.SshCommand command) : IDisposable
    {
        public Renci.SshNet.SshCommand Command { get; } = command;

        public void Dispose()
        {
            try
            {
                Command.Dispose();
            }
            catch (Exception e) when (e is SshException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }
    }

    /// <summary>Runs a script with sh on the server; what it wrote after the marker.</summary>
    private string RunShell(string script, Func<int, bool>? accepting = null)
    {
        var result = Exec(ShellScript.Command, input => input.Write(Encoding.UTF8.GetBytes(script)), null);
        if (_cancelled)
        {
            throw new RemoteException(RemoteException.Reason.Cancelled);
        }
        if (!(accepting ?? (s => s == 0))(result.Status ?? -1))
        {
            throw new RemoteException(RemoteException.Reason.Failed, Reason(result.Errors));
        }
        return ShellScript.Answer(Encoding.UTF8.GetString(result.Output));
    }

    /// <summary>The useful line of what the server wrote on failing.</summary>
    private string Reason(string errors) => DockerConnection.Reason(errors) is { Length: > 0 } line ? line : L("La connessione con %@ si è interrotta.", Server.Title);

    private List<RemoteEntry> ShellList(string path) =>
        [.. DockerListing.Parse(RunShell(ShellScript.List(path)), zone: TimeZoneInfo.Utc)];

    private string ShellHome()
    {
        var folder = RunShell(ShellScript.Home).Trim();
        return folder.StartsWith('/') ? folder : "/";
    }

    private IReadOnlyList<RemoteTreeEntry> ShellTree(string root) =>
        DockerListing.Tree(RunShell(ShellScript.Tree(root), s => s <= 1), root, zone: TimeZoneInfo.Utc);

    private void ShellPerform(IReadOnlyList<TransferStep> steps, Action<TransferStep, double> onProgress)
    {
        foreach (var step in steps.Where(s => s.Kind == TransferStep.StepKind.MakeLocalFolder))
        {
            Directory.CreateDirectory(step.Target);
        }
        var folders = steps.Where(s => s.Kind == TransferStep.StepKind.MakeRemoteFolder).Select(s => s.Target).ToList();
        foreach (var chunk in folders.Chunk(200))
        {
            RunShell(ShellScript.MakeFolders(chunk));
        }
        var (copies, before, total) = RemoteTransfer.Weights(steps);
        for (var i = 0; i < copies.Count; i++)
        {
            var step = copies[i];
            var start = before[i];
            var size = Math.Max(step.Size, 1);
            onProgress(step, start / total);
            void Report(long bytes) => onProgress(step, (start + Math.Min(bytes, size)) / total);
            if (step.Kind == TransferStep.StepKind.Download)
            {
                ShellDownloadFile(step.Source, step.Target, step.Modified, Report);
            }
            else
            {
                ShellUploadFile(step.Source, step.Target, Report);
            }
        }
    }

    /// <summary>Copies one file of the server here, with its date and, when it can be run, the executable bit.</summary>
    private void ShellDownloadFile(string remote, string local, DateTime? modified, Action<long> progress)
    {
        if (System.IO.Path.GetDirectoryName(local) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }
        var reader = new ShellScript.DownloadReader();
        long written = 0, reported = 0;
        ExecResult result;
        try
        {
            using var file = File.Create(local);
            result = Exec(ShellScript.Command, input => input.Write(Encoding.UTF8.GetBytes(ShellScript.Download(remote))), chunk =>
            {
                var bytes = reader.Take(chunk);
                if (bytes.Length == 0)
                {
                    return;
                }
                file.Write(bytes);
                written += bytes.Length;
                if (written - reported >= ProgressStep)
                {
                    reported = written;
                    progress(written);
                }
            });
        }
        catch
        {
            TryDelete(local);
            throw;
        }
        if (result.Status != 0 || !reader.FoundMarker)
        {
            TryDelete(local);
            throw new RemoteException(RemoteException.Reason.Failed, Reason(result.Errors));
        }
        if (modified is { } date)
        {
            File.SetLastWriteTime(local, date);
        }
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode plain = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            File.SetUnixFileMode(local, reader.Executable ? plain | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute : plain);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Copies one local file to the server, with its permissions and date.</summary>
    private void ShellUploadFile(string local, string remote, Action<long> progress)
    {
        var permissions = OperatingSystem.IsWindows() ? 0b110_100_100 : (int)File.GetUnixFileMode(local);
        if (ShellScript.UploadHeader(remote, permissions, File.GetLastWriteTimeUtc(local)) is not { } header)
        {
            throw new RemoteException(RemoteException.Reason.Failed, L("«%@» ha un a capo nel nome: senza SFTP non si può copiare.", RemoteTransfer.LastName(remote)));
        }
        FileStream file;
        try
        {
            file = File.OpenRead(local);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RemoteException(RemoteException.Reason.Failed, L("Impossibile leggere «%@».", local), e);
        }
        ExecResult result;
        using (file)
        {
            result = Exec(ShellScript.UploadCommand, input =>
            {
                input.Write(Encoding.UTF8.GetBytes(header));
                var buffer = new byte[ProgressStep];
                long sent = 0;
                int read;
                while ((read = file.Read(buffer)) > 0)
                {
                    if (_cancelled)
                    {
                        return;
                    }
                    input.Write(buffer, 0, read);
                    sent += read;
                    progress(sent);
                }
            }, null);
        }
        if (_cancelled)
        {
            throw new RemoteException(RemoteException.Reason.Cancelled);
        }
        if (result.Status != 0)
        {
            throw new RemoteException(RemoteException.Reason.Failed, Reason(result.Errors));
        }
    }

    private void ShellDownload(IReadOnlyList<string> paths, string directory, Action<string> onItem)
    {
        foreach (var path in paths)
        {
            var name = RemoteTransfer.LastName(path);
            onItem(name);
            var facts = DockerListing.Parse(RunShell(ShellScript.Facts(path)), zone: TimeZoneInfo.Utc);
            if (facts.Count == 0)
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("«%@» non c'è più.", name));
            }
            var entry = facts[0];
            var item = new RemoteTreeEntry(path, name, entry.IsDirectory, entry.Size, entry.Modified);
            var trees = new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal);
            if (entry.IsDirectory)
            {
                trees[path] = ShellTree(path);
            }
            ShellPerform(RemoteTransfer.DownloadSteps([item], trees, directory), (_, _) => { });
        }
    }

    private void ShellRemove(IReadOnlyList<(string Path, bool IsDirectory)> items, Action<string> onItem)
    {
        foreach (var (path, _) in items)
        {
            onItem(RemoteTransfer.LastName(path));
            RunShell(ShellScript.Remove(path));
        }
    }

    private void ShellRemoveSources(IReadOnlyList<TransferStep> steps)
    {
        var (files, folders) = RemoteTransfer.Removals(steps);
        foreach (var chunk in files.Chunk(200))
        {
            RunShell(ShellScript.RemoveFiles(chunk));
        }
        // Deepest first; one that still holds something skipped stays.
        if (folders.Count > 0)
        {
            RunShell(ShellScript.RemoveFolders(folders));
        }
    }

    private void ShellRename(IReadOnlyList<(string From, string To)> moves)
    {
        foreach (var (from, to) in moves)
        {
            var taken = false;
            RunShell(ShellScript.Rename(from, to), status =>
            {
                taken = status == 3;
                return status == 0 || taken;
            });
            if (taken)
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("«%@» esiste già.", RemoteTransfer.LastName(to)));
            }
        }
    }
}
