using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace SharpMUTerm.Avalonia;

/// <summary>
/// What a press does to the window when it has no title bar (<see cref="WindowDecorations.BorderOnly"/>): the
/// two jobs a title bar did, given to places the client does not use.
/// <para>
/// <b>Moving</b> is a drag on a blank cell of the header row — the band the client draws along the top, which
/// is where a title bar was and where a hand goes to look for one. Only a blank cell: the header's segments are
/// clickable (the brand button, the world and character), so a press on text is the client's. A double-click
/// there maximises and restores, as a title bar's does. <b>Resizing</b> is a thin band at each edge, handled here
/// rather than left to the platform, because a borderless window on Linux gets a resize border only from some
/// window managers.
/// </para>
/// </summary>
internal static class WindowChrome
{
    /// <summary>How wide the resize band is, in logical pixels.</summary>
    public const double EdgeBand = 5;

    /// <summary>The edge a press at <paramref name="position"/> would resize, or null.</summary>
    public static WindowEdge? EdgeAt(Point position, Size bounds)
    {
        var left = position.X < EdgeBand;
        var right = position.X >= bounds.Width - EdgeBand;
        var top = position.Y < EdgeBand;
        var bottom = position.Y >= bounds.Height - EdgeBand;
        return (top, bottom, left, right) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest,
            (true, _, _, true) => WindowEdge.NorthEast,
            (_, true, true, _) => WindowEdge.SouthWest,
            (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.North,
            (_, true, _, _) => WindowEdge.South,
            (_, _, true, _) => WindowEdge.West,
            (_, _, _, true) => WindowEdge.East,
            _ => null,
        };
    }

    /// <summary>Whether a press on <paramref name="cell"/> takes hold of the window rather than reaching the client.</summary>
    public static bool IsMoveHandle(ScreenFrame frame, System.Drawing.Point cell) =>
        cell.Y == 0 && cell.X >= 0 && cell.X < frame.Width
        && frame[cell.X, 0] is { IsWideContinuation: false } c && c.Rune.Value == ' ' && c.Combiners is null;

    public static StandardCursorType CursorFor(WindowEdge edge) => edge switch
    {
        WindowEdge.North or WindowEdge.South => StandardCursorType.SizeNorthSouth,
        WindowEdge.West or WindowEdge.East => StandardCursorType.SizeWestEast,
        WindowEdge.NorthWest => StandardCursorType.TopLeftCorner,
        WindowEdge.NorthEast => StandardCursorType.TopRightCorner,
        WindowEdge.SouthWest => StandardCursorType.BottomLeftCorner,
        _ => StandardCursorType.BottomRightCorner,
    };

    /// <summary>
    /// <paramref name="content"/> with a resize band along each edge of <paramref name="window"/>, for a window that draws
    /// its own frame (<see cref="WindowDecorations.None"/>) and so gets no border to resize by from the platform. Each band
    /// is <see cref="EdgeBand"/> wide, transparent, lies over the content's edge, shows the edge's cursor and begins the
    /// platform's resize on a left press — what <see cref="TerminalView"/> does for the main window. The corners are the
    /// two bands' overlap, read off the press position, so a corner resizes both ways. Nothing happens while the window
    /// is maximised, or cannot be resized.
    /// </summary>
    public static Panel WithResizeBands(Window window, Control content)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(content);
        var panel = new Panel();
        panel.Children.Add(content);
        foreach (var (horizontal, vertical, width, height) in new (HorizontalAlignment, VerticalAlignment, double, double)[]
                 {
                     (HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, EdgeBand),
                     (HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, EdgeBand),
                     (HorizontalAlignment.Left, VerticalAlignment.Stretch, EdgeBand, double.NaN),
                     (HorizontalAlignment.Right, VerticalAlignment.Stretch, EdgeBand, double.NaN),
                 })
        {
            var band = new Border
            {
                Background = Brushes.Transparent,
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical,
                Width = width,
                Height = height,
                Focusable = false,
                Tag = ResizeBandTag,
            };
            band.PointerMoved += (_, e) =>
            {
                var edge = BandEdge(window, e);
                band.Cursor = edge is { } at ? new Cursor(CursorFor(at)) : Cursor.Default;
            };
            band.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(window).Properties.IsLeftButtonPressed && BandEdge(window, e) is { } edge)
                {
                    e.Handled = true;
                    window.BeginResizeDrag(edge, e);
                }
            };
            panel.Children.Add(band);
        }

        return panel;
    }

    /// <summary>The <see cref="Control.Tag"/> each band of <see cref="WithResizeBands"/> carries, so a test can find them.</summary>
    internal const string ResizeBandTag = "resize-band";

    private static WindowEdge? BandEdge(Window window, PointerEventArgs e) =>
        window is { WindowState: WindowState.Normal, CanResize: true } ? EdgeAt(e.GetPosition(window), window.ClientSize) : null;

    /// <summary>
    /// ⌥F4 closes <paramref name="window"/> (<see cref="WindowHost.Close"/>). On Windows the platform closes a window on
    /// ⌥F4 only when the key reaches its default handling, and a handled key does not; every view here hands its keys to
    /// the client and marks them handled, so ⌥F4 did nothing. Taken on the way down, before any view, and handed to
    /// <see cref="Window.Close()"/>, which is the same close the platform would have asked for.
    /// </summary>
    public static void CloseOnAltF4(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (IsAltF4(e.Key, e.KeyModifiers))
            {
                e.Handled = true;
                window.Close();
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Whether a key is ⌥F4 and nothing else held.</summary>
    internal static bool IsAltF4(Key key, KeyModifiers modifiers) => key == Key.F4 && modifiers == KeyModifiers.Alt;
}
