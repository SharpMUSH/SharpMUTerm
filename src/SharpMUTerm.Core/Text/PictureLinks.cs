namespace SharpMUTerm.Core.Text;

/// <summary>
/// Marks the links on a line that point at a picture, so the client draws the picture under the line
/// (F7 ▸ LINKS &amp; PICTURES ▸ <c>pictures from links</c>, off by default). A link is a picture when it is
/// http(s) and its path ends in one of <see cref="Extensions"/>; the query and fragment are not looked at.
/// <para>
/// Off by default because a link can be anybody's: an MXP <c>&lt;IMAGE&gt;</c> is a secure tag only the
/// server writes, but a URL is plain text any player can put in a say. Fetching it tells that host the reader's
/// address. The player opts in for that.
/// </para>
/// <para>
/// The link stays as it was, text, colour and click; the picture is extra (<see cref="InlineImageRequest.FromLink"/>).
/// A span that already carries a picture, or sends a command, is left alone.
/// </para>
/// </summary>
public static class PictureLinks
{
    /// <summary>The path endings read as a picture: what the decoder reads (WebP through its own module).</summary>
    public static readonly IReadOnlyList<string> Extensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"];

    /// <summary>
    /// Returns <paramref name="line"/> with a picture request on every hyperlink to a picture, each held to
    /// <paramref name="maxRows"/> rows; the same instance when there is none or <paramref name="maxRows"/> is 0.
    /// </summary>
    public static StyledLine Apply(StyledLine line, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (maxRows <= 0)
        {
            return line;
        }

        StyledSpan[]? spans = null;
        for (var i = 0; i < line.Spans.Count; i++)
        {
            var span = line.Spans[i];
            if (span.Interaction is not { Kind: InteractionKind.Hyperlink, Image: null } interaction
                || PictureName(interaction.Target) is not { } name)
            {
                continue;
            }

            // A link a colour change split into several spans is one picture, carried by its first span.
            if (i > 0 && line.Spans[i - 1].Interaction == interaction)
            {
                continue;
            }

            spans ??= [.. line.Spans];
            spans[i] = new StyledSpan(span.Text, span.Style, interaction with
            {
                Image = new InlineImageRequest(interaction.Target, name) { FromLink = true, MaxRows = maxRows },
            });
        }

        return spans is null ? line : new StyledLine(spans, line.RuleColor, line.IsPrompt);
    }

    /// <summary>The file name of a URL that names a picture, or null when it does not.</summary>
    public static string? PictureName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        var path = uri.AbsolutePath;
        var name = path[(path.LastIndexOf('/') + 1)..];
        foreach (var extension in Extensions)
        {
            if (name.Length > extension.Length && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(name);
            }
        }

        return null;
    }
}
