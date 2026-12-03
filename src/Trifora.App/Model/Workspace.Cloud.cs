using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Where the content of the files of a cloud folder is, for the marks on
/// their icons; and the titles of the tabs on bookmarked folders.
/// </summary>
/// <remarks>As the Cloud part and <c>tabTitle</c> of Bifora's <c>PanelViewController.swift</c>.</remarks>
public sealed partial class Workspace
{
    /// <summary>Which folders are of the cloud, as found while drawing; kept while a panel stays in its folder.</summary>
    private readonly Dictionary<Side, (string Directory, Dictionary<string, bool> Folders)> _cloudFolders = [];

    /// <summary>Whether this system tells where the files of a cloud are.</summary>
    public static bool HasCloudStates => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    /// <summary>Where the content of a row is, if it is in a cloud folder. Asks for its attributes only: nothing is downloaded.</summary>
    public CloudState? CloudStateOf(FilePanel panel, FileItem item)
    {
        if (!Settings.ShowsCloudState || item.IsParentEntry || item.InArchive || panel.InArchive || panel.IsRemote
            || RemoteLocation.IsAddress(item.Path) || Path.GetDirectoryName(item.Path) is not { } folder)
        {
            return null;
        }
        if (!_cloudFolders.TryGetValue(panel.Side, out var known) || !string.Equals(known.Directory, panel.Directory, StringComparison.Ordinal))
        {
            _cloudFolders[panel.Side] = known = (panel.Directory, []);
        }
        if (!known.Folders.TryGetValue(folder, out var inCloud))
        {
            known.Folders[folder] = inCloud = Platform.IsCloudFolder(folder);
        }
        return Platform.CloudStateOf(item.Path, inCloud);
    }

    /// <summary>Settings → Appearance turned the marks on or off.</summary>
    public void SetShowsCloudState(bool shows)
    {
        Settings.ShowsCloudState = shows;
        _cloudFolders.Clear();
        Changed?.Invoke();
    }

    /// <summary>What the tooltip of an icon with a mark says.</summary>
    public static string CloudDescription(CloudState state, bool isDirectory) => (state, isDirectory, OperatingSystem.IsMacOS()) switch
    {
        (CloudState.OnlineOnly, true, true) => L("Solo nel cloud: macOS ne legge l'elenco quando la apri"),
        (CloudState.OnlineOnly, false, true) => L("Solo nel cloud: macOS lo scarica quando lo apri"),
        (CloudState.OnlineOnly, true, false) => L("Solo nel cloud: Windows ne legge l'elenco quando la apri"),
        (CloudState.OnlineOnly, false, false) => L("Solo nel cloud: Windows lo scarica quando lo apri"),
        (_, _, true) => L("Disponibile su questo Mac"),
        _ => L("Disponibile su questo computer"),
    };

    /// <summary>
    /// The title of a tab: on a folder of this computer that is a bookmark,
    /// the name of the bookmark, unless turned off in the settings; on the
    /// folder of a cloud drive, the name of the drive, also when its bookmark
    /// was never given another name than the folder's.
    /// </summary>
    public string TabTitle(FilePanel panel, PanelTab tab)
    {
        if (tab.Results is not null || RemoteLocation.IsAddress(tab.Directory)
            || (ReferenceEquals(tab, panel.Tab) && panel.InArchive))
        {
            return tab.Title;
        }
        var drive = CloudDrives().FirstOrDefault(d => Paths.Same(d.Path, tab.Directory))?.Title;
        if (Settings.BookmarkTabTitles && Bookmarks.IndexOf(tab.Directory) is { } index
            && Bookmarks.Items[index].Title is var title && (drive is null || title != Paths.LastComponent(tab.Directory)))
        {
            return title;
        }
        return drive ?? tab.Title;
    }
}
