using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SharpMUTerm.Client.Panels;
using SharpMUTerm.Core.Layouts;
using SharpMUTerm.Core.Workspaces;
using SharpMUTerm.Tui;
using SkiaSharp;
using Window = Avalonia.Controls.Window;

namespace SharpMUTerm.Avalonia.Tests;

/// <summary>
/// ⌥F4 closes the window it is pressed in (<see cref="WindowChrome.CloseOnAltF4"/>). Windows closes a window on ⌥F4 only
/// when the key reaches the platform's default handling, and <see cref="TerminalView"/> hands every key to the client and
/// marks it handled, so ⌥F4 used to reach the client as a key and close nothing.
/// </summary>
public class AltF4Tests
{
    private static readonly SKColor Back = new(0x10, 0x20, 0x30);

    [Test]
    public async Task AltF4ClosesAWindowWhoseKeysGoToTheClientAndTheClientNeverSeesIt()
    {
        var (closed, keys) = await Session.Dispatch(() =>
        {
            using var driver = new AvaloniaConsoleDriver(80, 24);
            var seen = new List<ConsoleKeyInfo>();
            driver.KeyPressed += (_, k) => seen.Add(k);
            var view = new TerminalView(driver, SKColors.White, Back, 16, null);
            var window = new Window { Content = view, Width = 640, Height = 480 };
            WindowChrome.CloseOnAltF4(window);
            var wasClosed = false;
            window.Closed += (_, _) => wasClosed = true;
            window.Show();
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.Alt);
            var closedByKey = wasClosed;
            if (!closedByKey)
            {
                window.Close();
            }

            return (closedByKey, seen);
        }, CancellationToken.None);

        await Assert.That(closed).IsTrue();
        await Assert.That(keys).IsEmpty().Because("⌥F4 is the window's, not a key for the client");
    }

    [Test]
    public async Task F4AloneAndOtherAltChordsStillReachTheClient()
    {
        var keys = await Session.Dispatch(() =>
        {
            using var driver = new AvaloniaConsoleDriver(80, 24);
            var seen = new List<ConsoleKeyInfo>();
            driver.KeyPressed += (_, k) => seen.Add(k);
            var view = new TerminalView(driver, SKColors.White, Back, 16, null);
            var window = new Window { Content = view, Width = 640, Height = 480 };
            WindowChrome.CloseOnAltF4(window);
            window.Show();
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.Alt | RawInputModifiers.Shift);
            var open = window.IsVisible;
            window.Close();
            return (open, seen.Select(k => (k.Key, k.Modifiers)).ToList());
        }, CancellationToken.None);

        await Assert.That(keys.open).IsTrue();
        await Assert.That(keys.Item2).IsEquivalentTo(new[]
        {
            (ConsoleKey.F4, (ConsoleModifiers)0),
            (ConsoleKey.F4, ConsoleModifiers.Alt | ConsoleModifiers.Shift),
        });
    }

    [Test]
    public async Task AltF4InAFloatingPanelDocksIt()
    {
        var docked = await Session.Dispatch(() =>
        {
            using var driver = new AvaloniaConsoleDriver(80, 24);
            var view = new TerminalView(driver, SKColors.White, Back, 16, null);
            var dock = 0;
            var windowId = $"panel:{PanelIds.Vitals}:demo";
            var content = new PanelOverlay(PanelIds.Vitals, windowId, default, new PanelInk("#3ccf6a", "#ff5555", "#333338"), null);
            var panel = new FloatingPanel(
                new FloatingPanelModel(windowId, PanelIds.Vitals, PanelIds.Vitals, "Corvid", new FloatingBounds(0, 0, 400, 300)),
                content, "#202024", "#e0e0e0", _ => { }, () => dock++);
            var window = new FloatingPanelWindow(panel, view);
            window.Show();
            window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.Alt);
            var result = dock;
            if (window.IsVisible)
            {
                window.Close();
            }

            return result;
        }, CancellationToken.None);

        await Assert.That(docked).IsEqualTo(1);
    }

    [Test]
    public async Task TheWindowSaysItKeepsAltF4SoF4DoesNotOfferIt()
    {
        await Assert.That(WindowHost.Keys.Reserved.Select(r => r.Chord)).Contains(WindowHost.Close.Chord);
    }

    private static HeadlessUnitTestSession Session => TerminalViewTests.Session;
}
