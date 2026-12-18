using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Iciclecreek.Terminal;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>Which keys the terminal leaves to Trifora while it has the keyboard.</summary>
public static class TerminalKeys
{
    /// <summary>
    /// Whether a key pressed in the terminal is Trifora's rather than the
    /// program's. The terminal's own commands always are (Ctrl+O aside: at
    /// the prompt it goes back to the panels, in a program it is the
    /// program's). On macOS, as in Bifora, every key with Command is the
    /// app's and every other one the program's, menu keys included. On
    /// Windows and Linux, as in their terminals, a command of Trifora's on
    /// Ctrl+Shift with a letter or digit is the app's, except Ctrl+Shift+C, V
    /// and A, which copy, paste and select in the terminal; and Alt+F4. The
    /// keys of git are Trifora's only with <paramref name="git"/>.
    /// </summary>
    public static bool BelongToApp(Key key, KeyModifiers modifiers, bool git = true)
    {
        if (key == Key.O && modifiers == KeyModifiers.Control)
        {
            return false;
        }
        if (Commands.ForGesture(key, modifiers) is CommandId.ToggleTerminal or CommandId.ToggleOutput or CommandId.TerminalOrPanels
            or CommandId.TerminalFullWindow or CommandId.DetachTerminal)
        {
            return true;
        }
        if (OperatingSystem.IsMacOS())
        {
            return modifiers.HasFlag(KeyModifiers.Meta);
        }
        if (modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key is (>= Key.A and <= Key.Z) or (>= Key.D0 and <= Key.D9))
        {
            return key is not (Key.C or Key.V or Key.A) && Commands.ForGesture(key, modifiers, git) is not null;
        }
        return key == Key.F4 && modifiers == KeyModifiers.Alt;
    }

    /// <summary>
    /// The text an Option key types on macOS, where Option is not Meta: Option+5
    /// on an Italian keyboard is "[". Null for keys that are not text (arrows,
    /// Return…) and for a dead key, which the input method then composes.
    /// </summary>
    public static string? OptionText(Key key, KeyModifiers modifiers, string? symbol)
    {
        if (!OperatingSystem.IsMacOS() || modifiers is not (KeyModifiers.Alt or (KeyModifiers.Alt | KeyModifiers.Shift)))
        {
            return null;
        }
        if (key is Key.Enter or Key.Back or Key.Tab or Key.Escape or Key.Delete or Key.Insert or Key.Home or Key.End
            or Key.PageUp or Key.PageDown or Key.Left or Key.Right or Key.Up or Key.Down or (>= Key.F1 and <= Key.F24))
        {
            return null;
        }
        return symbol is { Length: > 0 } text && !text.Any(char.IsControl) ? text : null;
    }
}

/// <summary>
/// The screen of a shell: Iciclecreek's terminal view with the keys Trifora
/// needs. With the keyboard it takes every key but those of
/// <see cref="TerminalKeys.BelongToApp"/>; Ctrl+O at an idle prompt goes
/// back to the panels; on macOS Option types its character.
/// </summary>
public sealed class TriforaTerminalView : TerminalView
{
    public TriforaTerminalView(TerminalSession session)
    {
        Session = session;
        // The shell is the session's: the view never starts one of its own.
        Process = "";
        Focusable = true;
        CursorBlink = true;
    }

    public TerminalSession Session { get; }

    /// <summary>Ctrl+O at an idle prompt.</summary>
    public Action? Leave { get; set; }

    /// <summary>Whether the git features are on, and their keys Trifora's.</summary>
    public Func<bool>? GitKeys { get; set; }

    /// <summary>Whether the connection of the session is shown here.</summary>
    public bool Attached { get; set; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (TerminalKeys.BelongToApp(e.Key, e.KeyModifiers, GitKeys?.Invoke() != false))
        {
            // Not handled: it goes on to the window and its commands.
            return;
        }
        if (e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control && Leave is { } leave && Session.IsIdle)
        {
            e.Handled = true;
            leave();
            return;
        }
        if (OperatingSystem.IsMacOS() && (e.KeyModifiers & (KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Meta)) == KeyModifiers.Alt)
        {
            if (TerminalKeys.OptionText(e.Key, e.KeyModifiers, e.KeySymbol) is { } text)
            {
                e.Handled = true;
                _ = SendInputAsync(text);
                return;
            }
            if (e.KeySymbol is not { Length: > 0 })
            {
                // A dead key (Option+E, Option+U…): left to the input method, which composes the letter.
                return;
            }
        }
        base.OnKeyDown(e);
    }

