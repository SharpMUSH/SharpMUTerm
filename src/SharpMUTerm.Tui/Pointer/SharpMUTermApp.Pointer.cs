using System.Runtime.CompilerServices;
using SharpConsoleUI.Controls;
using SharpConsoleUI.Drivers;
using SharpMUTerm.Client.Chrome;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Diagnostics;
using SharpMUTerm.Core.Workspaces;

namespace SharpMUTerm.Tui;

/// <summary>
/// The pointer, beyond clicks: what is under it (<see cref="TargetAt"/>), the pane dividers lighting up
/// under it and moving with a drag, the right-click menu, and the scroll positions a host draws scrollbars
/// from. Everything here is decided by the client and shown by the host (<see cref="IPointerPresenter"/>),
/// so the terminal and the window cannot disagree about what a cell is — only about how much of it they can
/// show.
/// <para>
/// <b>The divider cues are cells, and so are in every host.</b> A divider lights up under the pointer and
/// stays lit while it is dragged, in <see cref="WorkspacePalette.RuleHover"/>; a terminal with motion
/// reporting sees that as well as the window does. It is a recolour of a cell already drawn, so it costs
/// no cell and moves no pane rectangle — the NAWS rule every focus cue here keeps.
/// </para>
/// <para>
/// <b>Everything runs on the client's thread.</b> Mouse frames arrive on the driver's input thread and are
/// marshalled here (<see cref="OnPointerFrame"/>) because the answers read arranged layout, which only that
/// thread may touch.
/// </para>
/// </summary>
internal sealed partial class SharpMUTermApp
{
    /// <summary>Where a split pane's dividers are, rebuilt with the pane area.</summary>
    private readonly List<DividerSlot> _dividers = new();

    private PointerTarget _hovered = PointerTarget.Nothing;
    private DividerKey? _litDivider;
    private DividerDrag? _dividerDrag;
    private IReadOnlyList<PaneScrollbar> _scrollbars = Array.Empty<PaneScrollbar>();

    /// <summary>
    /// One divider between two children of a split: either the control that draws it, or — in a stack where the pane
    /// below draws a tab strip and so needs no divider row (<see cref="PaneExtent.DividerRows"/>) — that pane's id,
    /// whose strip's empty run past its last tab is the handle instead (<see cref="HeaderFill"/>).
    /// </summary>
    private sealed record DividerSlot(HorizontalGridControl? Control, SplitNode Split, int Index, string? HeaderPaneId = null);

