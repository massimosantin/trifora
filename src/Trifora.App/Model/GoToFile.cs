using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>Where a file chosen in Go to File goes: the panel, the editor or the viewer.</summary>
public enum GoToFileTarget { Panel, Editor, Viewer }

/// <summary>
/// Go to File: the files under a folder (those git knows in a repository),
/// filtered by a few letters as an editor's quick open does. The window shows
/// it; the tests drive it.
/// </summary>
/// <remarks>As Bifora's <c>QuickOpen.swift</c>, without the window.</remarks>
public sealed class GoToFileSession : IDisposable
{
    /// <summary>The files of the folders already read, and when: read again after a minute.</summary>
    private static readonly Dictionary<string, (IReadOnlyList<string> Paths, DateTime Read)> Cache = new(StringComparer.Ordinal);
    private static readonly Lock CacheGate = new();

    private readonly Workspace _workspace;
    private readonly CancellationTokenSource _stop = new();
    private int _generation;

    public GoToFileSession(Workspace workspace, string root)
    {
        _workspace = workspace;
        Root = Paths.Standardize(root);
    }

    public string Root { get; }
    public bool Loading { get; private set; } = true;
    public IReadOnlyList<string> Files { get; private set; } = [];
    public IReadOnlyList<FuzzyResult> Results { get; private set; } = [];
    public int Selected { get; private set; } = -1;
    public string Query { get; private set; } = "";

    /// <summary>Raised on the UI thread when the files are read or the results change.</summary>
    public event Action? Changed;

    /// <summary>Raised when a file was chosen and the window should close.</summary>
    public event Action? Finished;

    /// <summary>Reads the files, from the cache when they were read less than a minute ago.</summary>
    public async Task Load()
    {
        lock (CacheGate)
        {
            if (Cache.TryGetValue(Root, out var cached) && DateTime.UtcNow - cached.Read < TimeSpan.FromMinutes(1))
            {
                Files = cached.Paths;
            }
        }
        if (Files.Count == 0)
        {
            var root = Root;
            var token = _disposed ? new CancellationToken(true) : _stop.Token;
            try
            {
                Files = await Task.Run(() => ProjectFiles.List(root, cancel: token), token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (token.IsCancellationRequested)
            {
                return;
            }
            lock (CacheGate)
            {
                Cache[Root] = (Files, DateTime.UtcNow);
            }
        }
        Loading = false;
        await Filter(Query);
    }

    /// <summary>Stops reading: a file was chosen, or the window closed.</summary>
    public void Stop()
    {
        if (!_disposed)
        {
            _stop.Cancel();
        }
    }

    private bool _disposed;

    public void Dispose()
    {
        Stop();
        _disposed = true;
        _stop.Dispose();
    }

    /// <summary>The files that match what was typed, best first; the first hundred files without a query.</summary>
    public async Task Filter(string query)
    {
        Query = query;
        var generation = ++_generation;
        var files = Files;
        var ranked = await Task.Run(() => query.Trim().Length == 0
            ? files.Take(100).Select(p => new FuzzyResult(p, 0, [])).ToList()
            : FuzzyMatch.Rank(query, files)).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }
        Results = ranked;
        Selected = ranked.Count > 0 ? 0 : -1;
        Changed?.Invoke();
    }

    /// <summary>Moves the selection by <paramref name="step"/> rows, within the results.</summary>
    public void Move(int step)
    {
        if (Results.Count == 0)
        {
            return;
        }
        Selected = Math.Clamp(Selected + step, 0, Results.Count - 1);
        Changed?.Invoke();
    }

    public void Select(int row)
    {
        if (row >= 0 && row < Results.Count)
        {
            Selected = row;
            Changed?.Invoke();
        }
    }

    /// <summary>What the status line says: how many files and where, and the keys.</summary>
    public string Status
    {
        get
        {
            var hint = OperatingSystem.IsMacOS()
                ? L("↩ vai  ·  ⌘↩ editor  ·  ⌥↩ visualizzatore")
                : L("Invio vai  ·  Ctrl+Invio editor  ·  Alt+Invio visualizzatore");
            var count = _workspace.Formatter.Number(Files.Count);
            return (Loading ? L("Lettura dei file…") : L("%@ file in %@", count, Workspace.Abbreviate(Root))) + "  ·  " + hint;
        }
    }

    /// <summary>The full path of a result.</summary>
    public string PathOf(FuzzyResult result) => Path.Combine(Root, result.Path);

    /// <summary>
    /// The file of the selected row: the panel goes to it (Return), or it opens
    /// in the editor (⌘Return, Ctrl+Return) or in the viewer (⌥Return, Alt+Return).
    /// </summary>
    public void Choose(GoToFileTarget target, int? row = null)
    {
        var index = row ?? Selected;
        if (index < 0 || index >= Results.Count)
        {
            _workspace.Dialogs.Beep();
            return;
        }
        var path = PathOf(Results[index]);
        Stop();
        Finished?.Invoke();
        switch (target)
        {
            case GoToFileTarget.Editor:
                _workspace.OpenInEditor([path]);
                break;
            case GoToFileTarget.Viewer:
                _workspace.View(path);
                break;
            default:
                _workspace.Reveal(path);
                break;
        }
    }
}
