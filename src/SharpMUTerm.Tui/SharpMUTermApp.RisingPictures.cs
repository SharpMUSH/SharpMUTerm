using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Text;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui;

/// <summary>
/// Pictures in the middle of a line, drawn in it the way a browser draws an inline image (<see cref="RisingPictureLayout"/>):
/// a custom emoji relayed from Discord in a say stays between the quotes instead of dropping under the line.
/// </summary>
internal sealed partial class SharpMUTermApp
{
    /// <summary>
    /// Whether a line's pictures sit in it: the reader asked for it (F7 ▸ <c>pictures in a line</c> above 0) and the line
    /// has text besides their labels. A line of nothing but pictures keeps them as its own rows.
    /// </summary>
    private bool PicturesRiseIn(StyledLine line, List<int> labels) =>
        _config.Text.InlinePictureRows > 0
        && labels.All(index => line.Spans[index].Interaction?.Image?.FromLink != true)
        && line.Spans.Where((_, i) => !labels.Contains(i)).Any(span => !string.IsNullOrWhiteSpace(span.Text));

    /// <summary>
    /// Fetches a line's pictures at the reader's size — the world's size hints are dropped, because a picture with no
    /// cells laid out for it is the client's to size — and lays the line out once they have all come or failed.
    /// </summary>
    private void LoadRisingPictures(
        string windowId,
        long anchor,
        StyledLine line,
        List<int> labels,
        InlineImagePresentation presentation,
        Func<IGraphicsProtocol?> kitty)
    {
        var arrived = new IReadOnlyList<string>?[labels.Count];
        var rows = Math.Clamp(_config.Text.InlinePictureRows, 1, Core.Configuration.TextSettings.MaxInlinePictureRows);
        _inlineImages.Load(
            labels.Select(index => line.Spans[index].Interaction!.Image! with { Width = null, Height = null }).ToArray(),
            presentation,
            InlineImageColumns(windowId),
            kitty,
            (index, drawn) => arrived[index] = drawn,
            rows,
            _pointer?.ImageCellSize,
            done: () => LayOutRisingLine(windowId, anchor, line, labels, arrived));
    }

    /// <summary>
    /// Puts a line's arrived pictures in place of their labels and the rows they stand above the line on, cutting the
    /// line where the pane wraps it before a row that has a tall picture. When the line cannot be laid out that way,
    /// its pictures go under it as any other picture does.
    /// </summary>
    private void LayOutRisingLine(string windowId, long anchor, StyledLine line, List<int> labels, IReadOnlyList<string>?[] arrived)
    {
        if (!arrived.Any(rows => rows is { Count: > 0 }) || !_lines.TryGetValue(windowId, out var buffer))
        {
            return;
        }

        var at = buffer.FindIndex(l => l.ImageAnchor == anchor);
        if (at < 0)
        {
            return;
        }

        // The line's runs: each span, with a picture that arrived standing in for its label.
        var pieces = new List<RisingPiece>();
        var spans = new List<StyledSpan?>();
        var pictureRows = new List<IReadOnlyList<string>?>();
        for (var i = 0; i < line.Spans.Count; i++)
        {
            var label = labels.IndexOf(i);
            if (label >= 0 && arrived[label] is { Count: > 0 } rows)
            {
                var linked = Linked(rows, line.Spans[i].Interaction);
                pieces.Add(RisingPiece.Picture(PictureSlots.Cells(linked[0]), linked.Count));
                spans.Add(null);
                pictureRows.Add(linked);
            }
            else
            {
                pieces.Add(new RisingPiece(line.Spans[i].Text));
                spans.Add(line.Spans[i]);
                pictureRows.Add(null);
            }
        }

        var stamp = ShowTimestamps ? buffer[at].Stamp : null;
        var gutter = string.IsNullOrEmpty(stamp) ? "" : stamp + " ";
        var lead = line.RuleColor is null ? "" : "▌ ";
        if (RisingPictureLayout.Lay(pieces, lead, gutter, PaneTextColumns(windowId)) is not { } segments)
        {
            PicturesUnderTheLine(windowId, anchor, line, labels, arrived);
            return;
        }

        var laid = new List<PaneLine>();
        var blankStamp = buffer[at].Stamp is { Length: > 0 } s ? new string(' ', s.Length) : null;
        for (var k = 0; k < segments.Count; k++)
        {
            var segment = segments[k];
            foreach (var row in RowsAbove(segment, pieces, pictureRows))
            {
                laid.Add(new PaneLine(row, Stamp: k == 0 ? blankStamp : null, ImageAnchor: -anchor));
            }

            var markup = SegmentMarkup(segment, spans, pictureRows, k == 0 ? line.RuleColor : null);
            laid.Add(k == 0
                ? buffer[at] with { Markup = markup, Source = null }
                : new PaneLine(markup, ImageAnchor: -anchor));
        }

        var first = laid.FindIndex(l => l.ImageAnchor == anchor);
        buffer[at] = laid[first];
        buffer.InsertRange(at, laid.Take(first));

        // A boundary at the line (a freeze point, the first line missed) stays before the rows standing above it.
        MoveIndices(windowId, at + 1, first);
        var after = laid.Skip(first + 1).ToList();
        buffer.InsertRange(at + first + 1, after);
        MoveIndices(windowId, at + first + 1, after.Count);
        RepaintPane(windowId);
    }

