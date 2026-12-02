using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// The mark over the icon of a file of a cloud folder: a blue cloud for what
/// is only there, a green tick for what is on this computer. Both have a
/// white edge, to stand out on any icon and background.
/// </summary>
/// <remarks>As <c>CloudBadge</c> and the Cloud part of Bifora's <c>PanelViewController.swift</c>; Bifora takes its drawings from SF Symbols, here they are Trifora's own.</remarks>
public sealed partial class FileListControl
{
    /// <summary>Every how often the rows shown are looked at again: a download changes the file alone, and its folder does not tell.</summary>
    internal static TimeSpan CloudInterval { get; set; } = TimeSpan.FromSeconds(2);

    private static readonly IBrush CloudBlue = new SolidColorBrush(Color.FromRgb(0, 120, 242)).ToImmutable();
    private static readonly IBrush CloudGreen = new SolidColorBrush(Color.FromRgb(33, 158, 69)).ToImmutable();
    private static readonly IPen CloudEdge = new Pen(Brushes.White, 2.4, lineJoin: PenLineJoin.Round).ToImmutable();
    private static readonly IPen TickPen = new Pen(Brushes.White, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();
    private static readonly Geometry CloudShape = MakeCloud();
    private static readonly Geometry TickShape = MakeTick();

    /// <summary>The states the rows show, by path, read as a row is first drawn.</summary>
    private readonly Dictionary<string, CloudState?> _cloudShown = new(StringComparer.Ordinal);
    private IReadOnlyList<FileItem>? _cloudItems;
    private DispatcherTimer? _cloudTimer;

    /// <summary>Where the content of a row is; null for what is in no cloud folder.</summary>
    public Func<FileItem, CloudState?>? CloudStateOf { get; set; }

    /// <summary>The state shown on a row, read when it is not known yet.</summary>
    internal CloudState? CloudShown(FileItem item)
    {
        if (CloudStateOf is null || item.IsParentEntry)
        {
            return null;
        }
        if (!ReferenceEquals(_cloudItems, _panel?.Items))
        {
            _cloudItems = _panel?.Items;
            _cloudShown.Clear();
        }
        if (!_cloudShown.TryGetValue(item.Path, out var state))
        {
            _cloudShown[item.Path] = state = CloudStateOf(item);
            if (state is not null)
            {
                FollowCloud();
            }
        }
        return state;
    }

    /// <summary>The states are read again, all of them: the setting changed.</summary>
    internal void ForgetCloud()
    {
        _cloudShown.Clear();
        InvalidateVisual();
    }

    private void FollowCloud()
    {
        if (_cloudTimer is not null)
        {
            return;
        }
        _cloudTimer = new DispatcherTimer { Interval = CloudInterval };
        _cloudTimer.Tick += (_, _) => CheckCloud();
        _cloudTimer.Start();
    }

    private void StopCloud()
    {
        _cloudTimer?.Stop();
        _cloudTimer = null;
        _cloudShown.Clear();
    }

    /// <summary>Looks again at the rows in view, and draws them when one has changed.</summary>
    private void CheckCloud()
    {
        if (!_cloudShown.Values.Any(s => s is not null) || !ReferenceEquals(_cloudItems, _panel?.Items))
        {
            // Nothing of the cloud: the next drawing starts again if there is.
            StopCloud();
            InvalidateVisual();
            return;
        }
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized })
        {
            return;
        }
        var changed = false;
        for (var row = _topRow; row < _panel!.Items.Count && row < _topRow + VisibleRows + 1; row++)
        {
            var item = _panel.Items[row];
            if (item.IsParentEntry || CloudStateOf is null)
            {
                continue;
            }
            var state = CloudStateOf(item);
            changed |= !_cloudShown.TryGetValue(item.Path, out var shown) || shown != state;
            _cloudShown[item.Path] = state;
        }
        if (changed)
        {
            InvalidateVisual();
        }
    }

    /// <summary>The mark at the lower right corner of the icon at <paramref name="origin"/>.</summary>
    private static void DrawCloud(DrawingContext context, CloudState state, Point origin, double opacity)
    {
        // The box of the mark, 14 by 12, goes a little past the icon.
        var box = new Rect(origin.X + IconSize + 3 - 14, origin.Y + 7 + IconSize / 2 + 2 - 12, 14, 12);
        using var _ = context.PushOpacity(opacity);
        using var __ = context.PushTransform(Matrix.CreateTranslation(box.X, box.Y));
        if (state == CloudState.OnlineOnly)
        {
            context.DrawGeometry(Brushes.White, CloudEdge, CloudShape);
            context.DrawGeometry(CloudBlue, null, CloudShape);
            return;
        }
        var centre = new Point(8, 6);
        context.DrawEllipse(Brushes.White, null, centre, 6, 6);
        context.DrawEllipse(CloudGreen, null, centre, 4.8, 4.8);
        context.DrawGeometry(null, TickPen, TickShape);
    }

    private static StreamGeometry MakeCloud()
    {
        // Three puffs on a flat base.
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.SetFillRule(FillRule.NonZero);
        g.BeginFigure(new Point(3.6, 10.6), true);
        g.ArcTo(new Point(3.6, 5.6), new Size(2.5, 2.5), 0, false, SweepDirection.Clockwise);
        g.ArcTo(new Point(10, 4.9), new Size(3.4, 3.4), 0, false, SweepDirection.Clockwise);
        g.ArcTo(new Point(10.2, 10.6), new Size(2.85, 2.85), 0, true, SweepDirection.Clockwise);
        g.EndFigure(true);
        return geometry;
    }

    private static StreamGeometry MakeTick()
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(new Point(5.8, 6.2), false);
        g.LineTo(new Point(7.4, 7.8));
        g.LineTo(new Point(10.3, 4.4));
        g.EndFigure(false);
        return geometry;
    }
}
