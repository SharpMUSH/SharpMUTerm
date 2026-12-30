using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkiaSharp;
using Window = Avalonia.Controls.Window;

namespace SharpMUTerm.Avalonia.Tests;

/// <summary>
/// ⌥Space is the platform's window menu (<see cref="WindowHost.WindowMenu"/>). Windows opens it only from a key left
/// unhandled, so the view must neither hand it to the client nor mark it handled, and must not type the space after it.
/// </summary>
public class WindowMenuKeyTests
{
    private static readonly SKColor Back = new(0x10, 0x20, 0x30);

    [Test]
    public async Task AltSpaceIsLeftToThePlatformAndTheClientNeverSeesIt()
    {
        var (handled, keys) = await Session.Dispatch(() =>
        {
            using var driver = new AvaloniaConsoleDriver(80, 24);
            var seen = new List<ConsoleKeyInfo>();
            driver.KeyPressed += (_, k) => seen.Add(k);
            var view = new TerminalView(driver, SKColors.White, Back, 16, null);
            var window = new Window { Content = view, Width = 640, Height = 480 };
            var states = new List<bool>();
            window.AddHandler(InputElement.KeyDownEvent, (_, e) => states.Add(e.Handled), RoutingStrategies.Bubble, handledEventsToo: true);
            window.Show();
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Alt);
            window.KeyTextInput(" ");
            window.Close();
            return (states, seen);
        }, CancellationToken.None);

        await Assert.That(handled).IsEquivalentTo(new[] { false }).Because("a handled key never reaches the platform's window menu");
        await Assert.That(keys).IsEmpty();
    }

    [Test]
    public async Task ASpaceAndCtrlSpaceStillReachTheClient()
    {
        var keys = await Session.Dispatch(() =>
        {
            using var driver = new AvaloniaConsoleDriver(80, 24);
            var seen = new List<ConsoleKeyInfo>();
            driver.KeyPressed += (_, k) => seen.Add(k);
            var view = new TerminalView(driver, SKColors.White, Back, 16, null);
            var window = new Window { Content = view, Width = 640, Height = 480 };
            window.Show();
            view.Focus();
            window.KeyTextInput(" ");
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Control);
            window.Close();
            return seen.Select(k => (k.Key, k.Modifiers)).ToList();
        }, CancellationToken.None);

        await Assert.That(keys).IsEquivalentTo(new[]
        {
            (ConsoleKey.Spacebar, (ConsoleModifiers)0),
            (ConsoleKey.Spacebar, ConsoleModifiers.Control),
        });
    }

    [Test]
    public async Task TheWindowSaysItKeepsAltSpace()
    {
        await Assert.That(WindowHost.Keys.Reserved.Select(r => r.Chord)).Contains(WindowHost.WindowMenu.Chord);
    }

    private static HeadlessUnitTestSession Session => TerminalViewTests.Session;
}
