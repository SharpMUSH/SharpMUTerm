using SharpConsoleUI.Drivers;
using SharpMUTerm.Tui;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// The rule that turns the terminal's focus reports into a return worth marking. The reports themselves are the
/// driver's (SharpConsoleUI 2.12's <c>ReportFocus</c>); see <see cref="TerminalFocusWatcher"/>.
/// </summary>
public class TerminalFocusWatcherTests
{
    private static readonly TimeSpan Threshold = TimeSpan.FromSeconds(30);

    [Test]
    public async Task AReturnAfterALongAbsenceIsMeasuredFromTheDeparture()
    {
        var (watcher, time, returns) = Watcher();

        watcher.NoteInput();
        time.Advance(TimeSpan.FromMinutes(3));
        watcher.NoteFocus(false);
        time.Advance(TimeSpan.FromMinutes(12));
        watcher.NoteFocus(true);

        await Assert.That(returns).Count().IsEqualTo(1);
        await Assert.That(returns[0]).IsEqualTo(TimeSpan.FromMinutes(12));
    }

    /// <summary>A terminal that reports focus-in only, or a departure the client never heard: the last input stands in.</summary>
    [Test]
    public async Task AReturnWithNoDepartureSeenIsMeasuredFromTheLastInput()
    {
        var (watcher, time, returns) = Watcher();

        watcher.NoteInput();
        time.Advance(TimeSpan.FromMinutes(12));
        watcher.NoteFocus(true);

        await Assert.That(returns).Count().IsEqualTo(1);
        await Assert.That(returns[0]).IsEqualTo(TimeSpan.FromMinutes(12));
    }

    [Test]
    public async Task AGlanceAtAnotherWindowIsNoReturn()
    {
        var (watcher, time, returns) = Watcher();

        watcher.NoteFocus(false);
        time.Advance(TimeSpan.FromSeconds(5));
        watcher.NoteFocus(true);

        await Assert.That(returns).IsEmpty();
    }

    [Test]
    public async Task ADepartureIsSaidAsItHappens()
    {
        var (watcher, _, _) = Watcher();
        var left = 0;
        watcher.Left += () => left++;

        watcher.NoteFocus(false);

        await Assert.That(left).IsEqualTo(1);
    }

    [Test]
    public async Task ADisabledWatcherReportsNothing()
    {
        var (watcher, time, returns) = Watcher(enabled: false);

        watcher.NoteFocus(false);
        time.Advance(TimeSpan.FromHours(3));
        watcher.NoteFocus(true);

        await Assert.That(returns).IsEmpty();
    }

    /// <summary>The driver's own focus reports reach the watcher once it has started, and not before.</summary>
    [Test]
    public async Task TheDriversFocusReportsReachTheWatcher()
    {
        using var driver = new HeadlessConsoleDriver(80, 24);
        var time = new ManualTimeProvider();
        using var watcher = new TerminalFocusWatcher(driver, time, enabled: true, Threshold);
        var returns = new List<TimeSpan>();
        watcher.Returned += away => returns.Add(away);

        driver.SimulateFocusChange(false);
        time.Advance(TimeSpan.FromMinutes(5));
        driver.SimulateFocusChange(true);
        await Assert.That(returns).IsEmpty();

        watcher.Start();
        driver.SimulateFocusChange(false);
        time.Advance(TimeSpan.FromMinutes(5));
        driver.SimulateFocusChange(true);
        await Assert.That(returns).IsEquivalentTo(new[] { TimeSpan.FromMinutes(5) });
    }

    /// <summary>
    /// The watcher writes nothing to the terminal: asking for reports, and turning them off, are the driver's. This is
    /// also the guarantee the <c>save</c>/<c>logRoot</c> family carries one layer out.
    /// </summary>
    [Test]
    public async Task TheWatcherWritesNothingToTheTerminal()
    {
        var driver = new RecordingConsoleDriver();
        using var watcher = new TerminalFocusWatcher(driver, new ManualTimeProvider(), enabled: true);

        watcher.Start();
        watcher.Stop();

        await Assert.That(driver.Written).IsEmpty();
    }

    /// <summary>Motion reports keep coming while another window has focus; the pointer passing over is not the reader.</summary>
    [Test]
    public async Task MouseMotionWhileAwayIsNotInput()
    {
        using var driver = new HeadlessConsoleDriver(80, 24);
        using var watcher = new TerminalFocusWatcher(driver, new ManualTimeProvider(), enabled: true, Threshold);
        watcher.Start();

        driver.SimulateMouseEvent(new List<MouseFlags> { MouseFlags.ReportMousePosition }, new System.Drawing.Point(3, 3));
        await Assert.That(watcher.InputCount).IsEqualTo(1L);

        driver.SimulateFocusChange(false);
        driver.SimulateMouseEvent(new List<MouseFlags> { MouseFlags.ReportMousePosition }, new System.Drawing.Point(4, 3));
        await Assert.That(watcher.InputCount).IsEqualTo(1L);
    }

    /// <summary>Headless means no terminal to report focus and no reader to have left one.</summary>
    [Test]
    public async Task TheHeadlessHostDoesNotReportFocus()
    {
        using var headless = new HeadlessConsoleDriver(80, 24);
        var caps = new SharpMUTerm.Graphics.TerminalCapabilities(
            SharpMUTerm.Graphics.GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

        await Assert.That(ClientHost.Headless(headless, caps).FocusReporting).IsFalse();
    }

    /// <summary>
    /// Every input is announced, with a count that only goes up — which is what lets a subscriber that
    /// defers its work (the app does; these are raised on the driver's thread) order it against a return.
    /// </summary>
    [Test]
    public async Task NoteInputAnnouncesEveryInputEventWithARisingCount()
    {
        var (watcher, _, _) = Watcher();
        var seen = new List<long>();
        watcher.Input += at => seen.Add(at);

        watcher.NoteInput();
        watcher.NoteInput();

        await Assert.That(seen).IsEquivalentTo(new long[] { 1, 2 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(watcher.InputCount).IsEqualTo(2L);
    }

    private static (TerminalFocusWatcher Watcher, ManualTimeProvider Time, List<TimeSpan> Returns) Watcher(
        bool enabled = true)
    {
        var time = new ManualTimeProvider();
        var watcher = new TerminalFocusWatcher(new RecordingConsoleDriver(), time, enabled, Threshold);
        var returns = new List<TimeSpan>();
        watcher.Returned += away => returns.Add(away);
        return (watcher, time, returns);
    }
}
