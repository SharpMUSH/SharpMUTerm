using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Text;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// F7's <c>pictures from links</c>: a link to a picture gets the picture drawn under its line, and the link's own
/// text stays where it was.
/// </summary>
[NotInParallel]
public class PictureLinkTests
{
    private const string MainWindow = "main";

    [Test]
    public async Task ALinkToAPictureDrawsItUnderTheLineAndKeepsTheAddress()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.LinkPictureRows = 12;
        string? fetched = null;
        run.App.ImageFetch = (url, _) => { fetched = url; return Task.FromResult<byte[]?>(Png(64, 64)); };

        run.Receive("Ada says, \"look: https://cdn.example/cat.png\"");
        run.Receive("After.");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => MarkupText.Plain(l) == "Ada says, \"look: https://cdn.example/cat.png\"");
        await Assert.That(at).IsGreaterThanOrEqualTo(0).Because("the link's text stays on its line");
        await Assert.That(fetched).IsEqualTo("https://cdn.example/cat.png");
        await Assert.That(lines.Skip(at + 1).TakeWhile(l => l.Contains('▀')).Count()).IsEqualTo(4);
        await Assert.That(lines[at + 1]).Contains(LinkPayload.For(SpanInteraction.Link("https://cdn.example/cat.png"))!)
            .Because("clicking the picture opens it, as clicking the link does");
        await Assert.That(MarkupText.Plain(lines[at + 5])).IsEqualTo("After.");
    }

    [Test]
    public async Task ThePictureIsHeldToTheRowsTheReaderChose()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.LinkPictureRows = 2;
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(64, 64));

        run.Receive("https://cdn.example/cat.png");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => MarkupText.Plain(l) == "https://cdn.example/cat.png");
        await Assert.That(at).IsGreaterThanOrEqualTo(0);
        await Assert.That(lines.Skip(at + 1).TakeWhile(l => l.Contains('▀')).Count()).IsEqualTo(2);
    }

    [Test]
    public async Task OffByDefaultNothingIsFetched()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        var fetches = 0;
        run.App.ImageFetch = (_, _) => { fetches++; return Task.FromResult<byte[]?>(Png(64, 64)); };

        run.Receive("look: https://cdn.example/cat.png");
        await run.App.InlineImagesSettled;

        await Assert.That(run.App.Configuration.Text.LinkPictureRows).IsEqualTo(0);
        await Assert.That(fetches).IsEqualTo(0);
    }

    [Test]
    public async Task ALinkToAPageIsNotFetched()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.LinkPictureRows = 12;
        var fetches = 0;
        run.App.ImageFetch = (_, _) => { fetches++; return Task.FromResult<byte[]?>(Png(64, 64)); };

        run.Receive("read https://cdn.example/cat.html");
        await run.App.InlineImagesSettled;

        await Assert.That(fetches).IsEqualTo(0);
    }

    private static byte[] Png(int width, int height) =>
        TestPng.Encode(width, height, (x, _) => x < width / 2 ? ((byte)200, (byte)40, (byte)40) : ((byte)40, (byte)40, (byte)200));

    private sealed record Run(SharpMUTermApp App, RecordingTelnetSession Telnet) : IAsyncDisposable
    {
        public void Receive(string text)
        {
            Telnet.Receive(text);
            App.RenderNextFrame();
        }

        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private static async Task<Run> Start(GraphicsProtocol protocol)
    {
        var config = new AppConfiguration();
        config.Worlds.Add(new WorldDefinition
        {
            Name = "Aetherfall",
            Host = "aetherfall.example.org",
            Port = 4201,
            Characters = { new CharacterDefinition { Name = "Corvid", Logging = new LoggingSettings() } },
        });

        Console.SetIn(TextReader.Null);
        var capabilities = new TerminalCapabilities(
            protocol, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);
        var app = new SharpMUTermApp(config, capabilities, new HeadlessConsoleDriver(120, 40));
        var telnet = new RecordingTelnetSession();
        app.TelnetFactory = _ => telnet;
        if (!app.DispatchCommand(CommandIds.Character("Aetherfall.Corvid")))
        {
            throw new InvalidOperationException("the app would not switch to Aetherfall.Corvid");
        }

        await app.FindSession("Aetherfall.Corvid")!.ConnectAsync();
        app.RenderNextFrame();
        return new Run(app, telnet);
    }
}
