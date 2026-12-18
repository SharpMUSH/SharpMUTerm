using SharpMUTerm.Core.Configuration;
using Color = SharpConsoleUI.Color;
using Point = System.Drawing.Point;
using SharpConsoleUI;
using SharpConsoleUI.Core;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Layout;
using SharpMUTerm.Tui;
using Size = SharpConsoleUI.Helpers.Size;

namespace SharpMUTerm.Avalonia;

/// <summary>
/// A SharpConsoleUI console driver with no console behind it: the framework writes cells into a
/// <see cref="CellGrid"/>, <see cref="Flush"/> publishes them as a <see cref="ScreenFrame"/>, and a window paints
/// that frame. Input goes the other way — the window turns its own key and pointer events into the
/// <see cref="ConsoleKeyInfo"/>s and mouse flags a terminal driver would have parsed out of escapes, and raises
/// them here.
/// <para>
/// Nothing in it touches Avalonia, so it can be driven by a test, or by <c>--render-png</c>, with no window at
/// all. Both interfaces are public in the framework and nothing in the framework casts to a concrete driver,
/// which is what makes a third-party driver possible.
/// </para>
/// <para>
/// <b>It speaks the Kitty graphics protocol, and that is the point of it.</b> It reports
/// <see cref="SupportsKittyGraphics"/>, so the client sends a pane picture as pixels plus placeholder cells,
/// exactly as it would to kitty. A terminal on Windows cannot be reached that way (ConPTY drops the escapes);
/// this driver keeps the pixels in a <see cref="PictureStore"/> and the renderer draws them over the cells.
/// </para>
/// </summary>
internal sealed class AvaloniaConsoleDriver : IConsoleDriver, IGraphicsProtocol, IMouseInjector, IDisposable
{
    private readonly CellGrid _grid;
    private CaretState _caret;
    private ScreenFrame _frame;
    private long _frames;

    public AvaloniaConsoleDriver(int columns, int rows)
    {
        _grid = new CellGrid(columns, rows);
        _frame = ScreenFrame.Empty(_grid.Width, _grid.Height);
    }

    public event EventHandler<ConsoleKeyInfo>? KeyPressed;

    public event EventHandler<string>? Paste;

    public event IConsoleDriver.MouseEventHandler? MouseEvent;

    public event EventHandler<Size>? ScreenResized;

    /// <summary>Raised on the framework's render thread whenever a new frame is published.</summary>
    public event Action? FrameReady;

    /// <summary>Raised when the framework stops the driver — the loop is ending.</summary>
    public event Action? Stopped;

    public Size ScreenSize => new(_grid.Width, _grid.Height);

    /// <summary>The last published frame. Safe to read from any thread.</summary>
    public ScreenFrame Frame => Volatile.Read(ref _frame);

    /// <summary>How many frames have been published.</summary>
    public long FrameCount => Interlocked.Read(ref _frames);

    public PictureStore Pictures { get; } = new();

    /// <summary>What the client says is under the pointer, for the window to show (<see cref="WindowPointer"/>).</summary>
    public WindowPointer Pointer { get; } = new();

    public CellMetrics CellMetrics { get; } = new();

    /// <summary>The window's screen-reader regions; the window adds them beside the view.</summary>
    public WindowAnnouncer Announcer { get; } = new();

    /// <summary>The window's native settings window, which the main window owns (<see cref="SettingsPresenter"/>).</summary>
    public SettingsPresenter Settings { get; } = new();

    /// <summary>The window's native ⌃P, drawn over everything in the main window (<see cref="PalettePresenter"/>).</summary>
    public PalettePresenter Palette { get; } = new();

    /// <summary>The window's native F1, drawn over the cells in the main window (<see cref="ComposerPresenter"/>).</summary>
    public ComposerPresenter Composer { get; } = new();

    /// <summary>
    /// The window's native quit prompt, ⌃F, ⌃R, ⌥M and welcome, drawn over everything in the main window, the quit prompt
    /// always in front (<see cref="ModalPresenter"/>).
    /// </summary>
    public ModalPresenter Modals { get; } = new();

    /// <summary>The panels popped out into windows of their own (<see cref="ClientHost.FloatingPanels"/>).</summary>
    public FloatingPanelPresenter Floating { get; } = new();

    /// <summary>The window's title for what is in front, which the main window shows (<see cref="WindowTitleBar"/>).</summary>
    public WindowTitleBar TitleBar { get; } = new();

    /// <summary>F7's background transparency, which the main window draws (<see cref="WindowTranslucency"/>).</summary>
    public WindowTranslucency Translucency { get; } = new();

    /// <summary>The Text size page's sizes and the zoom, which the main window draws at (<see cref="WindowTextSize"/>).</summary>
    public WindowTextSize TextSize { get; } = new();

