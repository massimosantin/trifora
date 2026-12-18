using Avalonia.Controls;
using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>The windows of Git, and its items in the right-click menu of a row.</summary>
public sealed partial class MainWindow
{
    private void ShowGitWindow(UiRequest request)
    {
        switch (request)
        {
            case UiRequest.GitCommit when _workspace.GitCommitSession is { } commit:
                _ = new CommitWindow(commit).ShowDialog(this);
                break;
            case UiRequest.GitDiff when _workspace.GitDiffSession is { } diff:
                new DiffWindow(_workspace, diff).Show(this);
                break;
            case UiRequest.GitBlame when _workspace.GitBlameSession is { } blame:
                new BlameWindow(_workspace, blame).Show(this);
                break;
            case UiRequest.GitStatus when _workspace.GitStatusSession is { } status:
                new GitStatusWindow(_workspace, status).Show(this);
                break;
            case UiRequest.GitHistory when _workspace.GitHistorySession is { } history:
                new GitHistoryWindow(_workspace, history).Show(this);
                break;
            case UiRequest.GitMerge when _workspace.MergeSession is { } merge:
                new MergeWindow(_workspace, merge).Show(this);
                break;
        }
    }

    /// <summary>The Git submenu of a row inside a repository: Stage, Unstage, Discard Changes, Stash Chosen Files, Show Diff, Show History, Blame, Open on the Remote's Website, Add to .gitignore, Stop Tracking, Resolve Conflict.</summary>
    private void AddGitItems(List<Control> items)
    {
        if (_workspace.GitLocationOf(_workspace.Active) is null || _workspace.Active.InArchive)
        {
            return;
        }
        MenuItem Command(CommandId id) => PaneView.Item(Commands.Info(id).Title, () => _ = Run(id), _workspace.CanExecute(id));
        items.Add(new Separator());
        items.Add(new MenuItem
        {
            Header = "Git",
            ItemsSource = new List<Control>
            {
                Command(CommandId.GitStage), Command(CommandId.GitUnstage), Command(CommandId.GitDiscard), Command(CommandId.GitStashChosen),
                Command(CommandId.GitDiff), Command(CommandId.GitHistory), Command(CommandId.GitBlame), Command(CommandId.GitOpenOnSite),
                Command(CommandId.GitIgnore), Command(CommandId.GitUntrack), Command(CommandId.GitResolveConflict),
            },
        });
    }
}
