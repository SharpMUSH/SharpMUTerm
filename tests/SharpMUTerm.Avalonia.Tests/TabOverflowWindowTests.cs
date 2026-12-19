using SharpConsoleUI.Drivers;
using static SharpMUTerm.Avalonia.Tests.DesktopLayerTests;

namespace SharpMUTerm.Avalonia.Tests;

/// <summary>
/// The tab strip's <c>+N ▾</c> chip in the window: a click on it is struck by the same filter a terminal's is (the
/// client applies it in <c>ConsoleWindowSystem.PreviewMouseEvent</c>, which the window's loop raises as a terminal's
/// does), so the tab drawn under the chip is neither selected nor closed.
/// </summary>
[NotInParallel]
public class TabOverflowWindowTests
{
    [Test]
    public async Task InTheWindowAClickOnTheChipLeavesTheFrameworkNoClick()
    {
        using var driver = new AvaloniaConsoleDriver(56, 20);
        await using var app = InlineWindowApp(driver);
        app.RenderSnapshot("tabs-many");
        var (paneId, _) = app.TabOverflowMenus.Single();
        var chip = app.TabOverflowChipAt(paneId)!.Value;

        var at = new System.Drawing.Point(chip.X + 1, chip.Y);
        var press = new List<MouseFlags> { MouseFlags.Button1Pressed };
        var click = new List<MouseFlags> { MouseFlags.Button1Released, MouseFlags.Button1Clicked };

        await Assert.That(app.TakesTabOverflowPress(press, at)).IsTrue();
        await Assert.That(app.TakesTabOverflowPress(click, at)).IsTrue();
        await Assert.That(press.Concat(click).Any(f => f.ToString().StartsWith("Button1", StringComparison.Ordinal))).IsFalse();
        await Assert.That(app.AChipClickReachesTheTabUnderIt(paneId, filtered: true)).IsFalse();
    }
}
