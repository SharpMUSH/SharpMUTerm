using System.Drawing;
using SharpConsoleUI.Core;
using SharpConsoleUI.Drivers;

namespace SharpMUTerm.Tui;

/// <summary>
/// Notices that the reader has come back to the terminal after being away from it, so the client can
/// mark where they were (see <see cref="AwayBarRenderer"/>).
/// <para>
/// <b>The terminal's focus reports are the framework's.</b> Since SharpConsoleUI 2.12 the driver asks for them
/// (<c>NetConsoleDriverOptions.ReportFocus</c>, which <see cref="ClientHost.Terminal(SharpMUTerm.Graphics.TerminalCapabilities)"/>
/// sets), turns them off again on exit, decodes the bare <c>ESC [ I</c> / <c>ESC [ O</c> as focus rather than
/// as a Tab, and raises <see cref="IConsoleDriver.FocusChanged"/> for both. Before that this type wrote
/// <c>?1004</c> itself and read focus-in off the bare Tab the parser mistook it for; both workarounds are gone.
/// </para>
/// <para>
/// <b>It listens to the driver, so everything it raises runs on the driver's reader thread</b>, in the order the
/// terminal wrote it: a keystroke and a focus report are never reordered against each other here. A subscriber
/// touching UI-thread state marshals.
/// </para>
/// <para>
/// <b>A departure is timestamped now.</b> Focus-out is reported, so <see cref="Left"/> marks where the reader
/// was at the moment they left, and <see cref="Returned"/> measures the absence from then. A terminal that
/// reports focus-in only (or a return with no departure seen) falls back on the last input event.
/// </para>
/// </summary>
internal sealed class TerminalFocusWatcher : IDisposable
{
    /// <summary>
    /// How long an absence has to be before a return draws a bar. A terminal reports focus on every alt-tab, and a
    /// glance at another window for a few seconds is not an absence anybody needs marked.
    /// </summary>
    public static readonly TimeSpan DefaultReturnThreshold = TimeSpan.FromSeconds(30);

    private readonly IConsoleDriver _driver;
    private readonly TimeProvider _time;
    private readonly TimeSpan _threshold;
    private readonly bool _enabled;

    private DateTimeOffset _lastInputAt;
    private DateTimeOffset? _leftAt;
    private long _inputs;
    private bool _started;
    private bool _disposed;

    public TerminalFocusWatcher(
        IConsoleDriver driver,
        TimeProvider time,
        bool enabled,
        TimeSpan? threshold = null)
    {
        _driver = driver;
        _time = time;
        _enabled = enabled;
        _threshold = threshold ?? DefaultReturnThreshold;
        _lastInputAt = time.GetUtcNow();
    }

    /// <summary>Raised when the terminal says its window lost focus. Runs on the driver's reader thread.</summary>
    public event Action? Left;

    /// <summary>
    /// Raised when the reader has come back after at least the threshold, carrying how long they were away for.
    /// Runs on the driver's reader thread.
    /// </summary>
    public event Action<TimeSpan>? Returned;

    /// <summary>
    /// Raised for every input event the driver saw — keys, mouse and paste alike, and including input routed to an
    /// overlay rather than to the workspace, which the app's own key handler would not see. The argument counts
    /// the inputs seen, which lets a subscriber that defers its work order it against a return in between.
    /// </summary>
    public event Action<long>? Input;

    /// <summary>How many inputs this watcher has seen. Monotonic, and the value <see cref="Input"/> carries.</summary>
    public long InputCount => Interlocked.Read(ref _inputs);

    /// <summary>Whether this watcher listens at all; false in every host whose driver reports no focus.</summary>
    public bool IsEnabled => _enabled;

    /// <summary>Starts listening. Idempotent. Writes nothing: asking the terminal is the driver's.</summary>
    public void Start()
    {
        if (!_enabled || _started)
        {
            return;
        }

        _started = true;
        _driver.KeyPressed += OnKeyPressed;
        _driver.Paste += OnPaste;
        _driver.MouseEvent += OnMouse;
        _driver.FocusChanged += OnFocusChanged;
    }

    /// <summary>Stops listening.</summary>
    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _driver.KeyPressed -= OnKeyPressed;
        _driver.Paste -= OnPaste;
        _driver.MouseEvent -= OnMouse;
        _driver.FocusChanged -= OnFocusChanged;
    }

    /// <summary>Records one input event.</summary>
    public void NoteInput()
    {
        _lastInputAt = _time.GetUtcNow();
        // Counted before the null check: `Input?.Invoke(Increment(...))` skips the argument with no subscriber.
        var count = Interlocked.Increment(ref _inputs);
        Input?.Invoke(count);
    }

    /// <summary>
    /// Handles one focus report: a departure is remembered, a return after at least the threshold is raised.
    /// </summary>
    public void NoteFocus(bool focused)
    {
        if (!_enabled)
        {
            return;
        }

        var now = _time.GetUtcNow();
        if (!focused)
        {
            _leftAt ??= now;
            Left?.Invoke();
            return;
        }

        var since = _leftAt ?? _lastInputAt;
        _leftAt = null;
        var away = now - since;
        if (away >= _threshold)
        {
            Returned?.Invoke(away);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private void OnKeyPressed(object? sender, ConsoleKeyInfo key) => NoteInput();

    private void OnPaste(object? sender, string text) => NoteInput();

    // ?1003 reports motion over the window whether or not it has focus, so a pointer passing over the terminal
    // while the reader is in another window is not the reader coming back and must not move their place.
    private void OnMouse(object sender, List<MouseFlags> flags, Point point)
    {
        if (_leftAt is null)
        {
            NoteInput();
        }
    }

    private void OnFocusChanged(object? sender, TerminalFocusEventArgs e) => NoteFocus(e.Focused);
}
