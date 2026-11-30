using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.Linux;

/// <summary>
/// The icons of the Linux desktops: the type of a file from its name (or its
/// first bytes, when the name says nothing), and that type's icon in the icon
/// theme the desktop uses, as the Files app shows them. The usual folders
/// (desktop, documents, downloads…) have their own.
/// </summary>
internal sealed class FreedesktopIcons : IFileIcons
{
    private readonly Lazy<MimeDatabase> _mime;
    private readonly Lazy<IconThemes> _themes;
    private readonly Dictionary<string, string> _folders;
    private readonly Func<string, int, SystemIcon?>? _drawSvg;

    /// <param name="mime">The types of files.</param>
    /// <param name="themes">The icon themes, read the first time an icon is wanted.</param>
    /// <param name="home">The home folder.</param>
    /// <param name="userDirs">The folders of <c>user-dirs.dirs</c>, by their key (DESKTOP, DOCUMENTS…).</param>
    /// <param name="drawSvg">Draws an SVG file at a size in pixels; null when the system cannot.</param>
    public FreedesktopIcons(Func<MimeDatabase> mime, Func<IconThemes> themes, string home, IReadOnlyDictionary<string, string> userDirs, Func<string, int, SystemIcon?>? drawSvg)
    {
        _mime = new(mime);
        _themes = new(themes);
        _drawSvg = drawSvg;
        _folders = new(StringComparer.Ordinal) { [Trim(home)] = "user-home" };
        foreach (var (key, path) in userDirs)
        {
            var icon = key switch
            {
                "DESKTOP" => "user-desktop",
                "DOCUMENTS" => "folder-documents",
                "DOWNLOAD" => "folder-download",
                "MUSIC" => "folder-music",
                "PICTURES" => "folder-pictures",
                "PUBLICSHARE" => "folder-publicshare",
                "TEMPLATES" => "folder-templates",
                "VIDEOS" => "folder-videos",
                _ => null,
            };
            // A folder set to the home folder itself (as some systems do for the desktop) keeps the home's icon.
            if (icon is not null)
            {
                _folders.TryAdd(Trim(path), icon);
            }
        }
    }

    [SupportedOSPlatform("linux")]
    public static FreedesktopIcons ForThisDesktop()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataDirs = DataDirs(home);
        var drawSvg = Pixbuf.IsAvailable ? Pixbuf.Draw : (Func<string, int, SystemIcon?>?)null;
        return new FreedesktopIcons(
            () => MimeDatabase.Load(dataDirs),
            () => new IconThemes(ThemeName(home), [Path.Combine(home, ".icons"), .. dataDirs.Select(d => Path.Combine(d, "icons"))], drawSvg is not null),
            home, UserDirs.Read(home), drawSvg);
    }

    public string Key(IconSubject subject)
    {
        if (subject.IsDirectory)
        {
            return "d:" + FolderIcon(subject);
        }
        if (_mime.Value.TypeOf(subject.Name) is { } mime)
        {
            return "m:" + mime;
        }
        // Only its contents can say: each such file asks on its own.
        return subject.OnDisk ? "?" + subject.Path : "m:" + MimeDatabase.Unknown;
    }

    public SystemIcon? Load(IconSubject subject, int pixels)
    {
        IEnumerable<string> icons;
        if (subject.IsDirectory)
        {
            icons = FolderIcon(subject) is var folder && folder != "folder" ? [folder, "folder"] : ["folder"];
        }
        else
        {
            var mime = _mime.Value.TypeOf(subject.Name) ?? (subject.OnDisk ? MimeDatabase.Sniff(subject.Path) : MimeDatabase.Unknown);
            icons = _mime.Value.IconNames(mime).Concat(mime == MimeDatabase.Unknown ? [] : _mime.Value.IconNames(MimeDatabase.Unknown));
        }
        // 16 points at twice the pixels is the 16@2x folder; 24 pixels is the 24 folder.
        var (size, scale) = pixels % 16 == 0 ? (16, Math.Max(1, pixels / 16)) : (pixels, 1);
        if (_themes.Value.Find(icons, size, scale) is not { } file)
        {
            return null;
        }
        if (file.EndsWith(".svg", StringComparison.Ordinal))
        {
            return _drawSvg?.Invoke(file, pixels);
        }
        return new SystemIcon(file, File: file);
    }

    private string FolderIcon(IconSubject subject) =>
        subject.OnDisk && _folders.TryGetValue(Trim(subject.Path), out var icon) ? icon : "folder";

    private static string Trim(string path) => path.Length > 1 ? path.TrimEnd('/') : path;

    /// <summary>The data folders of the desktop, the user's first: <c>$XDG_DATA_HOME</c>, then <c>$XDG_DATA_DIRS</c>.</summary>
    internal static List<string> DataDirs(string home)
    {
        var dirs = new List<string>();
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        dirs.Add(string.IsNullOrEmpty(dataHome) ? Path.Combine(home, ".local", "share") : dataHome);
        var dataDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        dirs.AddRange((string.IsNullOrEmpty(dataDirs) ? "/usr/local/share:/usr/share" : dataDirs).Split(':', StringSplitOptions.RemoveEmptyEntries));
        // An AppImage or a Flatpak may set the variable without the system's folder.
        dirs.Add("/usr/share");
        return dirs.Select(d => d.TrimEnd('/')).Where(d => d.Length > 0).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The icon theme the desktop uses: KDE's setting, else GNOME's, else GTK's, else Adwaita.</summary>
    private static string ThemeName(string home)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(home, ".config");
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase))
        {
            return Setting(Path.Combine(config, "kdeglobals"), "Icons", "Theme") ?? "breeze";
        }
        if (Gsettings("org.gnome.desktop.interface", "icon-theme") is { } gnome)
        {
            return gnome;
        }
        return Setting(Path.Combine(config, "gtk-4.0", "settings.ini"), "Settings", "gtk-icon-theme-name")
            ?? Setting(Path.Combine(config, "gtk-3.0", "settings.ini"), "Settings", "gtk-icon-theme-name")
            ?? "Adwaita";
    }

    private static string? Gsettings(string schema, string key)
    {
        if (Launcher.Find("gsettings") is not { } gsettings)
        {
            return null;
        }
        try
        {
            var info = new ProcessStartInfo(gsettings) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            info.ArgumentList.Add("get");
            info.ArgumentList.Add(schema);
            info.ArgumentList.Add(key);
            using var process = Process.Start(info);
            if (process is null)
            {
                return null;
            }
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(3000) || process.ExitCode != 0)
            {
                return null;
            }
            var value = output.Trim().Trim('\'');
            return value.Length > 0 ? value : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static string? Setting(string file, string section, string key)
    {
        if (!File.Exists(file))
        {
            return null;
        }
        var inSection = false;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inSection = line == "[" + section + "]";
            }
            else if (inSection && line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                var value = line[(key.Length + 1)..].Trim();
                return value.Length > 0 ? value : null;
            }
        }
        return null;
    }
}

