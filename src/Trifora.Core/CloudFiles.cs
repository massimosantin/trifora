namespace Trifora.Core;

/// <summary>Where the content of a file of a cloud folder is.</summary>
public enum CloudState
{
    /// <summary>Only in the cloud: opening it downloads it. Of a folder, its list.</summary>
    OnlineOnly,
    /// <summary>Downloaded on this computer.</summary>
    Local,
}

/// <summary>
/// What the system tells of the files kept by a cloud service: macOS's File
/// Provider with a flag of the file, Windows' Cloud Files with attributes.
/// Linux has nothing of the kind: there no file has a state.
/// </summary>
/// <remarks>Ported from Bifora's <c>CloudFiles.swift</c>; Windows is Trifora's own.</remarks>
public static class CloudFiles
{
    /// <summary><c>SF_DATALESS</c> of macOS.</summary>
    internal const uint Dataless = 0x40000000;

    /// <summary><c>FILE_ATTRIBUTE_RECALL_ON_OPEN</c> and <c>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS</c>, which .NET does not name.</summary>
    internal const FileAttributes Recall = (FileAttributes)(0x40000 | 0x400000);

    /// <summary>
    /// The state of a file of macOS from its <c>st_mode</c> and
    /// <c>st_flags</c>; null when there is nothing to say of it. A folder on
    /// this computer says nothing of what is inside it, which may be only in
    /// the cloud.
    /// </summary>
    public static CloudState? State(int mode, uint flags, bool inCloudFolder) =>
        (flags & Dataless) != 0 ? CloudState.OnlineOnly
        : inCloudFolder && (mode & 0xF000) == 0x8000 ? CloudState.Local
        : null;

    /// <summary>The state of a file of Windows from its attributes; outside a cloud folder the attributes may be of other services, and say nothing.</summary>
    public static CloudState? State(FileAttributes attributes, bool isLink, bool inCloudFolder) =>
        !inCloudFolder || isLink ? null
        : (attributes & Recall) != 0 ? CloudState.OnlineOnly
        : attributes.HasFlag(FileAttributes.Directory) ? null
        : CloudState.Local;

    /// <summary>The state of a file on disk. Asks for its attributes only, which never downloads it.</summary>
    public static CloudState? State(string path, bool inCloudFolder)
    {
        if (OperatingSystem.IsMacOS())
        {
            return UnixNative.LStat(path) is { } info ? State(info.Mode, info.Flags, inCloudFolder) : null;
        }
        if (OperatingSystem.IsWindows() && inCloudFolder)
        {
            try
            {
                var info = new FileInfo(path);
                var attributes = info.Attributes;
                if ((int)attributes == -1)
                {
                    return null;
                }
                var isLink = attributes.HasFlag(FileAttributes.ReparsePoint) && info.LinkTarget is not null;
                return State(attributes, isLink, inCloudFolder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        return null;
    }
}
