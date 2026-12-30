using SharpMUTerm.Tui;

namespace SharpMUTerm.Avalonia;

/// <summary>
/// The desktop window as a <see cref="ClientHost"/>: this driver, the window's clipboard, no focus reports, and
/// the keys a window delivers differently from a terminal. <see cref="TerminalView"/> acts on
/// <see cref="Maximise"/> and <see cref="Paste"/> by reading them from here, so the chords the window keeps and
/// the chords the client's surfaces are told it keeps are one list.
/// </summary>
internal static class WindowHost
{
    /// <summary>⌥⏎ maximises and restores, as in Windows Terminal. The client's ⌥⏎ newline is the cost.</summary>
    public static ReservedChord Maximise { get; } = new(
        new HostChord(ConsoleKey.Enter, ConsoleModifiers.Alt, "Alt+⏎", "Alt+Enter"), "maximises and restores the window");

    /// <summary>
    /// ⌥F4 closes the window, as every Windows program does. The main window's close is the quit prompt; a floating
    /// panel docks; the settings window closes. Taken by the window before any view sees it
    /// (<see cref="WindowChrome.CloseOnAltF4"/>): a view that claimed it as a key left Windows nothing to close.
    /// </summary>
    public static ReservedChord Close { get; } = new(
        new HostChord(ConsoleKey.F4, ConsoleModifiers.Alt, "Alt+F4", "Alt+F4"), "closes the window");

    /// <summary>
    /// ⌥Space opens the window menu (move, size, minimise, close), as in every Windows program. The view leaves it
    /// unhandled (<see cref="TerminalView"/>), so the platform's default handling opens the menu; a handled key never
    /// reaches it. Where the window manager has no such menu, nothing happens.
    /// </summary>
    public static ReservedChord WindowMenu { get; } = new(
        new HostChord(ConsoleKey.Spacebar, ConsoleModifiers.Alt, "Alt+Space", "Alt+Space"), "opens the window menu");

    /// <summary>F11 goes in and out of full screen, as in a browser or Windows Terminal. A macro on F11 is the cost.</summary>
    public static ReservedChord FullScreen { get; } = new(
        new HostChord(ConsoleKey.F11, 0, "F11", "F11"), "goes in and out of full screen");

    /// <summary>⇧F11 goes in and out of windowed full screen: a borderless window the size of the screen.</summary>
    public static ReservedChord WindowedFullScreen { get; } = new(
        new HostChord(ConsoleKey.F11, ConsoleModifiers.Shift, "Shift+F11", "Shift+F11"), "goes in and out of windowed full screen");

    /// <summary>
    /// The window's zoom chords. Ctrl+0 is not one of them: ⌃1–⌃9 and ⌃0 go to the open characters
    /// (<c>SharpMUTermApp.JumpToCharacter</c>), so the reset is Ctrl+Numpad 0, the output's right-click menu and ⌃P.
    /// </summary>
    public static IReadOnlyList<ReservedChord> Zoom { get; } =
    [
        new(new HostChord(ConsoleKey.OemPlus, ConsoleModifiers.Control, "Ctrl+=", "Ctrl+="), "zooms in"),
        new(new HostChord(ConsoleKey.OemPlus, ConsoleModifiers.Control | ConsoleModifiers.Shift, "Ctrl++", "Ctrl++"), "zooms in"),
        new(new HostChord(ConsoleKey.Add, ConsoleModifiers.Control, "Ctrl+Add", "Ctrl+Add"), "zooms in"),
        new(new HostChord(ConsoleKey.OemMinus, ConsoleModifiers.Control, "Ctrl+-", "Ctrl+-"), "zooms out"),
        new(new HostChord(ConsoleKey.Subtract, ConsoleModifiers.Control, "Ctrl+Subtract", "Ctrl+Subtract"), "zooms out"),
        new(new HostChord(ConsoleKey.NumPad0, ConsoleModifiers.Control, "Ctrl+NumPad0", "Ctrl+NumPad0"), "resets terminal zoom"),
    ];

    /// <summary>Paste is the window's, on the terminal conventions, so a bare ⌃V still reaches the client as a key.</summary>
    public static IReadOnlyList<ReservedChord> Paste { get; } =
    [
        new(new HostChord(ConsoleKey.V, ConsoleModifiers.Control | ConsoleModifiers.Shift, "Ctrl+Shift+V", "Ctrl+Shift+V"), "paste (a bare Ctrl+V reaches the client as a key)"),
        new(new HostChord(ConsoleKey.Insert, ConsoleModifiers.Shift, "Shift+Insert", "Shift+Insert"), "paste (a bare Ctrl+V reaches the client as a key)"),
    ];

