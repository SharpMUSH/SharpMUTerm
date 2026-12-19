using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Session;
using SharpMUTerm.Graphics;
using SharpMUTerm.Tui;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// The bar marking where the reader was when they left the terminal: where it is drawn, and what makes
/// it go away again.
/// <para>
/// The rule that <em>recognises</em> a return lives in <see cref="TerminalFocusWatcherTests"/>, because
/// it is a rule about time and needs no client around it. These are about what the client does with one.
/// Both halves are exercised here at least once, through the real global-shortcut registration, so the
/// seam between them is not left to inspection.
/// </para>
/// </summary>
/// <remarks>
/// Serialised for the reason every file that renders a frame is: rendering redirects the process-global
/// <c>Console.Out</c>, and the harness redirects <c>Console.In</c>.
/// </remarks>
[NotInParallel]
public class AwayDividerTests
{
    private const int Width = 120;
    private const int Height = 32;

    /// <summary>The window the demo scene's own output lands in.</summary>
    private const string Main = "main";

    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    [Test]
    public async Task AReturnDrawsTheBarWhereTheReaderLeft()
    {
        var (app, session, _) = Bound();
        session.PrintSystem("*** before you left");
        app.SimulateKey(Key(ConsoleKey.LeftArrow)); // the reader is here; this is the boundary

        session.PrintSystem("*** while you were away");
        session.PrintSystem("*** and again");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));

        var index = app.AwayBarIndex(Main);
        await Assert.That(index).IsNotNull();

        var rows = app.PaneLines(Main);
        await Assert.That(rows[index!.Value]).Contains(AwayBarRenderer.Label);
        await Assert.That(rows[index.Value]).Contains("2 lines");
        await Assert.That(rows[index.Value]).Contains("12 min");

        // The boundary is where they left, so what they had already read is above it and what they
        // missed is below. A bar in the wrong place is worse than no bar.
        await Assert.That(rows[index.Value - 1]).Contains("before you left");
        await Assert.That(rows[index.Value + 1]).Contains("while you were away");
    }

    [Test]
    public async Task AWindowThatGainedNothingGetsNoBar()
    {
        var (app, session, _) = Bound();
        session.PrintSystem("*** before you left");
        app.SimulateKey(Key(ConsoleKey.LeftArrow));

        app.SimulateReturnFromAway(TimeSpan.FromHours(2));

        // Nothing arrived, so there is no boundary. A bar on the newest line of a quiet pane would be
        // furniture that says only "time passed", which the reader already knew.
        await Assert.That(app.AwayBarIndex(Main)).IsNull();
        await Assert.That(app.PaneLines(Main).Any(r => r.Contains(AwayBarRenderer.Label))).IsFalse();
    }

    [Test]
    public async Task ASecondReturnReplacesTheFirstBar()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** first absence");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(5));

        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** second absence");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(9));

        // Two boundaries in one pane cannot both be where the reader left.
        var bars = app.PaneLines(Main).Count(r => r.Contains(AwayBarRenderer.Label));
        await Assert.That(bars).IsEqualTo(1);

        var index = app.AwayBarIndex(Main);
        await Assert.That(app.PaneLines(Main)[index!.Value]).Contains("9 min");
    }

    /// <summary>
    /// The third consumption conjunct. A shallow absence puts the bar on screen with everything below
    /// it, so "seen" and "at the tail" are both true in the frame it is drawn — and clearing there would
    /// remove it before the reader had looked at it.
    /// </summary>
    [Test]
    public async Task TheBarSurvivesTheFrameItIsDrawnIn()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));
        app.RenderWholeFrame();

        await Assert.That(app.AwayBarIndex(Main)).IsNotNull();
    }

    [Test]
    public async Task TheBarGoesOnceItHasBeenSeenAndTheReaderTouchesSomething()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));
        app.RenderWholeFrame();

        app.SimulateKey(Key(ConsoleKey.LeftArrow));

        await Assert.That(app.AwayBarIndex(Main)).IsNull();
        await Assert.That(app.PaneLines(Main).Any(r => r.Contains(AwayBarRenderer.Label))).IsFalse();

        // What it marked is still there. The bar goes; the lines it pointed at do not.
        await Assert.That(app.PaneLines(Main).Any(r => r.Contains("while you were away"))).IsTrue();
    }

    /// <summary>
    /// The reported defect. Come back to more lines than the pane holds and the bar is drawn far above
    /// the fold, so nothing on screen changes — and nothing else covers for it, because a window that is
    /// visible and at its live tail throughout an absence accrues no unread badge either. The reader got
    /// no signal at all, which is indistinguishable from the terminal not reporting focus.
    /// <para>
    /// This asserts on the <em>frame</em> and not on the scroll offset, because the offset is where the
    /// second bug lived: a buffer index is not a viewport row, and a wrapped line occupies several rows,
    /// so scrolling to the index landed hundreds of rows adrift in content from a previous session. Only
    /// the painted frame can tell the two apart.
    /// </para>
    /// </summary>
    [Test]
    public async Task ADeepAbsenceScrollsThePaneSoTheBarIsOnScreen()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        for (var i = 0; i < 200; i++)
        {
            session.PrintSystem($"*** while you were away {i}");
        }

        // A live app has painted frames by now, which is what gives the pane an arranged viewport to
        // measure against. Without one there is nothing to scroll and nothing to scroll within.
        app.RenderWholeFrame();

        app.SimulateReturnFromAway(TimeSpan.FromHours(2));

        await Assert.That(Painted(app.RenderWholeFrame())).IsTrue();
    }

    /// <summary>
    /// And the scroll is what makes "back at the live tail" mean something: the pane has been taken off
    /// its tail, so returning to the bottom is the reader having come down through what they missed
    /// rather than never having left it.
    /// </summary>
    [Test]
    public async Task ADeepAbsenceKeepsItsBarUntilTheReaderReadsDownToTheTail()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        for (var i = 0; i < 200; i++)
        {
            session.PrintSystem($"*** while you were away {i}");
        }

        app.RenderWholeFrame();
        app.SimulateReturnFromAway(TimeSpan.FromHours(2));
        app.RenderWholeFrame();

        // Typing where you landed does not clear it — you have read the top of what you missed, not all.
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        await Assert.That(app.AwayBarIndex(Main)).IsNotNull();

        // ⌃End is the way back to live output, and arriving there is the gap being crossed.
        app.SimulateKey(Key(ConsoleKey.End, ctrl: true));
        app.RenderWholeFrame();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));

        await Assert.That(app.AwayBarIndex(Main)).IsNull();
    }

    /// <summary>
    /// A shallow absence must not be scrolled. The bar and everything under it are on screen already, so
    /// moving the pane off its live tail would turn a glance into a gesture the reader has to undo.
    /// </summary>
    [Test]
    public async Task AShallowAbsenceLeavesThePaneOnItsLiveTail()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");
        app.RenderWholeFrame();

        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));

        await Assert.That(Painted(app.RenderWholeFrame())).IsTrue();

        // Still at the tail, so one keystroke is all it takes to be done with it.
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        await Assert.That(app.AwayBarIndex(Main)).IsNull();
    }

    /// <summary>
    /// A second return to a window that gained nothing takes the old bar away, and it has to leave the
    /// screen with it: the removal and the repaint were separated by an early exit, so the row left the
    /// buffer and stayed on the control with no mark left to consume it.
    /// <para>
    /// Asserted on the painted frame, because the buffer was always right. The absence has to be a deep
    /// one — a shallow one is at the live tail, where <c>ConsumeReadAwayBars</c> removes and repaints
    /// before this path is reached.
    /// </para>
    /// </summary>
    [Test]
    public async Task ASecondReturnToAQuietWindowTakesTheOldBarOffTheScreen()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        for (var i = 0; i < 200; i++)
        {
            session.PrintSystem($"*** while you were away {i}");
        }

        app.RenderWholeFrame();
        app.SimulateReturnFromAway(TimeSpan.FromHours(2));
        await Assert.That(Painted(app.RenderWholeFrame())).IsTrue().Because("the first absence draws one");

        // Away again with nothing arriving: the same bar asked to go, not one being replaced.
        app.SimulateReturnFromAway(TimeSpan.FromHours(2));

        await Assert.That(app.AwayBarIndex(Main)).IsNull();
        await Assert.That(Painted(app.RenderWholeFrame())).IsFalse();
    }

    /// <summary>
    /// The bar is the client's own chrome, so it goes into the line buffer directly rather than through
    /// the append seam. A reader who was away and is now reading has enough to do without the badge
    /// counting the client's own furniture as something else they missed.
    /// </summary>
    [Test]
    public async Task TheBarIsNotCountedAsUnread()
    {
        var (app, session, _) = Bound();
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");

        var before = app.UnreadOf(Main);
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));

        // Without this the test passes against a client that stopped drawing bars at all — and at the
        // live tail both counts are zero, so the equality alone says little.
        await Assert.That(app.AwayBarIndex(Main)).IsNotNull();
        await Assert.That(before).IsEqualTo(0);
        await Assert.That(app.UnreadOf(Main)).IsEqualTo(before);
    }

    /// <summary>
    /// A bar trimmed off the top of the buffer is gone, and the mark has to go with it — a mark left
    /// pointing at row zero would have the next removal take a line of the game's output instead.
    /// </summary>
    [Test]
    public async Task ABarTrimmedOffTheTopOfTheBufferIsForgotten()
    {
        var config = Quiet();
        config.PaneLines = 40;
        var (app, session, _) = Bound(config);

        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");
        app.SimulateReturnFromAway(TimeSpan.FromMinutes(12));
        await Assert.That(app.AwayBarIndex(Main)).IsNotNull();

        for (var i = 0; i < 80; i++)
        {
            session.PrintSystem($"*** and life went on {i}");
        }

        await Assert.That(app.AwayBarIndex(Main)).IsNull();
    }

    /// <summary>
    /// The whole feature, end to end, through the driver's own focus reports — not <c>SimulateReturnFromAway</c>.
    /// This is the only test that crosses the seam between recognising a return and drawing one.
    /// </summary>
    [Test]
    public async Task ATerminalReportingFocusBackAfterAnAbsenceDrawsTheBar()
    {
        var config = Quiet();
        Console.SetIn(TextReader.Null);
        var time = new ManualTimeProvider();
        var driver = new HeadlessConsoleDriver(Width, Height);
        var app = new SharpMUTermApp(config, Headless, driver, time, focusReporting: true);
        var session = app.BindWorldWithoutConnecting(config.Worlds[0]);
        app.SimulateKey(Key(ConsoleKey.LeftArrow));

        driver.SimulateFocusChange(false);
        session.PrintSystem("*** while you were away");
        time.Advance(TimeSpan.FromMinutes(12));
        driver.SimulateFocusChange(true);

        await Assert.That(app.AwayBarIndex(Main)).IsNotNull();
    }

    /// <summary>
    /// The lines that land between the reader's last key and their leaving were on screen while they were still
    /// looking: the bar goes where they left, not where they last typed.
    /// </summary>
    [Test]
    public async Task TheBarMarksWhereTheReaderLeftNotWhereTheyLastTyped()
    {
        var config = Quiet();
        Console.SetIn(TextReader.Null);
        var time = new ManualTimeProvider();
        var driver = new HeadlessConsoleDriver(Width, Height);
        var app = new SharpMUTermApp(config, Headless, driver, time, focusReporting: true);
        var session = app.BindWorldWithoutConnecting(config.Worlds[0]);
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** read before leaving");
        var left = app.PaneLines(Main).Count;

        driver.SimulateFocusChange(false);
        session.PrintSystem("*** while you were away");
        time.Advance(TimeSpan.FromMinutes(12));
        driver.SimulateFocusChange(true);

        await Assert.That(app.AwayBarIndex(Main)).IsEqualTo(left);
    }

    /// <summary>A Tab is a Tab: nothing in the client claims it for focus any more, whatever the gap before it.</summary>
    [Test]
    public async Task ATabAfterAQuietGapIsATab()
    {
        var (app, session, time) = Bound(focusReporting: true);
        ToggleSecondBar(app);
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** a line");

        await Assert.That(app.SecondBarArmed).IsTrue().Because("raising the second bar arms it");
        time.Advance(TimeSpan.FromMinutes(12));
        app.SimulateKey(Key(ConsoleKey.Tab, '\t'));

        await Assert.That(app.SecondBarArmed).IsFalse().Because("a real Tab reaches the bar's sibling cycle");
        await Assert.That(app.AwayBarIndex(Main)).IsNull();
    }

    [Test]
    public async Task AnAppWithNoFocusReportingClaimsNoTabAtAll()
    {
        var (app, session, time) = Bound();
        ToggleSecondBar(app);
        app.SimulateKey(Key(ConsoleKey.LeftArrow));
        session.PrintSystem("*** while you were away");

        time.Advance(TimeSpan.FromHours(3));
        await Assert.That(app.SecondBarArmed).IsTrue();
        app.SimulateKey(Key(ConsoleKey.Tab, '\t'));

        // The gap in front of this Tab is three hours, so a live watcher would certainly have taken it.
        await Assert.That(app.SecondBarArmed).IsFalse();
        await Assert.That(app.AwayBarIndex(Main)).IsNull();
    }

    private static (SharpMUTermApp App, WorldSession Session, ManualTimeProvider Time) Bound(
        bool focusReporting = false) => Bound(Quiet(), focusReporting);

    /// <summary>
    /// The demo configuration with the scrollback spill off. These tests print more than a session's
    /// in-memory ring holds, and a spilling session writes segment files into the developer's own cache
    /// directory — which <c>UserDirectoryGuard</c> fails the run for, correctly.
    /// </summary>
    private static Core.Configuration.AppConfiguration Quiet()
    {
        var config = DemoScene.Build();
        config.ScrollbackSpill.Enabled = false;

        // And no dwell floor. These tests are about where the bar is drawn, what puts it on screen, and
        // what takes it away again — the two conditions that were always there — and several of them turn
        // on "one keystroke is all it takes", which is only the answer when the floor is zero. The floor
        // is a third condition with a suite of its own (ActivityBarDwellTests); setting it here keeps each
        // suite asserting one rule rather than both at once.
        config.Text.ActivityBarSeconds = 0;
        return config;
    }

    private static (SharpMUTermApp App, WorldSession Session, ManualTimeProvider Time) Bound(
        Core.Configuration.AppConfiguration config,
        bool focusReporting = false)
    {
        Console.SetIn(TextReader.Null);
        var time = new ManualTimeProvider();
        var app = new SharpMUTermApp(
            config,
            Headless,
            new HeadlessConsoleDriver(Width, Height),
            time,
            focusReporting: focusReporting);
        var session = app.BindWorldWithoutConnecting(config.Worlds[0]);
        return (app, session, time);
    }

    /// <summary>
    /// Whether the away bar is on the painted frame, read off the decoded cells. A frame is
    /// cursor-addressed SGR, so a substring search can miss a label split by a cursor move or a style run.
    /// </summary>
    private static bool Painted(string frame) =>
        FrameGrid.Decode(frame, Width, Height).Any(row => row.Contains(AwayBarRenderer.Label, StringComparison.Ordinal));

    /// <summary>Raises the second command line the way ⌃B i does, which also arms it.</summary>
    private static void ToggleSecondBar(SharpMUTermApp app)
    {
        app.SimulateKey(Key(ConsoleKey.B, ctrl: true));
        app.SimulateKey(new ConsoleKeyInfo('i', ConsoleKey.I, false, false, false));
    }

    private static ConsoleKeyInfo Key(ConsoleKey key, char character = '\0', bool ctrl = false) =>
        new(character, key, false, false, ctrl);

    private static ConsoleKeyInfo Key(ConsoleKey key, bool ctrl) => Key(key, '\0', ctrl);
}
