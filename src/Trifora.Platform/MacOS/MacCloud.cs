using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.MacOS;

/// <summary>
/// Whether iCloud keeps a folder (<c>NSURLIsUbiquitousItemKey</c>, called
/// through the Objective-C runtime): the Desktop and Documents folders, when
/// they are in iCloud Drive, are not under it on disk.
/// </summary>
[SupportedOSPlatform("macos")]
internal static partial class MacCloud
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    static MacCloud() =>
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");

    public static bool IsUbiquitous(string path)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var text = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), path);
            var url = text == 0 ? 0 : Send(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), text);
            var key = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), "NSURLIsUbiquitousItemKey");
            return url != 0
                && SendGet(url, sel_registerName("getResourceValue:forKey:error:"), out var value, key, 0) != 0
                && value != 0
                && SendBool(value, sel_registerName("boolValue")) != 0;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(ObjC)]
    private static partial nint objc_autoreleasePoolPush();

    [LibraryImport(ObjC)]
    private static partial void objc_autoreleasePoolPop(nint pool);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint argument);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Send(nint receiver, nint selector, string argument);

    // BOOL is a signed char on Intel and a bool on Apple silicon: one byte either way.
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendGet(nint receiver, nint selector, out nint value, nint key, nint error);
}