    /// <summary>
    /// The rows standing above a segment, top first: each rising picture's rows but its last, bottom-aligned on the
    /// segment's first row, at the column its last row has there.
    /// </summary>
    private static List<string> RowsAbove(RisingSegment segment, IReadOnlyList<RisingPiece> pieces, IReadOnlyList<IReadOnlyList<string>?> pictureRows)
    {
        var above = segment.RowsAbove(pieces);
        var rows = new List<string>(above);
        for (var j = 0; j < above; j++)
        {
            var sb = new System.Text.StringBuilder();
            var cursor = 0;
            foreach (var picture in segment.Rising.OrderBy(p => p.Column))
            {
                var piece = pieces[picture.Piece];
                var index = piece.Height - 1 - (above - j);
                if (index < 0)
                {
                    continue;
                }

                sb.Append(' ', Math.Max(0, picture.Column - cursor)).Append(pictureRows[picture.Piece]![index]);
                cursor = picture.Column + piece.Width;
            }

            rows.Add(sb.ToString());
        }

        return rows;
    }

    /// <summary>A segment's markup: its text formatted as the line's would be, and each picture's last row where its label was.</summary>
    private string SegmentMarkup(
        RisingSegment segment,
        IReadOnlyList<StyledSpan?> spans,
        IReadOnlyList<IReadOnlyList<string>?> pictureRows,
        TerminalColor? rule)
    {
        var sb = new System.Text.StringBuilder();
        var run = new List<StyledSpan>();
        void Flush()
        {
            if (run.Count > 0 || rule is not null)
            {
                sb.Append(_formatter.ToMarkup(new StyledLine(run, rule)));
                rule = null;
            }

            run.Clear();
        }

        foreach (var part in segment.Parts)
        {
            if (spans[part.Piece] is { } span)
            {
                run.Add(new StyledSpan(span.Text[part.From..part.To], span.Style, span.Interaction));
            }
            else
            {
                Flush();
                sb.Append(pictureRows[part.Piece]![^1]);
            }
        }

        Flush();
        return sb.ToString();
    }

    /// <summary>A line whose pictures could not be laid out in it: each goes under the line, as a picture on its own line does.</summary>
    private void PicturesUnderTheLine(string windowId, long anchor, StyledLine line, List<int> labels, IReadOnlyList<string>?[] arrived)
    {
        var shown = new InlinePictureLine(line, labels, null);
        for (var i = 0; i < arrived.Length; i++)
        {
            if (arrived[i] is { Count: > 0 } rows)
            {
                PlaceInlinePicture(windowId, anchor, shown, i, rows);
            }
        }
    }
}
