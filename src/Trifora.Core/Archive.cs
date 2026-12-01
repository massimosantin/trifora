using System.Formats.Tar;
using System.IO.Compression;
using ZipFile = ICSharpCode.SharpZipLib.Zip.ZipFile;
using ICSharpCode.SharpZipLib.Zip;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.LZMA;
using SharpCompress.Compressors.Xz;
using SharpCompress.Compressors.ZStandard;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>One member of an archive.</summary>
/// <param name="Path">Path inside the archive, with '/', without leading "./" or trailing "/".</param>
public sealed record ArchiveEntry(string Path, bool IsDirectory, bool IsSymlink, long Size, DateTime? Modified)
{
    public string Name => Path.Contains('/', StringComparison.Ordinal) ? Path[(Path.LastIndexOf('/') + 1)..] : Path;

    internal string Parent => Path.Contains('/', StringComparison.Ordinal) ? Path[..Path.LastIndexOf('/')] : "";
}

/// <summary>A place inside an archive: the archive file and a directory in it ("" at the top).</summary>
public sealed record ArchiveLocation(string Archive, string InnerPath)
{
    /// <summary>The path a panel shows for it: the archive's path followed by the path inside.</summary>
    public string VirtualPath => InnerPath.Length == 0
        ? Archive
        : System.IO.Path.Combine(Archive, InnerPath.Replace('/', System.IO.Path.DirectorySeparatorChar));
}

/// <summary>Why an archive operation failed.</summary>
/// <remarks>Ported from Bifora's <c>ArchiveError</c>.</remarks>
public sealed class ArchiveException : IOException
{
    public enum Reason { Unreadable, NotFound, Failed, Cancelled, ReadOnly, UnsupportedFormat, NeedsPassphrase, CannotEncrypt }

    public ArchiveException(Reason reason, string detail = "", Exception? inner = null)
        : base(Describe(reason, detail), inner)
    {
        Kind = reason;
        Detail = detail;
    }

    public ArchiveException() : this(Reason.Failed)
    {
    }

    public ArchiveException(string message) : base(message)
    {
        Detail = message;
    }

    public ArchiveException(string message, Exception innerException) : base(message, innerException)
    {
        Detail = message;
    }

    public Reason Kind { get; }
    public string Detail { get; } = "";

    private static string Describe(Reason reason, string detail) => reason switch
    {
        Reason.Unreadable => L("Non è possibile leggere l'archivio.") + (detail.Length > 0 ? "\n" + detail : ""),
        Reason.NotFound => L("«%@» non esiste nell'archivio.", detail),
        Reason.Failed => detail.Length == 0 ? L("L'operazione sull'archivio non è riuscita.") : detail,
        Reason.Cancelled => L("Operazione annullata."),
        Reason.ReadOnly => L("Questo archivio si può solo leggere. Trifora cambia il contenuto degli archivi .zip, .tar, .tar.gz, .tar.bz2, .tar.lz e .tar.zst, ma non rinomina né crea cartelle al loro interno, e non cambia un archivio contenuto in un altro o preso da un server. Per farlo estrailo, modificalo e comprimilo di nuovo."),
        Reason.UnsupportedFormat => L("«%@»: formato non supportato. Usa .zip, .tar, .tar.gz, .tgz, .tar.bz2, .tar.lz o .tar.zst.", detail),
        Reason.NeedsPassphrase => L("L'archivio è protetto da password."),
        _ => L("«%@»: solo gli archivi .zip si possono proteggere con una password.", detail),
    };
}

/// <summary>The contents of an archive, arranged as a tree.</summary>
public sealed class ArchiveListing
{
    private readonly Dictionary<string, List<ArchiveEntry>> _byParent;
    private readonly HashSet<string> _directories;

