using SharpConsoleUI.Drivers;
using SharpConsoleUI.Parsing;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// Where a pane wraps a line of output: at a space while the row has one (<see cref="LineBreaking"/>).
/// The reported line, at a pane 81 columns wide, left its closing quote alone on the row under it,
/// because the framework's own rules allow a break between a period and a quote.
/// </summary>
/// <remarks>Serialised: constructing the app and rendering a frame touch the process-global console streams.</remarks>
[NotInParallel]
public class LineBreakingTests
{
    private const int Height = 24;

    private const string Reported =
        "=<Exploration Club>= Shinobu Murasame says, \"Mayhaps you will finally be on time.\"";

    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    [Test]
    public async Task TheClientWrapsAtSpaces()
    {
        // Touching the assembly runs its module initializer, as a host or snapshot does before any frame.
        await Assert.That(LineBreaking.Policy).IsSameReferenceAs(WhitespaceLineBreakPolicy.Default);
        await Assert.That(MarkupParser.LineBreakPolicy).IsSameReferenceAs(LineBreaking.Policy);
    }

    [Test]
    public async Task AClosingQuoteMovesWithItsWordInAPane81ColumnsWide()
    {
        var (app, telnet, columns) = await PaneOfWidth(81);
        await using var _ = app;

        telnet.Receive(Reported + "\r\n");
        app.RenderWholeFrame();
        var rows = FrameGrid.Decode(app.RenderWholeFrame(), columns, Height);

        var first = rows.Select((row, index) => (row, index)).Single(r => r.row.Contains("Shinobu Murasame says", StringComparison.Ordinal));
        await Assert.That(first.row.TrimEnd()).EndsWith("finally be on");
        await Assert.That(rows[first.index + 1].Trim()).IsEqualTo("time.\"");
    }

    [Test]
    public async Task ASpaceIsPreferredToAHyphenAndAWordWiderThanTheRowStillBreaks()
    {
        var wrapped = Wrap("Corvid says, \"It's a well-known shortcut: take the north road, then the old mill-race path.\"", 81);
        await Assert.That(wrapped).IsEquivalentTo(new[]
        {
            "Corvid says, \"It's a well-known shortcut: take the north road, then the old",
            "mill-race path.\"",
        });

        // No space on the row: the framework's own breaks, then the width.
        await Assert.That(Wrap("state-of-the-art", 10)).IsEquivalentTo(new[] { "state-of-", "the-art" });
    }

    private static List<string> Wrap(string text, int width)
    {
        // Touch the client assembly first, so its module initializer has installed the policy even when
        // this test runs alone: nothing else here does before the framework parses.
        _ = LineBreaking.Policy;
        return MarkupParser.ParseLines(MarkupParser.Escape(text), width, SharpConsoleUI.Color.White, SharpConsoleUI.Color.Black)
            .Select(row => string.Concat(row.Where(c => !c.IsWideContinuation).Select(c => c.Character.ToString())))
            .ToList();
    }

    /// <summary>
    /// A connected world whose main window's pane is <paramref name="paneColumns"/> wide. The pane is the
    /// terminal less the chrome beside it, which depends on the width (the rail folds below 100), so the
    /// terminal width is found rather than assumed.
    /// </summary>
    private static async Task<(SharpMUTermApp App, RecordingTelnetSession Telnet, int Columns)> PaneOfWidth(int paneColumns)
    {
        Console.SetIn(TextReader.Null);
        for (var columns = paneColumns; columns <= paneColumns + 40; columns++)
        {
            var config = new AppConfiguration();
            config.Worlds.Add(new WorldDefinition { Name = "Club", Host = "club.example.org", Port = 4000 });
            var app = new SharpMUTermApp(config, Headless, new HeadlessConsoleDriver(columns, Height));
            var telnet = new RecordingTelnetSession();
            app.TelnetFactory = _ => telnet;
            await app.BindWorldWithoutConnecting(config.Worlds[0]).ConnectAsync();
            app.RenderWholeFrame();

            if (app.PaneOutputRects().Values.Single().Width == paneColumns)
            {
                return (app, telnet, columns);
            }

            await app.DisposeAsync();
        }

        throw new InvalidOperationException($"no terminal width gives a {paneColumns}-column pane");
    }
}
