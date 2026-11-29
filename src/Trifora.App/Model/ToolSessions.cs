using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>The colour of a status line: as usual, good news, or something wrong.</summary>
public enum StatusTone { Normal, Good, Bad }

/// <summary>
/// What the Multi-Rename window shows and does: the files, the options, the
/// new names with their conflicts, renaming and undoing it. No controls.
/// </summary>
/// <remarks>As Bifora's <c>MultiRenameWindow.swift</c>.</remarks>
public sealed class MultiRenameSession
{
    private readonly Workspace _workspace;
    private readonly Action<IReadOnlyList<RenameOutcome>> _done;
    private List<RenameEntry> _entries;
    private bool _finished;

    internal MultiRenameSession(Workspace workspace, IReadOnlyList<RenameEntry> entries, Action<IReadOnlyList<RenameOutcome>> done)
    {
        _workspace = workspace;
        _entries = [.. entries];
        _done = done;
        Replan();
    }

    /// <summary>The files, with the names they have now: after a renaming, the new ones.</summary>
    public IReadOnlyList<RenameEntry> Entries => _entries;

    public RenameOptions Options { get; } = new();
    public IReadOnlyList<RenamePlanItem> Plan { get; private set; } = [];
    public string? RegexError { get; private set; }
    public int Changing { get; private set; }
    public int Conflicts { get; private set; }
    public string Status { get; private set; } = "";
    public StatusTone Tone { get; private set; }

    /// <summary>What went wrong with each file not renamed, for the tooltip of the status line.</summary>
    public string? FailureDetails { get; private set; }

    /// <summary>What the last renaming did, until it is undone or the options change.</summary>
    public IReadOnlyList<RenameOutcome>? LastOutcomes { get; private set; }

    /// <summary>Something was renamed: the window's Cancel becomes Done.</summary>
    public bool HasRenamed { get; private set; }

    public bool CanRename => !_finished && Changing > 0 && Conflicts == 0 && RegexError is null;
    public bool CanUndo => LastOutcomes is not null;

    /// <summary>After a change of the options: the new names again.</summary>
    public void Update()
    {
        _finished = false;
        Replan();
    }

    /// <summary>After an edit of the masks or of the search: also forgets what Undo would give back.</summary>
    public void Edited()
    {
        LastOutcomes = null;
        Update();
    }

    private string Number(int value) => _workspace.Formatter.Number(value);

    private void Replan()
    {
        (Plan, RegexError) = MultiRename.Plan(_entries, Options);
        Changing = Plan.Count(p => p.Status == RenameStatus.Rename);
        Conflicts = Plan.Count(p => p.IsConflict);
        var text = L("File: %@; cambiano nome: %@", Number(Plan.Count), Number(Changing));
        if (Conflicts > 0)
        {
            text += "  ·  " + L("Conflitti: %@ (in rosso)", Number(Conflicts));
        }
        if (RegexError is not null)
        {
            text += "  ·  " + L("Espressione regolare non valida: %@", RegexError);
        }
        Status = text;
        Tone = Conflicts > 0 || RegexError is not null ? StatusTone.Bad : StatusTone.Normal;
        FailureDetails = null;
    }

    /// <summary>Why a new name cannot be had, for its tooltip; null when it can.</summary>
    public static string? Problem(RenameStatus status) => status switch
    {
        RenameStatus.Duplicate => L("Un altro file della cartella avrebbe lo stesso nome."),
        RenameStatus.Exists => L("Nella cartella c'è già un file con questo nome."),
        RenameStatus.Invalid => L("Un file non può chiamarsi così."),
        _ => null,
    };

    /// <summary>Renames the files, after making the plan again (the disk may have changed); false when it cannot.</summary>
    public bool Rename()
    {
        Replan();
        if (!CanRename)
        {
            return false;
        }
        Finish(MultiRename.Apply(Plan), undoing: false);
        return true;
    }

    /// <summary>Gives back the old names; true when they all have them again and the window can go.</summary>
    public bool Undo()
    {
        if (LastOutcomes is not { } last)
        {
            return false;
        }
        return Finish(MultiRename.Apply(MultiRename.UndoPlan(last)), undoing: true);
    }