    /// <summary>Directories that the archive mentions only through the files in them are added, so that every entry has a parent.</summary>
    public ArchiveListing(IEnumerable<ArchiveEntry> listed)
    {
        var byPath = new Dictionary<string, ArchiveEntry>(StringComparer.Ordinal);
        var order = new List<string>();
        void Insert(ArchiveEntry entry)
        {
            if (!byPath.ContainsKey(entry.Path))
            {
                order.Add(entry.Path);
            }
            byPath[entry.Path] = entry;
        }
        foreach (var entry in listed)
        {
            Insert(entry);
            for (var parent = entry.Parent; parent.Length > 0 && !byPath.ContainsKey(parent);
                 parent = parent.Contains('/', StringComparison.Ordinal) ? parent[..parent.LastIndexOf('/')] : "")
            {
                Insert(new ArchiveEntry(parent, true, false, 0, null));
            }
        }
        Entries = order.Select(p => byPath[p]).ToList();
        _byParent = Entries.GroupBy(e => e.Parent, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        _directories = Entries.Where(e => e.IsDirectory).Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlyList<ArchiveEntry> Entries { get; }

    public bool ContainsDirectory(string path) => path.Length == 0 || _directories.Contains(path);

    /// <summary>The entries directly inside a directory ("" for the top).</summary>
    public IReadOnlyList<ArchiveEntry> Children(string directory) => _byParent.TryGetValue(directory, out var list) ? list : [];

    /// <summary>Total size of the files below a directory.</summary>
    public long TreeSize(string directory)
    {
        var prefix = directory.Length == 0 ? "" : directory + "/";
        return Entries.Where(e => e.Path.StartsWith(prefix, StringComparison.Ordinal)).Sum(e => e.Size);
    }
}

/// <summary>
/// Reading and writing archives. Bifora hands them to the system's <c>tar</c>
/// (libarchive); the three systems do not share one, so Trifora reads them
/// itself: zip (also protected, ZipCrypto or AES) with SharpZipLib; tar with
/// any compression, 7z and rar with SharpCompress.
/// </summary>
/// <remarks>Ported from Bifora's <c>Archive.swift</c>.</remarks>
public static class Archive
{
    internal enum Format { Zip, Tar, SevenZip, Rar }

    /// <summary>Extensions entered like folders with Return.</summary>
    private static readonly string[] BrowsableSuffixes =
    [
        ".zip", ".jar", ".tar", ".tar.gz", ".tgz", ".tar.bz2", ".tbz", ".tbz2", ".tar.xz", ".txz",
        ".tar.zst", ".tzst", ".tar.lz", ".tlz", ".7z", ".rar",
    ];

    /// <summary>Extensions <see cref="ArchiveJob.Create"/> can write.</summary>
    private static readonly string[] WritableSuffixes = [".zip", ".tar", ".tar.gz", ".tgz", ".tar.bz2", ".tbz", ".tar.lz", ".tlz", ".tar.zst", ".tzst"];

    private static bool HasSuffix(string name, IEnumerable<string> suffixes)
    {
        var lower = name.ToLowerInvariant();
        return suffixes.Any(s => lower.EndsWith(s, StringComparison.Ordinal) && lower.Length > s.Length);
    }

    public static bool IsArchiveName(string name) => HasSuffix(name, BrowsableSuffixes);

    public static bool CanCreate(string name) => HasSuffix(name, WritableSuffixes);

    /// <summary>Only a zip can be protected with a password.</summary>
    public static bool CanEncrypt(string name) => HasSuffix(name, [".zip"]);

    /// <summary>The name without the archive extension: <c>a.tar.gz</c> → <c>a</c>.</summary>
    public static string BaseName(string name)
    {
        var lower = name.ToLowerInvariant();
        var suffix = BrowsableSuffixes.Where(s => lower.EndsWith(s, StringComparison.Ordinal)).MaxBy(s => s.Length);
        return suffix is not null ? name[..^suffix.Length] : Path.GetFileNameWithoutExtension(name);
    }

    /// <summary>
    /// Whether <paramref name="path"/> points at or into a file, which can then
    /// only be an archive: <c>/a/b.zip/docs</c> → (<c>/a/b.zip</c>, <c>docs</c>).
    /// Null for real folders and for paths that do not exist at all.
    /// </summary>
    public static ArchiveLocation? Locate(string path)
    {
        var probe = Paths.Standardize(path);
        var inner = new List<string>();
        while (true)
        {
            if (File.Exists(probe))
            {
                inner.Reverse();
                return new ArchiveLocation(probe, string.Join('/', inner));
            }
            if (Directory.Exists(probe))
            {
                return null;
            }
            var parent = Path.GetDirectoryName(probe);
            if (parent is null)
            {
                return null;
            }
            inner.Add(Path.GetFileName(probe));
            probe = parent;
        }
    }

    internal static Format? FormatOf(string archive)
    {
        var lower = Path.GetFileName(archive).ToLowerInvariant();
        if (lower.EndsWith(".7z", StringComparison.Ordinal))
        {
            return Format.SevenZip;
        }
        if (lower.EndsWith(".rar", StringComparison.Ordinal))
        {
            return Format.Rar;
        }
        if (lower.EndsWith(".zip", StringComparison.Ordinal) || lower.EndsWith(".jar", StringComparison.Ordinal))
        {
            return Format.Zip;
        }
        if (HasSuffix(lower, BrowsableSuffixes))
        {
            return Format.Tar;
        }
        // Any other name (Open as Archive on a .docx, an .epub, a .pak): by its first bytes.
        try
        {
            using var stream = File.OpenRead(archive);
            Span<byte> head = stackalloc byte[263];
            var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (read >= 4 && head[0] == 'P' && head[1] == 'K' && head[2] == 3 && head[3] == 4)
            {
                return Format.Zip;
            }
            if (read >= 6 && head[0] == '7' && head[1] == 'z' && head[2] == 0xBC && head[3] == 0xAF)
            {
                return Format.SevenZip;
            }
            if (read >= 4 && head[0] == 'R' && head[1] == 'a' && head[2] == 'r' && head[3] == '!')
            {
                return Format.Rar;
            }
            // A tar says "ustar" at byte 257 of its first header.
            if (read >= 262 && head[257..262].SequenceEqual("ustar"u8))
            {
                return Format.Tar;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>Whether a file is an archive Trifora can enter, by its name or, failing that, by its content.</summary>
    public static bool CanBrowse(string path) => File.Exists(path) && FormatOf(path) is not null;

    // Listing

    private sealed record CacheKey(string Path, DateTime Modified, long Size);

    private static readonly Dictionary<CacheKey, ArchiveListing> Cache = [];
    private static readonly Lock CacheGate = new();

    /// <summary>
    /// The contents of an archive. Listings are remembered until the file
    /// changes, so walking around inside an archive reads it only once.
    /// </summary>
    /// <param name="passphrase">Needed only by a 7z whose names are encrypted too.</param>
    public static ArchiveListing List(string archive, string? passphrase = null)
    {
        var info = new FileInfo(archive);
        if (!info.Exists)
        {
            throw new ArchiveException(ArchiveException.Reason.Unreadable, L("«%@» non esiste.", info.Name));
        }
        var key = new CacheKey(info.FullName, info.LastWriteTimeUtc, info.Length);
        lock (CacheGate)
        {
            if (Cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }
        var listing = new ArchiveListing(Read(archive, passphrase));
        lock (CacheGate)
        {
            if (Cache.Count >= 8)
            {
                Cache.Clear();
            }
            Cache[key] = listing;
        }
        return listing;
    }

    /// <summary>Forgets the listing of an archive just written again, whatever its date and size.</summary>
    public static void Forget(string archive)
    {
        var full = Path.GetFullPath(archive);
        lock (CacheGate)
        {
            foreach (var key in Cache.Keys.Where(k => string.Equals(k.Path, full, StringComparison.Ordinal)).ToList())
            {
                Cache.Remove(key);
            }
        }
    }

    private static List<ArchiveEntry> Read(string archive, string? passphrase)
    {
        var format = FormatOf(archive) ?? throw new ArchiveException(ArchiveException.Reason.Unreadable);
        try
        {
            return format switch
            {
                Format.Zip => ReadZip(archive),
                Format.Tar => ReadTar(archive),
                _ => ReadRandomAccess(archive, passphrase),
            };
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or SharpCompress.Common.CryptographicException)
        {
            throw new ArchiveException(ArchiveException.Reason.NeedsPassphrase, "", e);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or ZipException
            or SharpCompressException or NotSupportedException or ArgumentException or IndexOutOfRangeException or EndOfStreamException)
        {
            throw new ArchiveException(ArchiveException.Reason.Unreadable, e.Message, e);
        }
    }

    private static List<ArchiveEntry> ReadZip(string archive)
    {
        using var zip = new ZipFile(archive);
        var entries = new List<ArchiveEntry>();
        foreach (ZipEntry entry in zip)
        {
            if (Normalise(entry.Name) is not { } path)
            {
                continue;
            }
            // A link is a file whose Unix mode, high in the external attributes, says so.
            var isLink = entry.HostSystem == (int)HostSystemID.Unix && ((entry.ExternalFileAttributes >> 16) & 0xF000) == 0xA000;
            entries.Add(new ArchiveEntry(path, entry.IsDirectory, isLink, entry.IsDirectory ? 0 : entry.Size, entry.DateTime));
        }
        return entries;
    }

    private static List<ArchiveEntry> ReadTar(string archive)
    {
        using var stream = TarStreams.OpenRead(archive);
        using var reader = new TarReader(stream);
        var entries = new List<ArchiveEntry>();
        while (reader.GetNextEntry(copyData: false) is { } entry)
        {
            if (TarStreams.IsMetadata(entry) || Normalise(entry.Name) is not { } path)
            {
                continue;
            }
            var isDirectory = entry.EntryType == TarEntryType.Directory;
            entries.Add(new ArchiveEntry(path, isDirectory, entry.EntryType == TarEntryType.SymbolicLink,
                isDirectory ? 0 : entry.Length, entry.ModificationTime.LocalDateTime));
        }
        return entries;
    }

    private static List<ArchiveEntry> ReadRandomAccess(string archive, string? passphrase)
    {
        using var opened = ArchiveFactory.Open(new FileInfo(archive), new ReaderOptions { Password = passphrase });
        var entries = new List<ArchiveEntry>();
        foreach (var entry in opened.Entries)
        {
            if (entry.Key is null || Normalise(entry.Key) is not { } path)
            {
                continue;
            }
            entries.Add(new ArchiveEntry(path, entry.IsDirectory, entry.LinkTarget is not null, entry.IsDirectory ? 0 : entry.Size, entry.LastModifiedTime));
        }
        return entries;
    }

    /// <summary>The rows of a panel showing a folder of an archive; each row's path is the archive's followed by the path inside it.</summary>
    public static IReadOnlyList<FileItem> Items(ArchiveLocation location, bool showHidden, string? passphrase = null)
    {
        var listing = List(location.Archive, passphrase);
        if (!listing.ContainsDirectory(location.InnerPath))
        {
            throw new ArchiveException(ArchiveException.Reason.NotFound, location.InnerPath);
        }
        return listing.Children(location.InnerPath)
            .Where(e => showHidden || !e.Name.StartsWith('.'))
            .Select(e => new FileItem
            {
                Path = new ArchiveLocation(location.Archive, e.Path).VirtualPath,
                Name = e.Name,
                IsDirectory = e.IsDirectory,
                IsSymlink = e.IsSymlink,
                IsHidden = e.Name.StartsWith('.'),
                Size = e.Size,
                Modified = e.Modified,
                InArchive = true,
            })
            .ToList();
    }

    /// <summary>
    /// A member path as stored → the path used here; null for members that
    /// would escape the archive (<c>..</c>) or name nothing.
    /// </summary>
    public static string? Normalise(string raw)
    {
        var parts = raw.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToList();
        return parts.Count == 0 || parts.Contains("..") ? null : string.Join('/', parts);
    }
}

/// <summary>
/// A long archive operation: extracting members or creating an archive.
/// <see cref="Run"/> blocks, so call it off the UI thread; <see cref="Cancel"/>
/// may come from any thread.
/// </summary>
public sealed class ArchiveJob : IArchiveTask
{
    private readonly Action<ArchiveJob> _body;
    private volatile bool _cancelled;

    private ArchiveJob(Action<ArchiveJob> body) => _body = body;

    /// <summary>Called on the thread running the job with each member processed.</summary>
    public Action<string>? OnItem { get; set; }

    public bool IsCancelled => _cancelled;

    public void Cancel() => _cancelled = true;

    public void Run()
    {
        if (_cancelled)
        {
            throw new ArchiveException(ArchiveException.Reason.Cancelled);
        }
        _body(this);
    }

    private void CheckCancelled()
    {
        if (_cancelled)
        {
            throw new ArchiveException(ArchiveException.Reason.Cancelled);
        }
    }

    // Extracting

    /// <summary>
    /// Extracts the given members (folders with everything below them), or
    /// the whole archive when <paramref name="paths"/> is null, keeping their
    /// paths. A protected archive needs <paramref name="passphrase"/>: without
    /// it, or with a wrong one, the job fails with <see cref="ArchiveException.Reason.NeedsPassphrase"/>.
    /// </summary>
    public static ArchiveJob Extract(string archive, IReadOnlyList<string>? paths, string directory, string? passphrase = null) =>
        new(job => job.RunExtract(archive, paths, directory, passphrase));

    private void RunExtract(string archive, IReadOnlyList<string>? paths, string directory, string? passphrase)
    {
        var wanted = paths?.Select(p => Archive.Normalise(p) ?? p).ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        bool Wanted(string path)
        {
            if (wanted is null)
            {
                return true;
            }
            foreach (var w in wanted)
            {
                if (path == w || path.StartsWith(w + "/", StringComparison.Ordinal))
                {
                    found.Add(w);
                    return true;
                }
            }
            return false;
        }
        var format = Archive.FormatOf(archive) ?? throw new ArchiveException(ArchiveException.Reason.Unreadable);
        try
        {
            switch (format)
            {
                case Archive.Format.Zip:
                    ExtractZip(archive, directory, passphrase, Wanted);
                    break;
                case Archive.Format.Tar:
                    ExtractTar(archive, directory, Wanted);
                    break;
                default:
                    ExtractRandomAccess(archive, directory, passphrase, Wanted);
                    break;
            }
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception e) when (IsPassphraseProblem(e))
        {
            throw new ArchiveException(ArchiveException.Reason.NeedsPassphrase, "", e);
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or SharpCompressException or NotSupportedException or EndOfStreamException)
        {
            throw new ArchiveException(ArchiveException.Reason.Failed, e.Message, e);
        }
        if (wanted is not null && wanted.FirstOrDefault(w => !found.Contains(w)) is { } missing)
        {
            throw new ArchiveException(ArchiveException.Reason.NotFound, missing);
        }
    }

    private static bool IsPassphraseProblem(Exception e) =>
        e is System.Security.Cryptography.CryptographicException or SharpCompress.Common.CryptographicException
        || (e is ZipException && e.Message.Contains("password", StringComparison.OrdinalIgnoreCase));

    /// <summary>Where a member goes, refusing any name that would leave <paramref name="directory"/>.</summary>
    private static string Target(string directory, string path)
    {
        var target = Path.GetFullPath(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!Paths.IsInside(target, directory))
        {
            throw new ArchiveException(ArchiveException.Reason.Failed, L("«%@» non esiste nell'archivio.", path));
        }
        return target;
    }

    private void Write(Stream source, string target, DateTime? modified)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    CheckCancelled();
                    output.Write(buffer, 0, read);
                }
            }
            if (modified is { } date)
            {
                File.SetLastWriteTime(target, date);
            }
        }
        catch
        {
            // Never leave half a file, nor one full of zeros after a wrong password.
            try
            {
                File.Delete(target);
            }
            catch (IOException)
            {
            }
            throw;
        }
    }

    private void ExtractZip(string archive, string directory, string? passphrase, Func<string, bool> wanted)
    {
        using var zip = new ZipFile(archive) { Password = passphrase };
        foreach (ZipEntry entry in zip)
        {
            CheckCancelled();
            if (Archive.Normalise(entry.Name) is not { } path || !wanted(path))
            {
                continue;
            }
            var target = Target(directory, path);
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                if (entry.IsCrypted && passphrase is null)
                {
                    throw new ArchiveException(ArchiveException.Reason.NeedsPassphrase);
                }
                using var input = zip.GetInputStream(entry);
                Write(input, target, entry.DateTime);
            }
            OnItem?.Invoke(path);
        }
    }

    private void ExtractTar(string archive, string directory, Func<string, bool> wanted)
    {
        using var stream = TarStreams.OpenRead(archive);
        using var reader = new TarReader(stream);
        var links = new List<(string Target, string Link)>();
        while (reader.GetNextEntry(copyData: false) is { } entry)
        {
            CheckCancelled();
            if (TarStreams.IsMetadata(entry) || Normalise(entry.Name) is not { } path || !wanted(path))
            {
                continue;
            }
            var target = Target(directory, path);
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(target);
                    break;
                case TarEntryType.SymbolicLink:
                    links.Add((target, entry.LinkName));
                    break;
                case TarEntryType.HardLink:
                    // Made as a copy of the file it names, once that is out.
                    if (Normalise(entry.LinkName) is { } original)
                    {
                        links.Add((target, "\0hard:" + Target(directory, original)));
                    }
                    break;
                default:
                    if (entry.DataStream is { } data)
                    {
                        Write(data, target, entry.ModificationTime.LocalDateTime);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.WriteAllBytes(target, []);
                    }
                    break;
            }
            OnItem?.Invoke(path);
        }
        MakeLinks(links);
    }