    /// <summary>
    /// A window reports Ctrl and Shift on Enter, so either reaches the command line's modified-⏎ arm as a
    /// newline. ⌃⏎ is the one surfaces name.
    /// </summary>
    public static HostKeys Keys { get; } = new()
    {
        Newline = new HostChord(ConsoleKey.Enter, ConsoleModifiers.Control, "Ctrl+⏎", "Ctrl+Enter"),
        Reserved = [Maximise, Close, WindowMenu, FullScreen, WindowedFullScreen, .. Paste, .. Zoom],

        // Avalonia reports the key and its modifiers: ⌃digit, ⌃⇧letter, ⌃Tab and ⌥O arrive as themselves.
        ReportsChordsWhole = true,

        // KeyMapper reads Key.NumPad0–9 (Num Lock on) and hands the client ConsoleKey.NumPad0–9 with the digit.
        DeliversNumpad = true,
    };

    /// <param name="driver">The window's driver.</param>
    /// <param name="clipboard">Where a copy goes.</param>
    /// <param name="chrome">
    /// Which chrome the window draws natively. The header, the rail and the tab strips by default (<see cref="HostChrome.Native"/>), which is the window a person runs;
    /// <see cref="HostChrome.None"/> for <c>--render-png</c> and <c>--cell-chrome</c>, where the cells carry it all.
    /// </param>
    /// <param name="emulated">
    /// <c>--emulated</c>: nothing native. Every surface the window would draw itself is left to the cells, and the
    /// pointer presenter drops the native views it would otherwise lay over them (<see cref="WindowPointer.CellsOnly"/>).
    /// </param>
    public static ClientHost Create(AvaloniaConsoleDriver driver, Action<string>? clipboard, HostChrome? chrome = null, bool emulated = false)
    {
        var host = Build(driver, clipboard, emulated ? HostChrome.None : chrome);
        driver.Pointer.CellsOnly = emulated;
        driver.TextSize.SizesAreas = !emulated;
        return emulated
            ? host with
            {
                NativeSettings = null,
                NativePalette = null,
                NativeComposer = null,
                NativeModals = null,
                FloatingPanels = null,
                FilePicker = null,
            }
            : host;
    }

    private static ClientHost Build(AvaloniaConsoleDriver driver, Action<string>? clipboard, HostChrome? chrome) => new()
    {
        Name = "window",
        Driver = driver,
        Capabilities = WindowOptions.Capabilities,
        Clipboard = clipboard,
        OpenUrl = ExternalBrowser.Open,
        OpenFile = ExternalBrowser.OpenFile,
        OpenFolder = FolderOpener.Open,

        // Focus reporting is a terminal escape, and its focus-in arrives disguised as a Tab: in a window it
        // would only ever turn a real Tab after a pause into a "you were away" bar.
        FocusReporting = false,
        Keys = Keys,
        RunsInline = false,
        Pointer = driver.Pointer,
        CellMetrics = driver.CellMetrics,
        SixelCell = SharpMUTermApp.SixelCellSize(null),

        // The same desktop device as the terminal: both are desktop processes on the same machine.
        Audio = () => SharpMUTerm.Audio.DesktopAudio.TryCreate(),

        // Discord's IPC is a local socket either host can reach.
        Presence = () => new SharpMUTerm.Core.Presence.DiscordIpc(),

        // A live region a screen reader watches; the terminal has none, and --plain is its answer.
        Announcer = driver.Announcer,
        ScreenIsSeen = true,

        // F7 and F8 open a native settings window generated from their declarations; the rest stay cell screens.
        NativeSettings = driver.Settings,

        // The header band and the connections sidebar are the window's own controls, beside the cell grid rather
        // than over it (MainWindow, DesktopLayer): the client draws neither.
        Chrome = chrome ?? HostChrome.Desktop,
        // ⌃P is a native palette over the window, listing the same rows as the cell one.
        NativePalette = driver.Palette,

        // F1 and the docked composer are a native editor: a proportional or monospace face, IME, native selection and
        // a real underline under a misspelling. The draft, the send and the keys stay the client's.
        NativeComposer = driver.Composer,

        // The quit prompt, ⌃F, ⌃R, ⌥M and the welcome are native modals over the window, the prompt always in front.
        NativeModals = driver.Modals,
        // The title bar and the taskbar entry say who is in front: Character@World — SharpMUTerm.
        Title = driver.TitleBar,

        // A panel popped out is a window of its own, owned by the main one, for a second monitor.
        FloatingPanels = driver.Floating,

        // A page while the window is behind another: a desktop notification and the taskbar's attention state.
        Attention = driver.Attention,

        // An import from another client starts at the desktop's own file picker.
        FilePicker = driver.FilePicker,

        // F11 full screen, ⇧F11 windowed full screen, and how the window opens (the Window settings page).
        WindowModes = driver.WindowModes,

        // F7's background transparency is drawn here: every plane at the level, over a translucent desktop window.
        Translucency = driver.Translucency,

        // The Text size page and the zoom: the window draws its cells and its native views at the sizes the client says.
        TextSize = driver.TextSize,

        // Set by the live launch alone (ClientLaunch.Run), so the demo and every test ask GitHub nothing.
        Updates = null,
    };
}
