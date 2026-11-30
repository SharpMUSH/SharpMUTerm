using System.Text;
using SharpConsoleUI.Parsing;
using SColor = SharpConsoleUI.Color;

namespace SharpMUTerm.Tui;

/// <summary>
/// One run of a line whose pictures sit in it: the text of a span, or a picture <see cref="Width"/> cells wide and
/// <see cref="Height"/> rows tall standing where its label was.
/// </summary>
internal readonly record struct RisingPiece(string? Text, int Width = 0, int Height = 0)
{
    public bool IsPicture => Text is null;

    public static RisingPiece Picture(int width, int height) => new(null, width, height);
}

/// <summary>Part of a piece on one segment: a text piece's characters from <see cref="From"/> to <see cref="To"/>, or a whole picture.</summary>
internal readonly record struct RisingPart(int Piece, int From, int To);

/// <summary>A picture standing above a segment's first row: which piece it is and the cell it starts at.</summary>
internal readonly record struct RisingPicture(int Piece, int Column);

/// <summary>
/// A run of the line's wrapped rows kept together as one pane line, and the pictures on its first row that are taller
/// than a row, whose upper rows go above it.
/// </summary>
internal sealed record RisingSegment(IReadOnlyList<RisingPart> Parts, IReadOnlyList<RisingPicture> Rising)
{
    /// <summary>How many rows stand above the segment: its tallest rising picture less the row it shares with the text.</summary>
    public int RowsAbove(IReadOnlyList<RisingPiece> pieces) =>
        Rising.Count == 0 ? 0 : Rising.Max(p => pieces[p.Piece].Height) - 1;
}

/// <summary>
/// Lays out a line whose pictures sit in it the way a browser lays out an inline image: each picture's bottom row on
/// the line in its label's place, its upper rows standing above the line, and the line as tall as its tallest picture.
/// <para>
/// A pane wraps a line the server sent as one, and rows that stand above a picture have to stand above the
/// <em>wrapped</em> row it lands on, not above the line's first. So the line is wrapped here exactly as the pane will
/// wrap it — by the framework's own <see cref="MarkupParser.ParseLines(string, int, SColor, SColor, out List{List{LinkSpan}}, out List{bool}, SharpConsoleUI.Configuration.MarkdownStyle?)"/>,
/// never by counting characters — with each picture stood in for by as many private-use characters as it is wide, and
/// cut before each wrapped row that has a picture taller than a row on it. Each cut is a pane line of its own, so the
/// rows above can go between them.
/// </para>
/// <para>
/// Null when the line cannot be laid out that way, and the caller puts the pictures under the line instead: a
/// picture the wrap broke in two, or a wrap whose rows cannot be matched back to the line's characters.
/// </para>
/// </summary>
internal static class RisingPictureLayout
{
    /// <summary>The first private-use character a picture is stood in for by; picture N is this plus N.</summary>
    internal const int Sentinel = 0xF0000;

    /// <param name="pieces">The line's runs in order.</param>
    /// <param name="lead">Cells drawn ahead of the line's text that wrap with it (a trigger's rule), as text.</param>
    /// <param name="gutter">The timestamp gutter ahead of the line, as text; columns are given without it.</param>
    /// <param name="width">The pane's width in cells.</param>
    public static IReadOnlyList<RisingSegment>? Lay(IReadOnlyList<RisingPiece> pieces, string lead, string gutter, int width)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        if (width <= 0)
        {
            return null;
        }

        // The probe, one rune at a time, with where each came from: a piece and the character it starts at, or the
        // gutter and lead (piece -1).
        var probe = new StringBuilder();
        var origin = new List<(int Piece, int Char)>();
        void Add(string text, int piece)
        {
            for (var i = 0; i < text.Length;)
            {
                var rune = Rune.GetRuneAt(text, i);
                probe.Append(rune.ToString());
                origin.Add((piece, i));
                i += rune.Utf16SequenceLength;
            }
        }