    /// <summary>The window's alerts while it is behind another (<see cref="WindowAttention"/>).</summary>
    public WindowAttention Attention { get; } = new();

    /// <summary>The desktop's file picker, for an import from another client (<see cref="WindowFilePicker"/>).</summary>
    public WindowFilePicker FilePicker { get; } = new();

    /// <summary>Full screen, windowed full screen, maximised and windowed (<see cref="WindowModes"/>).</summary>
    public WindowModes WindowModes { get; } = new();

    public bool IsRunning { get; private set; }

    // ── IConsoleDriver: output ────────────────────────────────────────────────────────────────

    public void Initialize(ConsoleWindowSystem windowSystem)
    {
    }

    public void Start() => IsRunning = true;

    public void Stop()
    {
        IsRunning = false;
        Stopped?.Invoke();
    }

    public void Clear() => _grid.Clear();

    public void Flush()
    {
        // The band the client said while this frame was painted (PostBufferPaint runs before the flush, on this thread).
        var frame = _grid.Snapshot(_caret);
        if (Pointer.Band is { } band && band.Top + band.Rows <= frame.Height)
        {
            frame = frame.WithBand(band);
        }

        if (Pointer.Dividers is { Count: > 0 } dividers)
        {
            frame = frame.WithDividers(dividers);
        }

        Volatile.Write(ref _frame, frame);
        Interlocked.Increment(ref _frames);
        FrameReady?.Invoke();
    }

    public void SetNarrowCell(int x, int y, char character, Color fg, Color bg) =>
        _grid.Set(x, y, new GridCell(new System.Text.Rune(character), null, fg, bg, TextDecoration.None, false));

    public void FillCells(int x, int y, int width, char character, Color fg, Color bg) =>
        _grid.Fill(x, y, width, new GridCell(new System.Text.Rune(character), null, fg, bg, TextDecoration.None, false));

    public void WriteBufferRegion(int destX, int destY, CharacterBuffer source, int srcX, int srcY, int width, Color fallbackBg) =>
        _grid.CopyFrom(destX, destY, source, srcX, srcY, width, fallbackBg);

    /// <summary>Every flush publishes the whole grid, so there is no dirty count to report.</summary>
    public int GetDirtyCharacterCount() => 0;

    public void SetCursorPosition(int x, int y) => MoveCaret(_caret with { X = x, Y = y });

    public void SetCursorVisible(bool visible) => MoveCaret(_caret with { Visible = visible });

    public void SetCursorShape(CursorShape shape) => MoveCaret(_caret with { Shape = shape });

    public void ResetCursorShape() => MoveCaret(_caret with { Shape = default });

    /// <summary>
    /// The framework places the caret after a frame is flushed, and since 2.11 it neither repeats an unchanged
    /// caret nor paints a frame that has nothing dirty, so a caret held until the next flush could wait for ever.
    /// A move republishes the last frame with the caret where it now is; the cells are shared, not copied.
    /// </summary>
    private void MoveCaret(CaretState caret)
    {
        _caret = caret;
        var frame = Volatile.Read(ref _frame);
        if (frame.Caret == caret || frame.Width != _grid.Width || frame.Height != _grid.Height)
        {
            return;
        }

        Volatile.Write(ref _frame, frame.WithCaret(caret));
        Interlocked.Increment(ref _frames);
        FrameReady?.Invoke();
    }

    // ── IGraphicsProtocol ─────────────────────────────────────────────────────────────────────

    public bool SupportsKittyGraphics => true;

    public void TransmitImage(uint imageId, byte[] pngData, int columns, int rows) =>
        Pictures.AddEncoded(imageId, pngData, columns, rows);

    public void TransmitRawRgb(uint imageId, byte[] rgbData, int pixelWidth, int pixelHeight, int columns, int rows) =>
        Pictures.AddRgb(imageId, rgbData, pixelWidth, pixelHeight, columns, rows);

    public void UpdateRawRgbFrame(uint imageId, byte[] rgbData, int pixelWidth, int pixelHeight) =>
        Pictures.UpdateRgb(imageId, rgbData, pixelWidth, pixelHeight);

    public void DeleteImage(uint imageId) => Pictures.Remove(imageId);

    // ── Input, raised by the window ───────────────────────────────────────────────────────────

    public void RaiseKey(ConsoleKeyInfo key) => KeyPressed?.Invoke(this, key);

    public void RaiseMouse(List<MouseFlags> flags, Point cell) => MouseEvent?.Invoke(this, flags, cell);

    void IMouseInjector.InjectMouse(List<MouseFlags> flags, Point cell) => RaiseMouse(flags, cell);

    public void RaisePaste(string text) => Paste?.Invoke(this, text);

