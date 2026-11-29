using SharpMUTerm.Core.Session;
using SharpMUTerm.Core.Workspaces;

namespace SharpMUTerm.Tui;

/// <summary>
/// F8 ▸ <c>main tab picks the target</c> (<see cref="Core.Configuration.InputSettings.MainTabTarget"/>): with it on,
/// only a character's main window decides who a typed line goes to.
/// <para>
/// Off, ⏎ goes to whoever owns the window in front of the focused pane (<see cref="WindowSession"/>), so clicking
/// another character's Chat tab moves the command line to that character. Players who keep several characters' captures
/// on screen asked for that to stop: on, bringing a capture, a panel, the map or the web view forward leaves the command
/// line with the character whose main window was last in front, and only another main window moves it. The prompt and
/// the bar's colour read <see cref="SendTarget"/>, so they say who that is.
/// </para>
/// <para>
/// The main window last in front is recorded whether the setting is on or not, so turning it on applies at once. If that
/// character's session has gone, or no main window has been in front yet, the window's own owner answers, as with the
/// setting off.
/// </para>
/// </summary>
internal sealed partial class SharpMUTermApp
{
    /// <summary>The session key of the character whose main window was last brought forward.</summary>
    private string? _mainTabOwner;

    /// <summary>Notes the window just activated if it is a character's main window.</summary>
    private void NoteMainTab(string windowId)
    {
        if (_workspace.FindWindow(windowId) is { Kind: WindowKind.Main } window
            && (WindowSession(windowId)?.SessionKey ?? window.SessionKey) is { Length: > 0 } key)
        {
            _mainTabOwner = key;
        }
    }

    /// <summary>
    /// The session the main tab keeps the command line on while <paramref name="windowId"/> is in front, or null when
    /// the window's own owner decides: the setting is off, the window is a main window itself, or no main window's
    /// character has a session.
    /// </summary>
    private WorldSession? MainTabSession(string windowId)
    {
        if (!_config.Input.MainTabTarget
            || _mainTabOwner is not { } key
            || _workspace.FindWindow(windowId) is { Kind: WindowKind.Main })
        {
            return null;
        }

        return _sessions.Find(key);
    }

    /// <summary>For tests: who the main tab keeps the command line on, if anyone.</summary>
    internal string? MainTabOwner => _mainTabOwner;

    /// <summary>For tests: the session key ⏎ would send to now.</summary>
    internal string? SendTargetKey => SendTarget()?.SessionKey;
}
