using System.Text.Json;
using SharpMUTerm.Core.Text;
using TelnetNegotiationCore.Gmcp;

namespace SharpMUTerm.Core.Protocols;

/// <summary>What a <c>mudstd.frame</c> message asks the client to do, read by <see cref="GmcpFrames.Read"/>.</summary>
public enum FrameRequestKind
{
    /// <summary>Send <see cref="GmcpFrames.Support"/>: the server sent <c>mudstd.frame.query</c>.</summary>
    Query,

    /// <summary>Open the frame's window.</summary>
    Open,

    /// <summary>Write lines to the frame's window, cleared first when <see cref="FrameRequest.Clear"/>.</summary>
    Write,

    /// <summary>Close the frame's window: the server sent <c>mudstd.frame.close</c>.</summary>
    Close,

    /// <summary>The frame asks for content this client does not show: answer with <c>mudstd.frame.closed</c>.</summary>
    Refuse,
}

/// <summary>One <c>mudstd.frame</c> request, with the window it names already chosen.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Id">The server's id for the frame, as it sent it.</param>
/// <param name="Window">The window title the frame is shown under (empty for <see cref="FrameRequestKind.Query"/>).</param>
/// <param name="Lines">For <see cref="FrameRequestKind.Write"/>, the lines; otherwise empty.</param>
/// <param name="Clear">For <see cref="FrameRequestKind.Write"/>, whether the window is cleared first.</param>
public sealed record FrameRequest(FrameRequestKind Kind, string Id, string Window, IReadOnlyList<StyledLine> Lines, bool Clear = false);

/// <summary>
/// The client half of the GMCP <c>mudstd.frame</c> proposal for one connection
/// (<see href="https://mudstandards.org/gmcp/mudstandards_frame"/>): which frames the server has opened and the
/// window each is shown in. A frame is a spawn window, the kind a capture rule opens, so it gets a tab, the restore log,
/// search and the unread badge for nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only terminal content, and only as a tab.</b> <see cref="Support"/> says so, and that is the honest claim: every
/// frame is placed the way a capture window is, as a tab, whatever <c>type</c>, <c>align</c> or size it asks for. A
/// web view or image frame is refused with <c>mudstd.frame.closed</c> rather than opened empty.
/// </para>
/// <para>
/// <b>Server text names windows</b>, so a title is the label (else the id) through <see cref="ChannelCapture.WindowName"/>,
/// two frames never share one, and a connection holds at most <see cref="MaxFrames"/>. Text for a frame that was never
/// opened is dropped: a frame exists because the server opened it.
/// </para>
/// <para>Touched from the read loop and the UI thread, so every member takes <see cref="_gate"/>.</para>
/// </remarks>
public sealed class GmcpFrames
{
    /// <summary>What this client says it supports in <c>mudstd.frame.support</c>.</summary>
    public static FrameSupport Support { get; } = new([FrameTypes.Tab], [FrameContents.Terminal]);

    /// <summary>
    /// <c>mudstd.frame.query</c>. Spelled here until the TelnetNegotiationCore pinned has <c>GmcpPackages.MudstdFrameQuery</c>.
    /// </summary>
    public const string QueryPackage = "mudstd.frame.query";

    /// <summary>The most frames one connection may hold open.</summary>
    public const int MaxFrames = 32;

    /// <summary>The longest frame id kept; a longer one is refused.</summary>
    public const int MaxIdLength = 64;

    /// <summary>The most text one <c>mudstd.frame.terminal</c> message writes; the rest is cut.</summary>
    public const int MaxTextLength = 16 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<string, Frame> _frames = new(StringComparer.Ordinal);

    private sealed class Frame(string window)
    {
        public string Window { get; } = window;

        public (long Width, long Height)? Reported { get; set; }
    }

