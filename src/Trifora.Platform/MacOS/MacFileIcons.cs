using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.MacOS;

/// <summary>
/// The Finder's icons, from <c>NSWorkspace</c> as Bifora takes them: by kind
/// for files, and of the item itself for applications, packages and the
/// usual folders (Applications, Documents, Downloads…), whose icons are their own.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed partial class MacFileIcons : IFileIcons
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const ulong PngFileType = 4; // NSBitmapImageFileTypePNG

    private static readonly HashSet<string> BundleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "appex", "bundle", "component", "framework", "kext", "mdimporter", "plugin",
        "prefPane", "qlgenerator", "saver", "systemextension", "wdgt", "xpc",
    };

    private readonly HashSet<string> _ownIcons;

    static MacFileIcons() =>
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");

    public MacFileIcons()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _ownIcons = new HashSet<string>(StringComparer.Ordinal)
        {
            "/", "/Applications", "/Library", "/System", "/Users", "/Volumes", home,
        };
        foreach (var name in new[] { "Applications", "Desktop", "Documents", "Downloads", "Library", "Movies", "Music", "Pictures", "Public", "Sites" })
        {
            _ownIcons.Add(Path.Combine(home, name));
        }
    }

    public string Key(IconSubject subject)
    {
        if (subject.IsDirectory)
        {
            var path = subject.Path.Length > 1 ? subject.Path.TrimEnd('/') : subject.Path;
            var ownIcon = subject.OnDisk && (_ownIcons.Contains(path) || Path.HasExtension(subject.Name)
                || path.StartsWith("/Volumes/", StringComparison.Ordinal) && path.IndexOf('/', 9) < 0);
            return ownIcon ? "p:" + path : "dir";
        }
        return "e:" + Path.GetExtension(subject.Name).TrimStart('.').ToLowerInvariant();
    }

    public SystemIcon? Load(IconSubject subject, int pixels)
    {
        var key = Key(subject);
        var pool = objc_autoreleasePoolPush();
        try
        {
            var workspace = Send(Class("NSWorkspace"), Selector("sharedWorkspace"));
            IntPtr image;
            if (key.StartsWith("p:", StringComparison.Ordinal) && !LooksLikeBrokenBundle(key[2..]))
            {
                image = Send(workspace, Selector("iconForFile:"), NSString(key[2..]));
            }
            else
            {
                // A folder named like an application but not one: a folder, as Bifora draws it.
                var type = key.StartsWith("e:", StringComparison.Ordinal) && key.Length > 2 ? key[2..]
                    : key.StartsWith("e:", StringComparison.Ordinal) ? "public.data"
                    : "'fldr'";
                image = Send(workspace, Selector("iconForFileType:"), NSString(type));
            }
            return image == IntPtr.Zero ? null : Png(image, pixels, key + "@" + pixels);
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static bool LooksLikeBrokenBundle(string path) =>
        BundleExtensions.Contains(Path.GetExtension(path).TrimStart('.'))
        && !BundleLayout.Any(part => Path.Exists(Path.Combine(path, part)));

    /// <summary>The files every bundle has, as Bifora's PackageCheck looks for them.</summary>
    private static readonly string[] BundleLayout = ["Contents/Info.plist", "Contents/MacOS", "Info.plist", "Versions/Current", "Resources/Info.plist"];

    /// <summary>The image drawn at this size in pixels, as PNG data.</summary>
    private static unsafe SystemIcon? Png(IntPtr image, int pixels, string identity)
    {
        var rect = stackalloc double[4] { 0, 0, pixels, pixels };
        var cgImage = Send(image, Selector("CGImageForProposedRect:context:hints:"), (IntPtr)rect, IntPtr.Zero, IntPtr.Zero);
        if (cgImage == IntPtr.Zero)
        {
            return null;
        }
        var rep = Send(Send(Class("NSBitmapImageRep"), Selector("alloc")), Selector("initWithCGImage:"), cgImage);
        if (rep == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            var properties = Send(Class("NSDictionary"), Selector("dictionary"));
            var data = SendType(rep, Selector("representationUsingType:properties:"), PngFileType, properties);
            if (data == IntPtr.Zero)
            {
                return null;
            }
            var length = (int)SendLength(data, Selector("length"));
            var bytes = new byte[length];
            Marshal.Copy(Send(data, Selector("bytes")), bytes, 0, length);
            return new SystemIcon(identity, Png: bytes);
        }
        finally
        {
            Send(rep, Selector("release"));
        }
    }

    private static IntPtr Class(string name) => objc_getClass(name);
    private static IntPtr Selector(string name) => sel_registerName(name);

    private static IntPtr NSString(string text) =>
        Send(Class("NSString"), Selector("stringWithUTF8String:"), text);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC)]
    private static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(ObjC)]
    private static partial void objc_autoreleasePoolPop(IntPtr pool);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second, IntPtr third);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, string argument);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendType(IntPtr receiver, IntPtr selector, ulong type, IntPtr properties);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nuint SendLength(IntPtr receiver, IntPtr selector);
}
