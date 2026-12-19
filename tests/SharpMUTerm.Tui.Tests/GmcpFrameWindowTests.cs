using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Workspaces;
using SharpMUTerm.Graphics;
using TelnetNegotiationCore.Gmcp;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// GMCP <c>mudstd.frame</c> over a live connection: a terminal frame is a spawn window of its character's, written
/// to by the server, sized like its pane, and closing it tells the server <c>user</c>.
/// </summary>
[NotInParallel]
public class GmcpFrameWindowTests
{
    private const string Ann = "Convergence.Ann";

    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    private static async Task<(SharpMUTermApp App, RecordingTelnetSession Wire)> Connected()
    {
        Console.SetIn(TextReader.Null);
        var config = new AppConfiguration();
        config.Worlds.Add(new WorldDefinition
        {
            Name = "Convergence",
            Host = "convergence.example",
            Port = 4201,
            Characters = { new CharacterDefinition { Name = "Ann", Logging = new LoggingSettings() } },
        });
        var wire = new RecordingTelnetSession();
        var app = new SharpMUTermApp(config, Headless, new HeadlessConsoleDriver(160, 32));
        app.TelnetFactory = _ => wire;
        await Assert.That(app.DispatchCommand(CommandIds.Character(Ann))).IsTrue();
        await app.FindSession(Ann)!.ConnectAsync();
        return (app, wire);
    }

    private static string FrameWindow(string title) => Workspace.SpawnWindowId(Ann, title);

    [Test]
    public async Task AFrameOpensAWindowTheServerWritesTo()
    {
        var (app, wire) = await Connected();
        await using var _ = app;

        wire.ReceiveGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"who","type":"tab","content":"terminal","label":"Who"}""");
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameTerminal, """{"id":"who","ansi":"Ann the Bold\n"}""");

        await Assert.That(app.WindowIds()).Contains(FrameWindow("Who"));
        await Assert.That(app.WindowOwnerOf(FrameWindow("Who"))).IsEqualTo(Ann);
        await Assert.That(string.Join("\n", app.PaneLines(FrameWindow("Who")))).Contains("Ann the Bold");
    }

    [Test]
    public async Task ClearEmptiesTheWindowBeforeWriting()
    {
        var (app, wire) = await Connected();
        await using var _ = app;
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"who","label":"Who"}""");
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameTerminal, """{"id":"who","ansi":"old roster"}""");

        wire.ReceiveGmcp(GmcpPackages.MudstdFrameTerminal, """{"id":"who","ansi":"new roster","clear":true}""");

        var text = string.Join("\n", app.PaneLines(FrameWindow("Who")));
        await Assert.That(text).Contains("new roster");
        await Assert.That(text).DoesNotContain("old roster");
    }

    [Test]
    public async Task TheServerClosingAFrameClosesItsWindowAndSaysSystem()
    {
        var (app, wire) = await Connected();
        await using var _ = app;
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"who","label":"Who"}""");

        wire.ReceiveGmcp(GmcpPackages.MudstdFrameClose, """{"id":"who"}""");

        await Assert.That(app.WindowIds()).DoesNotContain(FrameWindow("Who"));
        var closed = wire.SentGmcp.Where(m => m.Package == GmcpPackages.MudstdFrameClosed).ToList();
        await Assert.That(closed.Count).IsEqualTo(1);
        await Assert.That(closed[0].Json).Contains("\"system\"");
    }

    [Test]
    public async Task ThePlayerClosingAFrameSaysUser()
    {
        var (app, wire) = await Connected();
        await using var _ = app;
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"who","label":"Who"}""");

        app.CloseStripTab(FrameWindow("Who"));

        await Assert.That(app.WindowIds()).DoesNotContain(FrameWindow("Who"));
        var closed = wire.SentGmcp.Where(m => m.Package == GmcpPackages.MudstdFrameClosed).ToList();
        await Assert.That(closed.Count).IsEqualTo(1);
        await Assert.That(closed[0].Json).Contains("\"user\"");
    }

    [Test]
    public async Task AFramesSizeIsItsPanesOnceDrawn()
    {
        var (app, wire) = await Connected();
        await using var _ = app;
        wire.ReceiveGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"who","label":"Who"}""");

        app.RenderNextFrame();
        app.RenderNextFrame();

        var opened = wire.SentGmcp.Where(m => m.Package == GmcpPackages.MudstdFrameOpened).ToList();
        await Assert.That(opened.Count).IsEqualTo(1);
        await Assert.That(opened[0].Json).Contains("\"id\":\"who\"");
    }
}
