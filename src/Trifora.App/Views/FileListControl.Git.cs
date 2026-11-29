using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// The Git column after the name (the letters of <c>git status</c>, a dot
/// for a folder with changes inside), ignored files dimmed, and the yellow
/// background of the files changed lately.
/// </summary>
/// <remarks>As Bifora's Git column in <c>PanelViewController.swift</c> and <c>GitText</c>.</remarks>
public sealed partial class FileListControl
{
    private const double GitWidth = 30;

    /// <summary>What git says about a row; null outside a repository, and then the column is not there.</summary>
    public Func<FileItem, GitRowState?>? GitState { get; set; }

    /// <summary>Whether a row was changed lately, and what its tooltip says then.</summary>
    public Func<FileItem, bool>? IsRecent { get; set; }

    public Func<FileItem, string>? RecentDescription { get; set; }

    /// <summary>Whether the Git column is shown: inside a repository whose state is known.</summary>
    public bool ShowsGit
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateVisual();
            }
        }
    }

    private double GitColumnWidth => ShowsGit ? GitWidth : 0;

    private bool IsIgnored(FileItem item) => ShowsGit && GitState?.Invoke(item)?.Entry?.Kind == GitStateKind.Ignored;

    private void InitializeGit() => PointerMoved += (_, e) => UpdateGitToolTip(e.GetPosition(this));

    private void DrawGitHeader(DrawingContext context, Palette palette, double nameWidth)
    {
        if (!ShowsGit)
        {
            return;
        }
        var line = new Pen(palette.Brush(ThemeRole.Dimmed), 0.5);
        DrawText(context, "Git", new Point(nameWidth, (HeaderHeight - _fontSize * 1.3) / 2), palette.Brush(ThemeRole.Dimmed), GitWidth, TextAlignment.Center, small: true);
        context.DrawLine(line, new Point(nameWidth, 3), new Point(nameWidth, HeaderHeight - 3));
    }

    private void DrawRecent(DrawingContext context, Palette palette, FileItem item, Rect rowRect)
    {
        if (IsRecent?.Invoke(item) == true)
        {
            context.DrawRectangle(palette.Brush(ThemeRole.Recent), null, rowRect, 3, 3);
        }
    }

    private void DrawGitBadge(DrawingContext context, Palette palette, FileItem item, double y, double nameWidth)
    {
        if (!ShowsGit || item.IsParentEntry)
        {
            return;
        }
        var pieces = GitTexts.Badge(GitState?.Invoke(item));
        if (pieces.Count == 0)
        {
            return;
        }
        var texts = pieces.Select(p => new FormattedText(p.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(_typeface.FontFamily, FontStyle.Normal, FontWeight.Bold), _fontSize - 1, GitMenus.Brush(palette, p.Tone))).ToList();
        var width = texts.Sum(t => t.Width);
        var x = nameWidth + (GitWidth - width) / 2;
        foreach (var text in texts)
        {
            context.DrawText(text, new Point(x, y + (_rowHeight - text.Height) / 2));
            x += text.Width;
        }
    }

    /// <summary>Over a mark: what it means; over the name of a secret: why; over a row changed lately: when.</summary>
    private void UpdateGitToolTip(Point point)
    {
        string? tip = null;
        var row = RowAt(point);
        if (row >= 0 && _panel is { } panel && row < panel.Items.Count)
        {
            var item = panel.Items[row];
            var nameWidth = Columns()[0].Width;
            if (ShowsGit && point.X >= nameWidth && point.X < nameWidth + GitWidth && GitState?.Invoke(item) is { } state)
            {
                tip = GitTexts.Description(state);
            }
            else if (point.X < nameWidth && SecretToolTip(item) is { } secret)
            {
                tip = secret;
            }
            else if (point.X < nameWidth && IsRecent?.Invoke(item) == true)
            {
                tip = RecentDescription?.Invoke(item);
            }
        }
        if (!Equals(ToolTip.GetTip(this), tip))
        {
            ToolTip.SetTip(this, tip);
        }
    }
}
