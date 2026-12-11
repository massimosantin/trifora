using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>A progress sheet: shown only if the operation takes more than a moment.</summary>
public interface IProgressSheet
{
    void Update(FileOperation.Progress progress);
    void Close();
}

/// <summary>What a prompt that can send its operation to the background returns.</summary>
public sealed record TextOrBackground(string Text, bool Background);

/// <summary>
/// The questions Trifora asks. The window shows them as dialogs; the tests
/// answer them without a screen.
/// </summary>
public interface IDialogs
{
    /// <summary>A line of text, or null when cancelled.</summary>
    /// <remarks>
    /// With a <paramref name="history"/> the field lists the answers of before
    /// and completes what is typed; a button takes the one shown off the list,
    /// with <paramref name="forget"/>.
    /// </remarks>
    Task<string?> AskText(string title, string message, string initial, string okTitle, bool selectBaseName = false,
        IReadOnlyList<string>? history = null, Action<string>? forget = null);

    Task<bool> Confirm(string title, string message, string okTitle, bool destructive = false);

    Task<FileOperation.ConflictChoice> AskConflict(string name, string folder, string existing, string incoming);

    Task<FileOperation.ErrorChoice> AskError(string name, string message);

    Task<FileOperation.TrashChoice> AskTrashFailed(string name, string message);

    Task ShowError(string message);

    /// <summary>Tells something that needs no answer.</summary>
    Task Inform(string title, string message);

    /// <summary>A password, or null when cancelled; with <paramref name="confirming"/> it is typed twice, until the two agree.</summary>
    Task<string?> AskPassword(string title, string message, bool confirming = false);

    /// <param name="toBackground">Given when the operation can go on in the background: the sheet offers it.</param>
    IProgressSheet BeginProgress(string title, Action cancel, Action? toBackground = null);

    /// <summary>A line of text with an In Background button next to OK; null when cancelled.</summary>
    Task<TextOrBackground?> AskTextOrBackground(string title, string message, string initial, string okTitle);

    void Beep();

    /// <summary>
    /// A question with several answers, the first of them chosen by Return; the
    /// index of the one chosen, -1 when the question is closed or Esc is pressed.
    /// </summary>
    Task<int> Choose(string title, string message, IReadOnlyList<string> answers) => Task.FromResult(-1);
}
