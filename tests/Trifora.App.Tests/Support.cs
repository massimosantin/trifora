using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Answers the questions of the workspace as a test says, and remembers them.</summary>
internal sealed class FakeDialogs : IDialogs
{
    public Queue<string?> Texts { get; } = [];
    public Queue<bool> Confirmations { get; } = [];
    public Queue<FileOperation.ConflictChoice> Conflicts { get; } = [];
    public List<string> Asked { get; } = [];
    public List<string> Errors { get; } = [];
    public int Beeps { get; private set; }

    /// <summary>The list the last prompt offered, and how it takes one off.</summary>
    public (IReadOnlyList<string>? History, Action<string>? Forget) LastList { get; private set; }

    public Task<string?> AskText(string title, string message, string initial, string okTitle, bool selectBaseName = false,
        IReadOnlyList<string>? history = null, Action<string>? forget = null)
    {
        Asked.Add($"{title}|{message}|{initial}");
        LastList = (history, forget);
        return Task.FromResult(Texts.Count > 0 ? Texts.Dequeue() : null);
    }

    public Task<bool> Confirm(string title, string message, string okTitle, bool destructive = false)
    {
        Asked.Add(title);
        return Task.FromResult(Confirmations.Count > 0 && Confirmations.Dequeue());
    }

    public Task<FileOperation.ConflictChoice> AskConflict(string name, string folder, string existing, string incoming)
    {
        Asked.Add("conflict:" + name);
        return Task.FromResult(Conflicts.Count > 0 ? Conflicts.Dequeue() : FileOperation.ConflictChoice.Cancel);
    }

    public Task<FileOperation.ErrorChoice> AskError(string name, string message)
    {
        Errors.Add(name + ": " + message);
        return Task.FromResult(FileOperation.ErrorChoice.Skip);
    }

    public Task<FileOperation.TrashChoice> AskTrashFailed(string name, string message) => Task.FromResult(FileOperation.TrashChoice.Skip);

    public Task ShowError(string message)
    {
        Errors.Add(message);
        return Task.CompletedTask;
    }

    public List<string> Told { get; } = [];

    public Task Inform(string title, string message)
    {
        Told.Add(title);
        return Task.CompletedTask;
    }

    public Queue<string?> Passwords { get; } = [];

    public Task<string?> AskPassword(string title, string message, bool confirming = false)
    {
        Asked.Add("password:" + message);
        return Task.FromResult(Passwords.Count > 0 ? Passwords.Dequeue() : null);
    }

    /// <summary>The In Background action of the last progress sheet, to press it.</summary>
    public Action? LastToBackground { get; private set; }

    public IProgressSheet BeginProgress(string title, Action cancel, Action? toBackground = null)
    {
        LastToBackground = toBackground;
        return new NoProgress();
    }

    /// <summary>Whether the next prompts answer with In Background.</summary>
    public bool InBackground { get; set; }

    public Task<TextOrBackground?> AskTextOrBackground(string title, string message, string initial, string okTitle)
    {
        Asked.Add($"{title}|{message}|{initial}");
        var text = Texts.Count > 0 ? Texts.Dequeue() : null;
        return Task.FromResult(text is null ? null : new TextOrBackground(text, InBackground));
    }

    public void Beep() => Beeps++;

    /// <summary>The answers to the questions with several of them, by index; -1 when the queue is empty.</summary>
    public Queue<int> Choices { get; } = [];

    public Task<int> Choose(string title, string message, IReadOnlyList<string> answers)
    {
        Asked.Add("choose:" + title + "|" + message);
        return Task.FromResult(Choices.Count > 0 ? Choices.Dequeue() : -1);
    }

    private sealed class NoProgress : IProgressSheet
    {
        public void Update(FileOperation.Progress progress)
        {
        }

        public void Close()
        {
        }
    }
}

/// <summary>A folder tree for a test, and a workspace with both panels in it.</summary>
internal sealed class Bench : IDisposable
{
    public Bench(Action<Bench>? setup = null, Trifora.Platform.IPlatform? platform = null)
    {
        Root = Paths.Standardize(Directory.CreateTempSubdirectory("TriforaApp-").FullName);
        Directory.CreateDirectory(Path.Combine(Root, "left"));
        Directory.CreateDirectory(Path.Combine(Root, "right"));
        setup?.Invoke(this);
        var settings = new AppSettings
        {
            Left = new SavedSide([new SavedTab(Path.Combine(Root, "left"))]),
            Right = new SavedSide([new SavedTab(Path.Combine(Root, "right"))]),
            // Off in a fresh installation: on here, for the tests of what it shows.
            ShowsGit = true,
        };
        Workspace = new Workspace(settings, Dialogs, platform ?? Trifora.Platform.CurrentPlatform.Instance, action => Dispatcher.UIThread.Post(action));
        // A test never opens the browser: in an SSH session with no display xdg-open waits for good.
        Workspace.OpenAddress = OpenedAddresses.Add;
        // Nor reads the user's login shell to find kubectl: none, unless a test gives one.
        Workspace.Remote.Kubectl = (null, new Dictionary<string, string>());
        Workspace.Start();
    }

    /// <summary>The web addresses the workspace opened.</summary>
    public List<string> OpenedAddresses { get; } = [];

    public string Root { get; }
    public FakeDialogs Dialogs { get; } = new();
    public Workspace Workspace { get; }
    public FilePanel Left => Workspace.Left;
    public FilePanel Right => Workspace.Right;

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string File(string relative, string content = "x")
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    public string Dir(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    public static IReadOnlyList<string> Names(FilePanel panel) => panel.Items.Select(i => i.Name).ToList();

    /// <summary>Runs the dispatcher until <paramref name="condition"/> holds, or fails after a few seconds.</summary>
    public static async Task WaitFor(Func<bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not come true in time.");
            }
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    public void Dispose()
    {
        Workspace.Dispose();
        try
        {
            FileOperation.DeleteItem(Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
