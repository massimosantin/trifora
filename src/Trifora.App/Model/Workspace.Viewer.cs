using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>A file to show in the viewer: where it is read from, and where it is shown to be (a file in an archive is read from a copy).</summary>
/// <param name="Formatted">Opens laid out (Markdown as it reads), as Bifora's Acknowledgements.</param>
/// <param name="Follow">The viewer follows the end of the file as it grows (a log written meanwhile).</param>
/// <param name="OnClose">Runs when the viewer's window closes.</param>
public sealed record ViewRequest(string Path, string DisplayPath, int? Line = null, bool Formatted = false, bool Follow = false, Action? OnClose = null);

/// <summary>Two files to compare side by side, read from <see cref="Left"/> and <see cref="Right"/>.</summary>
public sealed record CompareRequest(string Left, string Right, string LeftPath, string RightPath);

public sealed partial class Workspace
{
    /// <summary>Copies of archive members already taken out, by archive, its date and member.</summary>
    private readonly Dictionary<string, string> _memberCopies = new(StringComparer.Ordinal);

    /// <summary>The viewer is asked for (F3).</summary>
    public event Action<ViewRequest>? ViewRequested;

    /// <summary>Compare Files is asked for (Shift+F3).</summary>
    public event Action<CompareRequest>? CompareRequested;

    /// <summary>F3: the file under the cursor in Trifora's viewer, whatever the file.</summary>
    private async Task View()
    {
        var panel = Active;
        if (panel.CursorItem is not { IsParentEntry: false, IsDirectory: false } item)
        {
            _dialogs.Beep();
            return;
        }
        if (await LocalFile(item, panel) is { } path)
        {
            ViewRequested?.Invoke(new ViewRequest(path, item.Path));
        }
    }

    /// <summary>Opens the viewer on a file, at a line (Search in Files).</summary>
    public void View(string path, int? line = null) => ViewRequested?.Invoke(new ViewRequest(path, path, line));

    /// <summary>
    /// Shift+F3: the two files marked in the active panel; or the file under
    /// the cursor and, in the other panel, the file of the same name, or else
    /// the one under its cursor. What is in the left panel goes on the left.
    /// </summary>
    private async Task CompareFiles()
    {
        if (await CompareWithReference())
        {
            return;
        }
        if (FilesToCompare() is not var (first, second))
        {
            await _dialogs.Inform(L("Quali file confronto?"), L("Segna due file nel pannello attivo, oppure metti il cursore su un file in ciascun pannello."));
            return;
        }
        if (await LocalFile(first.Item, first.Panel) is not { } a || await LocalFile(second.Item, second.Panel) is not { } b)
        {
            return;
        }
        CompareRequested?.Invoke(new CompareRequest(a, b, first.Item.Path, second.Item.Path));
    }

    private ((FileItem Item, FilePanel Panel), (FileItem Item, FilePanel Panel))? FilesToCompare()
    {
        var panel = Active;
        var marked = panel.Items.Where(i => panel.Marked.Contains(i.Name) && !i.IsDirectory && !i.IsParentEntry).ToList();
        if (marked.Count == 2)
        {
            return ((marked[0], panel), (marked[1], panel));
        }
        if (panel.CursorItem is not { IsParentEntry: false, IsDirectory: false } item)
        {
            return null;
        }
        var other = Other;
        var match = other.Items.FirstOrDefault(i => i.Name == item.Name && !i.IsDirectory && !i.IsParentEntry)
            ?? (other.CursorItem is { IsParentEntry: false, IsDirectory: false } facing ? facing : null);
        if (match is null)
        {
            return null;
        }
        return ActiveSide == Side.Left ? ((item, panel), (match, other)) : ((match, other), (item, panel));
    }

    /// <summary>
    /// The file as a file on disk: itself, or, for a file in an archive, a
    /// copy taken out the first time it is needed (and again when the archive changes).
    /// </summary>
    private async Task<string?> LocalFile(FileItem item, FilePanel panel)
    {
        if (panel.IsRemote)
        {
            return await RemoteLocalFile(item, panel);
        }
        if (panel.Archive is not { } location)
        {
            return item.Path;
        }
        var member = Member(item, location.Archive);
        var stamp = File.GetLastWriteTimeUtc(location.Archive).Ticks;
        var key = $"{location.Archive}\n{stamp}\n{member}";
        if (_memberCopies.TryGetValue(key, out var known) && File.Exists(known))
        {
            return known;
        }
        var folder = Path.Combine(Path.GetTempPath(), "Trifora", "view", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, item.Name);
        if (!(await Extract(location.Archive, [(member, target)], folder, null)).Succeeded || !File.Exists(target))
        {
            return null;
        }
        _memberCopies[key] = target;
        return target;
    }
}