        Add(gutter + lead, -1);
        var ordinal = 0;
        var pictureAt = new Dictionary<int, int>();
        for (var p = 0; p < pieces.Count; p++)
        {
            if (pieces[p].IsPicture)
            {
                pictureAt[Sentinel + ordinal] = p;
                Add(string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(Sentinel + ordinal), pieces[p].Width)), p);
                ordinal++;
            }
            else
            {
                Add(pieces[p].Text!, p);
            }
        }

        var markup = MarkupParser.Escape(probe.ToString());
        var rows = MarkupParser.ParseLines(markup, width, SColor.White, SColor.Black, out _, out var soft);
        if (rows.Count == 0 || soft.Count != rows.Count)
        {
            return null;
        }

        // Each row's first rune in the probe, found the way the framework's copy finds it: a soft-wrapped row starts
        // past the spaces the wrap broke at. A row whose characters are not the probe's from there cannot be placed.
        var runes = probe.ToString().EnumerateRunes().ToArray();
        var starts = new int[rows.Count];
        var pictures = new List<RisingPicture>[rows.Count];
        var cursor = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            if (r > 0 && !soft[r])
            {
                return null;
            }

            if (r > 0)
            {
                while (cursor < runes.Length && runes[cursor].Value == ' ')
                {
                    cursor++;
                }
            }

            starts[r] = cursor;
            pictures[r] = new List<RisingPicture>();
            var seen = new HashSet<int>();
            for (var column = 0; column < rows[r].Count; column++)
            {
                var cell = rows[r][column];
                if (cell.IsWideContinuation)
                {
                    continue;
                }

                if (cursor >= runes.Length || cell.Character != runes[cursor])
                {
                    return null;
                }

                if (pictureAt.TryGetValue(cell.Character.Value, out var piece) && seen.Add(piece))
                {
                    pictures[r].Add(new RisingPicture(piece, column - (r == 0 ? gutter.Length : 0)));
                }

                cursor++;
            }
        }

        // A picture the wrap broke across two rows has no one row to stand on.
        if (pictures.SelectMany(row => row).GroupBy(p => p.Piece).Any(g => g.Count() > 1))
        {
            return null;
        }

        // Cut before each row (past the first) holding a picture taller than a row.
        var cuts = new List<int> { 0 };
        for (var r = 1; r < rows.Count; r++)
        {
            if (pictures[r].Any(p => pieces[p.Piece].Height > 1))
            {
                cuts.Add(r);
            }
        }

        var segments = new List<RisingSegment>();
        for (var c = 0; c < cuts.Count; c++)
        {
            var from = starts[cuts[c]];
            var to = c + 1 < cuts.Count ? starts[cuts[c + 1]] : runes.Length;

            // The spaces a cut wrap broke at belong to neither row; the pane would not have drawn them.
            while (c + 1 < cuts.Count && to > from && runes[to - 1].Value == ' ')
            {
                to--;
            }

            segments.Add(new RisingSegment(
                Parts(origin, pieces, from, to),
                pictures[cuts[c]].Where(p => pieces[p.Piece].Height > 1).ToArray()));
        }

        return segments;
    }

    /// <summary>The pieces, and parts of text pieces, that the probe's runes <paramref name="from"/> to <paramref name="to"/> came from.</summary>
    private static IReadOnlyList<RisingPart> Parts(List<(int Piece, int Char)> origin, IReadOnlyList<RisingPiece> pieces, int from, int to)
    {
        var parts = new List<RisingPart>();
        var i = from;
        while (i < to)
        {
            var (piece, start) = origin[i];
            var j = i;
            while (j < to && origin[j].Piece == piece)
            {
                j++;
            }

            if (piece >= 0)
            {
                var end = j < origin.Count && origin[j].Piece == piece ? origin[j].Char : pieces[piece].IsPicture ? 0 : pieces[piece].Text!.Length;
                parts.Add(new RisingPart(piece, pieces[piece].IsPicture ? 0 : start, pieces[piece].IsPicture ? 0 : end));
            }

            i = j;
        }

        return parts;
    }
}