    /// <summary>What the screen shows, line by line, trailing spaces taken off: for the tests.</summary>
    public string Text
    {
        get
        {
            var buffer = Terminal?.Buffer;
            if (buffer is null)
            {
                return "";
            }
            var text = new StringBuilder();
            for (var y = 0; y < buffer.Lines.Length; y++)
            {
                if (buffer.Lines[y] is { } line)
                {
                    text.Append(line.TranslateToString(true).TrimEnd()).Append('\n');
                }
            }
            return text.ToString().Trim('\n');
        }
    }
}

/// <summary>
/// The pane under the panels with the terminal: a bar with the shell's place,
/// the detach, zoom and close buttons, and the screen of the shell of the
/// active panel's place; the others are kept, hidden, while they run.
/// </summary>
/// <remarks>The <c>TerminalPane</c> of Bifora's <c>EmbeddedTerminal.swift</c>.</remarks>
public sealed class TerminalPane : Border
{
    private readonly Workspace _workspace;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _holder = new();
    private readonly Dictionary<TerminalSession, TriforaTerminalView> _views = [];
    private Palette _palette = Palette.Current(global::Trifora.Core.Theme.System);
    private FontFamily _font = FontFamily.Default;
    private double _fontSize = 12;

    public TerminalPane(Workspace workspace)
    {
        _workspace = workspace;
        CloseButton = BarButton("✕", L("Nascondi il terminale"));
        CloseButton.Click += (_, _) => _workspace.HideBottom();
        ZoomButton = BarButton("⤢", ZoomTip);
        ZoomButton.Click += (_, _) => _workspace.ToggleTerminalFullWindow();
        DetachButton = BarButton("⧉", L("Sposta questa shell in una finestra sua; qui ne parte un'altra"));
        DetachButton.Click += (_, _) => _workspace.DetachTerminal();
        var bar = new DockPanel { Height = OutputView.HeaderHeight, Margin = new Thickness(8, 0, 4, 0) };
        foreach (var button in new[] { CloseButton, ZoomButton, DetachButton })
        {
            DockPanel.SetDock(button, Dock.Right);
            bar.Children.Add(button);
        }
        bar.Children.Add(_title);
        var separator = new Border { Height = 1, Background = new SolidColorBrush(Colors.Gray, 0.35) };
        DockPanel.SetDock(separator, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        _holder.Margin = new Thickness(4, 0, 0, 0);
        Child = new DockPanel { Children = { separator, bar, _holder } };
    }

    public Button CloseButton { get; }

    public Button ZoomButton { get; }

    public Button DetachButton { get; }

    /// <summary>The screen of the shell shown.</summary>
    public TriforaTerminalView? CurrentView => _workspace.CurrentTerminal is { } session && _views.TryGetValue(session, out var view) ? view : null;

    /// <summary>What the bar says.</summary>
    public string Title => _title.Text ?? "";

    private static string ZoomTip => OperatingSystem.IsMacOS()
        ? L("Terminale a tutta finestra, e ritorno (⌃⌥O)")
        : L("Terminale a tutta finestra, e ritorno (⌃⌥O)").Replace("⌃⌥O", "F11", StringComparison.Ordinal);

    private static Button BarButton(string glyph, string tip)
    {
        var button = new Button
        {
            Content = glyph,
            FontSize = 12,
            Padding = new Thickness(6, 1),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            Focusable = false,
        };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    /// <summary>Shows the shell of the workspace, its screen made and connected when it is ready.</summary>
    public void Update()
    {
        if (_workspace.CurrentTerminal is { } session)
        {
            if (!_views.TryGetValue(session, out var view))
            {
                view = MakeView(session);
            }
            if (!view.Attached && session.Connection is { } connection && session.IsRunning)
            {
                view.Attached = true;
                view.AttachConnection(connection);
            }
        }
        foreach (var (owner, view) in _views.ToList())
        {
            // The screen of a shell that ended and is no longer shown goes.
            if (owner != _workspace.CurrentTerminal && !owner.IsRunning)
            {
                _views.Remove(owner);
                _holder.Children.Remove(view);
                continue;
            }
            view.IsVisible = owner == _workspace.CurrentTerminal;
        }
        _title.Text = _workspace.CurrentTerminal?.Title ?? "";
        ToolTip.SetTip(_title, _title.Text);
        ZoomButton.Content = _workspace.TerminalFullWindow ? "⤡" : "⤢";
    }

    private TriforaTerminalView MakeView(TerminalSession session)
    {
        var view = new TriforaTerminalView(session) { Leave = _workspace.LeaveTerminal, GitKeys = () => _workspace.Settings.ShowsGit };
        Style(view);
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property == TerminalView.CurrentDirectoryProperty && view.CurrentDirectory is { } folder)
            {
                session.Report(folder);
            }
        };
        view.ShellStateChanged += (_, e) => session.Marked(e.NewState switch
        {
            XTerm.Common.ShellState.Prompt => ShellMark.Prompt,
            XTerm.Common.ShellState.Input => ShellMark.Input,
            XTerm.Common.ShellState.Running => ShellMark.Running,
            _ => ShellMark.Unknown,
        });
        view.WritingMessage += (_, message) =>
        {
            if (message.Kind == TerminalMessageKind.ProcessExited)
            {
                message.Text = "[" + L("Shell terminata: Invio nella riga di comando ne apre un'altra") + "]";
            }
        };
        view.GotFocus += (_, _) => _workspace.TerminalHasFocus = true;
        view.LostFocus += (_, _) => _workspace.TerminalHasFocus = false;
        _views[session] = view;
        _holder.Children.Add(view);
        return view;
    }