    private bool Finish(IReadOnlyList<RenameOutcome> outcomes, bool undoing)
    {
        _done(outcomes);
        // The preview goes on from the names the files have now.
        _entries = _entries.Select(entry =>
            outcomes.FirstOrDefault(o => o.From == entry.Path)?.To is { } to ? new RenameEntry(to, entry.Modified) : entry).ToList();
        Replan();
        var failures = outcomes.Where(o => o.Error is not null).ToList();
        var renamed = Number(outcomes.Count - failures.Count);
        if (failures.Count == 0)
        {
            if (undoing)
            {
                LastOutcomes = null;
                return true;
            }
            Status = L("Rinominati: %@.", renamed);
            Tone = StatusTone.Normal;
        }
        else
        {
            Status = L("Rinominati: %@; non rinominati: %@.", renamed, Number(failures.Count));
            Tone = StatusTone.Bad;
            FailureDetails = string.Join('\n', failures.Select(f => $"{Path.GetFileName(f.From)}: {f.Error}"));
        }
        LastOutcomes = undoing ? null : outcomes;
        HasRenamed = true;
        _finished = true;
        return false;
    }
}

/// <summary>
/// What the Checksums window shows: the checksums of files computed in the
/// background, compared with a value pasted in, or checked against a file
/// of checksums; copied and saved as <c>shasum</c> writes them.
/// </summary>
/// <remarks>As Bifora's <c>ChecksumWindow.swift</c>.</remarks>
public sealed class ChecksumSession
{
    /// <summary>A file and its checksums, once computed.</summary>
    public sealed class Row(string name, string path, string? expected, ChecksumAlgorithm? expectedAlgorithm)
    {
        public string Name { get; } = name;
        public string Path { get; } = path;

        /// <summary>From the file of checksums, when verifying.</summary>
        public string? Expected { get; } = expected;

        public ChecksumAlgorithm? ExpectedAlgorithm { get; } = expectedAlgorithm;
        public IReadOnlyDictionary<ChecksumAlgorithm, string>? Hashes { get; internal set; }
        public string? Failure { get; internal set; }
        public bool IsDone => Hashes is not null || Failure is not null;
    }

    private readonly Workspace _workspace;
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopped;

    private ChecksumSession(Workspace workspace, IReadOnlyList<Row> rows, string title, string? verifying)
    {
        _workspace = workspace;
        Rows = rows;
        Title = title;
        Verifying = verifying;
    }

    internal static ChecksumSession Computing(Workspace workspace, IReadOnlyList<string> files) =>
        new(workspace, files.Select(f => new Row(Path.GetFileName(f), f, null, null)).ToList(),
            files.Count == 1 ? L("Checksum di %@", Path.GetFileName(files[0])) : L("Checksum di %@ file", workspace.Formatter.Number(files.Count)),
            null);

    internal static ChecksumSession Verification(Workspace workspace, string list, string text)
    {
        var folder = Path.GetDirectoryName(list) ?? "";
        var rows = ChecksumFile.Parse(text)
            .Select(line => new Row(line.Name, Path.Combine(folder, line.Name.Replace('/', Path.DirectorySeparatorChar)), line.Hash, line.Algorithm))
            .ToList();
        return new(workspace, rows, L("Verifica di %@", Path.GetFileName(list)), list);
    }

    public IReadOnlyList<Row> Rows { get; }
    public string Title { get; }

    /// <summary>The file of checksums being verified; null when computing.</summary>
    public string? Verifying { get; }

    public bool IsVerifying => Verifying is not null;
    public ChecksumAlgorithm Algorithm { get; set; } = ChecksumAlgorithm.Sha256;

    /// <summary>The checksum pasted in Compare With.</summary>
    public string CompareWith { get; set; } = "";

    public int DoneCount { get; private set; }

    /// <summary>Raised on the UI thread when a row has its checksums.</summary>
    public event Action<int>? RowChanged;

    /// <summary>Completes once every file has been read.</summary>
    public Task Finished => _finished.Task;

    internal void Start()
    {
        if (Rows.Count == 0)
        {
            _finished.TrySetResult();
            return;
        }
        _ = Task.Run(() =>
        {
            for (var index = 0; index < Rows.Count; index++)
            {
                if (_stopped)
                {
                    return;
                }
                var row = Rows[index];
                IReadOnlyDictionary<ChecksumAlgorithm, string>? hashes = null;
                string? failure = null;
                try
                {
                    hashes = Checksum.Compute(row.Path, shouldStop: () => _stopped);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    failure = File.Exists(row.Path) ? e.Message : L("File assente");
                }
                var shown = index;
                _workspace.Post(() =>
                {
                    if (_stopped)
                    {
                        return;
                    }
                    row.Hashes = hashes;
                    row.Failure = failure;
                    DoneCount++;
                    RowChanged?.Invoke(shown);
                    if (DoneCount == Rows.Count)
                    {
                        _finished.TrySetResult();
                    }
                });
            }
        });
    }