    /// <summary>The window changed size in cells. A no-op when the size is unchanged.</summary>
    public void Resize(int columns, int rows)
    {
        columns = Math.Max(1, columns);
        rows = Math.Max(1, rows);
        if (columns == _grid.Width && rows == _grid.Height)
        {
            return;
        }

        _grid.Resize(columns, rows);
        ScreenResized?.Invoke(this, ScreenSize);
    }

    public void Dispose() => Pictures.Dispose();
}

/// <summary>
/// The window's half of <see cref="IWindowTranslucency"/>: the client says F7's level on its own thread, and the main
/// window, which subscribes, asks the desktop for a translucent window and paints its planes at that level on Avalonia's.
/// </summary>
internal sealed class WindowTranslucency : IWindowTranslucency
{
    /// <summary>The last level, 0 (opaque) before the client has said one.</summary>
    public int Percent { get; private set; }

    /// <summary>Raised on the client's thread with each new level.</summary>
    public event Action<int>? Changed;

    public void Show(int percent)
    {
        Percent = Math.Clamp(percent, 0, SharpMUTerm.Core.Configuration.TextSettings.MaxBackgroundTransparency);
        Changed?.Invoke(Percent);
    }

    /// <summary>
    /// How opaque the window's planes are drawn for F7's <paramref name="percent"/>, on a window the desktop made
    /// <paramref name="actual"/>: 255 (opaque) at 0% or where the desktop gave no translucency — a plane drawn translucent
    /// on an opaque window would show black, not the desktop — else the rest of 255 the level leaves, 0 at 100%.
    /// </summary>
    public static byte PlaneAlpha(int percent, global::Avalonia.Controls.WindowTransparencyLevel actual) =>
        percent <= 0 || actual == global::Avalonia.Controls.WindowTransparencyLevel.None
            ? (byte)255
            : (byte)Math.Round(255 * (100 - Math.Min(percent, 100)) / 100.0);
}

/// <summary>
/// The window's half of <see cref="IWindowTextSize"/>: the client says the sizes on its own thread, and the main window,
/// which subscribes, redraws at them on Avalonia's; the window's zoom keys and Ctrl+wheel ask the client to step the zoom
/// through <see cref="RequestZoom"/>. With no client listening (a test of the view alone) a request steps
/// <see cref="Current"/> here, so the keys still zoom.
/// </summary>
internal sealed class WindowTextSize : IWindowTextSize
{
    private DisplaySettings _current = new();

    /// <summary>The sizes in force: the configuration's until the client says otherwise.</summary>
    public DisplaySettings Current => Volatile.Read(ref _current);

    /// <summary>Whether the window draws native views whose sizes the page's areas set; false in <c>--emulated</c>.</summary>
    public bool SizesAreas { get; set; } = true;

    /// <summary>Raised with each new set of sizes, on whichever thread said them.</summary>
    public event Action<DisplaySettings>? Changed;

    /// <inheritdoc/>
    public event Action<int>? ZoomRequested;

    /// <summary>Starts from the configuration's sizes, before the client exists, so the first frame is drawn at them.</summary>
    public void Start(DisplaySettings sizes) => Volatile.Write(ref _current, sizes.Clamped());

    public void Show(DisplaySettings sizes)
    {
        Volatile.Write(ref _current, sizes.Clamped());
        Changed?.Invoke(Current);
    }

    /// <summary>
    /// The window's own zoom keys or wheel: in for a positive <paramref name="step"/>, out for a negative one, 100% for
    /// zero. The client steps, saves and says the result; with none, the step is taken here.
    /// </summary>
    public void RequestZoom(int step)
    {
        if (ZoomRequested is { } client)
        {
            client(step);
            return;
        }

        var current = Current;
        var next = new DisplaySettings
        {
            Zoom = ZoomLevels.Stepped(current.Zoom, step),
            OutputPoints = current.OutputPoints,
            ComposerText = current.ComposerText,
            InterfaceText = current.InterfaceText,
            PanelText = current.PanelText,
            DialogText = current.DialogText,
        };
        Show(next);
    }
}

/// <summary>
/// The window's half of <see cref="IWindowTitle"/>: the client hands it <c>Character@World — SharpMUTerm</c> on its own
/// thread, and the main window, which subscribes, puts it on the title bar and the taskbar entry on Avalonia's.
/// </summary>
internal sealed class WindowTitleBar : IWindowTitle
{
    /// <summary>The last title, or null before the client has said one.</summary>
    public string? Current { get; private set; }

    /// <summary>Raised on the client's thread with each new title.</summary>
    public event Action<string>? Changed;

    public void Show(string title)
    {
        Current = title;
        Changed?.Invoke(title);
    }

    /// <summary>A window's title goes with the window; there is nothing to give back.</summary>
    public void Restore()
    {
    }
}