    private static string? Normalise(string raw) => Archive.Normalise(raw);

    private void ExtractRandomAccess(string archive, string directory, string? passphrase, Func<string, bool> wanted)
    {
        using var opened = ArchiveFactory.Open(new FileInfo(archive), new ReaderOptions { Password = passphrase });
        var links = new List<(string Target, string Link)>();
        foreach (var entry in opened.Entries)
        {
            CheckCancelled();
            if (entry.Key is null || Archive.Normalise(entry.Key) is not { } path || !wanted(path))
            {
                continue;
            }
            var target = Target(directory, path);
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
            }
            else if (entry.LinkTarget is { } link)
            {
                links.Add((target, link));
            }
            else
            {
                if (entry.IsEncrypted && passphrase is null)
                {
                    throw new ArchiveException(ArchiveException.Reason.NeedsPassphrase);
                }
                using var input = entry.OpenEntryStream();
                Write(input, target, entry.LastModifiedTime);
            }
            OnItem?.Invoke(path);
        }
        MakeLinks(links);
    }

    /// <summary>Links last, once what they point at is there; where the system refuses them they are skipped.</summary>
    private static void MakeLinks(List<(string Target, string Link)> links)
    {
        foreach (var (target, link) in links)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (link.StartsWith("\\0hard:", StringComparison.Ordinal))
                {
                    File.Copy(link["\\0hard:".Length..], target, overwrite: true);
                }
                else
                {
                    File.CreateSymbolicLink(target, link);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Windows without Developer Mode cannot make links.
            }
        }
    }

    // Creating

    /// <summary>
    /// Creates <paramref name="archive"/> with the items <paramref name="names"/>
    /// of the folder <paramref name="baseDirectory"/>. The format follows the
    /// extension (see <see cref="Archive.CanCreate"/>). With
    /// <paramref name="passphrase"/> (a zip only) the files are encrypted with
    /// AES-256. The archive is written under a temporary name and appears only
    /// when complete.
    /// </summary>
    public static ArchiveJob Create(string archive, string baseDirectory, IReadOnlyList<string> names, string? passphrase = null)
    {
        var name = Path.GetFileName(archive);
        if (passphrase is not null && !Archive.CanEncrypt(name))
        {
            throw new ArchiveException(ArchiveException.Reason.CannotEncrypt, name);
        }
        if (!Archive.CanCreate(name))
        {
            throw new ArchiveException(ArchiveException.Reason.UnsupportedFormat, name);
        }
        return new ArchiveJob(job => job.RunCreate(archive, baseDirectory, names, passphrase));
    }

    /// <summary>Every file and folder to store, with its path in the archive; the Finder's .DS_Store files are left out, as Bifora does.</summary>
    private static IEnumerable<(string Source, string Path, bool IsDirectory)> Members(string baseDirectory, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (name == ".DS_Store")
            {
                continue;
            }
            var source = Path.Combine(baseDirectory, name);
            if (Directory.Exists(source) && new DirectoryInfo(source).LinkTarget is null)
            {
                yield return (source, name, true);
                foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos("*", new EnumerationOptions
                {
                    RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true,
                }))
                {
                    if (entry.Name == ".DS_Store")
                    {
                        continue;
                    }
                    var relative = Path.GetRelativePath(baseDirectory, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (entry is DirectoryInfo directory)
                    {
                        if (directory.LinkTarget is null)
                        {
                            yield return (entry.FullName, relative, true);
                        }
                    }
                    else if (File.Exists(entry.FullName))
                    {
                        yield return (entry.FullName, relative, false);
                    }
                }
            }
            else if (File.Exists(source))
            {
                yield return (source, name, false);
            }
            else
            {
                throw new ArchiveException(ArchiveException.Reason.Failed, L("«%@» non esiste.", name));
            }
        }
    }

    private void RunCreate(string archive, string baseDirectory, IReadOnlyList<string> names, string? passphrase)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Paths.Standardize(archive))!, $".{Path.GetFileName(archive)}.{Guid.NewGuid():N}.part");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                if (Archive.CanEncrypt(Path.GetFileName(archive)))
                {
                    CreateZip(output, baseDirectory, names, passphrase);
                }
                else
                {
                    CreateTar(output, Path.GetFileName(archive), baseDirectory, names);
                }
            }
            CheckCancelled();
            File.Move(temporary, archive, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
            throw;
        }
    }

    private void CreateZip(Stream output, string baseDirectory, IReadOnlyList<string> names, string? passphrase)
    {
        using var zip = new ZipOutputStream(output) { IsStreamOwner = false };
        zip.SetLevel(6);
        if (passphrase is not null)
        {
            zip.Password = passphrase;
        }
        var buffer = new byte[81920];
        foreach (var (source, path, isDirectory) in Members(baseDirectory, names))
        {
            CheckCancelled();
            var entry = new ZipEntry(isDirectory ? path + "/" : path)
            {
                DateTime = isDirectory ? Directory.GetLastWriteTime(source) : File.GetLastWriteTime(source),
                IsUnicodeText = true,
            };
            if (!OperatingSystem.IsWindows())
            {
                // The Unix permissions, as zip and Info-ZIP keep them.
                entry.HostSystem = (int)HostSystemID.Unix;
                var mode = (int)File.GetUnixFileMode(source) | (isDirectory ? 0x4000 : 0x8000);
                entry.ExternalFileAttributes = mode << 16;
            }
            if (passphrase is not null && !isDirectory)
            {
                entry.AESKeySize = 256;
            }
            if (!isDirectory)
            {
                entry.Size = new FileInfo(source).Length;
            }
            zip.PutNextEntry(entry);
            if (!isDirectory)
            {
                using var input = File.OpenRead(source);
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    CheckCancelled();
                    zip.Write(buffer, 0, read);
                }
            }
            zip.CloseEntry();
            OnItem?.Invoke(path);
        }
        zip.Finish();
    }

    private void CreateTar(Stream output, string name, string baseDirectory, IReadOnlyList<string> names)
    {
        using var compressed = TarStreams.OpenWrite(output, name);
        using var writer = new TarWriter(compressed, TarEntryFormat.Pax, leaveOpen: true);
        foreach (var (source, path, isDirectory) in Members(baseDirectory, names))
        {
            CheckCancelled();
            if (isDirectory)
            {
                var entry = new PaxTarEntry(TarEntryType.Directory, path + "/") { ModificationTime = Directory.GetLastWriteTime(source) };
                if (!OperatingSystem.IsWindows())
                {
                    entry.Mode = File.GetUnixFileMode(source);
                }
                writer.WriteEntry(entry);
            }
            else
            {
                using var input = File.OpenRead(source);
                var entry = new PaxTarEntry(TarEntryType.RegularFile, path)
                {
                    ModificationTime = File.GetLastWriteTime(source),
                    DataStream = input,
                };
                if (!OperatingSystem.IsWindows())
                {
                    entry.Mode = File.GetUnixFileMode(source);
                }
                writer.WriteEntry(entry);
            }
            OnItem?.Invoke(path);
        }
    }
}

