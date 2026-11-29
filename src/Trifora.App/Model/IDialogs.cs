using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>A progress sheet: shown only if the operation takes more than a moment.</summary>
public interface IProgressSheet
{
    void Update(FileOperation.Progress progress);
    void Close();
}

/// <summary>
/// The questions Trifora asks. The window shows them as dialogs; the tests
/// answer them without a screen.
/// </summary>
public interface IDialogs
{
    /// <summary>A line of text, or null when cancelled.</summary>
    Task<string?> AskText(string title, string message, string initial, string okTitle, bool selectBaseName = false);

    Task<bool> Confirm(string title, string message, string okTitle, bool destructive = false);

    Task<FileOperation.ConflictChoice> AskConflict(string name, string folder, string existing, string incoming);

    Task<FileOperation.ErrorChoice> AskError(string name, string message);

    Task<FileOperation.TrashChoice> AskTrashFailed(string name, string message);

    Task ShowError(string message);

    /// <summary>Tells something that needs no answer.</summary>
    Task Inform(string title, string message);

    /// <summary>A password, or null when cancelled; with <paramref name="confirming"/> it is typed twice, until the two agree.</summary>
    Task<string?> AskPassword(string title, string message, bool confirming = false);

    IProgressSheet BeginProgress(string title, Action cancel);

    void Beep();
}