    /// <summary>Stops reading: the window closed.</summary>
    public void Stop() => _stopped = true;

    /// <summary>Whether a row agrees with what it is compared with: null while there is nothing to compare or it is not ready.</summary>
    public bool? Agrees(Row row)
    {
        if (row.Hashes is not { } hashes)
        {
            return null;
        }
        if (row.Expected is { } expected)
        {
            return row.ExpectedAlgorithm is { } algorithm && hashes.TryGetValue(algorithm, out var hash) && Checksum.Matches(expected, hash);
        }
        if (CompareWith.Trim().Length == 0)
        {
            return null;
        }
        // Whatever the algorithm of the value pasted in.
        return hashes.Values.Any(h => Checksum.Matches(CompareWith, h));
    }

    /// <summary>What the column of the checksum shows for a row.</summary>
    public (string Text, StatusTone Tone) HashText(Row row)
    {
        if (row.Expected is { } expected)
        {
            return (expected, StatusTone.Normal);
        }
        if (row.Failure is { } failure)
        {
            return (failure, StatusTone.Bad);
        }
        return row.Hashes is { } hashes ? (hashes.GetValueOrDefault(Algorithm, ""), StatusTone.Normal) : ("…", StatusTone.Normal);
    }

    /// <summary>What the column of the result shows for a row.</summary>
    public (string Text, StatusTone Tone) ResultText(Row row)
    {
        if (row.Failure is { } failure && row.Expected is not null)
        {
            return (failure, StatusTone.Bad);
        }
        return Agrees(row) switch
        {
            true => ("✓ " + L("corrisponde"), StatusTone.Good),
            false => ("✗ " + L("diverso"), StatusTone.Bad),
            _ => ("", StatusTone.Normal),
        };
    }

    public (string Text, StatusTone Tone) Status()
    {
        string Number(int value) => _workspace.Formatter.Number(value);
        if (DoneCount < Rows.Count)
        {
            return (L("Calcolo: %@ di %@ file…", Number(DoneCount), Number(Rows.Count)), StatusTone.Normal);
        }
        var results = Rows.Select(Agrees).ToList();
        var failed = Rows.Count(r => r.Failure is not null);
        if (IsVerifying)
        {
            var good = results.Count(r => r == true);
            var bad = Rows.Count - good - failed;
            return (L("Corrispondono: %@; diversi: %@; assenti o illeggibili: %@", Number(good), Number(bad), Number(failed)),
                bad + failed > 0 ? StatusTone.Bad : StatusTone.Good);
        }
        if (results.Any(r => r is not null))
        {
            var good = results.Count(r => r == true);
            return good > 0
                ? (L("Corrisponde: %@ di %@", Number(good), Number(Rows.Count)), StatusTone.Good)
                : (L("Nessun file corrisponde."), StatusTone.Bad);
        }
        return (L("File: %@", Number(Rows.Count)) + (failed > 0 ? "  ·  " + L("illeggibili: %@", Number(failed)) : ""), StatusTone.Normal);
    }

    /// <summary>
    /// <c>hash  name</c> lines of the rows chosen, or of all; the names seen
    /// from <paramref name="folder"/> when given, with <c>/</c> between folders.
    /// </summary>
    public string Lines(IReadOnlyCollection<int>? chosen = null, string? folder = null)
    {
        var indices = chosen is { Count: > 0 } ? chosen.Order() : Enumerable.Range(0, Rows.Count);
        var entries = new List<(string Name, string Hash)>();
        foreach (var index in indices)
        {
            var row = Rows[index];
            if (row.Hashes?.GetValueOrDefault(Algorithm) is not { } hash)
            {
                continue;
            }
            var name = folder is null ? row.Name : FileUtilities.RelativePath(row.Path, folder).Replace(Path.DirectorySeparatorChar, '/');
            entries.Add((name, hash));
        }
        return ChecksumFile.Text(entries);
    }

    /// <summary>The name proposed by Save: <c>name.sha256</c> for one file, <c>SHA256SUMS</c> for more.</summary>
    public string ProposedSaveName => Rows.Count == 1
        ? Rows[0].Name + "." + Algorithm.FileExtension()
        : Algorithm.FileExtension().ToUpperInvariant() + "SUMS";

    /// <summary>The folder proposed by Save: the first file's.</summary>
    public string? ProposedSaveFolder => Rows.Count > 0 ? Path.GetDirectoryName(Rows[0].Path) : null;