    /// <summary>A divider by what it divides, which survives the rebuild that replaces its control.</summary>
    private readonly record struct DividerKey(SplitNode Split, int Index)
    {
        public bool Equals(DividerKey other) => ReferenceEquals(Split, other.Split) && Index == other.Index;

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Split), Index);
    }

    /// <summary>A divider being dragged.</summary>
    private sealed record DividerDrag(DividerKey Key);

    /// <summary>What the pointer was last over. Internal for tests.</summary>
    internal PointerTarget Hovered => _hovered;

    /// <summary>Whether a divider is lit (hovered or dragged). Internal for tests.</summary>
    internal bool DividerLit => _litDivider is not null;

    /// <summary>A pane divider: the hairline, registered so the pointer can find it, and lit if it is the one under the pointer.</summary>
    private HorizontalGridControl PaneDivider(SplitNode split, int index)
    {
        var key = new DividerKey(split, index);
        var rule = Divider(_litDivider is { } lit && lit.Equals(key));

        // Beside a fixed-height strip no rule is drawn at all (PaneExtent.DividerRows: it sits flush); should one
        // ever be, it is not registered: it cannot move, so it offers no resize cue, no drag and no double-click.
        var held = split.Direction == SplitDirection.Column
            && (PaneExtent.FixedRows(split.Children[index]) is not null
                || PaneExtent.FixedRows(split.Children[index + 1]) is not null);
        if (!held)
        {
            _dividers.Add(new DividerSlot(rule, split, index));
        }

        return rule;
    }

    /// <summary>
    /// Registers the tab strips of the panes along the top of a stacked split's child <paramref name="index"/> + 1 as
    /// the divider above it, where <see cref="PaneExtent.DividerRows"/> drew no row. Nothing is registered beside a
    /// fixed strip, for <see cref="PaneDivider"/>'s reason: it cannot move.
    /// </summary>
    private void RegisterHeaderDivider(SplitNode split, int index)
    {
        if (split.Direction != SplitDirection.Column
            || PaneExtent.FixedRows(split.Children[index]) is not null
            || PaneExtent.FixedRows(split.Children[index + 1]) is not null)
        {
            return;
        }

        foreach (var pane in PaneExtent.HeaderPanes(split.Children[index + 1]))
        {
            _dividers.Add(new DividerSlot(null, split, index, pane.Id));
        }
    }

    /// <summary>
    /// The run of a pane's tab strip to the right of its last tab, in desktop cells, or null when the strip is not
    /// drawn or its tabs fill it. Only that run is the divider: a tab, its <c>×</c> and the separators between tabs
    /// stay the framework's, and its own hit test is what says where the last tab ends.
    /// </summary>
    private PaneRect? HeaderFill(string paneId)
    {
        // A panel's heading band standing in for the divider (HeadingDividers): its run as the last paint left it.
        if (HeadingFill(paneId) is { } heading)
        {
            return heading;
        }

        TabControl? tabs;
        lock (_paneTabsLock)
        {
            tabs = _paneTabs.GetValueOrDefault(paneId);
        }

        if (tabs is not { ShowTabHeader: true } || BoundsOf(tabs) is not { Height: > 0 } rect)
        {
            return null;
        }

        // A host that draws the strips takes the presses on its tabs; what reaches the cells is the strip's empty run,
        // wherever the host's tabs end, so the whole blank row is the handle.
        if (Host.Chrome.Tabs)
        {
            return new PaneRect(rect.X, rect.Y, rect.Width, 1);
        }

        var from = rect.Width;
        while (from > 0 && FrameworkHitTests.TabAt(tabs, from - 1) < 0)
        {
            from--;
        }

        // A strip whose hit test answers nothing at all (a framework that renamed it) offers no handle rather than
        // turning its tabs into one.
        if (from == 0 && tabs.TabCount > 0)
        {
            return null;
        }

        return from >= rect.Width ? null : new PaneRect(rect.X + from, rect.Y, rect.Width - from, 1);
    }

    /// <summary>Every tab strip's run that is a divider's handle, for the pane drag to leave alone.</summary>
    /// <remarks>
    /// Called from the driver's input thread (<see cref="PaneSnapshot"/>), so it reads the copy
    /// <see cref="PublishHeaderDividers"/> swapped in, never the list a rebuild is filling.
    /// </remarks>
    private List<PaneRect> HeaderDividerCells() =>
        Volatile.Read(ref _headerDividerSlots)
            .Select(AreaOf)
            .Where(area => area is not null)
            .Select(area => area!.Value)
            .ToList();

    /// <summary>The tab strips standing in for dividers, as of the last rebuild; swapped whole, read off-thread.</summary>
    private DividerSlot[] _headerDividerSlots = [];

    /// <summary>Publishes the rebuilt pane area's tab-strip dividers for <see cref="HeaderDividerCells"/>.</summary>
    private void PublishHeaderDividers() =>
        Volatile.Write(ref _headerDividerSlots, _dividers.Where(slot => slot.HeaderPaneId is not null).ToArray());

    private IReadOnlyList<PaneDividerOverlay> _dividersSaid = [];

    /// <summary>
    /// Tells the host where the drawn dividers are (<see cref="IPointerPresenter.Dividers"/>), on every paint of the main
    /// window, before the frame is flushed; said only on change.
    /// </summary>
    private void PublishDividers()
    {
        if (_pointer is null || _window is null)
        {
            return;
        }

        var now = DividersNow();
        if (now.SequenceEqual(_dividersSaid))
        {
            return;
        }

        _dividersSaid = now;
        _pointer.Dividers(now);
    }

    /// <summary>
    /// The dividers drawn as cells (a tab strip standing in for one is the host's strip, not a divider), or none while
    /// anything is drawn over the panes. Internal for tests.
    /// </summary>
    internal IReadOnlyList<PaneDividerOverlay> DividersNow()
    {
        if (!MainWindowInFront() || AnyOverlayOpen)
        {
            return [];
        }

        var list = new List<PaneDividerOverlay>();
        foreach (var slot in _dividers)
        {
            if (slot.Control is null || AreaOf(slot) is not { Width: > 0, Height: > 0 } area)
            {
                continue;
            }

            var lit = _litDivider is { } key && key.Equals(new DividerKey(slot.Split, slot.Index));
            list.Add(new PaneDividerOverlay(area, slot.Split.Direction == SplitDirection.Row, lit));
        }

        return list;
    }

    /// <summary>Where a divider's handle is, in desktop cells: its control's cells, or the empty run of a tab strip.</summary>
    private PaneRect? AreaOf(DividerSlot slot) =>
        slot.Control is { } control ? BoundsOf(control) : slot.HeaderPaneId is { } paneId ? HeaderFill(paneId) : null;

    /// <summary>
    /// Lights the tab strip standing in for the divider under the pointer (or being dragged). A recolour of cells the
    /// strip already drew, after the frame is painted — the framework paints that run in the control's own
    /// background, which is also what the pane's content inherits, so it cannot be set on the control.
    /// </summary>
    private void PaintHeaderDividers(SharpConsoleUI.Layout.CharacterBuffer buffer)
    {
        if (_litDivider is not { } lit)
        {
            return;
        }

        var hover = ToColor(WorkspacePalette.RuleHover(_theme));
        foreach (var slot in _dividers)
        {
            if (slot.HeaderPaneId is null || !lit.Equals(new DividerKey(slot.Split, slot.Index)) || AreaOf(slot) is not { } fill)
            {
                continue;
            }

            var top = _window.Top + _system.DesktopUpperLeft.Y;
            for (var x = fill.X; x < fill.X + fill.Width; x++)
            {
                var bx = x - _window.Left;
                var by = fill.Y - top;
                if (bx < 0 || by < 0 || bx >= buffer.Width || by >= buffer.Height)
                {
                    continue;
                }

                buffer.SetCellColors(bx, by, buffer.GetCell(bx, by).Foreground, hover);
            }
        }
    }

    /// <summary>
    /// One mouse frame, on the client's thread: a divider drag, a right-click menu, or a hover. Nothing
    /// here consumes the frame — the framework and the pane-drag tracker see it as they always did.
    /// </summary>
    private void OnPointerFrame(List<MouseFlags> flags, System.Drawing.Point point)
    {
        if (AnyOverlayOpen || _moveMode || _dragActive)
        {
            _dividerDrag = null;
            SetHover(PointerTarget.Nothing);
            return;
        }

        var pressed = flags.Contains(MouseFlags.Button1Pressed);
        var dragged = flags.Contains(MouseFlags.Button1Dragged);

        if (_dividerDrag is { } drag)
        {
            if (flags.Contains(MouseFlags.Button1Released))
            {
                _dividerDrag = null;
                UpdateHover(point);
            }
            else if (pressed)
            {
                // A drag frame, or the bare press a held button repeats every 100 ms: either way, the pointer is here.
                MoveDivider(drag.Key, point);
            }

            return;
        }

        // The tab strip's +N ▾ chip lists the tabs past its edges; it is painted over the strip's last cells.
        if (pressed && !dragged && TabOverflowAt(point) is { } overflowing)
        {
            OpenTabOverflow(overflowing, point);
            return;
        }

        if (flags.Contains(MouseFlags.Button1DoubleClicked) && DividerAt(point) is { } evened)
        {
            if (PaneResize.Even(evened.Split))
            {
                RebuildPaneArea();
            }

            return;
        }

        if (pressed && !dragged && DividerAt(point) is { } grabbed)
        {
            _dividerDrag = new DividerDrag(new DividerKey(grabbed.Split, grabbed.Index));
            return;
        }

        if (flags.Contains(MouseFlags.Button3Pressed))
        {
            // A host that draws no menus still gets a link's menu (a server's <SEND> menu, or what a
            // one-command link can do), as the client's own chooser.
            if (_pointer is not { DrawsMenus: true }
                && TargetAt(point) is { Kind: PointerKind.Link } link
                && LinkOf(link) is { } menu)
            {
                ShowSendMenu(menu.WindowId, menu.Url);
                return;
            }

            ShowPointerMenu(point);
            return;
        }

        UpdateHover(point);
    }

    /// <summary>
    /// One mouse frame through the pointer path, as the driver would deliver it. The test seam, for
    /// <see cref="SimulatePaneClick"/>'s reason: the driver's mouse handler is registered inside <c>Run()</c>.
    /// </summary>
    internal void SimulatePointer(System.Drawing.Point point, params MouseFlags[] flags) => OnPointerFrame([.. flags], point);

    /// <summary>Works out what is at <paramref name="point"/> and tells the host if it changed.</summary>
    private void UpdateHover(System.Drawing.Point point) => SetHover(TargetAt(point));

    private void SetHover(PointerTarget target)
    {
        var divider = _dividerDrag?.Key
            ?? (target.Kind == PointerKind.Divider && DividerAt(target.Area) is { } slot ? new DividerKey(slot.Split, slot.Index) : (DividerKey?)null);
        if (!Nullable.Equals(divider, _litDivider))
        {
            _litDivider = divider;
            RelightDividers();
        }

        if (target.Key == _hovered.Key && target.Tooltip == _hovered.Tooltip)
        {
            return;
        }

        _hovered = target;
        _pointer?.Hover(target);
    }

    /// <summary>Recolours the dividers in place for the one now lit, without rebuilding anything.</summary>
    private void RelightDividers()
    {
        foreach (var slot in _dividers)
        {
            if (slot.Control is null)
            {
                continue; // a tab strip standing in for the divider is lit after the paint (PaintHeaderDividers)
            }

            var lit = _litDivider is { } key && key.Equals(new DividerKey(slot.Split, slot.Index));
            slot.Control.BackgroundColor = ToColor(lit ? WorkspacePalette.RuleHover(_theme) : WorkspacePalette.Rule(_theme));
        }

        _window.Invalidate(true);
    }

    /// <summary>Moves a dragged divider's border to the pointer, as far as the panes either side allow.</summary>
    private void MoveDivider(DividerKey key, System.Drawing.Point point)
    {
        var boundary = key.Split.Direction == SplitDirection.Row ? point.X : point.Y;
        if (PaneResize.DragBorder(key.Split, key.Index, boundary, PaneRectsForResize()).Changed)
        {
            RebuildPaneArea();
        }
    }

    /// <summary>Every realised pane's whole rectangle, in desktop cells — what the resize arithmetic measures.</summary>
    private Dictionary<string, PaneRect> PaneRectsForResize() =>
        RealisedPanes().ToDictionary(p => p.PaneId, p => p.Rect, StringComparer.Ordinal);

    /// <summary>The divider whose cells include <paramref name="point"/>, or null.</summary>
    private DividerSlot? DividerAt(System.Drawing.Point point)
    {
        foreach (var slot in _dividers)
        {
            if (AreaOf(slot) is { } rect && Contains(rect, point))
            {
                return slot;
            }
        }

        return null;
    }

    /// <summary>The divider occupying exactly <paramref name="area"/>, or null.</summary>
    private DividerSlot? DividerAt(PaneRect area) => _dividers.FirstOrDefault(slot => AreaOf(slot) == area);

    /// <summary>
    /// What is at a desktop cell, as the pointer sees it. Internal so a test can ask without a mouse.
    /// </summary>
    internal PointerTarget TargetAt(System.Drawing.Point point)
    {
        if (DividerAt(point) is { } divider && AreaOf(divider) is { } line)
        {
            var columns = divider.Split.Direction == SplitDirection.Row;
            return new PointerTarget(
                PointerKind.Divider,
                line,
                columns ? PointerShape.ResizeColumns : PointerShape.ResizeRows,
                columns
                    ? "Drag to resize the panes either side · double-click to even them out\n⌥⇧← ⌥⇧→ resize the focused pane"
                    : "Drag to resize the panes above and below · double-click to even them out\n⌥⇧↑ ⌥⇧↓ resize the focused pane",
                $"divider:{RuntimeHelpers.GetHashCode(divider.Split)}:{divider.Index}");
        }

        if (BoundsOf(_rail) is { } rail && Contains(rail, point))
        {
            return RailTargetAt(rail, point);
        }

        foreach (var (paneId, tabs, rect) in RealisedPanes())
        {
            if (Contains(rect, point))
            {
                return PaneTargetAt(paneId, tabs, rect, point);
            }
        }

        foreach (var bar in new[] { _input, _second })
        {
            if (bar.Visible && BoundsOf(bar) is { } box && Contains(box, point))
            {
                return new PointerTarget(PointerKind.CommandLine, box, PointerShape.Text, null, bar == _input ? "input" : "input2");
            }
        }

        return PointerTarget.Nothing;
    }

    private PointerTarget RailTargetAt(PaneRect rail, System.Drawing.Point point)
    {
        if (FrameworkHitTests.LinkAt(_rail, point.X - rail.X, point.Y - rail.Y) is not { } hit)
        {
            return PointerTarget.Nothing;
        }

        var row = new PaneRect(rail.X, point.Y, rail.Width, 1);
        var target = hit.Span.Url;
        string tooltip;
        if (target.StartsWith(RailModel.NoCharactersPrefix, StringComparison.Ordinal))
        {
            tooltip = $"{target[RailModel.NoCharactersPrefix.Length..]} has no characters yet — F5 adds one";
        }
        else if (BuildCatalog().FirstOrDefault(c => c.Id == target) is { } command)
        {
            tooltip = command.Subtitle is { Length: > 0 } subtitle ? $"{command.Title}\n{subtitle}" : command.Title;
        }
        else
        {
            tooltip = hit.Span.Text.Trim();
        }

        var owner = target.StartsWith(CommandIds.CharacterPrefix, StringComparison.Ordinal)
            ? target[CommandIds.CharacterPrefix.Length..]
            : target.StartsWith(CommandIds.WindowPrefix, StringComparison.Ordinal)
                ? _workspace.FindWindow(target[CommandIds.WindowPrefix.Length..])?.SessionKey
                : null;
        tooltip += TintLine(owner);

        return new PointerTarget(PointerKind.RailRow, row, PointerShape.Hand, tooltip, "rail:" + target);
    }

    private PointerTarget PaneTargetAt(string paneId, TabControl tabs, PaneRect rect, System.Drawing.Point point)
    {
        if (point.Y < rect.Y + tabs.TabHeaderHeight)
        {
            // Where the host draws the strips, the framework's labels under them are blank cells: a press on the row
            // that reaches the cells is past the host's last tab, nothing the framework's hit test should answer.
            if (Host.Chrome.Tabs)
            {
                return PointerTarget.Nothing;
            }

            var index = FrameworkHitTests.TabAt(tabs, point.X - rect.X);
            var pages = tabs.TabPages;
            if (index < 0 || index >= pages.Count || pages[index].Tag is not string tabWindow)
            {
                return PointerTarget.Nothing;
            }

            // The tab's own columns: the run either side of the pointer the framework says is the same tab.
            var from = point.X - rect.X;
            var to = from;
            while (from > 0 && FrameworkHitTests.TabAt(tabs, from - 1) == index)
            {
                from--;
            }

            while (to + 1 < rect.Width && FrameworkHitTests.TabAt(tabs, to + 1) == index)
            {
                to++;
            }

            return new PointerTarget(
                PointerKind.Tab,
                new PaneRect(rect.X + from, point.Y, to - from + 1, 1),
                PointerShape.Hand,
                TabTooltip(tabWindow, pages[index].IsClosable),
                $"tab:{paneId}:{tabWindow}");
        }

        if (_workspace.Layout.FindPane(paneId)?.ActiveTab is not { } windowId)
        {
            return PointerTarget.Nothing;
        }

        foreach (var control in new[] { _frozenPanes.GetValueOrDefault(windowId), _panes.GetValueOrDefault(windowId) })
        {
            if (control is null || BoundsOf(control) is not { } box || !Contains(box, point))
            {
                continue;
            }

            if (FrameworkHitTests.LinkAt(control, point.X - box.X, point.Y - box.Y) is { } hit)
            {
                var span = new PaneRect(box.X + hit.Start, point.Y, hit.Span.EndCol - hit.Span.StartCol, 1);
                return new PointerTarget(
                    PointerKind.Link, span, PointerShape.Hand, LinkTooltip(windowId, hit.Span.Url),
                    LinkKey(windowId, hit.Span.LinkIndex, hit.Span.Url));
            }
        }

        return new PointerTarget(PointerKind.Output, rect, PointerShape.Text, null, "out:" + windowId);
    }

    /// <summary>What clicking a tab does, and the window's whole title, which the strip may have elided.</summary>
    private string TabTooltip(string windowId, bool closable)
    {
        var window = _workspace.FindWindow(windowId);
        var title = Snippet(WindowTitle(windowId));
        var unread = window is { Unread: > 0 } ? $" · {window.Unread} unread" : string.Empty;
        var actions = closable ? "click to show it · drag it onto another pane · × closes it" : "click to show it · drag it onto another pane";
        return $"{title}{unread}\n{actions}{TintLine(window?.SessionKey)}";
    }

    /// <summary>
    /// The pane colour a character chose, <em>by name</em>, as a line for a tooltip — the cue that does not
    /// depend on telling hues apart. Ten tints at one luminance cannot all be told apart by a reader with a
    /// colour-vision deficiency (see <see cref="WorkspacePalette.Tint"/>), and the rail and the tab strip may
    /// not spend a cell on saying it (the NAWS rule), so the name goes where it costs none. Empty for a
    /// window nobody owns and for a character with no tint.
    /// </summary>
    private string TintLine(string? sessionKey) =>
        TintOf(sessionKey) is var tint && tint != PaneTint.None
            ? $"\npane colour: {tint.ToString().ToLowerInvariant()}"
            : string.Empty;

    /// <summary>
    /// What clicking a pane's link does, said before it is done. For a link a server wrote, that is the
    /// whole point: a URL is shown in full before anything opens it, and a <c>&lt;SEND&gt;</c> says what it
    /// sends and to whom.
    /// </summary>
    private string? LinkTooltip(string windowId, string payload)
    {
        switch (LinkPayload.Parse(payload))
        {
            case { Choices: { } choices } menu:
                var verb = menu.Action == LinkAction.Prompt ? "Puts on the command line" : "Sends";
                return $"{verb}:\n{Snippet(choices[0].Command)}\nright-click for {choices.Count - 1} more";
            case (LinkAction.Send, var command):
                return WindowSession(windowId) is { } session
                    ? $"Sends to {SessionTitle(session)}:\n{Snippet(command)}"
                    : $"Would send, but this window has no connection:\n{Snippet(command)}";
            case (LinkAction.Prompt, var text):
                return $"Puts this on the command line:\n{Snippet(text)}";
            case (LinkAction.Web, var url) when windowId == WebWindowId:
                return $"Opens here:\n{Snippet(url)}";
            case (LinkAction.Web, var url):
                return _openUrl is null ? $"No browser is set up to open:\n{Snippet(url)}" : $"Opens in your browser:\n{Snippet(url)}";
            default:
                return null;
        }
    }

    /// <summary>
    /// The right-click menu for whatever is at <paramref name="point"/>, handed to the host to draw. The
    /// entries are the ⌃P surface's own commands wherever one exists, so a menu cannot offer an action the
    /// keyboard does not have, and what it says beside each is the key that does the same.
    /// </summary>
    private void ShowPointerMenu(System.Drawing.Point point)
    {
        if (_pointer is null)
        {
            return;
        }

        var items = PointerMenu(point);
        if (items.Count > 0)
        {
            _pointer.ShowMenu(point, items);
        }
    }

    /// <summary>The pointer menu's last entry, which opens ⌃P.</summary>
    internal const string MoreCommandsLabel = "More commands…";

    /// <summary>The menu <see cref="ShowPointerMenu"/> would show. Internal so a test can read it.</summary>
    internal IReadOnlyList<PointerMenuItem> PointerMenu(System.Drawing.Point point)
    {
        var target = TargetAt(point);
        var items = new List<PointerMenuItem>();
        switch (target.Kind)
        {
            case PointerKind.Divider when DividerAt(point) is { } divider:
                items.Add(new PointerMenuItem("Even out these panes", "double-click", () => OnUiThread(() =>
                {
                    if (PaneResize.Even(divider.Split))
                    {
                        RebuildPaneArea();
                    }
                })));
                break;

            case PointerKind.RailRow:
                // The native sidebar's row menu, entry for entry (SidebarRowMenu): one menu for one row, whichever
                // host draws the rail.
                foreach (var entry in SidebarRowMenu(RailRowKeyFor(target.Key["rail:".Length..])).Entries)
                {
                    items.Add(entry.IsSeparator
                        ? PointerMenuItem.Separator
                        : new PointerMenuItem(entry.Label, entry.Key, () => OnUiThread(() => RunSidebarMenuEntry(entry.Command!)), entry.Enabled));
                }

                break;

            case PointerKind.Tab:
                AddTabMenu(items, target.Key.Split(':', 3)[2]);
                break;

            case PointerKind.Link:
            case PointerKind.Output:
                var paneId = PaneAt(point);
                if (paneId is not null && paneId != _workspace.Layout.FocusedPaneId)
                {
                    FocusPane(paneId);
                }

                if (target.Kind == PointerKind.Link)
                {
                    AddLinkItems(items, LinkOf(target)!.Value.WindowId, LinkOf(target)!.Value.Url);
                    items.Add(PointerMenuItem.Separator);
                }

                AddCommands(
                    items,
                    "term:copy", "term:trigger-from-selection", null,
                    "layout:split-right", "layout:split-down", "layout:zoom", "layout:unzoom", "layout:close", null,
                    "term:freeze", "term:unfreeze", "term:scroll-live", "term:clear", "term:timestamps-on", "term:timestamps-off");
                AddPopOut(items);

                // The window covering the screen: offered only where the host is a window.
                AddCommands(items, null, SharpMUTerm.Client.Commands.BuiltInCommands.FullScreenCommand, SharpMUTerm.Client.Commands.BuiltInCommands.WindowedFullScreenCommand);
                break;

            case PointerKind.CommandLine:
                AddCommands(items, "term:copy", "term:compose", "term:history", "term:newline");
                break;
        }

        // Everything else is on ⌃P, and the menu says so: the same palette the chord opens, native in the window.
        if (items.Count > 0 && target.Kind != PointerKind.Divider)
        {
            items.Add(PointerMenuItem.Separator);
            items.Add(new PointerMenuItem(MoreCommandsLabel, HeaderModel.PaletteKey, () => OnUiThread(() => OpenMenu())));
        }

        return Tidy(items);
    }

    /// <summary>
    /// A tab's menu: the tab is brought forward, so every entry acts on it, then Close and the pane's own commands. One
    /// list for a right click on a cell tab and on the window's native tab (<see cref="OpenTabMenu"/>).
    /// </summary>
    private void AddTabMenu(List<PointerMenuItem> items, string tabWindow)
    {
        Activate(tabWindow);
        if (CanClose(tabWindow))
        {
            items.Add(new PointerMenuItem("Close tab", "⌃W", () => OnUiThread(() => CloseWindow(tabWindow))));
        }

        AddCommands(items, "layout:next-tab", null, "layout:split-right", "layout:split-down", "layout:zoom", "layout:unzoom", "layout:close");
        AddPopOut(items);
    }

    /// <summary>The window and payload of a link target, read back out of its key.</summary>
    private static (string WindowId, string Url, LinkPayload Payload)? LinkOf(PointerTarget target)
    {
        var parts = target.Key.Split(':', 4);
        return parts.Length == 4 && parts[0] == "link"
            ? (Uri.UnescapeDataString(parts[1]), parts[3], LinkPayload.Parse(parts[3]))
            : null;
    }

    /// <summary>
    /// A link target's key. The window id is escaped because ids hold colons (a second character's window is
    /// <c>char:World.Name</c>, a capture <c>spawn:…</c>), and an unescaped one split the payload off at the wrong colon:
    /// the menu lost the link's entries in every window but the first character's.
    /// </summary>
    private static string LinkKey(string windowId, int linkIndex, string url) =>
        $"link:{Uri.EscapeDataString(windowId)}:{linkIndex}:{url}";

    /// <summary>
    /// What a link offers on a right click: each command of a server's menu by its label, else the click's own action
    /// and a copy of its command or address. One list for the window's menu and the terminal's chooser.
    /// </summary>
    private void AddLinkItems(List<PointerMenuItem> items, string windowId, string payload)
    {
        var parsed = LinkPayload.Parse(payload);
        if (parsed.Choices is { } choices)
        {
            // A server's menu: each of its commands, by its label, in its order.
            foreach (var choice in choices)
            {
                items.Add(new PointerMenuItem(Snippet(choice.Label), choice == choices[0] ? "click" : null,
                    () => OnUiThread(() => RunSendChoice(windowId, parsed.Action, choice.Command))));
            }

            return;
        }

        var (action, value) = parsed;
        var label = action switch
        {
            LinkAction.Send => "Send it",
            LinkAction.Prompt => "Put it on the command line",
            LinkAction.Web when windowId == WebWindowId => "Open it here",
            LinkAction.Web => "Open in browser",
            _ => null,
        };
        if (label is not null)
        {
            items.Add(new PointerMenuItem(label, "click", () => OnUiThread(() => OnLinkClicked(windowId, payload))));
        }

        if (value.Length > 0)
        {
            items.Add(new PointerMenuItem(
                action == LinkAction.Web ? "Copy link address" : "Copy the command",
                null,
                () => OnUiThread(() =>
                {
                    if (_clipboard is null)
                    {
                        RefuseCommand("this client has no clipboard to copy to");
                        return;
                    }

                    _clipboard(value);
                    Notice($"copied {Snippet(value)}", MessageSeverity.Info);
                }),
                _clipboard is not null));
        }
    }

    /// <summary>
    /// The focused pane's front window, popped out into a window of its own — when it is a panel that can float and the
    /// host can float it (the entry is ⌃P's, which lists it only then), after a rule.
    /// </summary>
    private void AddPopOut(List<PointerMenuItem> items)
    {
        var front = ActiveWindowId();
        if (FloatablePanelOf(front) is not null)
        {
            AddCommands(items, null, SharpMUTerm.Client.Panels.PanelFloatCommands.PopOut(front));
        }
    }

    /// <summary>Adds the ⌃P entries with these ids that the surface lists right now, in this order; null is a rule.</summary>
    private void AddCommands(List<PointerMenuItem> items, params string?[] ids)
    {
        var catalog = BuildCatalog();
        foreach (var id in ids)
        {
            if (id is null)
            {
                items.Add(PointerMenuItem.Separator);
                continue;
            }

            if (catalog.FirstOrDefault(c => c.Id == id) is { } command)
            {
                items.Add(new PointerMenuItem(command.Title, MenuKeyHint(command), () => OnUiThread(() => DispatchCommand(id))));
            }
        }
    }

    /// <summary>
    /// The key a catalog subtitle names, when its first part is one (<c>⌃B |</c>, <c>⌥R</c>, <c>F1</c>); null
    /// when it describes rather than names (<c>Aetherfall · connected</c>), since a menu has room for a key only.
    /// </summary>
    internal static string? ShortHint(string? subtitle)
    {
        var first = subtitle?.Split(" · ", 2)[0].Trim();
        if (first is not { Length: > 0 and <= 12 })
        {
            return null;
        }

        var key = first[0] is '⌃' or '⌥' or '⇧' or '^'
            || first.StartsWith("Alt+", StringComparison.Ordinal)
            || first.StartsWith("Ctrl+", StringComparison.Ordinal)
            || (first.Length is 2 or 3 && first[0] == 'F' && char.IsDigit(first[1]));
        return key ? first : null;
    }

    /// <summary>No rule at either end and never two together.</summary>
    private static List<PointerMenuItem> Tidy(List<PointerMenuItem> items)
    {
        var tidy = new List<PointerMenuItem>(items.Count);
        foreach (var item in items)
        {
            if (item.IsSeparator && (tidy.Count == 0 || tidy[^1].IsSeparator))
            {
                continue;
            }

            tidy.Add(item);
        }

        if (tidy.Count > 0 && tidy[^1].IsSeparator)
        {
            tidy.RemoveAt(tidy.Count - 1);
        }

        return tidy;
    }

    /// <summary>The pane whose rectangle holds <paramref name="point"/>, or null.</summary>
    private string? PaneAt(System.Drawing.Point point) =>
        RealisedPanes().FirstOrDefault(p => Contains(p.Rect, point)).PaneId;

    /// <summary>
    /// Tells the host where each pane is scrolled to, when any of that changed. Rides the frame, for
    /// <see cref="ReportPaneSizes"/>' reason: the numbers exist only once a layout is arranged.
    /// </summary>
    private void PublishScrollbars()
    {
        if (_pointer is null)
        {
            return;
        }

        var outputs = PaneOutputRects();
        var bars = new List<PaneScrollbar>(outputs.Count);
        foreach (var (paneId, rect) in outputs)
        {
            if (_workspace.Layout.FindPane(paneId) is not { ActiveTab: { } windowId } pane
                || pane.Frozen
                || _paneScrolls.GetValueOrDefault(windowId) is not { } panel)
            {
                continue;
            }

            // A pane split by scrolling back is measured as if it were whole: the track is the pane and the viewport the
            // rows the pane had before it split. The history can scroll no further down than that before the split closes
            // (MeetsTail), so the bar maps the same offsets either way, and opening or closing the split under a thumb
            // moves the thumb not at all.
            var viewport = ScrollbarViewportRows(windowId, panel);
            bars.Add(new PaneScrollbar(
                windowId, rect, panel.TotalContentHeight, viewport, panel.VerticalScrollOffset,
                offset => OnUiThread(() =>
                {
                    if (_paneScrolls.GetValueOrDefault(windowId) is { } live && live.VerticalScrollOffset != offset)
                    {
                        live.ScrollVerticalBy(offset - live.VerticalScrollOffset);
                        SyncScrollbackState(windowId);
                    }
                }),
                held => OnUiThread(() => HoldScrollbar(windowId, held))));
        }

        if (bars.Count == _scrollbars.Count && bars.Zip(_scrollbars).All(pair => pair.First.SameAs(pair.Second)))
        {
            return;
        }

        _scrollbars = bars;
        _pointer.Scrollbars(bars);
    }

    /// <summary>A control's arranged rectangle in desktop cells, or null before it has been arranged.</summary>
    private PaneRect? BoundsOf(IWindowControl control)
    {
        if (_window.GetLayoutNode(control) is not { } node || node.AbsoluteBounds.Width <= 0)
        {
            return null;
        }

        var origin = ContentOrigin();
        var bounds = node.AbsoluteBounds;
        return new PaneRect(origin.X + bounds.X, origin.Y + bounds.Y, bounds.Width, bounds.Height);
    }

    private static bool Contains(PaneRect rect, System.Drawing.Point point) =>
        point.X >= rect.X && point.X < rect.X + rect.Width && point.Y >= rect.Y && point.Y < rect.Y + rect.Height;
}
