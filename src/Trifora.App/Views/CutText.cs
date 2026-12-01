using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Trifora.App.Views;

/// <summary>
/// Text cut short by the width of its column, ending in an ellipsis, shows
/// whole while the mouse rests on it; text that fits shows nothing. This
/// holds for every trimmed text of the app: the lists of find, synchronize,
/// git status, code search, checksums, servers, disk space, cleanup,
/// multi-rename, shortcuts and user commands, and the lines of status.
/// </summary>
/// <remarks>
/// As <c>allowsExpansionToolTips</c> on the cells of Bifora's tables. AppKit
/// draws the whole text over the cell; Avalonia has no such thing, so here it
/// is a tooltip. A text that has a tooltip of its own (a name whose tooltip
/// is its path) keeps it; with the transparent background, those tooltips
/// show over the whole cell too, not only where the list has none.
/// </remarks>
internal static class CutText
{
    /// <summary>The tooltips set here, so that they are told from the ones the windows set.</summary>
    private static readonly ConditionalWeakTable<TextBlock, string> Ours = new();

    public static void Install()
    {
        // Avalonia finds a text under the mouse only where it draws a
        // background: a transparent one makes the whole cell count.
        TextBlock.TextTrimmingProperty.Changed.AddClassHandler<TextBlock>((block, _) =>
        {
            if (block.TextTrimming != TextTrimming.None && block.Background is null)
            {
                block.Background = Brushes.Transparent;
            }
        });
        InputElement.PointerEnteredEvent.AddClassHandler<TextBlock>((block, _) => Update(block), handledEventsToo: true);
    }

    /// <summary>Gives <paramref name="block"/> its whole text as tooltip when it is cut, and takes it away when it is not.</summary>
    internal static void Update(TextBlock block)
    {
        var current = ToolTip.GetTip(block);
        var ours = Ours.TryGetValue(block, out var set) && Equals(set, current);
        if (current is not null && !ours)
        {
            return;
        }
        if (IsCut(block) && block.Text is { } whole)
        {
            ToolTip.SetTip(block, whole);
            Ours.AddOrUpdate(block, whole);
        }
        else if (ours)
        {
            block.ClearValue(ToolTip.TipProperty);
            Ours.Remove(block);
        }
    }

    /// <summary>Whether the block shows its text with an ellipsis.</summary>
    public static bool IsCut(TextBlock block) =>
        block.TextTrimming != TextTrimming.None
        && !string.IsNullOrEmpty(block.Text)
        && block.TextLayout.TextLines.Any(line => line.HasCollapsed);
}
