using SharpConsoleUI.Drivers;

namespace SharpMUTerm.Tui;

/// <summary>Where the client's title goes (<see cref="SharpMUTerm.Client.Chrome.WindowTitle"/>), as a host shows it.</summary>
internal interface IWindowTitle
{
    /// <summary>Shows <paramref name="title"/>. Called on the client's thread, only when the title changed.</summary>
    void Show(string title);

    /// <summary>Gives the title back to whatever had it before the client: called once, as the client's loop ends.</summary>
    void Restore();
}

/// <summary>
/// The terminal's title (its window or tab), set with OSC 2 through the driver's own <see cref="IConsoleDriver.SetTitle"/>
/// (SharpConsoleUI 2.12), which strips control characters, keeps the title the terminal had on xterm's title stack
/// (<c>CSI 22 ; 2 t</c>) before the first one and gives it back (<c>CSI 23 ; 2 t</c>) when handed null — and on exit
/// even if nothing here does, so the shell's own title returns when the client quits.
/// </summary>
internal sealed class TerminalTitle(IConsoleDriver driver) : IWindowTitle
{
    public void Show(string title) => driver.SetTitle(title);

    public void Restore() => driver.SetTitle(null);
}
