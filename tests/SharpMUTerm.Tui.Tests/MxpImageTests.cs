using Color = SharpConsoleUI.Color;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Parsing;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Session;
using SharpMUTerm.Core.Text;
using SharpMUTerm.Core.Theming;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// MXP <c>&lt;IMAGE&gt;</c> in an output pane: a picture is a run of rows inserted under the line that
/// named it — Kitty placeholders or half-blocks, both plain markup — and on a terminal that can draw
/// neither, the line's own <c>[image: name]</c> link is the whole of it.
/// </summary>
[NotInParallel]
public class MxpImageTests
{
    private const string Secure = "\x1b[1z";
    private const string MainWindow = "main";

    // ---- Sizing -------------------------------------------------------------------------------

    [Test]
    public async Task APictureIsItsOwnSizeInEightBySixteenCells()
    {
        var box = InlineImageLayout.Fit(160, 160, null, null, availableColumns: 100);

        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(20, 10));
    }

    [Test]
    public async Task APictureWiderThanThePaneShrinksAndKeepsItsShape()
    {
        var box = InlineImageLayout.Fit(800, 400, null, null, availableColumns: 50);

        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(50, 13));
    }

    [Test]
    public async Task ATallPictureIsHeldToTheRowCeiling()
    {
        var box = InlineImageLayout.Fit(100, 2000, null, null, availableColumns: 100);

        await Assert.That(box.Rows).IsEqualTo(InlineImageLayout.MaxRows);
        await Assert.That(box.Columns).IsEqualTo(2);
    }

    [Test]
    public async Task OneHintScalesTheOtherEdge()
    {
        var box = InlineImageLayout.Fit(160, 80, new ImageExtent(40, ImageExtentUnit.Characters), null, 100);

        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(40, 10));
    }

    /// <summary>Spec: "If the specified height is different from the image, the image is stretched."</summary>
    [Test]
    public async Task BothHintsStretch()
    {
        var box = InlineImageLayout.Fit(
            160, 160, new ImageExtent(50, ImageExtentUnit.Percent), new ImageExtent(32, ImageExtentUnit.Pixels), 80);

        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(40, 2));
    }

    [Test]
    public async Task MeasuredCellsKeepOneHintPhysicallySquare()
    {
        var box = InlineImageLayout.Fit(160, 160, new ImageExtent(24, ImageExtentUnit.Characters), null, 100,
            cellSize: new ImageCellSize(10, 24));
        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(24, 10));
    }

    [Test]
    public async Task MeasuredPixelHintsUseActualCells()
    {
        var box = InlineImageLayout.Fit(160, 160, new ImageExtent(120, ImageExtentUnit.Pixels),
            new ImageExtent(120, ImageExtentUnit.Pixels), 100, cellSize: new ImageCellSize(10, 24));
        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(12, 5));
    }

    [Test]
    public async Task ExplicitCellBoxRemainsTheServersGeometry()
    {
        var box = InlineImageLayout.Fit(160, 160, new ImageExtent(24, ImageExtentUnit.Characters),
            new ImageExtent(12, ImageExtentUnit.Characters), 100, cellSize: new ImageCellSize(10, 24));
        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(24, 12));
    }

    [Test]
    public async Task InvalidMeasuredCellsKeepTerminalFallback()
    {
        var box = InlineImageLayout.Fit(160, 160, null, null, 100, cellSize: new ImageCellSize(double.NaN, 0));
        await Assert.That(box).IsEqualTo(new WebImageLayout.CellBox(20, 10));
    }

    // ---- Rows ---------------------------------------------------------------------------------

    /// <summary>
    /// The rows go through the framework's own markup parser, which is what a pane uses: each cell
    /// must come out as U+10EEEE carrying its row and column diacritics, in a foreground that is the
    /// image id. A parser that dropped the combiners or a formatter that "corrected" the colour would
    /// name a different cell or a different image, and nothing else would notice.
    /// </summary>
    [Test]
    public async Task KittyRowsSurviveTheFrameworksMarkupParser()
    {
        const int id = 0xC00123;
        var rows = InlineImageRows.Kitty(id, columns: 3, rows: 2);

        var cells = MarkupParser.Parse(rows[1], Color.White, Color.Black);

        await Assert.That(cells.Count).IsEqualTo(3);
        for (var col = 0; col < 3; col++)
        {
            await Assert.That(cells[col].Character.Value).IsEqualTo(KittyGraphicsProtocol.PlaceholderCodePoint);
            await Assert.That(cells[col].Foreground).IsEqualTo(new Color(0xC0, 0x01, 0x23));
            await Assert.That(cells[col].Combiners).IsEqualTo(
                char.ConvertFromUtf32(KittyGraphicsProtocol.RowColumnDiacritics[1]) +
                char.ConvertFromUtf32(KittyGraphicsProtocol.RowColumnDiacritics[col]));
        }
    }

    [Test]
    public async Task TheDiacriticTableIsKittysWholeTable()
    {
        await Assert.That(KittyGraphicsProtocol.RowColumnDiacritics.Length).IsEqualTo(297);
        await Assert.That(KittyGraphicsProtocol.RowColumnDiacritics[^1]).IsEqualTo(0x1D244);
    }

    [Test]
    public async Task HalfBlockRowsCarryTwoPixelsACell()
    {
        var rows = InlineImageRows.HalfBlock((x, y) => y == 0 ? ((byte)255, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)255), 2, 1);

        var cells = MarkupParser.Parse(rows[0], Color.White, Color.Black);

        await Assert.That(cells.Count).IsEqualTo(2);
        await Assert.That(cells[0].Character.ToString()).IsEqualTo("▀");
        await Assert.That(cells[0].Foreground).IsEqualTo(new Color(255, 0, 0));
        await Assert.That(cells[0].Background).IsEqualTo(new Color(0, 0, 255));
        await Assert.That(rows[0].Split("[/]").Length).IsEqualTo(2); // one run, one tag
    }

    // ---- In a pane ----------------------------------------------------------------------------

    /// <summary>With F7's <c>pictures in a line</c> at 0, a picture mid-line goes under its line at its own size.</summary>
    [Test]
    public async Task OnAHalfBlockTerminalThePictureLandsUnderItsLine()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.InlinePictureRows = 0;
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(64, 64));

        run.Receive(Secure + "A map: <IMAGE map.png URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("A map:", StringComparison.Ordinal));
        await Assert.That(at).IsGreaterThanOrEqualTo(0);
        var picture = lines.Skip(at + 1).TakeWhile(l => l.Contains('▀')).Count();
        await Assert.That(picture).IsEqualTo(4); // 64×64 px is 8×4 cells
        await Assert.That(lines.Any(l => l.Contains("[image:", StringComparison.Ordinal))).IsFalse()
            .Because("a picture that is drawn takes its label's place");
    }

    /// <summary>
    /// A WebP is drawn like any other picture. The framework's decoder stopped reading WebP at 2.7, and
    /// every picture SharpMUSH serves is one, so for a while each stayed its label.
    /// </summary>
    [Test]
    public async Task AWebPPictureIsDrawn()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.InlinePictureRows = 0;
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(TestImages.WebP(64, 64));

        run.Receive(Secure + "A map: <IMAGE map.webp URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("A map:", StringComparison.Ordinal));
        await Assert.That(at).IsGreaterThanOrEqualTo(0);
        await Assert.That(lines.Skip(at + 1).TakeWhile(l => l.Contains('▀')).Count()).IsEqualTo(4);
        await Assert.That(lines.Any(l => l.Contains("[image:", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>
    /// A picture in the middle of a line sits in it as a browser draws an inline image: its last row in its label's
    /// place between the words, the rows above it standing over the line at the same column. The client sizes it to
    /// F7's <c>pictures in a line</c> (2 rows by default) and ignores the world's hint, here 22 px.
    /// </summary>
    [Test]
    public async Task APictureMidLineSitsInTheLineAndStandsAboveIt()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(48, 48));
        run.Receive("Before.");

        run.Receive(Secure + "Ada says, \"Hi <IMAGE wave.png URL=\"https://cdn.example/\" W=22> there\"");
        run.Receive("After.");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("Before.", StringComparison.Ordinal));
        await Assert.That(MarkupText.Plain(lines[at + 1])).IsEqualTo(new string(' ', 14) + "▀▀▀▀")
            .Because("48 px square held to two rows is four cells across, its top row above the line at the label's column");
        await Assert.That(MarkupText.Plain(lines[at + 2])).IsEqualTo("Ada says, \"Hi ▀▀▀▀ there\"");
        await Assert.That(lines[at + 2]).Contains(LinkPayload.For(SpanInteraction.Link("https://cdn.example/wave.png"))!);
        await Assert.That(lines[at + 1]).Contains(LinkPayload.For(SpanInteraction.Link("https://cdn.example/wave.png"))!);
        await Assert.That(lines[at + 3]).Contains("After.");
    }

    /// <summary>
    /// A line that arrives just after ⌥F belongs to the live tail, and so do the rows standing above it: the freeze
    /// point stays before them rather than moving down past them onto the line.
    /// </summary>
    [Test]
    public async Task RowsAboveALineArrivingAfterAFreezeStayInTheLiveTail()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(48, 48));
        run.Receive("Before.");
        run.App.SimulateKey(new ConsoleKeyInfo('f', ConsoleKey.F, shift: false, alt: true, control: false));

        run.Receive(Secure + "Ada says, \"Hi <IMAGE wave.png URL=\"https://cdn.example/\"> there\"");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        // The live tail is what follows the freeze point: the row above the line, then the line.
        var tail = run.App.PaneLines(MainWindow).Select(MarkupText.Plain).ToList();
        await Assert.That(tail).IsEquivalentTo(new[] { new string(' ', 14) + "▀▀▀▀", "Ada says, \"Hi ▀▀▀▀ there\"" });
    }

    /// <summary>F7's <c>pictures in a line</c> is how tall such a picture is drawn.</summary>
    [Test]
    public async Task TheReaderChoosesHowTallAPictureInALineIs()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.Configuration.Text.InlinePictureRows = 1;
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(48, 48));
        run.Receive("Before.");

        run.Receive(Secure + "Ada says, \"Hi <IMAGE wave.png URL=\"https://cdn.example/\"> there\"");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("Before.", StringComparison.Ordinal));
        await Assert.That(MarkupText.Plain(lines[at + 1])).IsEqualTo("Ada says, \"Hi ▀▀ there\"");
    }

    // ---- Laying a line out around its pictures --------------------------------------------------

    [Test]
    public async Task ALineThatFitsIsOneSegmentWithItsPictureRising()
    {
        RisingPiece[] pieces = [new("Hi "), RisingPiece.Picture(4, 2), new(" there")];
        var segments = RisingPictureLayout.Lay(pieces, "", "", 40)!;

        await Assert.That(segments.Count).IsEqualTo(1);
        await Assert.That(segments[0].Parts).IsEquivalentTo(new[] { new RisingPart(0, 0, 3), new RisingPart(1, 0, 0), new RisingPart(2, 0, 6) });
        await Assert.That(segments[0].Rising).IsEquivalentTo(new[] { new RisingPicture(1, 3) });
        await Assert.That(segments[0].RowsAbove(pieces)).IsEqualTo(1);
    }

    /// <summary>
    /// A picture the pane wraps onto a later row stands above that row, not the line's first: the line is cut where
    /// the pane wraps it, before the picture's row, and the spaces the wrap broke at go.
    /// </summary>
    [Test]
    public async Task APictureOnAWrappedRowCutsTheLineBeforeThatRow()
    {
        RisingPiece[] pieces = [new("aaaa bbbb cccc dddd eeee "), RisingPiece.Picture(2, 3), new(" ffff")];
        var segments = RisingPictureLayout.Lay(pieces, "", "", 20)!;

        await Assert.That(segments.Count).IsEqualTo(2);
        await Assert.That(segments[0].Parts).IsEquivalentTo(new[] { new RisingPart(0, 0, 19) });
        await Assert.That(segments[0].Rising).IsEmpty();
        await Assert.That(segments[1].Parts).IsEquivalentTo(new[] { new RisingPart(0, 20, 25), new RisingPart(1, 0, 0), new RisingPart(2, 0, 5) });
        await Assert.That(segments[1].Rising).IsEquivalentTo(new[] { new RisingPicture(1, 5) });
        await Assert.That(segments[1].RowsAbove(pieces)).IsEqualTo(2);
    }

    /// <summary>A timestamp gutter wraps with the line but is not counted in a picture's column, since every row gets one.</summary>
    [Test]
    public async Task AGutterWrapsWithTheLineButIsNotAColumn()
    {
        RisingPiece[] pieces = [new("Hi "), RisingPiece.Picture(2, 2)];
        var segments = RisingPictureLayout.Lay(pieces, "▌ ", "09:24 ", 40)!;

        await Assert.That(segments[0].Rising).IsEquivalentTo(new[] { new RisingPicture(1, 5) });
    }

    /// <summary>
    /// A line that was nothing but its picture is replaced by the picture, rather than left as an empty row
    /// above it, and the picture is the link the label was.
    /// </summary>
    [Test]
    public async Task APictureOnALineOfItsOwnIsTheLineAndItsLink()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(64, 64));
        run.Receive("Before.");

        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        run.Receive("After.");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("Before.", StringComparison.Ordinal));
        var picture = lines.Skip(at + 1).Take(4).ToList();
        foreach (var row in picture)
        {
            await Assert.That(row).Contains('▀');
            await Assert.That(row).Contains(LinkPayload.For(SpanInteraction.Link("https://mud.example/map.png"))!);
        }

        await Assert.That(lines[at + 5]).Contains("After.");
        await Assert.That(lines.Any(l => l.Contains("[image:", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>
    /// A line of nothing but two pictures leaves no blank row above them once both are drawn, and they keep
    /// the order the line named them in.
    /// </summary>
    [Test]
    public async Task TwoPicturesOnALineOfTheirOwnLeaveNoBlankRow()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (url, _) => Task.FromResult<byte[]?>(url.EndsWith("a.png", StringComparison.Ordinal) ? Png(32, 32) : Png(32, 64));
        run.Receive("Before.");

        run.Receive(Secure + "<IMAGE a.png URL=\"https://mud.example/\"> <IMAGE b.png URL=\"https://mud.example/\">");
        run.Receive("After.");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains("Before.", StringComparison.Ordinal));
        var a = LinkPayload.For(SpanInteraction.Link("https://mud.example/a.png"))!;
        var b = LinkPayload.For(SpanInteraction.Link("https://mud.example/b.png"))!;
        var expected = new[] { a, a, b, b, b, b }; // 32×32 px is two rows, 32×64 four
        for (var i = 0; i < expected.Length; i++)
        {
            await Assert.That(lines[at + 1 + i]).Contains('▀').And.Contains(expected[i]);
        }

        await Assert.That(lines[at + 1 + expected.Length]).Contains("After.");
    }

    /// <summary>
    /// A picture in a box that the server could not size in time comes as one row of description inside the
    /// box. Drawn under that row it would cut the box open; it takes the row's place instead, the box's edges
    /// go down either side of it, and it is held to the room between them.
    /// </summary>
    [Test]
    public async Task APictureInABoxKeepsTheBoxsEdges()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(320, 160));
        var before = run.App.PaneLines(MainWindow).Count;

        run.Receive("┌" + new string('─', 18) + "┐");
        run.Receive(Secure + "│ <IMAGE map.png URL=\"https://mud.example/\">" + new string(' ', 16) + " │");
        run.Receive("│ Nothing to see.  │");
        run.Receive("└" + new string('─', 18) + "┘");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).Skip(before).Select(MarkupText.Plain).ToList();
        await Assert.That(lines.Select(l => l.Length).Distinct().ToArray()).IsEquivalentTo(new[] { 20 });
        var picture = lines.Skip(1).TakeWhile(l => l.Contains('▀')).ToList();
        await Assert.That(picture.Count).IsGreaterThan(1);
        foreach (var row in picture)
        {
            await Assert.That(row).StartsWith("│ ").And.EndsWith("│");
        }

        await Assert.That(lines[1 + picture.Count]).IsEqualTo("│ Nothing to see.  │");
        await Assert.That(lines.Any(l => l.Contains("[image:", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A picture inside a <c>&lt;SEND&gt;</c> sends that command when clicked, as its label did.</summary>
    [Test]
    public async Task APictureInsideASendIsThatCommand()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(32, 32));

        run.Receive(Secure + "<SEND \"look map\"><IMAGE map.png URL=\"https://mud.example/\"></SEND>");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var rows = run.App.PaneLines(MainWindow).Where(l => l.Contains('▀')).ToList();
        await Assert.That(rows.Count).IsEqualTo(2);
        foreach (var row in rows)
        {
            await Assert.That(row).Contains(LinkPayload.For(SpanInteraction.Command("look map", null, false))!);
        }
    }

    /// <summary>
    /// A picture arrives after its line, and more output can land in between. The rows go under the
    /// line that named them, not at the bottom where the pane happens to be when they arrive.
    /// </summary>
    [Test]
    public async Task APictureThatArrivesLateStillGoesUnderItsOwnLine()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        var gate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        run.App.ImageFetch = (_, _) => gate.Task;

        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        run.Receive("A town guard stands watch.");
        run.Receive("The fountain burbles.");
        gate.SetResult(Png(32, 32));
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).ToList();
        var at = lines.FindIndex(l => l.Contains('▀'));
        await Assert.That(lines[at + 1]).Contains("▀");
        await Assert.That(lines[at + 2]).Contains("A town guard stands watch.");
        await Assert.That(lines[^1]).Contains("The fountain burbles.");
    }

    /// <summary>
    /// Nothing to draw with, nothing fetched: a world cannot make a text-only client contact a host
    /// by naming one. The link stays, and opens the picture in the desktop's browser when clicked.
    /// </summary>
    [Test]
    public async Task OnATextOnlyTerminalNothingIsFetchedAndTheLinkStays()
    {
        await using var run = await Start(GraphicsProtocol.None);
        var fetched = 0;
        run.App.ImageFetch = (_, _) =>
        {
            Interlocked.Increment(ref fetched);
            return Task.FromResult<byte[]?>(Png(64, 64));
        };

        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;

        var line = run.App.PaneLines(MainWindow).Single(l => l.Contains("map.png", StringComparison.Ordinal));
        await Assert.That(line).Contains(LinkPayload.WebScheme);
        await Assert.That(fetched).IsEqualTo(0);
        await Assert.That(run.App.PaneLines(MainWindow).Any(l => l.Contains('▀'))).IsFalse();
    }

    /// <summary>A game re-sending its room map on every look fetches it once.</summary>
    [Test]
    public async Task TheSamePictureIsFetchedOnce()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        var fetched = 0;
        run.App.ImageFetch = (_, _) =>
        {
            Interlocked.Increment(ref fetched);
            return Task.FromResult<byte[]?>(Png(32, 32));
        };

        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;
        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        await Assert.That(fetched).IsEqualTo(1);
        await Assert.That(run.App.PaneLines(MainWindow).Count(l => l.Contains('▀'))).IsEqualTo(4);
    }

    [Test]
    public async Task ABrokenPictureLeavesTheLinkAndNothingElse()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(new byte[] { 1, 2, 3 });

        run.Receive(Secure + "<IMAGE map.png URL=\"https://mud.example/\">");
        await run.App.InlineImagesSettled;

        await Assert.That(run.App.PaneLines(MainWindow).Any(l => l.Contains('▀'))).IsFalse();
        await Assert.That(run.App.PaneLines(MainWindow).Any(l => l.Contains("[image: map.png]"))).IsTrue();
    }

    // ---- In cells the server left -------------------------------------------------------------

    /// <summary>
    /// A figure inside a box, as a server that lays pictures out sends it: the tag sized in cells, and
    /// those cells left blank on its row and the rows under it. The picture is drawn there, so the box keeps
    /// its rows and both its edges.
    /// </summary>
    [Test]
    public async Task APictureTheServerLeftCellsForIsDrawnInThemAndAddsNoRows()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(64, 48));
        var before = run.App.PaneLines(MainWindow).Count;

        var blanks = new string(' ', 8);
        run.Receive("+----------+");
        run.Receive(Secure + "| <IMAGE map.png URL=\"https://mud.example/\" W=8c H=3c>" + blanks + " |");
        run.Receive("| " + blanks + " |");
        run.Receive("| " + blanks + " |");
        run.Receive("+----------+");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).Skip(before).ToList();
        await Assert.That(lines.Count).IsEqualTo(5);
        foreach (var row in lines.Skip(1).Take(3))
        {
            var plain = MarkupText.Plain(row);
            await Assert.That(plain.Length).IsEqualTo(12);
            await Assert.That(plain).StartsWith("| ").And.EndsWith(" |");
            await Assert.That(plain.Count(c => c == '▀')).IsEqualTo(8);
            await Assert.That(row).Contains(LinkPayload.WebScheme).Because("clicking the picture opens it, as its label did");
        }
    }

    /// <summary>
    /// The picture can land before the rows under its line do, or after; either way each row holds its own
    /// part of it.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task EveryRowIsDrawnWhicheverArrivesFirst(bool pictureFirst)
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        var gate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        run.App.ImageFetch = (_, _) => gate.Task;
        var before = run.App.PaneLines(MainWindow).Count;

        var blanks = new string(' ', 8);
        run.Receive(Secure + "| <IMAGE map.png URL=\"https://mud.example/\" W=8c H=3c>" + blanks + " |");
        if (pictureFirst)
        {
            gate.SetResult(Png(64, 48));
            await run.App.InlineImagesSettled;
            run.App.RenderNextFrame();
        }

        run.Receive("| " + blanks + " |");
        run.Receive("| " + blanks + " |");
        gate.TrySetResult(Png(64, 48));
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).Skip(before).ToList();
        await Assert.That(lines.Count).IsEqualTo(3);
        foreach (var row in lines)
        {
            await Assert.That(MarkupText.Plain(row).Count(c => c == '▀')).IsEqualTo(8);
        }
    }

    /// <summary>Text where the picture's next row would go ends the picture there, rather than drawing over the text.</summary>
    [Test]
    public async Task APictureStopsAtTheFirstLineWithoutItsCells()
    {
        await using var run = await Start(GraphicsProtocol.HalfBlock);
        run.App.ImageFetch = (_, _) => Task.FromResult<byte[]?>(Png(64, 48));
        var before = run.App.PaneLines(MainWindow).Count;

        var blanks = new string(' ', 8);
        run.Receive(Secure + "| <IMAGE map.png URL=\"https://mud.example/\" W=8c H=3c>" + blanks + " |");
        run.Receive("| " + blanks + " |");
        run.Receive("| A town guard |");
        await run.App.InlineImagesSettled;
        run.App.RenderNextFrame();

        var lines = run.App.PaneLines(MainWindow).Skip(before).ToList();
        await Assert.That(lines.Count).IsEqualTo(3);
        await Assert.That(lines[0]).Contains("▀");
        await Assert.That(lines[1]).Contains("▀");
        await Assert.That(MarkupText.Plain(lines[2])).IsEqualTo("| A town guard |");
    }

    /// <summary>With nothing to draw with, the label sits in the cells and the box is the width it was laid out at.</summary>
    [Test]
    public async Task OnATextOnlyTerminalTheLabelSitsInTheCells()
    {
        await using var run = await Start(GraphicsProtocol.None);
        var before = run.App.PaneLines(MainWindow).Count;

        run.Receive(Secure + "| <IMAGE map.png URL=\"https://mud.example/\" W=20c H=3c>" + new string(' ', 20) + " |");
        await run.App.InlineImagesSettled;

        var line = MarkupText.Plain(run.App.PaneLines(MainWindow)[before]);
        await Assert.That(line).IsEqualTo("| [image: map.png]     |");
    }

    [Test]
    public async Task PiecesJoinToTheWholeLine()
    {
        var formatter = new MarkupFormatter(ThemeLibrary.Dark());
        var line = new StyledLine(new[]
        {
            new StyledSpan("ab", TextStyle.Default),
            new StyledSpan("cdef", TextStyle.Default.WithForeground(TerminalColor.FromIndex(1))),
            new StyledSpan("gh", TextStyle.Default),
        });

        var pieces = formatter.ToMarkupPieces(line, new[] { (1, 2), (5, 2) });

        await Assert.That(pieces.Length).IsEqualTo(5);
        await Assert.That(string.Concat(pieces.Select(MarkupText.Plain))).IsEqualTo("abcdefgh");
        await Assert.That(pieces.Select(MarkupText.Plain).ToArray()).IsEquivalentTo(new[] { "a", "bc", "de", "fg", "h" });
    }

    [Test]
    public async Task AKittyPlaceholderIsOneCell()
    {
        var rows = InlineImageRows.Kitty(0xC00001, columns: 5, rows: 1);

        await Assert.That(PictureSlots.Cells(rows[0])).IsEqualTo(5);
    }

    // ---- Harness ------------------------------------------------------------------------------

    private static byte[] Png(int width, int height) =>
        TestPng.Encode(width, height, (x, y) => x < width / 2 ? ((byte)200, (byte)40, (byte)40) : ((byte)40, (byte)40, (byte)200));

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
            ContentFormat = ContentFormat.Mxp,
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