    /// <summary>Writes the lines into <paramref name="path"/>, the names seen from its folder.</summary>
    public void Save(string path, IReadOnlyCollection<int>? chosen = null)
    {
        File.WriteAllText(path, Lines(chosen, Path.GetDirectoryName(Paths.Standardize(path))));
        _workspace.RefreshPanels();
    }
}

/// <summary>
/// What the window of what takes space shows: the folder read once, then a
/// level at a time, largest first; into folders and back, to the Trash.
/// </summary>
/// <remarks>As Bifora's <c>DiskUsageWindowController</c> in <c>SpaceWindows.swift</c>.</remarks>
public sealed class DiskUsageSession
{
    private readonly Workspace _workspace;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopped;

    internal DiskUsageSession(Workspace workspace, string root)
    {
        _workspace = workspace;
        Root = Paths.Standardize(root);
        Folder = Root;
        Dialogs = workspace.Dialogs;
        MoveToTrash = workspace.Platform.MoveToTrash;
        Status = L("Lettura…");
    }

    public string Root { get; }
    public string Folder { get; private set; }
    public DiskUsageTree? Tree { get; private set; }
    public IReadOnlyList<SpaceEntry> Entries { get; private set; } = [];

    /// <summary>The row chosen, -1 for none.</summary>
    public int Selected { get; set; } = -1;

    public string Status { get; private set; }
    public string Title => L("Cosa occupa spazio in %@", Paths.Parent(Root) is null ? Root : Paths.LastComponent(Root));

    /// <summary>The questions, asked over the window once it is open.</summary>
    public IDialogs Dialogs { get; set; }

    /// <summary>How an item goes to the Trash: the system's; the tests delete instead.</summary>
    public Action<string> MoveToTrash { get; set; }

    /// <summary>Raised on the UI thread when what is shown changes.</summary>
    public event Action? Changed;

    /// <summary>Completes once the folder has been read.</summary>
    public Task Ready => _ready.Task;

    public bool CanGoUp => Tree is not null && !Paths.Same(Folder, Root);
    public long FolderSize => Tree?.Sizes.GetValueOrDefault(Folder) ?? 0;

    /// <summary>The share of the folder shown that an entry takes, from 0 to 1.</summary>
    public double Share(SpaceEntry entry) => FolderSize > 0 ? (double)entry.Size / FolderSize : 0;

    internal void Start()
    {
        var root = Root;
        _ = Task.Run(() =>
        {
            var tree = DiskUsage.Scan(root, () => _stopped, count => _workspace.Post(() =>
            {
                if (!_stopped && Tree is null)
                {
                    Status = L("Lettura… %@ cartelle", _workspace.Formatter.Number(count));
                    Changed?.Invoke();
                }
            }));
            _workspace.Post(() =>
            {
                if (_stopped)
                {
                    return;
                }
                Tree = tree;
                Show(Folder);
                _ready.TrySetResult();
            });
        });
    }

    public void Stop() => _stopped = true;

    /// <summary>Shows what a folder holds, the row of <paramref name="selecting"/> chosen, or the first.</summary>
    public void Show(string folder, string? selecting = null)
    {
        if (Tree is not { } tree)
        {
            return;
        }
        Folder = Paths.Standardize(folder);
        Entries = DiskUsage.Entries(Folder, tree);
        var row = selecting is null ? -1 : Entries.ToList().FindIndex(e => e.Name == selecting);
        Selected = Entries.Count == 0 ? -1 : Math.Max(0, row);
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (Tree is not { } tree)
        {
            return;
        }
        var text = L("%@ su disco in %@ elementi", _workspace.Formatter.Size(FolderSize), _workspace.Formatter.Number(Entries.Count));
        if (Paths.Same(Folder, Root))
        {
            text += "  ·  " + L("cartelle lette: %@", _workspace.Formatter.Number(tree.Folders));
        }
        Status = text;
        Changed?.Invoke();
    }

    private SpaceEntry? Chosen => Selected >= 0 && Selected < Entries.Count ? Entries[Selected] : null;

    /// <summary>Return or a double click: into a folder; a file is shown in the panel.</summary>
    public void Open()
    {
        if (Chosen is not { } entry)
        {
            return;
        }
        if (entry.IsDirectory)
        {
            Show(entry.Path);
        }
        else
        {
            Reveal();
        }
    }