    /// <summary>The frames open now, by id, with their window titles.</summary>
    public IReadOnlyDictionary<string, string> Open
    {
        get
        {
            lock (_gate)
            {
                return _frames.ToDictionary(pair => pair.Key, pair => pair.Value.Window, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Forgets every frame: a new connection starts with none.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _frames.Clear();
        }
    }

    /// <summary>
    /// Reads one GMCP message. Null when it is not a <c>mudstd.frame</c> request this client acts on, or is malformed.
    /// </summary>
    public FrameRequest? Read(string package, string json)
    {
        if (!package.StartsWith("mudstd.frame.", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Is(package, QueryPackage))
        {
            return new FrameRequest(FrameRequestKind.Query, string.Empty, string.Empty, []);
        }

        try
        {
            if (Is(package, GmcpPackages.MudstdFrameOpen) && FrameOpen.TryParse(json, out var open))
            {
                return Opened(open);
            }

            if (Is(package, GmcpPackages.MudstdFrameTerminal) && FrameTerminal.TryParse(json, out var terminal))
            {
                return Written(terminal);
            }

            if (Is(package, GmcpPackages.MudstdFrameClose) && FrameClose.TryParse(json, out var close))
            {
                lock (_gate)
                {
                    return _frames.Remove(close.Id, out var frame)
                        ? new FrameRequest(FrameRequestKind.Close, close.Id, frame.Window, [])
                        : null;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private FrameRequest? Opened(FrameOpen open)
    {
        if (open.Id.Length > MaxIdLength)
        {
            return null;
        }

        if (open.Content is { } content && !string.Equals(content, FrameContents.Terminal, StringComparison.OrdinalIgnoreCase))
        {
            return new FrameRequest(FrameRequestKind.Refuse, open.Id, string.Empty, []);
        }

        lock (_gate)
        {
            // Reopening a frame keeps its window: the server is saying it again, not asking for a second one.
            if (_frames.TryGetValue(open.Id, out var existing))
            {
                existing.Reported = null; // and is owed `opened` again
                return new FrameRequest(FrameRequestKind.Open, open.Id, existing.Window, []);
            }

            if (_frames.Count >= MaxFrames)
            {
                return new FrameRequest(FrameRequestKind.Refuse, open.Id, string.Empty, []);
            }

            var name = ChannelCapture.WindowName(string.IsNullOrWhiteSpace(open.Label) ? open.Id : open.Label);
            if (name.Length == 0)
            {
                name = "Frame";
            }

            var window = name;
            for (var n = 2; _frames.Values.Any(frame => string.Equals(frame.Window, window, StringComparison.Ordinal)); n++)
            {
                window = $"{name} ({n})";
            }

            _frames[open.Id] = new Frame(window);
            return new FrameRequest(FrameRequestKind.Open, open.Id, window, []);
        }
    }

    private FrameRequest? Written(FrameTerminal terminal)
    {
        string window;
        lock (_gate)
        {
            if (!_frames.TryGetValue(terminal.Id, out var frame))
            {
                return null;
            }

            window = frame.Window;
        }

        var text = terminal.Ansi.Length > MaxTextLength ? terminal.Ansi[..MaxTextLength] : terminal.Ansi;
        var lines = new List<StyledLine>(MarkupLineParser.ParseAll(text.Replace("\r", string.Empty, StringComparison.Ordinal)));

        // A message is written whole, so a newline it ends with is the end of its last line, not a blank one after it.
        if (lines.Count > 0 && text.EndsWith('\n') && lines[^1].Text.Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var clear = terminal.Clear == true;
        return lines.Count == 0 && !clear ? null : new FrameRequest(FrameRequestKind.Write, terminal.Id, window, lines, clear);
    }

    /// <summary>
    /// The message to send now that the frame's window is <paramref name="columns"/> by <paramref name="rows"/>:
    /// <c>mudstd.frame.opened</c> the first time, <c>mudstd.frame.resized</c> after, nothing when it has not changed or
    /// the frame is not open.
    /// </summary>
    public FrameSized? Sized(string id, int columns, int rows)
    {
        lock (_gate)
        {
            if (!_frames.TryGetValue(id, out var frame) || columns <= 0 || rows <= 0)
            {
                return null;
            }

            var size = ((long)columns, (long)rows);
            if (frame.Reported == size)
            {
                return null;
            }

            var resized = frame.Reported is not null;
            frame.Reported = size;
            return new FrameSized(id, new FrameSize(columns, rows), resized);
        }
    }

    /// <summary>
    /// The player closed the frame's window: forgets it and returns <c>mudstd.frame.closed</c> with reason
    /// <c>user</c>, or null when the frame was not open.
    /// </summary>
    public FrameClosed? ClosedByUser(string id)
    {
        lock (_gate)
        {
            return _frames.Remove(id) ? new FrameClosed(id, "user") : null;
        }
    }

    private static bool Is(string package, string expected) =>
        string.Equals(package, expected, StringComparison.OrdinalIgnoreCase);
}
