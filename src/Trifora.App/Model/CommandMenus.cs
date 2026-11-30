using Avalonia.Input;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>The menus made each time they open, from what is around the active panel.</summary>
public enum DynamicMenu
{
    /// <summary>Commands → My Commands: the user's own, then Edit Commands….</summary>
    UserCommands,
    /// <summary>Commands → Project Commands: the scripts and targets of the project files.</summary>
    ProjectCommands,
    /// <summary>Commands → Kubernetes → Running Port-forwards: each one, with an item that stops it.</summary>
    PortForwards,
}

/// <summary>An entry of a menu whose items are made when it opens.</summary>
public sealed record DynamicSubmenuEntry(string Title, DynamicMenu Menu) : MenuEntry;

/// <summary>One item of a menu made when it opens: a command to run, a header, a separator or a submenu.</summary>
/// <param name="Tip">What the tooltip says: the command line it runs.</param>
public sealed record MenuAction(
    string Title,
    Func<Task>? Run = null,
    string? Tip = null,
    KeyGesture? Gesture = null,
    bool IsHeader = false,
    IReadOnlyList<MenuAction>? Items = null,
    bool Enabled = true)
{
    public bool IsSeparator => Title.Length == 0 && Run is null && Items is null;

    public static MenuAction Separator { get; } = new("");
}

/// <summary>The keys of the user's first nine commands: ⌃⌥1…9 on macOS as in Bifora, Alt+Shift+1…9 on Windows and Linux.</summary>
public static class UserCommandKeys
{
    public const int Count = 9;

    private static readonly Key[] Digits = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8, Key.D9];

    /// <summary>The command of the user's command at <paramref name="index"/> (from 0); null past the ninth.</summary>
    public static CommandId? Command(int index) => index is >= 0 and < Count ? CommandId.UserCommand1 + index : null;

    /// <summary>The index of the user's command a command stands for; null for the others.</summary>
    public static int? Index(CommandId id) => id is >= CommandId.UserCommand1 and <= CommandId.UserCommand9 ? id - CommandId.UserCommand1 : null;

    /// <summary>The nine commands, hidden from the menus: My Commands lists them by their names.</summary>
    public static IEnumerable<CommandInfo> Infos()
    {
        for (var i = 0; i < Count; i++)
        {
            yield return new CommandInfo(CommandId.UserCommand1 + i, L("Comandi personali") + " " + (i + 1),
                new KeyGesture(Digits[i], KeyModifiers.Control | KeyModifiers.Alt), new KeyGesture(Digits[i], KeyModifiers.Alt | KeyModifiers.Shift), Hidden: true);
        }
    }
}