    /// <summary>Backspace: the folder above, the folder left chosen; false at the top.</summary>
    public bool GoUp()
    {
        if (!CanGoUp)
        {
            return false;
        }
        var name = Paths.LastComponent(Folder);
        Show(Paths.Parent(Folder)!, name);
        return true;
    }

    /// <summary>Show in Panel: the active panel goes to the item chosen.</summary>
    public void Reveal()
    {
        if (Chosen is { } entry)
        {
            _workspace.RevealInPanel(entry.Path);
        }
    }

    /// <summary>Moves the item chosen to the Trash, after asking; the sizes above it shrink.</summary>
    public async Task<bool> Trash()
    {
        if (Chosen is not { } entry)
        {
            return false;
        }
        if (!await Dialogs.Confirm(L("Spostare «%@» nel Cestino?", entry.Name),
            L("Libera %@ quando il Cestino viene svuotato.", _workspace.Formatter.Size(entry.Size)), Commands.Info(CommandId.Trash).Title))
        {
            return false;
        }
        var trash = MoveToTrash;
        try
        {
            await Task.Run(() => trash(entry.Path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await Dialogs.ShowError(e.Message);
            return false;
        }
        Tree?.Remove(entry.Path, entry.Size);
        var row = Selected;
        Show(Folder);
        Selected = Entries.Count == 0 ? -1 : Math.Min(row, Entries.Count - 1);
        Changed?.Invoke();
        _workspace.RefreshPanels();
        return true;
    }
}

/// <summary>A build folder found, with what it takes and whether it is ticked.</summary>
public sealed class CleanupRow(BuildFolder folder)
{
    public BuildFolder Folder { get; } = folder;
    public long? Size { get; internal set; }
    public DateTime? Modified { get; internal set; }
    public bool Chosen { get; set; } = true;

    /// <summary>Git keeps files in it: it is not only a build folder, and is not offered.</summary>
    public bool Tracked { get; internal set; }
}

/// <summary>
/// What the window of the build folders shows: the folders that build tools
/// and package managers make again by themselves, measured, to move to the Trash.
/// </summary>
/// <remarks>
/// As Bifora's <c>CleanupWindowController</c> in <c>SpaceWindows.swift</c>;
/// Xcode's DerivedData only on macOS.
/// </remarks>
public sealed class CleanupSession
{
    private readonly Workspace _workspace;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _generation;
    private string? _searching;

    internal CleanupSession(Workspace workspace, string root)
    {
        _workspace = workspace;
        Root = Paths.Standardize(root);
        Dialogs = workspace.Dialogs;
        MoveToTrash = workspace.Platform.MoveToTrash;
    }

    public string Root { get; }
    public List<CleanupRow> Rows { get; private set; } = [];
    public bool Scanning { get; private set; }
    public bool Trashing { get; private set; }
    public string Title => L("Cartelle di build in %@", Paths.Parent(Root) is null ? Root : Paths.LastComponent(Root));
    public IDialogs Dialogs { get; set; }
    public Action<string> MoveToTrash { get; set; }

    /// <summary>Raised on the UI thread when what is shown changes.</summary>
    public event Action? Changed;

    /// <summary>Completes once the folders are found and measured.</summary>
    public Task Ready => _ready.Task;

    /// <summary>Xcode's DerivedData is offered only on macOS.</summary>
    public static bool OffersDerivedData => OperatingSystem.IsMacOS();

    /// <summary>Also the folders of Xcode's DerivedData; remembered in the settings.</summary>
    public bool IncludeDerivedData
    {
        get => OffersDerivedData && _workspace.Settings.CleanupIncludesDerivedData;
        set
        {
            if (value != IncludeDerivedData && OffersDerivedData)
            {
                _workspace.Settings.CleanupIncludesDerivedData = value;
                Start();
            }
        }
    }

    public IReadOnlyList<CleanupRow> ChosenRows => Rows.Where(r => r.Chosen).ToList();

    /// <summary>Finds the folders, then measures them one by one; the largest first at the end.</summary>
    internal void Start()
    {
        var generation = ++_generation;
        if (_ready.Task.IsCompleted)
        {
            _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        var ready = _ready;
        Rows = [];
        Scanning = true;
        _searching = null;
        Changed?.Invoke();
        var root = Root;
        var derivedData = IncludeDerivedData;
        bool Stopped() => generation != Volatile.Read(ref _generation);
        _ = Task.Run(() =>
        {
            var last = 0L;
            var found = BuildFolders.Find(root, Stopped, folder =>
            {
                var now = Environment.TickCount64;
                if (now - last > 200)
                {
                    last = now;
                    _workspace.Post(() =>
                    {
                        if (!Stopped())
                        {
                            _searching = folder;
                            Changed?.Invoke();
                        }
                    });
                }
            }).ToList();
            if (derivedData)
            {
                var known = found.Select(f => f.Path).ToHashSet(Paths.Comparer);
                found.AddRange(BuildFolders.XcodeDerivedData().Where(f => !known.Contains(f.Path)));
            }
            var rows = found.Select(f => new CleanupRow(f)).ToList();
            _workspace.Post(() =>
            {
                if (!Stopped())
                {
                    Rows = rows;
                    Changed?.Invoke();
                }
            });
            foreach (var row in rows)
            {
                if (Stopped())
                {
                    return;
                }
                var tracked = Git.HoldsTrackedFiles(row.Folder.Path);
                var size = DiskUsage.SizeOf(row.Folder.Path, Stopped);
                DateTime? modified = Directory.Exists(row.Folder.Path) ? Directory.GetLastWriteTime(row.Folder.Path) : null;
                _workspace.Post(() =>
                {
                    if (!Stopped())
                    {
                        row.Size = size;
                        row.Modified = modified;
                        row.Tracked = tracked;
                        row.Chosen &= !tracked;
                        Changed?.Invoke();
                    }
                });
            }
            _workspace.Post(() =>
            {
                if (Stopped())
                {
                    return;
                }
                Scanning = false;
                Rows = [.. Rows.OrderByDescending(r => r.Size ?? 0)];
                Changed?.Invoke();
                ready.TrySetResult();
            });
        });
    }

    public void Stop() => Interlocked.Increment(ref _generation);

    public string Status
    {
        get
        {
            string Number(int value) => _workspace.Formatter.Number(value);
            if (Scanning && Rows.Count == 0)
            {
                return _searching is null ? L("Lettura…") : L("Ricerca in %@…", Workspace.Abbreviate(_searching));
            }
            var chosen = ChosenRows;
            var text = Rows.Count == 0
                ? L("Nessuna cartella di build.")
                : L("Cartelle: %@, %@ in tutto  ·  spuntate: %@, %@", Number(Rows.Count), _workspace.Formatter.Size(Rows.Sum(r => r.Size ?? 0)),
                    Number(chosen.Count), _workspace.Formatter.Size(chosen.Sum(r => r.Size ?? 0)));
            if (Rows.Count(r => r.Tracked) is > 0 and var tracked)
            {
                text += "  ·  " + L("con file tenuti da git, lasciate stare: %@", Number(tracked));
            }
            return Scanning ? L("Misura in corso…") + "  " + text : text;
        }
    }

    public bool CanTrash => !Scanning && !Trashing && ChosenRows.Count > 0;

    /// <summary>The project a folder belongs to, as the list names it: its path under the folder searched.</summary>
    public string ProjectName(CleanupRow row)
    {
        var path = row.Folder.Path;
        var sep = Path.DirectorySeparatorChar;
        if (row.Folder.Tool == "Xcode" && Path.GetFileName(Path.GetDirectoryName(path)) == "DerivedData"
            && path.Contains($"{sep}Library{sep}Developer{sep}Xcode{sep}", StringComparison.Ordinal))
        {
            return "DerivedData: " + BuildFolders.DerivedDataProject(Path.GetFileName(path));
        }
        var project = Paths.Standardize(row.Folder.Project);
        if (Paths.Same(project, Root))
        {
            return Paths.LastComponent(project);
        }
        return Paths.IsInside(project, Root) ? Path.GetRelativePath(Root, project) : Workspace.Abbreviate(project);
    }

    /// <summary>Show in Panel: the active panel goes to the folder.</summary>
    public void Reveal(CleanupRow row) => _workspace.RevealInPanel(row.Folder.Path);

    /// <summary>Moves the ticked folders to the Trash, after asking; those gone leave the list.</summary>
    public async Task<bool> Trash()
    {
        var chosen = ChosenRows;
        if (!CanTrash)
        {
            return false;
        }
        var bytes = _workspace.Formatter.Size(chosen.Sum(r => r.Size ?? 0));
        var tools = string.Join(", ", chosen.Select(r => r.Folder.Tool).Distinct().Order(StringComparer.Ordinal));
        var title = chosen.Count == 1
            ? L("Spostare «%@» nel Cestino?", Path.GetFileName(chosen[0].Folder.Path))
            : L("Spostare %@ cartelle nel Cestino?", _workspace.Formatter.Number(chosen.Count));
        if (!await Dialogs.Confirm(title, L("Liberano %@ quando il Cestino viene svuotato. %@ le rifà alla prossima installazione o build.", bytes, tools),
            Commands.Info(CommandId.Trash).Title))
        {
            return false;
        }
        Trashing = true;
        Changed?.Invoke();
        var trash = MoveToTrash;
        var gone = new List<CleanupRow>();
        string? failure = null;
        await Task.Run(() =>
        {
            foreach (var row in chosen)
            {
                try
                {
                    trash(row.Folder.Path);
                    gone.Add(row);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    failure = e.Message;
                }
            }
        });
        Trashing = false;
        Rows = Rows.Where(r => !gone.Contains(r)).ToList();
        Changed?.Invoke();
        _workspace.RefreshPanels();
        if (failure is not null)
        {
            await Dialogs.ShowError(failure);
        }
        return failure is null;
    }
}

/// <summary>
/// What the Change Attributes window shows and does: what the files share
/// fills the form; only what is changed is applied.
/// </summary>
/// <remarks>
/// As Bifora's <c>AttributesSheet.swift</c>, without Finder tags. The
/// permission bits are for macOS and Linux, the attributes for Windows; the
/// owner and the group change only on macOS and Linux, as an administrator
/// when that is needed, the system asking for the password.
/// </remarks>
public sealed class AttributesSession
{
    private readonly Action _done;
    private IReadOnlyList<Account>? _users;
    private IReadOnlyList<Account>? _groups;

    internal AttributesSession(IReadOnlyList<string> paths, Action done)
    {
        Files = paths;
        _done = done;
        Shared = ChangeAttributes.Shared(paths);
        HasFolders = paths.Any(Directory.Exists);
        var now = DateTime.Now;
        Modified = Shared.Modified?.ToLocalTime() ?? now;
        Created = Shared.Created?.ToLocalTime() ?? now;
        foreach (var bit in ChangeAttributes.PermissionBits)
        {
            Bits[bit] = Shared.Bits.GetValueOrDefault(bit);
        }
        foreach (var flag in ChangeAttributes.WindowsAttributes)
        {
            Flags[flag] = Shared.Attributes.GetValueOrDefault(flag);
        }
        Owner = Shared.Owner;
        Group = Shared.Group;
    }

    public IReadOnlyList<string> Files { get; }
    public SharedAttributes Shared { get; }
    public bool HasFolders { get; }

    public string Title => Files.Count == 1 ? L("Attributi di «%@»", Path.GetFileName(Files[0])) : L("Attributi di %d elementi", Files.Count);

    public bool ModifiedOn { get; set; }

    /// <summary>The date of modification to give, in local time.</summary>
    public DateTime Modified { get; set; }

    public bool CreatedOn { get; set; }

    /// <summary>The date of creation to give, in local time.</summary>
    public DateTime Created { get; set; }

    /// <summary>Linux cannot change when a file was created.</summary>
    public static bool CanSetCreated => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Permission bits and owners on macOS and Linux; attributes on Windows.</summary>
    public static bool HasPermissions => !OperatingSystem.IsWindows();

    /// <summary>The nine permission bits: true ticked, false not, null mixed (the files differ).</summary>
    public Dictionary<int, bool?> Bits { get; } = [];

    /// <summary>The attributes of Windows, in the same way.</summary>
    public Dictionary<FileAttributes, bool?> Flags { get; } = [];

    /// <summary>The user to give the files; null leaves each with its own.</summary>
    public uint? Owner { get; set; }

    /// <summary>The group to give the files; null leaves each with its own.</summary>
    public uint? Group { get; set; }

    public bool Recursive { get; set; }

    /// <summary>What went wrong the last time Apply was tried.</summary>
    public string? Error { get; private set; }

    /// <summary>The people who can own the files, the files' own and the current user always among them.</summary>
    public IReadOnlyList<Account> Users => _users ??= Account.Users(new[] { Shared.Owner, Account.CurrentUserId }.OfType<uint>().ToHashSet());

    public IReadOnlyList<Account> Groups => _groups ??= Account.Groups(new[] { Shared.Group }.OfType<uint>().ToHashSet());

    /// <summary>Both dates to now, ticked.</summary>
    public void SetNow()
    {
        Modified = Created = DateTime.Now;
        ModifiedOn = true;
        CreatedOn = CanSetCreated;
    }

    /// <summary>The permissions in octal, a <c>?</c> for a digit whose bits differ among the files: <c>6?0</c>.</summary>
    public string Octal
    {
        get
        {
            var digits = "";
            for (var group = 0; group < 3; group++)
            {
                var bits = ChangeAttributes.PermissionBits.Skip(group * 3).Take(3).ToList();
                digits += bits.Any(b => Bits[b] is null)
                    ? "?"
                    : bits.Sum(b => Bits[b] == true ? b >> ((2 - group) * 3) : 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return digits;
        }
    }

    /// <summary>Ticks the boxes of three octal digits (<c>755</c>); false, and nothing changed, when they are not.</summary>
    public bool SetOctal(string text)
    {
        var digits = text.Trim();
        if (digits.Length != 3 || digits.Any(c => c is < '0' or > '7'))
        {
            return false;
        }
        var mode = ((digits[0] - '0') << 6) | ((digits[1] - '0') << 3) | (digits[2] - '0');
        foreach (var bit in ChangeAttributes.PermissionBits)
        {
            Bits[bit] = (mode & bit) != 0;
        }
        return true;
    }

    /// <summary>What the form asks: only what differs from what the files share.</summary>
    public AttributeChange Change()
    {
        int set = 0, clear = 0;
        if (HasPermissions)
        {
            foreach (var (bit, state) in Bits)
            {
                var before = Shared.Bits.GetValueOrDefault(bit);
                if (state == true && before != true)
                {
                    set |= bit;
                }
                if (state == false && before != false)
                {
                    clear |= bit;
                }
            }
        }
        FileAttributes give = 0, take = 0;
        if (!HasPermissions)
        {
            foreach (var (flag, state) in Flags)
            {
                var before = Shared.Attributes.GetValueOrDefault(flag);
                if (state == true && before != true)
                {
                    give |= flag;
                }
                if (state == false && before != false)
                {
                    take |= flag;
                }
            }
        }
        return new AttributeChange
        {
            Modified = ModifiedOn ? Modified.ToUniversalTime() : null,
            Created = CreatedOn && CanSetCreated ? Created.ToUniversalTime() : null,
            SetBits = set,
            ClearBits = clear,
            SetAttributes = give,
            ClearAttributes = take,
            Owner = HasPermissions && Owner != Shared.Owner ? Owner : null,
            Group = HasPermissions && Group != Shared.Group ? Group : null,
            Recursive = HasFolders && Recursive,
        };
    }

    /// <summary>
    /// Applies the change; true when done and the window can close. When the
    /// owner or the group need an administrator, the rest is applied and
    /// <see cref="Error"/> says what was not.
    /// </summary>
    public bool Apply()
    {
        var change = Change();
        Error = null;
        if (change.IsEmpty)
        {
            return true;
        }
        try
        {
            ChangeAttributes.Apply(change, Files);
        }
        catch (Exception e) when (change.ChangesOwnership && ChangeAttributes.NeedsAdministrator(e))
        {
            // The rest as the user; the owner and the group as an
            // administrator, after the system asks for the password.
            try
            {
                ChangeAttributes.Apply(change.WithoutOwnership, Files);
                Error = ChangeOwnerAsAdministrator(change) switch
                {
                    AdministratorOutcome.Done => null,
                    AdministratorOutcome.Cancelled => L("Proprietario e gruppo non cambiati: %@", L("annullato")),
                    AdministratorOutcome.Failed failed => L("Proprietario e gruppo non cambiati: %@", failed.Message),
                    _ => L("Proprietario e gruppo non cambiati: %@", e.Message),
                };
            }
            catch (Exception other) when (other is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Error = other.Message;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error = e.Message;
        }
        _done();
        return Error is null;
    }

    /// <summary>Runs <c>chown</c> as an administrator: <c>osascript</c> on macOS, <c>pkexec</c> on Linux. The tests give one that only answers.</summary>
    public ProcessRunner AdministratorRunner { get; set; } = Processes.Run;

    /// <summary>The system this runs on, for the way to ask for an administrator.</summary>
    public PlatformKind Platform { get; set; } = CurrentPlatform.Instance.Kind;

    private AdministratorOutcome ChangeOwnerAsAdministrator(AttributeChange change)
    {
        if (ChangeAttributes.ChownArguments(change, Files) is not { } arguments)
        {
            return new AdministratorOutcome.Done();
        }
        var what = Files.Count == 1 ? "«" + Path.GetFileName(Files[0]) + "»" : L("%d elementi", Files.Count);
        return Administrator.ChangeOwner(Platform, arguments, L("Trifora deve cambiare proprietario o gruppo di %@.", what), AdministratorRunner);
    }
}