/// <summary>
/// The compression around a tar: .NET reads and writes tar itself (PAX, GNU
/// and ustar, as macOS's and Linux's tar write them); bzip2, xz, lzip and
/// zstd come from SharpCompress, gzip from .NET.
/// </summary>
internal static class TarStreams
{
    /// <summary>The decompressed tar of <paramref name="archive"/>, recognised by its first bytes.</summary>
    public static Stream OpenRead(string archive)
    {
        var file = File.OpenRead(archive);
        Span<byte> head = stackalloc byte[6];
        var read = file.Read(head);
        file.Position = 0;
        if (read >= 2 && head[0] == 0x1F && head[1] == 0x8B)
        {
            return new GZipStream(file, CompressionMode.Decompress);
        }
        if (read >= 3 && head[0] == 'B' && head[1] == 'Z' && head[2] == 'h')
        {
            return new BZip2Stream(file, SharpCompress.Compressors.CompressionMode.Decompress, decompressConcatenated: true);
        }
        if (read >= 6 && head[0] == 0xFD && head[1] == '7' && head[2] == 'z' && head[3] == 'X' && head[4] == 'Z' && head[5] == 0)
        {
            return new XZStream(file);
        }
        if (read >= 4 && head[0] == 'L' && head[1] == 'Z' && head[2] == 'I' && head[3] == 'P')
        {
            return new LZipStream(file, SharpCompress.Compressors.CompressionMode.Decompress);
        }
        if (read >= 4 && head[0] == 0x28 && head[1] == 0xB5 && head[2] == 0x2F && head[3] == 0xFD)
        {
            return new DecompressionStream(file, 0, true, false);
        }
        return file;
    }

