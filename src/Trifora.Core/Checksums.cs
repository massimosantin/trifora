using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Trifora.Core;

/// <summary>The checksums Trifora computes.</summary>
/// <remarks>Ported from Bifora's <c>Checksums.swift</c>, as the rest of this file.</remarks>
public enum ChecksumAlgorithm { Md5, Sha1, Sha256, Sha512 }

public static class ChecksumAlgorithms
{
    public static IReadOnlyList<ChecksumAlgorithm> All { get; } = Enum.GetValues<ChecksumAlgorithm>();

    public static string Name(this ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => "MD5",
        ChecksumAlgorithm.Sha1 => "SHA-1",
        ChecksumAlgorithm.Sha256 => "SHA-256",
        _ => "SHA-512",
    };

    /// <summary>The extension of a file of checksums of this kind: md5, sha1, sha256, sha512.</summary>
    public static string FileExtension(this ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => "md5",
        ChecksumAlgorithm.Sha1 => "sha1",
        ChecksumAlgorithm.Sha256 => "sha256",
        _ => "sha512",
    };

    /// <summary>How many hexadecimal digits the checksum has.</summary>
    public static int Length(this ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => 32,
        ChecksumAlgorithm.Sha1 => 40,
        ChecksumAlgorithm.Sha256 => 64,
        _ => 128,
    };

    /// <summary>The algorithm of a checksum, from its length.</summary>
    public static ChecksumAlgorithm? Of(string hash) =>
        All.Where(a => a.Length() == hash.Length).Select(a => (ChecksumAlgorithm?)a).FirstOrDefault();

    /// <summary>The algorithm whose file extension is <paramref name="label"/>; null for none.</summary>
    public static ChecksumAlgorithm? FromExtension(string label) =>
        All.Where(a => a.FileExtension() == label).Select(a => (ChecksumAlgorithm?)a).FirstOrDefault();

    internal static HashAlgorithmName HashName(this ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => HashAlgorithmName.MD5,
        ChecksumAlgorithm.Sha1 => HashAlgorithmName.SHA1,
        ChecksumAlgorithm.Sha256 => HashAlgorithmName.SHA256,
        _ => HashAlgorithmName.SHA512,
    };
}

/// <summary>Checksums of a file: all algorithms in one reading.</summary>
public static class Checksum
{
    /// <summary>
    /// The checksums of <paramref name="path"/>, in lowercase hexadecimal.
    /// <paramref name="progress"/> gets the bytes read so far;
    /// <paramref name="shouldStop"/> is asked between pieces and stops with
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public static IReadOnlyDictionary<ChecksumAlgorithm, string> Compute(
        string path, Action<long>? progress = null, Func<bool>? shouldStop = null)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 0, FileOptions.SequentialScan);
        // MD5 and SHA-1 are not for security here: they name files, as md5sum does.
#pragma warning disable CA5350, CA5351
        var hashes = ChecksumAlgorithms.All.ToDictionary(a => a, a => IncrementalHash.CreateHash(a.HashName()));
#pragma warning restore CA5350, CA5351
        try
        {
            var buffer = new byte[1 << 20];
            long read = 0;
            int count;
            while ((count = ReadPiece(stream, buffer)) > 0)
            {
                if (shouldStop?.Invoke() == true)
                {
                    throw new OperationCanceledException();
                }
                foreach (var hash in hashes.Values)
                {
                    hash.AppendData(buffer, 0, count);
                }
                read += count;
                progress?.Invoke(read);
            }
            return hashes.ToDictionary(p => p.Key, p => Convert.ToHexStringLower(p.Value.GetHashAndReset()));
        }
        finally
        {
            foreach (var hash in hashes.Values)
            {
                hash.Dispose();
            }
        }
    }

    // A whole piece unless the file ends, as FileHandle.read(upToCount:) gives it.
    private static int ReadPiece(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }
            total += read;
        }
        return total;
    }

    /// <summary>The same checksum, written with any capitals and spaces.</summary>
    public static bool Matches(string a, string b)
    {
        static string Clean(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
        var left = Clean(a);
        return left.Length > 0 && left == Clean(b);
    }
}

/// <summary>Files listing checksums, as <c>shasum</c> and <c>md5sum</c> write them.</summary>
public static class ChecksumFile
{
    public sealed record Line(string Hash, string Name, ChecksumAlgorithm? Algorithm);

    /// <summary>True for a name that is usually a file of checksums.</summary>
    public static bool IsChecksumFile(string name)
    {
        var lower = name.ToLowerInvariant();
        var dot = lower.LastIndexOf('.');
        var extension = dot > 0 ? lower[(dot + 1)..] : "";
        return ChecksumAlgorithms.FromExtension(extension) is not null
            || lower.Contains("sums", StringComparison.Ordinal) || lower.StartsWith("checksum", StringComparison.Ordinal);
    }