    private void Style(TriforaTerminalView view)
    {
        view.Background = _palette.Brush(ThemeRole.OutputBackground);
        view.Foreground = _palette.Brush(ThemeRole.OutputText);
        view.CursorColor = _palette.Color(ThemeRole.OutputCommand);
        view.FontFamily = _font;
        view.FontSize = _fontSize;
    }

    /// <summary>The size in characters of the screen shown, once laid out: a new shell starts with it.</summary>
    public (int Columns, int Rows)? ScreenSize()
    {
        if (CurrentView is not { } view)
        {
            return null;
        }
        view.UpdateLayout();
        return view.Terminal is { Cols: > 1, Rows: > 1 } terminal ? (terminal.Cols, terminal.Rows) : null;
    }

    /// <summary>Lets go of every connection: the window is closing, and the shells are about to end.</summary>
    public void DetachAll()
    {
        foreach (var view in _views.Values.Where(v => v.Attached))
        {
            view.DetachConnection();
            view.Attached = false;
        }
    }

    /// <summary>Gives the keyboard to the shell shown.</summary>
    public void FocusTerminal() => CurrentView?.Focus();

    /// <summary>Takes the screen of <paramref name="session"/> out of the pane, for a window of its own.</summary>
    public TriforaTerminalView? TakeOut(TerminalSession session)
    {
        if (!_views.Remove(session, out var view))
        {
            return null;
        }
        view.BeginReparent();
        _holder.Children.Remove(view);
        view.Leave = null;
        return view;
    }

    public void ApplyAppearance(Palette palette, FontFamily font, double size)
    {
        _palette = palette;
        _font = font;
        _fontSize = size;
        Background = palette.Brush(ThemeRole.OutputBackground);
        _title.Foreground = palette.Brush(ThemeRole.Dimmed);
        foreach (var button in new[] { CloseButton, ZoomButton, DetachButton })
        {
            button.Foreground = palette.Brush(ThemeRole.OutputText);
        }
        foreach (var view in _views.Values)
        {
            Style(view);
        }
    }
}

/// <summary>
/// A shell detached from the pane under the panels: it goes on in a window of
/// its own, titled with its place, no longer tied to a panel, until it ends or
/// the window is closed.
/// </summary>
public sealed class DetachedTerminalWindow : Window
{
    private static readonly List<DetachedTerminalWindow> Open = [];

    public DetachedTerminalWindow(TriforaTerminalView view, Size size)
    {
        View = view;
        Width = Math.Max(size.Width, 640);
        Height = Math.Max(size.Height, 360);
        MinWidth = 320;
        MinHeight = 160;
        Background = view.Background;
        Content = new Border { Padding = new Thickness(4, 2, 0, 0), Child = view };
        view.EndReparent();
        var session = view.Session;
        UpdateTitle();
        session.FolderReported += (_, _) => Dispatcher.UIThread.Post(UpdateTitle);
        session.Ended += _ => Dispatcher.UIThread.Post(Close);
        Opened += (_, _) => view.Focus();
        Closed += (_, _) =>
        {
            // Closing the window ends its shell.
            Open.Remove(this);
            View.DetachConnection();
            session.Close();
        };
        Open.Add(this);
    }

    public TriforaTerminalView View { get; }

    /// <summary>The windows open now, the last one last: for the tests and for quitting.</summary>
    public static IReadOnlyList<DetachedTerminalWindow> All => Open;

    private void UpdateTitle() => Title = View.Session.Title;
}