    /// <summary>A stream that compresses into <paramref name="output"/> as the name says; the caller disposes it before closing the output.</summary>
    public static Stream OpenWrite(Stream output, string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.EndsWith(".gz", StringComparison.Ordinal) || lower.EndsWith(".tgz", StringComparison.Ordinal))
        {
            return new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true);
        }
        if (lower.EndsWith(".bz2", StringComparison.Ordinal) || lower.EndsWith(".tbz", StringComparison.Ordinal))
        {
            return new BZip2Stream(new NonClosing(output), SharpCompress.Compressors.CompressionMode.Compress, false);
        }
        if (lower.EndsWith(".lz", StringComparison.Ordinal) || lower.EndsWith(".tlz", StringComparison.Ordinal))
        {
            return new LZipStream(new NonClosing(output), SharpCompress.Compressors.CompressionMode.Compress);
        }
        if (lower.EndsWith(".zst", StringComparison.Ordinal) || lower.EndsWith(".tzst", StringComparison.Ordinal))
        {
            return new CompressionStream(output, 3, 0, leaveOpen: true);
        }
        return new NonClosing(output);
    }

    /// <summary>PAX and GNU headers that only describe the next entry.</summary>
    public static bool IsMetadata(TarEntry entry) => entry.EntryType is TarEntryType.ExtendedAttributes or TarEntryType.GlobalExtendedAttributes
        or TarEntryType.LongLink or TarEntryType.LongPath;

    /// <summary>Lets a compressor be disposed (which finishes it) without closing the file under it.</summary>
    private sealed class NonClosing(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        protected override void Dispose(bool disposing)
        {
            inner.Flush();
            base.Dispose(disposing);
        }
    }
}