/// <summary>
/// SVG icons drawn by the desktop's own image library, gdk-pixbuf, when it is
/// there: themes such as Breeze have no PNG files. It is called, not shipped.
/// </summary>
internal static partial class Pixbuf
{
    private const string Library = "libgdk_pixbuf-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string GLib = "libglib-2.0.so.0";

    public static bool IsAvailable { get; } = OperatingSystem.IsLinux()
        && NativeLibrary.TryLoad(Library, out _) && NativeLibrary.TryLoad(GObject, out _) && NativeLibrary.TryLoad(GLib, out _);

    public static SystemIcon? Draw(string file, int pixels)
    {
        var pixbuf = gdk_pixbuf_new_from_file_at_size(file, pixels, pixels, out var error);
        if (pixbuf == IntPtr.Zero)
        {
            if (error != IntPtr.Zero)
            {
                g_error_free(error);
            }
            return null;
        }
        try
        {
            var width = gdk_pixbuf_get_width(pixbuf);
            var height = gdk_pixbuf_get_height(pixbuf);
            var stride = gdk_pixbuf_get_rowstride(pixbuf);
            var channels = gdk_pixbuf_get_n_channels(pixbuf);
            var source = gdk_pixbuf_get_pixels(pixbuf);
            if (channels is not (3 or 4) || width <= 0 || height <= 0)
            {
                return null;
            }
            var row = new byte[stride];
            var bgra = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(source + y * stride, row, 0, Math.Min(stride, width * channels));
                for (var x = 0; x < width; x++)
                {
                    var from = x * channels;
                    var to = (y * width + x) * 4;
                    bgra[to] = row[from + 2];
                    bgra[to + 1] = row[from + 1];
                    bgra[to + 2] = row[from];
                    bgra[to + 3] = channels == 4 ? row[from + 3] : (byte)255;
                }
            }
            return new SystemIcon(file + "@" + pixels, Width: width, Height: height, Bgra: bgra);
        }
        finally
        {
            g_object_unref(pixbuf);
        }
    }

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr gdk_pixbuf_new_from_file_at_size(string filename, int width, int height, out IntPtr error);

    [LibraryImport(Library)]
    private static partial int gdk_pixbuf_get_width(IntPtr pixbuf);

    [LibraryImport(Library)]
    private static partial int gdk_pixbuf_get_height(IntPtr pixbuf);

    [LibraryImport(Library)]
    private static partial int gdk_pixbuf_get_rowstride(IntPtr pixbuf);

    [LibraryImport(Library)]
    private static partial int gdk_pixbuf_get_n_channels(IntPtr pixbuf);

    [LibraryImport(Library)]
    private static partial IntPtr gdk_pixbuf_get_pixels(IntPtr pixbuf);

    [LibraryImport(GObject)]
    private static partial void g_object_unref(IntPtr instance);

    [LibraryImport(GLib)]
    private static partial void g_error_free(IntPtr error);
}
