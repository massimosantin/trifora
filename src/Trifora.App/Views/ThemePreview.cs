using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// A small panel drawn with the theme in use and the fonts chosen: the bar
/// of the active panel, a few rows (a folder, the cursor, a selected file, a
/// hidden one, a secret, names coloured by their kind, git letters, one
/// changed lately), the
/// command line and a line of code.
/// </summary>
/// <remarks>As Bifora's <c>ThemePreviewView</c> in <c>AppearanceSettings.swift</c>.</remarks>
public sealed class ThemePreview : Control
{
    private readonly Func<Palette> _palette;
    private readonly AppSettings _settings;

    public ThemePreview(Func<Palette> palette, AppSettings settings, double height)
    {
        _palette = palette;
        _settings = settings;
        Width = 420;
        Height = height;
        ClipToBounds = true;
    }

    private static FormattedText Text(string text, Typeface typeface, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);

    private static Typeface Face(string? family, string fallback, FontWeight weight = FontWeight.Normal) =>
        new(new FontFamily(FontCheck.Usable(family) ?? fallback), FontStyle.Normal, weight);

    public override void Render(DrawingContext context)
    {
        var palette = _palette();
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(palette.Brush(ThemeRole.PanelBackground), bounds);

        var panelFace = FontCheck.Usable(_settings.PanelFont) is { Length: > 0 } family ? new Typeface(family) : new Typeface(FontFamily.Default);
        var panelSize = Math.Clamp(_settings.PanelFontSize, 8, 40);
        var rowHeight = Math.Ceiling(panelSize * 1.55);
        var mono = MainWindow.DefaultMonospace();

        // The bar of the active panel: a line under the path, or the theme's band (PaneView.Refresh).
        var bar = new Rect(0, 0, bounds.Width, 22);
        context.FillRectangle(palette.Brush(ThemeRole.HeaderActive), palette.HeaderIsLine ? new Rect(0, bar.Bottom - 2, bar.Width, 2) : bar);
        var barFace = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var barText = palette.Brush(palette.HeaderIsLine ? ThemeRole.Text : ThemeRole.HeaderText);
        context.DrawText(Text("~/projects/trifora", barFace, 12, barText), new Point(8, 4));
        var branch = Text("main ●2", barFace, 12, barText);
        context.DrawText(branch, new Point(bounds.Width - branch.Width - 8, 4));

        IBrush Named(string name) => palette.FileBrush(name, false) ?? palette.Brush(ThemeRole.Text);
        (string Name, IBrush Brush, string? Letter, IBrush? LetterBrush)[] rows =
        [
            ("Sources", palette.Brush(ThemeRole.Folder), null, null),
            ("README.md", Named("README.md"), "M", palette.Brush(ThemeRole.GitUnstaged)),
            ("release.zip", Named("release.zip"), "U", palette.Brush(ThemeRole.GitConflict)),
            ("build.sh", Named("build.sh"), null, null),
            ("Trifora.slnx", palette.Brush(ThemeRole.Marked), "A", palette.Brush(ThemeRole.GitStaged)),
            (".env", palette.Brush(ThemeRole.Secret), "?", palette.Brush(ThemeRole.GitUnstaged)),
            (".gitignore", palette.Brush(ThemeRole.Dimmed), null, null),
        ];
        var y = bar.Bottom + 2;
        var letterFace = Face(null, mono, FontWeight.SemiBold);
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var rect = new Rect(1.5, y + 0.5, Math.Max(0, bounds.Width - 3), rowHeight - 1);
            if (index == 1)
            {
                FileListControl.DrawCursor(context, palette, rect, active: true);
            }
            else if (index == 3)
            {
                context.DrawRectangle(palette.Brush(ThemeRole.Recent), null, rect, 3, 3);
            }
            var name = Text(row.Name, panelFace, panelSize, row.Brush);
            context.DrawText(name, new Point(10, y + (rowHeight - name.Height) / 2));
            if (row.Letter is { } letter && row.LetterBrush is { } letterBrush)
            {
                var mark = Text(letter, letterFace, 11, letterBrush);
                context.DrawText(mark, new Point(170, y + (rowHeight - mark.Height) / 2));
            }
            y += rowHeight;
            if (y > bounds.Height - 44 - rowHeight)
            {
                break;
            }
        }

        // The command line and a line of code.
        var command = new Rect(0, bounds.Height - 42, bounds.Width, 20);
        context.FillRectangle(palette.Brush(ThemeRole.CommandBackground), command);
        var commandFace = Face(_settings.CommandFont, mono);
        var prompt = Text("~/projects/trifora ❯ git status", commandFace, Math.Min(13, _settings.CommandFontSize), palette.Brush(ThemeRole.CommandText));
        context.DrawText(prompt, new Point(8, command.Y + (command.Height - prompt.Height) / 2));

        var code = new Rect(0, bounds.Height - 22, bounds.Width, 22);
        context.FillRectangle(palette.Brush(ThemeRole.ViewerBackground), code);
        var codeFace = Face(_settings.ViewerFont, mono);
        var x = 8.0;
        foreach (var (text, role) in new[]
        {
            ("let", ThemeRole.SyntaxKeyword), (" size = ", ThemeRole.ViewerText), ("42", ThemeRole.SyntaxNumber),
            (" ", ThemeRole.ViewerText), ("// ", ThemeRole.SyntaxComment), ("\"points\"", ThemeRole.SyntaxString),
        })
        {
            var piece = Text(text, codeFace, 12, palette.Brush(role));
            context.DrawText(piece, new Point(x, code.Y + (code.Height - piece.Height) / 2));
            x += piece.WidthIncludingTrailingWhitespace;
        }
        context.DrawRectangle(null, new Pen(palette.Brush(ThemeRole.Dimmed), 1), bounds.Deflate(0.5));
    }
}
