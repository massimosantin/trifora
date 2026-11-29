using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Core;

/// <summary>
/// Says when something changes in one folder (not in the folders inside it):
/// a file made, deleted, renamed, written or given other attributes.
/// </summary>
/// <remarks>
/// On Linux it talks to inotify itself: .NET's <see cref="FileSystemWatcher"/>
/// keeps its inotify instance open for good when the folder it watched was
/// deleted before it is disposed, and a user has only 128 of them, so a
/// long session that saw folders go would stop seeing changes. On macOS and
/// Windows it is a <see cref="FileSystemWatcher"/>.
/// </remarks>
public sealed partial class FolderWatcher : IDisposable
{
    private static int s_live;
    private IDisposable? _inner;
    private int _disposed;

    /// <summary>
    /// Raised on a thread of its own when the folder changed. True when
    /// changes were lost (too many at once, or the watching stopped): the
    /// whole folder should be read again and the watcher made anew.
    /// </summary>
    public event Action<bool>? Changed;

    public string Path { get; }

    /// <summary>The watchers made and not disposed yet: for the tests of long sessions.</summary>
    public static int Live => Volatile.Read(ref s_live);

    private FolderWatcher(string path)
    {
        Path = path;
    }

    /// <summary>Starts watching <paramref name="path"/>; throws <see cref="IOException"/> when the system will not (no such folder, the limit of watchers reached).</summary>
    public static FolderWatcher Start(string path)
    {
        var watcher = new FolderWatcher(path);
        if (OperatingSystem.IsLinux())
        {
            watcher._inner = new InotifyWatch(path, watcher.Raise);
        }
        else
        {
            watcher._inner = SystemWatch(path, watcher.Raise);
        }
        Interlocked.Increment(ref s_live);
        return watcher;
    }

    private void Raise(bool overflow)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            Changed?.Invoke(overflow);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _inner?.Dispose();
            Interlocked.Decrement(ref s_live);
        }
    }

    private static FileSystemWatcher SystemWatch(string path, Action<bool> changed)
    {
        var watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                | NotifyFilters.LastWrite | NotifyFilters.Attributes,
        };
        watcher.Created += (_, _) => changed(false);
        watcher.Deleted += (_, _) => changed(false);
        watcher.Renamed += (_, _) => changed(false);
        watcher.Changed += (_, _) => changed(false);
        watcher.Error += (_, _) => changed(true);
        try
        {
            watcher.EnableRaisingEvents = true;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
        return watcher;
    }

    /// <summary>
    /// An inotify instance with one watch, read by a thread of its own that
    /// waits on it and on a pipe; disposing writes to the pipe, and the thread
    /// closes everything as it leaves, whatever became of the folder.
    /// </summary>
    [SupportedOSPlatform("linux")]
    private sealed unsafe partial class InotifyWatch : IDisposable
    {
        private const int NonBlocking = 0x800;       // O_NONBLOCK, IN_NONBLOCK
        private const int CloseOnExec = 0x80000;     // O_CLOEXEC, IN_CLOEXEC
        private const uint Mask = 0x2 | 0x4 | 0x8 | 0x40 | 0x80 | 0x100 | 0x200 | 0x400 | 0x800 | 0x01000000;
        private const uint Overflow = 0x4000;        // IN_Q_OVERFLOW
        private const uint Ignored = 0x8000;         // IN_IGNORED: the watch is gone
        private const short PollIn = 1;
        private const int Interrupted = 4;           // EINTR
        private const int WouldBlock = 11;           // EAGAIN

        private readonly int _inotify;
        private readonly int _wakeRead;
        private readonly int _wakeWrite;
        private readonly Action<bool> _changed;
        private int _stopped;

        public InotifyWatch(string path, Action<bool> changed)
        {
            _changed = changed;
            _inotify = inotify_init1(NonBlocking | CloseOnExec);
            if (_inotify < 0)
            {
                throw new IOException($"inotify: {Marshal.GetLastPInvokeErrorMessage()}");
            }
            if (inotify_add_watch(_inotify, path, Mask) < 0)
            {
                var message = Marshal.GetLastPInvokeErrorMessage();
                close(_inotify);
                throw new IOException($"inotify {path}: {message}");
            }
            var pipe = stackalloc int[2];
            if (pipe2(pipe, NonBlocking | CloseOnExec) < 0)
            {
                var message = Marshal.GetLastPInvokeErrorMessage();
                close(_inotify);
                throw new IOException($"pipe: {message}");
            }
            _wakeRead = pipe[0];
            _wakeWrite = pipe[1];
            new Thread(Run) { IsBackground = true, Name = "Trifora folder watcher" }.Start();
        }

        private void Run()
        {
            var buffer = stackalloc byte[8192];
            var fds = stackalloc PollFd[2];
            try
            {
                while (Volatile.Read(ref _stopped) == 0)
                {
                    fds[0] = new PollFd { Fd = _inotify, Events = PollIn };
                    fds[1] = new PollFd { Fd = _wakeRead, Events = PollIn };
                    if (poll(fds, 2, -1) < 0)
                    {
                        if (Marshal.GetLastPInvokeError() == Interrupted)
                        {
                            continue;
                        }
                        _changed(true);
                        return;
                    }
                    if (fds[1].Revents != 0 || Volatile.Read(ref _stopped) != 0)
                    {
                        return;
                    }
                    if (fds[0].Revents == 0)
                    {
                        continue;
                    }
                    var any = false;
                    var lost = false;
                    while (true)
                    {
                        var count = read(_inotify, buffer, 8192);
                        if (count < 0)
                        {
                            var error = Marshal.GetLastPInvokeError();
                            if (error == Interrupted)
                            {
                                continue;
                            }
                            lost |= error != WouldBlock;
                            break;
                        }
                        if (count == 0)
                        {
                            break;
                        }
                        // struct inotify_event { int wd; uint mask; uint cookie; uint len; char name[len]; }
                        for (nint offset = 0; offset + 16 <= count;)
                        {
                            var mask = *(uint*)(buffer + offset + 4);
                            var length = *(uint*)(buffer + offset + 12);
                            any = true;
                            lost |= (mask & (Overflow | Ignored)) != 0;
                            offset += 16 + (nint)length;
                        }
                    }
                    if (any || lost)
                    {
                        _changed(lost);
                    }
                }
            }
            finally
            {
                close(_inotify);
                close(_wakeRead);
                close(_wakeWrite);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopped, 1) == 0)
            {
                byte one = 1;
                write(_wakeWrite, &one, 1);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PollFd
        {
            public int Fd;
            public short Events;
            public short Revents;
        }

        [LibraryImport("libc", SetLastError = true)]
        private static partial int inotify_init1(int flags);

        [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int inotify_add_watch(int fd, string path, uint mask);

        [LibraryImport("libc", SetLastError = true)]
        private static partial int pipe2(int* fds, int flags);

        [LibraryImport("libc", SetLastError = true)]
        private static partial int poll(PollFd* fds, nuint count, int timeout);

        [LibraryImport("libc", SetLastError = true)]
        private static partial nint read(int fd, byte* buffer, nuint count);

        [LibraryImport("libc", SetLastError = true)]
        private static partial nint write(int fd, byte* buffer, nuint count);

        [LibraryImport("libc", SetLastError = true)]
        private static partial int close(int fd);
    }
}
