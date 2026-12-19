using SharpConsoleUI.Controls;
using SharpConsoleUI.Parsing;

namespace SharpMUTerm.Tui;

/// <summary>
/// The two hit tests a hover needs, over the framework's own public ones (SharpConsoleUI 2.12:
/// <see cref="MarkupControl.LinkAt"/> and <see cref="TabControl.HitTest"/>). Both answer from where the control's
/// last paint put things, the record a click is tested against, so a hover agrees with what a click would do.
/// They read private paint geometry by reflection until 2.12 made them public.
/// </summary>
internal static class FrameworkHitTests
{
    /// <summary>
    /// The link at a cell of <paramref name="control"/>, measured from the control's own top-left (what the
    /// framework hands <c>ProcessMouseEvent</c>), with the control-relative column its run starts at on that row; or
    /// null.
    /// </summary>
    internal static (LinkSpan Span, int Start)? LinkAt(MarkupControl control, int x, int y)
    {
        if (control.LinkAt(x, y) is not { } span)
        {
            return null;
        }

        // The span's columns are counted from where its row was painted, which alignment and margins move; the run
        // on screen is found by walking to its first cell, which is never more than the link's own width.
        var start = x;
        while (start > 0 && control.LinkAt(start - 1, y) is { } left && Same(left, span))
        {
            start--;
        }

        return (span, start);
    }

    /// <summary>
    /// The index of the tab whose label (or close button) is at column <paramref name="x"/> of the strip's header
    /// row, control-relative, or -1. A scrolled strip is hit-tested against the tabs it actually drew.
    /// </summary>
    internal static int TabAt(TabControl tabs, int x)
    {
        var hit = tabs.HitTest(x, tabs.Margin.Top);
        return hit.Zone is TabHitZone.Tab or TabHitZone.CloseButton ? hit.TabIndex : -1;
    }

    private static bool Same(LinkSpan a, LinkSpan b) =>
        a.StartCol == b.StartCol && a.EndCol == b.EndCol && a.LinkIndex == b.LinkIndex
        && string.Equals(a.Url, b.Url, StringComparison.Ordinal);
}
