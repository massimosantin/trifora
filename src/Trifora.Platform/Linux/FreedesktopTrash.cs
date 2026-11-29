using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Trifora.Core;

namespace Trifora.Platform.Linux;

/// <summary>
/// The trash of the Linux desktops (GNOME, KDE and the others), as the
/// FreeDesktop.org Trash specification describes it: the item moves to
/// <c>files/</c> and a <c>.trashinfo</c> in <c>info/</c> says where it came
/// from, so the desktop's file manager can put it back.
/// </summary>
[SupportedOSPlatform("linux")]
internal static partial class FreedesktopTrash
{
    public static void MoveToTrash(string path) => MoveToTrash(path, HomeTrash());

    /// <summary>The trash in the user's data folder.</summary>
    internal static string HomeTrash()
    {
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(data))
        {
            data = Path.Combine(Paths.Home, ".local", "share");
        }
        return Path.Combine(data, "Trash");
    }

    internal static void MoveToTrash(string path, string homeTrash)
    {
        var full = Paths.Standardize(path);
        var item = FileNode.Of(full) ?? throw new FileNotFoundException(null, full);
        Directory.CreateDirectory(homeTrash);

        string trash;
        string recordedPath;
        if (FileNode.Of(homeTrash) is { } home && home.Device == item.Device)
        {
            trash = homeTrash;
            recordedPath = full;
        }
        else
        {
            // Another disk: its own trash at its top, paths relative to the top.
            var top = TopDirectory(full, item.Device);
            trash = VolumeTrash(top) ?? throw new IOException("This disk has no trash.");
            recordedPath = Path.GetRelativePath(top, full);
        }

        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);

        var name = Path.GetFileName(full);
        var infoText = "[Trash Info]\nPath=" + Encode(recordedPath) +
            "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "\n";

        // The .trashinfo is made first, exclusively: it reserves the name.
        for (var attempt = 1; ; attempt++)
        {
            var candidate = attempt == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)}.{attempt}{Path.GetExtension(name)}";
            var infoFile = Path.Combine(info, candidate + ".trashinfo");
            try
            {
                using var stream = new FileStream(infoFile, FileMode.CreateNew, FileAccess.Write);
                stream.Write(Encoding.UTF8.GetBytes(infoText));
            }
            catch (IOException) when (File.Exists(infoFile) && attempt < 10_000)
            {
                continue;
            }
            var target = Path.Combine(files, candidate);
            if (FileNode.Of(target) is not null)
            {
                File.Delete(infoFile);
                continue;
            }
            try
            {
                if (item.Kind == NodeKind.Directory)
                {
                    Directory.Move(full, target);
                }
                else
                {
                    File.Move(full, target);
                }
            }
            catch
            {
                File.Delete(infoFile);
                throw;
            }
            return;
        }
    }

    /// <summary>The topmost folder above <paramref name="path"/> still on the same disk: its mount point.</summary>
    private static string TopDirectory(string path, long device)
    {
        var top = path;
        for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
        {
            if (FileNode.Of(parent) is not { } node || node.Device != device)
            {
                break;
            }
            top = parent;
        }
        return top;
    }

    /// <summary><c>$top/.Trash/$uid</c> when the administrator made one, else <c>$top/.Trash-$uid</c>.</summary>
    private static string? VolumeTrash(string top)
    {
        var uid = getuid().ToString(CultureInfo.InvariantCulture);
        var shared = Path.Combine(top, ".Trash");
        if (FileNode.Of(shared) is { Kind: NodeKind.Directory } node && (node.Mode & 0x200) != 0) // sticky, not a link
        {
            var mine = Path.Combine(shared, uid);
            try
            {
                Directory.CreateDirectory(mine);
                return mine;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Fall back to the per-user trash below.
            }
        }
        var own = Path.Combine(top, ".Trash-" + uid);
        try
        {
            Directory.CreateDirectory(own);
            return own;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Percent-encodes a path as the specification asks, keeping the slashes.</summary>
    internal static string Encode(string path)
    {
        var result = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(path))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '~')
            {
                result.Append(c);
            }
            else
            {
                result.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return result.ToString();
    }

    [LibraryImport("libc")]
    private static partial uint getuid();
}
