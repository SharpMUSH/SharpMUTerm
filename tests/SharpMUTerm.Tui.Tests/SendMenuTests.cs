using System.Drawing;
using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Text;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui.Tests;

/// <summary>An MXP <c>&lt;SEND&gt;</c> menu: the payload round trip, the window's menu, and the terminal's chooser.</summary>
[NotInParallel]
public class SendMenuTests
{
    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    private static readonly SpanInteraction Menu = SpanInteraction.Command("buy lantern") with
    {
        Choices = [new SendChoice("Buy it", "buy lantern"), new SendChoice("Haggle, | , %", "haggle over a, b | c %20")],
    };

    [Test]
    public async Task AMenuSurvivesTheLinkRoundTripAndItsSeparatorsCannotBeForged()
    {
        var emitted = LinkPayload.For(Menu)!;
        var delivered = LinkPayload.Delivered(emitted);

        await Assert.That(delivered.Action).IsEqualTo(LinkAction.Send);
        await Assert.That(delivered.Target).IsEqualTo("buy lantern");
        await Assert.That(delivered.Choices!.Select(c => (c.Label, c.Command))).IsEquivalentTo(
            Menu.Choices!.Select(c => (c.Label, c.Command)), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(LinkPayload.Delivered(LinkPayload.For(Menu with { PromptOnly = true })!).Action).IsEqualTo(LinkAction.Prompt);
    }

    [Test]
    public async Task AMalformedMenuIsNoPayloadAtAll()
    {
        await Assert.That(LinkPayload.Parse(LinkPayload.MenuScheme + "no-comma").Action).IsEqualTo(LinkAction.Unknown);
    }

    private static SharpMUTermApp Snapshot()
    {
        Console.SetIn(TextReader.Null);
        var app = new SharpMUTermApp(DemoScene.Build(), Headless, new HeadlessConsoleDriver(120, 32));
        app.RenderSnapshot("send-menu");
        return app;
    }

    [Test]
    public async Task ARightClickInATerminalOpensTheChooserAndADigitSendsThatCommand()
    {
        await using var app = Snapshot();

        await Assert.That(app.SendMenu.IsOpen).IsTrue();
        var text = string.Join("\n", app.SendMenu.Lines.Select(MarkupText.Plain));
        await Assert.That(text).Contains("Buy it");
        await Assert.That(text).Contains("haggle over a brass lantern");
    }

    [Test]
    public async Task TheWindowsMenuListsEveryCommandByItsLabel()
    {
        Console.SetIn(TextReader.Null);
        var host = ClientHost.ForHarness(Headless, new HeadlessConsoleDriver(120, 32), null, null, _ => { }) with { Pointer = new MenuPresenter() };
        await using var app = new SharpMUTermApp(DemoScene.Build(), host);
        app.RenderSnapshot("send-menu");

        // The view opens the terminal's chooser; this is about the menu a right-click gets in the window.
        app.SendMenu.Close();
        app.RenderWholeFrame();
        var cell = app.MenuLinkCell(SharpMUTermApp.MainWindowId)!.Value;
        var labels = app.PointerMenu(cell).Select(i => i.Label).ToArray();
        await Assert.That(labels).Contains("Buy it");
        await Assert.That(labels).Contains("Look at it");
        await Assert.That(labels).Contains("Haggle");
        await Assert.That(app.TargetAt(cell).Tooltip).Contains("right-click for 2 more");
    }

    [Test]
    public async Task TheChooserSendsTheChosenCommandToTheWindowsOwnWorld()
    {
        Console.SetIn(TextReader.Null);
        var config = new SharpMUTerm.Core.Configuration.AppConfiguration();
        config.Worlds.Add(new SharpMUTerm.Core.Configuration.WorldDefinition
        {
            Name = "Market",
            Host = "market.example",
            Port = 4000,
            ContentFormat = SharpMUTerm.Core.Configuration.ContentFormat.Mxp,
            Characters = { new SharpMUTerm.Core.Configuration.CharacterDefinition { Name = "Ann", Logging = new() } },
        });
        await using var app = new SharpMUTermApp(config, Headless, new HeadlessConsoleDriver(120, 32));
        var wire = new RecordingTelnetSession();
        app.TelnetFactory = _ => wire;
        app.DispatchCommand(SharpMUTerm.Core.Commands.CommandIds.Character("Market.Ann"));
        await app.FindSession("Market.Ann")!.ConnectAsync();
        wire.Receive("\x1b[1zOn the cloth: <SEND \"buy &text;|look &text;\">a lantern</SEND>.");
        app.RenderNextFrame();
        var window = app.ActiveWindowId();

        app.SimulatePointer(app.MenuLinkCell(window)!.Value, MouseFlags.Button3Pressed);
        await Assert.That(app.SendMenu.IsOpen).IsTrue();
        app.SendMenu.SimulateKey(new ConsoleKeyInfo('2', ConsoleKey.D2, false, false, false));

        await Assert.That(app.SendMenu.IsOpen).IsFalse();
        await Assert.That(wire.Lines).Contains("look a lantern");
    }

    [Test]
    public async Task ARightClickOnAOneCommandLinkInATerminalOffersItAndItsCopy()
    {
        Console.SetIn(TextReader.Null);
        var copied = new List<string>();
        await using var app = Market(copied.Add, out var wire);
        wire.Receive("\x1b[1zA door: <SEND \"open door\">the door</SEND>.");
        app.RenderNextFrame();
        var window = app.ActiveWindowId();

        app.SimulatePointer(app.MenuLinkCell(window, anyLink: true)!.Value, MouseFlags.Button3Pressed);

        await Assert.That(app.SendMenu.IsOpen).IsTrue();
        var text = string.Join("\n", app.SendMenu.Lines.Select(MarkupText.Plain));
        await Assert.That(text).Contains("Send it").And.Contains("open door").And.Contains("Copy the command");
        app.SendMenu.SimulateKey(new ConsoleKeyInfo('2', ConsoleKey.D2, false, false, false));
        await Assert.That(copied).IsEquivalentTo(new[] { "open door" });
        await Assert.That(wire.Lines).DoesNotContain("open door");

        app.SimulatePointer(app.MenuLinkCell(window, anyLink: true)!.Value, MouseFlags.Button3Pressed);
        app.SendMenu.SimulateKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        await Assert.That(wire.Lines).Contains("open door");
    }

    [Test]
    public async Task APuebloLinkAroundASendMenuOffersEveryCommandOnARightClick()
    {
        Console.SetIn(TextReader.Null);
        await using var app = Market(null, out var wire, SharpMUTerm.Core.Configuration.ContentFormat.Pueblo);
        // SharpMUSH's cmdmenu() over Pueblo: the xch_cmd link with BeipMU's <SEND> menu inside it.
        wire.Receive("<a xch_cmd=\"look Wren\" xch_hint=\"Wren\"><send href=\"look Wren|page Wren=\" hint=\"Wren|Look|Page\">Wren</send></a> is here.");
        app.RenderNextFrame();
        var window = app.ActiveWindowId();

        app.SimulatePointer(app.MenuLinkCell(window)!.Value, MouseFlags.Button3Pressed);

        var text = string.Join("\n", app.SendMenu.Lines.Select(MarkupText.Plain));
        await Assert.That(text).Contains("Look").And.Contains("Page").And.Contains("page Wren=");
        app.SendMenu.SimulateKey(new ConsoleKeyInfo('2', ConsoleKey.D2, false, false, false));
        await Assert.That(wire.Lines).Contains("page Wren=");
    }

    // What SharpMUSH's @mail/list writes for a subject (MailLinks.Menu through MarkupString 2.35.0's MXP emitter), byte
    // for byte: a secure line, an unquoted HINT whose first entry is the tooltip, and Read/Thread/Clear.
    private const string SharpMushMailRow =
        "\u001b[1z  3 U  Grave  <SEND HREF=\"@mail 412|@mail/thread 400|@mail/clear 412\" HINT=Read|Read|Thread|Clear>Meeting tonight</SEND>";

    [Test]
    public async Task SharpMushsMailSubjectOpensItsMenuOnARightClickInATerminal()
    {
        Console.SetIn(TextReader.Null);
        await using var app = Market(null, out var wire);
        wire.Receive(SharpMushMailRow);
        app.RenderNextFrame();
        var window = app.ActiveWindowId();

        app.SimulatePointer(app.MenuLinkCell(window)!.Value, MouseFlags.Button3Pressed);

        var text = string.Join("\n", app.SendMenu.Lines.Select(MarkupText.Plain));
        await Assert.That(text).Contains("Read").And.Contains("Thread").And.Contains("Clear");
        app.SendMenu.SimulateKey(new ConsoleKeyInfo('2', ConsoleKey.D2, false, false, false));
        await Assert.That(wire.Lines).Contains("@mail/thread 400");
    }

    [Test]
    public async Task SharpMushsMailSubjectOpensItsMenuOnARightClickInTheWindow()
    {
        Console.SetIn(TextReader.Null);
        var presenter = new MenuPresenter();
        await using var app = Market(null, out var wire, pointer: presenter);
        wire.Receive(SharpMushMailRow);
        app.RenderNextFrame();
        var cell = app.MenuLinkCell(app.ActiveWindowId())!.Value;

        var items = app.PointerMenu(cell);
        await Assert.That(items.Select(i => i.Label)).Contains("Read").And.Contains("Thread").And.Contains("Clear");
        items.First(i => i.Label == "Clear").Run();
        await Assert.That(wire.Lines).Contains("@mail/clear 412");
    }

    [Test]
    [Arguments("none")]
    [Arguments("desktop")]
    public async Task AMenuOpensOnARightClickWhicheverChromeTheHostDraws(string chrome)
    {
        Console.SetIn(TextReader.Null);
        await using var app = Market(null, out var wire, pointer: new MenuPresenter(), chrome: chrome == "desktop" ? HostChrome.Desktop : HostChrome.None);
        wire.Receive(SharpMushMailRow);
        app.RenderWholeFrame();

        var rows = FrameGrid.Decode(app.RenderWholeFrame(), 120, 32);
        var row = rows.Select((text, index) => (text, index)).FirstOrDefault(r => r.text.Contains("Meeting tonight"));
        await Assert.That(row.text).IsNotNull().Because(string.Join("\n", rows));
        var cell = new System.Drawing.Point(row.text!.IndexOf("Meeting tonight", StringComparison.Ordinal) + 2, row.index);

        var labels = app.PointerMenu(cell).Select(i => i.Label).ToArray();
        await Assert.That(labels).Contains("Thread");
    }

    [Test]
    public async Task ASecondCharactersWindowStillOffersItsLinksMenu()
    {
        // The first character's window is "main"; every other one is "char:World.Name", a window id with a colon in it,
        // which once split the link's payload off at the wrong place and left only the pane's own entries.
        Console.SetIn(TextReader.Null);
        var config = new SharpMUTerm.Core.Configuration.AppConfiguration();
        config.Worlds.Add(new SharpMUTerm.Core.Configuration.WorldDefinition
        {
            Name = "Market",
            Host = "market.example",
            Port = 4000,
            ContentFormat = SharpMUTerm.Core.Configuration.ContentFormat.Mxp,
            Characters =
            {
                new SharpMUTerm.Core.Configuration.CharacterDefinition { Name = "Ann", Logging = new() },
                new SharpMUTerm.Core.Configuration.CharacterDefinition { Name = "Bea", Logging = new() },
            },
        });
        var host = ClientHost.ForHarness(Headless, new HeadlessConsoleDriver(120, 32), null, null, null) with { Pointer = new MenuPresenter() };
        await using var app = new SharpMUTermApp(config, host);
        var wires = new Queue<RecordingTelnetSession>([new RecordingTelnetSession(), new RecordingTelnetSession()]);
        var bea = wires.Last();
        app.TelnetFactory = _ => wires.Dequeue();
        app.DispatchCommand(SharpMUTerm.Core.Commands.CommandIds.Character("Market.Ann"));
        app.FindSession("Market.Ann")!.ConnectAsync().GetAwaiter().GetResult();
        app.DispatchCommand(SharpMUTerm.Core.Commands.CommandIds.Character("Market.Bea"));
        app.FindSession("Market.Bea")!.ConnectAsync().GetAwaiter().GetResult();
        bea.Receive(SharpMushMailRow);
        app.RenderWholeFrame();
        var window = app.ActiveWindowId();
        await Assert.That(window).Contains(":");

        var cell = app.MenuLinkCell(window)!.Value;
        var items = app.PointerMenu(cell);
        await Assert.That(items.Select(i => i.Label)).Contains("Thread");
        items.First(i => i.Label == "Thread").Run();
        await Assert.That(bea.Lines).Contains("@mail/thread 400");
    }

    [Test]
    public async Task TwoChoicesWithOneLabelEachShowTheirOwnCommand()
    {
        Console.SetIn(TextReader.Null);
        await using var app = Market(null, out var wire);
        wire.Receive("\u001b[1z<SEND HREF=\"look door|open door\" HINT=\"Door|Act|Act\">door</SEND>");
        app.RenderNextFrame();

        app.SimulatePointer(app.MenuLinkCell(app.ActiveWindowId())!.Value, MouseFlags.Button3Pressed);

        var rows = app.SendMenu.Lines.Select(MarkupText.Plain).Where(l => l.Contains("Act")).ToArray();
        await Assert.That(rows.Length).IsEqualTo(2);
        await Assert.That(rows[0]).Contains("look door");
        await Assert.That(rows[1]).Contains("open door");
    }

    private static SharpMUTermApp Market(Action<string>? clipboard, out RecordingTelnetSession wire, SharpMUTerm.Core.Configuration.ContentFormat format = SharpMUTerm.Core.Configuration.ContentFormat.Mxp, IPointerPresenter? pointer = null, HostChrome? chrome = null)
    {
        var config = new SharpMUTerm.Core.Configuration.AppConfiguration();
        config.Worlds.Add(new SharpMUTerm.Core.Configuration.WorldDefinition
        {
            Name = "Market",
            Host = "market.example",
            Port = 4000,
            ContentFormat = format,
            Characters = { new SharpMUTerm.Core.Configuration.CharacterDefinition { Name = "Ann", Logging = new() } },
        });
        var host = ClientHost.ForHarness(Headless, new HeadlessConsoleDriver(120, 32), null, null, clipboard);
        if (pointer is not null)
        {
            host = host with { Pointer = pointer };
        }

        if (chrome is { } drawn)
        {
            host = host with { Chrome = drawn };
        }

        var app = new SharpMUTermApp(config, host);
        var session = new RecordingTelnetSession();
        app.TelnetFactory = _ => session;
        app.DispatchCommand(SharpMUTerm.Core.Commands.CommandIds.Character("Market.Ann"));
        app.FindSession("Market.Ann")!.ConnectAsync().GetAwaiter().GetResult();
        wire = session;
        return app;
    }

    private sealed class MenuPresenter : IPointerPresenter
    {
        public List<IReadOnlyList<PointerMenuItem>> Menus { get; } = [];

        public void Hover(PointerTarget target)
        {
        }

        public void ShowMenu(Point cell, IReadOnlyList<PointerMenuItem> items) => Menus.Add(items);

        public bool DrawsMenus => true;

        public void Scrollbars(IReadOnlyList<PaneScrollbar> bars)
        {
        }
    }
}
