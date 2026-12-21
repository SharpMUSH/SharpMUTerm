using SharpMUTerm.Core.Protocols;
using SharpMUTerm.Core.Session;
using SharpMUTerm.Core.Workspaces;

namespace SharpMUTerm.Tui;

/// <summary>
/// GMCP <c>mudstd.frame</c>: a terminal frame the server opens is a spawn window of its character's, the kind a capture
/// rule opens (<see cref="GmcpFrames"/>, Core). Opened as a background tab when the server opens it, written to by
/// <c>mudstd.frame.terminal</c>, closed by <c>mudstd.frame.close</c>. Its size is the pane's output rectangle, the one
/// NAWS reports, sent as <c>opened</c> then <c>resized</c>; closing its tab tells the server <c>closed</c>, <c>user</c>.
/// </summary>
internal sealed partial class SharpMUTermApp
{
    /// <summary>Each frame's window, with the session and the server's id for it. UI thread only.</summary>
    private readonly Dictionary<string, (WorldSession Session, string FrameId)> _frameWindows = new(StringComparer.Ordinal);

    private void OnFrameRequest(WorldSession session, FrameRequest request)
    {
        var id = Workspace.SpawnWindowId(session.SessionKey, request.Window);
        switch (request.Kind)
        {
            case FrameRequestKind.Open:
                OpenFrameWindow(session, request);
                break;
            case FrameRequestKind.Write:
                if (!_frameWindows.ContainsKey(id))
                {
                    OpenFrameWindow(session, request); // not opened here yet, say after a restart of the shell's view
                }

                if (request.Clear)
                {
                    ClearFrameWindow(id);
                }

                var window = _workspace.FindWindow(id) ?? _workspace.PlaceSpawn(request.Window, session.SessionKey);
                foreach (var line in request.Lines)
                {
                    _workspace.NoteActivity(id);
                    DeliverSpawnLine(session, window, line, existed: true);
                }

                break;
            case FrameRequestKind.Close:
                // Forgotten first, so closing the tab is not reported as the player's.
                _frameWindows.Remove(id);
                if (_workspace.FindWindow(id) is not null)
                {
                    CloseWindow(id); // rebuilds the pane area itself
                }

                break;
        }
    }

    private void OpenFrameWindow(WorldSession session, FrameRequest request)
    {
        var existed = _workspace.FindWindow(Workspace.SpawnWindowId(session.SessionKey, request.Window)) is { } known
            && _workspace.Layout.FindWindow(known.Id) is not null;
        var window = _workspace.PlaceSpawn(request.Window, session.SessionKey);
        _frameWindows[window.Id] = (session, request.Id);
        window.OwnerLabel ??= SessionTitle(session);
        PaneContentFor(window.Id, window.Title);
        if (!existed)
        {
            PlaceNewSpawnWindow(session, window.Id);
            RebuildPaneArea();
        }
        else
        {
            RefreshTabTitles();
        }
    }

    /// <summary>
    /// <c>clear</c>: the frame's window starts empty. Everything that indexes its buffer goes with the lines, as a trim
    /// that took them all would take it (the freeze point, the away, NEW and search bars, reserved pictures).
    /// </summary>
    private void ClearFrameWindow(string windowId)
    {
        if (_lines.TryGetValue(windowId, out var buffer))
        {
            buffer.Clear();
        }

        _freezePoints.Remove(windowId);
        _awayPending.Remove(windowId);
        _awayMarks.Remove(windowId);
        _missedFrom.Remove(windowId);
        _reservedPictures.Remove(windowId);
        if (_searchMark is { } search && string.Equals(search.WindowId, windowId, StringComparison.Ordinal))
        {
            _searchMark = null;
        }

        RepaintPane(windowId);
    }

    /// <summary>From <see cref="CloseWindow"/>: a frame's window the server did not close was closed by the player.</summary>
    private void NoteFrameWindowClosed(string windowId)
    {
        if (_frameWindows.Remove(windowId, out var frame) && frame.Session.IsConnected)
        {
            frame.Session.ReportFrameClosedByUser(frame.FrameId);
        }
    }

    /// <summary>From <see cref="ReportPaneSizes"/>: each frame's pane, in cells. Sent only when it changed.</summary>
    private void ReportFrameSizes(IReadOnlyDictionary<string, PaneRect> rects)
    {
        foreach (var (windowId, frame) in _frameWindows)
        {
            if (frame.Session.IsConnected
                && _workspace.Layout.FindWindow(windowId) is { } pane
                && rects.TryGetValue(pane.Id, out var rect)
                && !rect.IsEmpty)
            {
                frame.Session.ReportFrameSize(frame.FrameId, rect.Width, rect.Height);
            }
        }
    }
}
