using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Trifora.Platform;

namespace Trifora.App.Views;

/// <summary>
/// The system's icons of the rows, asked for once per kind and size and kept:
/// a row whose icon is not here yet is drawn with Trifora's own, and the
/// lists are drawn again when it arrives. The system is asked on a single
/// background thread, so that a folder of thousands of files never waits for it.
/// </summary>
public sealed class FileIconCache
{
    public static FileIconCache Shared { get; } = new(CurrentPlatform.Instance.FileIcons);

    private readonly IFileIcons _source;
    // Read and written on the UI thread only.
    private readonly Dictionary<(string Key, int Pixels), Bitmap?> _icons = [];
    private readonly HashSet<(string Key, int Pixels)> _asked = [];
    // Written on the loading thread only: the same picture is decoded once.
    private readonly Dictionary<string, Bitmap?> _pictures = new(StringComparer.Ordinal);
    private readonly BlockingCollection<(IconSubject Subject, string Key, int Pixels)> _queue = [];
    private Thread? _thread;
    private bool _changePosted;

    public FileIconCache(IFileIcons source) => _source = source;

    /// <summary>Raised on the UI thread when icons have arrived: what shows them draws again.</summary>
    public event Action? Changed;

    /// <summary>The icon of a row at this size in pixels; null while it is being found, or when the system has none.</summary>
    public Bitmap? Get(IconSubject subject, int pixels)
    {
        var key = (_source.Key(subject), pixels);
        if (_icons.TryGetValue(key, out var icon))
        {
            return icon;
        }
        if (_asked.Add(key))
        {
            EnsureThread();
            _queue.Add((subject, key.Item1, pixels));
        }
        return null;
    }

    private void EnsureThread()
    {
        if (_thread is not null)
        {
            return;
        }
        _thread = new Thread(Work) { IsBackground = true, Name = "File icons" };
        if (OperatingSystem.IsWindows())
        {
            // The shell gives icons on a single-threaded apartment.
            _thread.SetApartmentState(ApartmentState.STA);
        }
        _thread.Start();
    }

    private void Work()
    {
        foreach (var (subject, key, pixels) in _queue.GetConsumingEnumerable())
        {
            Bitmap? bitmap = null;
            try
            {
                if (_source.Load(subject, pixels) is { } icon)
                {
                    if (!_pictures.TryGetValue(icon.Identity, out bitmap))
                    {
                        bitmap = _pictures[icon.Identity] = Decode(icon);
                    }
                }
            }
#pragma warning disable CA1031 // Whatever goes wrong with the system's icons, the thread goes on and Trifora's own stay.
            catch (Exception)
            {
            }
#pragma warning restore CA1031
            Dispatcher.UIThread.Post(() =>
            {
                _icons[(key, pixels)] = bitmap;
                if (!_changePosted)
                {
                    // Many icons arrive together: the lists are drawn again once for them all.
                    _changePosted = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        _changePosted = false;
                        Changed?.Invoke();
                    }, DispatcherPriority.Background);
                }
            });
        }
    }

    private static Bitmap? Decode(SystemIcon icon)
    {
        if (icon.File is { } file)
        {
            return new Bitmap(file);
        }
        if (icon.Png is { } png)
        {
            using var stream = new MemoryStream(png);
            return new Bitmap(stream);
        }
        if (icon.Bgra is { } bgra && icon.Width > 0 && icon.Height > 0 && bgra.Length >= icon.Width * icon.Height * 4)
        {
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(bgra, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                // The pixels are copied: the array can go.
                return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, pinned.AddrOfPinnedObject(),
                    new PixelSize(icon.Width, icon.Height), new Vector(96, 96), icon.Width * 4);
            }
            finally
            {
                pinned.Free();
            }
        }
        return null;
    }
}
