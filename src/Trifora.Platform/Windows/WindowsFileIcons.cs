using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.Windows;

/// <summary>
/// File Explorer's icons, from the shell (<c>SHGetFileInfo</c>): by extension
/// for most files, without reading them, and of the item itself for programs,
/// shortcuts, icons, drives and the usual folders, whose icons are their own.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsFileIcons : IFileIcons
{
    private static readonly HashSet<string> OwnIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "ico", "lnk", "url", "cur", "ani", "scr", "msc", "appref-ms", "cpl",
    };

    private readonly HashSet<string> _ownIconFolders = new(StringComparer.OrdinalIgnoreCase);

    public WindowsFileIcons()
    {
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Favorites, Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
        })
        {
            if (Environment.GetFolderPath(folder) is { Length: > 0 } path)
            {
                _ownIconFolders.Add(Path.TrimEndingDirectorySeparator(path));
            }
        }
        // The home's own folders too: when OneDrive keeps Documents, the system names its copy, not these.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in new[] { "Desktop", "Documents", "Downloads", "Music", "Pictures", "Videos", "Favorites", "Contacts", "Links", "Saved Games", "Searches", "OneDrive" })
        {
            _ownIconFolders.Add(Path.Combine(home, name));
        }
    }

    public string Key(IconSubject subject)
    {
        if (subject.IsDirectory)
        {
            var path = Path.TrimEndingDirectorySeparator(subject.Path);
            var drive = path.Length == 2 && path[1] == ':';
            return subject.OnDisk && (drive || _ownIconFolders.Contains(path)) ? "p:" + path : "dir";
        }
        var extension = Path.GetExtension(subject.Name).TrimStart('.').ToLowerInvariant();
        return subject.OnDisk && OwnIconExtensions.Contains(extension) ? "p:" + subject.Path : "e:" + extension;
    }

    public SystemIcon? Load(IconSubject subject, int pixels)
    {
        var key = Key(subject);
        var size = pixels <= 16 ? SmallIcon : LargeIcon;
        string path;
        uint attributes;
        uint flags = Icon | size;
        if (key.StartsWith("p:", StringComparison.Ordinal))
        {
            path = key[2..];
            if (path.Length == 2)
            {
                path += "\\";
            }
            attributes = 0;
        }
        else
        {
            // Only the name counts: nothing is read from the disk.
            path = key == "dir" ? "folder" : key.Length > 2 ? "file." + key[2..] : "file";
            attributes = key == "dir" ? FileAttributeDirectory : FileAttributeNormal;
            flags |= UseFileAttributes;
        }
        ShFileInfo info;
        if (SHGetFileInfoW(path, attributes, &info, (uint)sizeof(ShFileInfo), flags) == IntPtr.Zero || info.Icon == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Pixels(info.Icon, key + "@" + pixels);
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    /// <summary>The icon's pixels, BGRA with straight alpha; from its mask when the colours carry none.</summary>
    private static SystemIcon? Pixels(IntPtr icon, string identity)
    {
        if (!GetIconInfo(icon, out var iconInfo))
        {
            return null;
        }
        var screen = GetDC(IntPtr.Zero);
        try
        {
            if (iconInfo.Color == IntPtr.Zero)
            {
                return null;
            }
            Bitmap bitmap;
            if (GetObjectW(iconInfo.Color, sizeof(Bitmap), &bitmap) == 0 || bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                return null;
            }
            int width = bitmap.Width, height = bitmap.Height;
            var bgra = Bits(screen, iconInfo.Color, width, height);
            if (bgra is null)
            {
                return null;
            }
            var hasAlpha = false;
            for (var i = 3; i < bgra.Length && !hasAlpha; i += 4)
            {
                hasAlpha = bgra[i] != 0;
            }
            if (!hasAlpha)
            {
                // An old icon: the mask says what is transparent (white) and what is not (black).
                var mask = iconInfo.Mask != IntPtr.Zero ? Bits(screen, iconInfo.Mask, width, height) : null;
                for (var i = 3; i < bgra.Length; i += 4)
                {
                    bgra[i] = mask is null || mask[i - 1] == 0 ? (byte)255 : (byte)0;
                }
            }
            return new SystemIcon(identity, Width: width, Height: height, Bgra: bgra);
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, screen);
            if (iconInfo.Color != IntPtr.Zero)
            {
                DeleteObject(iconInfo.Color);
            }
            if (iconInfo.Mask != IntPtr.Zero)
            {
                DeleteObject(iconInfo.Mask);
            }
        }
    }

    private static byte[]? Bits(IntPtr dc, IntPtr bitmap, int width, int height)
    {
        // The header, followed by room for a colour table that 32 bits per pixel do not use.
        var info = stackalloc byte[sizeof(BitmapInfoHeader) + 256 * 4];
        var header = (BitmapInfoHeader*)info;
        *header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = width,
            Height = -height, // top row first
            Planes = 1,
            BitCount = 32,
        };
        var bits = new byte[width * height * 4];
        fixed (byte* pointer = bits)
        {
            return GetDIBits(dc, bitmap, 0, (uint)height, pointer, info, 0) == height ? bits : null;
        }
    }

    private const uint Icon = 0x100;
    private const uint LargeIcon = 0x0;
    private const uint SmallIcon = 0x1;
    private const uint UseFileAttributes = 0x10;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        public fixed ushort DisplayName[260];
        public fixed ushort TypeName[80];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColoursUsed;
        public uint ColoursImportant;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr SHGetFileInfoW(string path, uint attributes, ShFileInfo* info, uint size, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(IntPtr icon, out IconInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(IntPtr handle, int size, void* buffer);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, void* bits, void* info, uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);
}
