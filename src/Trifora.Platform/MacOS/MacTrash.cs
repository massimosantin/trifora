using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.MacOS;

/// <summary>
/// Moves items to the Trash with <c>-[NSFileManager trashItemAtURL:…]</c>,
/// as Bifora does, called through the Objective-C runtime: the item can be
/// put back from the Finder.
/// </summary>
[SupportedOSPlatform("macos")]
internal static partial class MacTrash
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    static MacTrash() =>
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");

    public static void MoveToTrash(string path)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var manager = Send(Class("NSFileManager"), Selector("defaultManager"));
            var url = Send(Class("NSURL"), Selector("fileURLWithPath:"), NSString(path));
            var ok = SendBool(manager, Selector("trashItemAtURL:resultingItemURL:error:"), url, IntPtr.Zero, out var error);
            if (ok == 0)
            {
                var description = error == IntPtr.Zero
                    ? "The item could not be moved to the Trash."
                    : FromNSString(Send(error, Selector("localizedDescription")));
                throw new IOException(description);
            }
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static IntPtr Class(string name) => objc_getClass(name);
    private static IntPtr Selector(string name) => sel_registerName(name);

    private static IntPtr NSString(string text) =>
        Send(Class("NSString"), Selector("stringWithUTF8String:"), text);

    private static string FromNSString(IntPtr value) =>
        value == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(Send(value, Selector("UTF8String"))) ?? "";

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

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, string argument);

    // BOOL is a signed char on Intel and a bool on Apple silicon: one byte either way.
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second, out IntPtr error);
}