    /// <summary>
    /// The lines of such a file: <c>&lt;hash&gt;  &lt;name&gt;</c> (with <c>*</c>
    /// before the name for binary mode) or <c>SHA256 (&lt;name&gt;) = &lt;hash&gt;</c>.
    /// Other lines are left out.
    /// </summary>
    public static IReadOnlyList<Line> Parse(string text)
    {
        var result = new List<Line>();
        foreach (var raw in SplitLines(text))
        {
            var line = raw.Trim(' ', '\t');
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            // BSD: ALGO (name) = hash
            var open = line.IndexOf('(', StringComparison.Ordinal);
            var close = line.LastIndexOf(") = ", StringComparison.Ordinal);
            if (open >= 0 && close >= 0)
            {
                if (close < open)
                {
                    continue;
                }
                var label = line[..open].Trim(' ', '\t').ToLowerInvariant().Replace("-", "", StringComparison.Ordinal);
                var name = line[(open + 1)..close];
                var bsdHash = line[(close + 4)..].Trim(' ', '\t').ToLowerInvariant();
                if (!IsHex(bsdHash))
                {
                    continue;
                }
                result.Add(new Line(bsdHash, name, ChecksumAlgorithms.FromExtension(label) ?? ChecksumAlgorithms.Of(bsdHash)));
                continue;
            }
            // GNU: hash  name, or hash *name
            var space = line.IndexOfAny([' ', '\t']);
            if (space < 0)
            {
                continue;
            }
            var hash = line[..space].ToLowerInvariant();
            var rest = line[space..].TrimStart(' ', '\t');
            if (rest.StartsWith('*'))
            {
                rest = rest[1..];
            }
            if (!IsHex(hash) || rest.Length == 0)
            {
                continue;
            }
            result.Add(new Line(hash, rest, ChecksumAlgorithms.Of(hash)));
        }
        return result;
    }

    private static bool IsHex(string text) =>
        text.Length > 0 && ChecksumAlgorithms.Of(text) is not null && text.All(char.IsAsciiHexDigit);

    /// <summary>The text of a file of checksums, as <c>shasum</c> writes it.</summary>
    public static string Text(IEnumerable<(string Name, string Hash)> entries) =>
        string.Concat(entries.Select(e => $"{e.Hash}  {e.Name}\n"));

    // Lines ended by \n, \r\n or \r; a text that ends with a newline has no empty last line.
    private static List<string> SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', '\r').ToList();
        if (lines.Count > 1 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return lines;
    }
}

/// <summary>Small changes developers make to files.</summary>
public static class FileUtilities
{
    /// <summary>
    /// The permissions with the executable bits added where the reading
    /// ones are (<c>rw-r--r--</c> becomes <c>rwxr-xr-x</c>), or all taken away.
    /// </summary>
    public static int ExecutableMode(int mode, bool executable)
    {
        if (!executable)
        {
            return mode & ~0b001_001_001;
        }
        var result = mode;
        foreach (var (read, execute) in new[] { (0b100_000_000, 0b001_000_000), (0b000_100_000, 0b000_001_000), (0b000_000_100, 0b000_000_001) })
        {
            if ((mode & read) != 0)
            {
                result |= execute;
            }
        }
        return result;
    }

    public static bool IsExecutable(int mode) => (mode & 0b001_000_000) != 0;

    /// <summary>
    /// Makes the files executable, or not executable when all of them
    /// already are. Returns whether they became executable.
    /// </summary>
    /// <remarks>Windows has no executable bit: files run by their extension.</remarks>
    [UnsupportedOSPlatform("windows")]
    public static bool ToggleExecutable(IReadOnlyList<string> paths)
    {
        var modes = paths.Select(p => (int)File.GetUnixFileMode(p)).ToList();
        var makeExecutable = !modes.All(IsExecutable);
        for (var i = 0; i < paths.Count; i++)
        {
            File.SetUnixFileMode(paths[i], (UnixFileMode)ExecutableMode(modes[i], makeExecutable));
        }
        return makeExecutable;
    }

    /// <summary>
    /// The path of <paramref name="target"/> seen from <paramref name="directory"/>,
    /// for a relative link: <c>../lib/a.txt</c>. On another drive (Windows)
    /// there is none, and the full path is given.
    /// </summary>
    public static string RelativePath(string target, string directory)
    {
        var to = Paths.Standardize(target);
        var from = Paths.Standardize(directory);
        if (!string.Equals(Path.GetPathRoot(to), Path.GetPathRoot(from), Paths.Comparison))
        {
            return to;
        }
        var toParts = to.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var fromParts = from.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var common = 0;
        while (common < toParts.Length && common < fromParts.Length
            && string.Equals(toParts[common], fromParts[common], Paths.Comparison))
        {
            common++;
        }
        var parts = Enumerable.Repeat("..", fromParts.Length - common).Concat(toParts[common..]).ToList();
        return parts.Count == 0 ? "." : string.Join(Path.DirectorySeparatorChar, parts);
    }
}
