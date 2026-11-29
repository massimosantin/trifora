using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Trifora.Core;

namespace Trifora.App.ViewModels;

/// <summary>One of the two file panels. A placeholder until the panel prototype.</summary>
public sealed partial class PanelViewModel : ObservableObject
{
    [ObservableProperty]
    private string _directory;

    [ObservableProperty]
    private FileItem? _current;

    [ObservableProperty]
    private string? _error;

    public ObservableCollection<FileItem> Items { get; } = [];

    public PanelViewModel(string directory)
    {
        _directory = directory;
        Reload();
    }

    /// <summary>Enters the directory under the cursor, or goes up for "..".</summary>
    public void Open(FileItem? item)
    {
        if (item is null || !item.IsNavigable)
        {
            return;
        }
        var previous = Directory;
        Directory = item.Path;
        Reload();
        if (item.IsParentEntry)
        {
            // Back in the parent: put the cursor on the folder we came from.
            Current = Items.FirstOrDefault(i => i.Path == previous) ?? Current;
        }
    }

    public void Reload()
    {
        Items.Clear();
        Error = null;
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Directory)) is not null)
        {
            Items.Add(FileItem.ParentEntry(Directory));
        }
        try
        {
            var sorted = DirectoryListing.Sort(DirectoryListing.Load(Directory, showHidden: false), new FileSortOrder());
            foreach (var item in sorted)
            {
                Items.Add(item);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
        Current = Items.FirstOrDefault();
    }
}
