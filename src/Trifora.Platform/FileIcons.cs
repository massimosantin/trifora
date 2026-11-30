namespace Trifora.Platform;

/// <summary>A row whose icon is wanted: <paramref name="OnDisk"/> is false inside archives and on servers, where only the name can say.</summary>
public readonly record struct IconSubject(string Path, string Name, bool IsDirectory, bool OnDisk);

/// <summary>
/// An icon the system gives, in one of three forms: a PNG or SVG file of the
/// icon theme (Linux), PNG data (macOS), or the pixels themselves, BGRA with
/// straight alpha (Windows, and SVGs drawn by the system on Linux).
/// <see cref="Identity"/> is the same for the same picture, so that it is held once.
/// </summary>
public sealed record SystemIcon(string Identity, string? File = null, byte[]? Png = null, int Width = 0, int Height = 0, byte[]? Bgra = null);

/// <summary>
/// The icons the system draws for files and folders, as Bifora shows the
/// Finder's: the file manager's own on Windows, the icon theme of the desktop
/// on Linux, the Finder's on macOS.
/// </summary>
public interface IFileIcons
{
    /// <summary>
    /// What the icon of a row depends on: rows with the same key share it.
    /// Called while drawing, so it reads nothing from the disk.
    /// </summary>
    string Key(IconSubject subject);

    /// <summary>
    /// The icon of rows like this one, about <paramref name="pixels"/> wide;
    /// null when the system has none, and Trifora draws its own. Called on one
    /// background thread, the same each time (on Windows, a single-threaded
    /// apartment, as the shell wants).
    /// </summary>
    SystemIcon? Load(IconSubject subject, int pixels);
}

/// <summary>No icons from the system: Trifora draws a folder or a sheet.</summary>
public sealed class NoFileIcons : IFileIcons
{
    public static NoFileIcons Instance { get; } = new();

    public string Key(IconSubject subject) => subject.IsDirectory ? "dir" : "file";

    public SystemIcon? Load(IconSubject subject, int pixels) => null;
}
