using SharpMUTerm.Core.Text;
using static SharpMUTerm.Tui.MarkupText;

namespace SharpMUTerm.Tui;

/// <summary>
/// A link's right-click menu. An MXP <c>&lt;SEND HREF="a|b|c"&gt;</c> (or Pueblo's <c>xch_cmd</c> link around one)
/// offers each of its commands, a one-command link what a click does and a copy — in the window's own menu, and in a
/// terminal, which has none, in this chooser.
/// </summary>
internal sealed partial class SharpMUTermApp
{
    private readonly ListOverlay _sendMenu;

    private int _sendMenuSelected;

    internal ListOverlay SendMenu => _sendMenu;

    /// <summary>Sends, or puts on the command line, one command of a menu, as a click on a one-command link would.</summary>
    private void RunSendChoice(string windowId, LinkAction action, string command) =>
        OnLinkClicked(windowId, (action == LinkAction.Prompt ? LinkPayload.PromptScheme : LinkPayload.SendScheme) + command);

    /// <summary>
    /// The chooser a host without menus gets on a right click over a link: the entries the window's menu lists for it
    /// (<see cref="AddLinkItems"/>), ↑↓ and ⏎, or a digit for one of the first nine. A server's menu lists each command
    /// by its label; a one-command link lists what a click does and the copy.
    /// </summary>
    internal void ShowSendMenu(string windowId, string url)
    {
        if (AnyOverlayOpen)
        {
            return;
        }

        var items = new List<PointerMenuItem>();
        AddLinkItems(items, windowId, url);
        var payload = LinkPayload.Parse(url);
        var entries = items.Where(i => !i.IsSeparator).Select((i, index) => new SendMenuEntry(i.Label, DetailFor(i, index, payload), i.Run, i.Enabled)).ToList();
        if (entries.Count == 0)
        {
            return;
        }

        _sendMenuSelected = Math.Max(0, entries.FindIndex(e => e.Enabled));
        var to = WindowSession(windowId) is { } session ? SessionTitle(session) : null;
        var title = payload.Action switch
        {
            LinkAction.Prompt => "Put on the command line",
            LinkAction.Web => "Link",
            _ => to is null ? "Send" : $"Send to {Snippet(to)}",
        };
        _sendMenu.Open(
            "menu",
            title,
            width => SendMenuLines(entries, _sendMenuSelected, width),
            key =>
            {
                switch (key.Key)
                {
                    case ConsoleKey.UpArrow:
                        _sendMenuSelected = Step(entries, _sendMenuSelected, -1);
                        return true;
                    case ConsoleKey.DownArrow:
                        _sendMenuSelected = Step(entries, _sendMenuSelected, 1);
                        return true;
                    case ConsoleKey.Enter when entries[_sendMenuSelected].Enabled:
                        entries[_sendMenuSelected].Run();
                        return false;
                    case >= ConsoleKey.D1 and <= ConsoleKey.D9 when key.Key - ConsoleKey.D1 < entries.Count && entries[key.Key - ConsoleKey.D1].Enabled:
                        entries[key.Key - ConsoleKey.D1].Run();
                        return false;
                    default:
                        return true;
                }
            },
            width: SendMenuLines(entries, 0, int.MaxValue).Max(MarkupText.VisibleLength));
    }

    /// <summary>One row of the chooser: what it is called, what it sends or opens when that is not its name, and what it does.</summary>
    internal sealed record SendMenuEntry(string Label, string? Detail, Action Run, bool Enabled = true);

    /// <summary>
    /// The command a row sends, shown beside its label: a menu entry's own, or the link's for the row a click runs. A
    /// menu's rows are its choices in order (<see cref="AddLinkItems"/>), so a row is paired with its choice by position;
    /// two choices with one label (or labels cut to the same text) each show their own command.
    /// </summary>
    private static string? DetailFor(PointerMenuItem item, int index, LinkPayload payload)
    {
        if (payload.Choices is { } choices)
        {
            return index < choices.Count && choices[index] is var choice && choice.Command != choice.Label ? choice.Command : null;
        }

        return item.Hint == "click" ? payload.Target : null;
    }

    private static int Step(List<SendMenuEntry> entries, int from, int by)
    {
        for (var i = from + by; i >= 0 && i < entries.Count; i += by)
        {
            if (entries[i].Enabled)
            {
                return i;
            }
        }

        return from;
    }

    internal static List<string> SendMenuLines(IReadOnlyList<SendMenuEntry> entries, int selected, int width)
    {
        var lines = new List<string>();
        var column = entries.Max(e => e.Label.Length) + 2;
        for (var i = 0; i < entries.Count; i++)
        {
            var key = i < 9 ? $"{i + 1}" : " ";
            var mark = i == selected ? $"[bold {ScreenPalette.Accent}]▸[/]" : " ";
            var ink = entries[i].Enabled ? ScreenPalette.Value : ScreenPalette.Label;
            var detail = entries[i].Detail is { } d ? $"[{ScreenPalette.Label}]{Escape(Snippet(d))}[/]" : string.Empty;
            lines.Add($"{mark} [{ScreenPalette.Label}]{key}[/] [{(i == selected ? "bold " : string.Empty)}{ink}]{Escape(entries[i].Label.PadRight(column))}[/]{detail}");
        }

        lines.Add(string.Empty);
        lines.Add($"[{ScreenPalette.Label}]↑↓ select · ⏎ or a digit chooses · Esc cancels[/]");
        return lines;
    }

    /// <summary>
    /// The first cell of a <c>&lt;SEND&gt;</c> menu in <paramref name="windowId"/>'s pane (of any link, with
    /// <paramref name="anyLink"/>), read off the arranged frame; for the demo and tests.
    /// </summary>
    internal System.Drawing.Point? MenuLinkCell(string windowId, bool anyLink = false)
    {
        var size = _system.ConsoleDriver.ScreenSize;
        for (var y = 0; y < size.Height; y++)
        {
            for (var x = 0; x < size.Width; x++)
            {
                var cell = new System.Drawing.Point(x, y);
                if (TargetAt(cell) is { Kind: PointerKind.Link } target && LinkOf(target) is { } link && (anyLink || link.Payload.Choices is not null) && link.WindowId == windowId)
                {
                    return cell;
                }
            }
        }

        return null;
    }
}
