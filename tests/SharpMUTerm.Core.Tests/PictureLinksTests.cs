using SharpMUTerm.Core.Text;

namespace SharpMUTerm.Core.Tests;

public class PictureLinksTests
{
    private static StyledLine Linked(string text) => UrlDetector.ApplyToLine(new StyledLine(new[] { new StyledSpan(text, TextStyle.Default) }));

    [Test]
    [Arguments("https://cdn.example/a/cat.png", "cat.png")]
    [Arguments("http://cdn.example/CAT.JPEG?size=large#top", "CAT.JPEG")]
    [Arguments("https://cdn.example/my%20dog.webp", "my dog.webp")]
    [Arguments("https://cdn.example/x.gif", "x.gif")]
    public async Task APathEndingInAPictureIsAPicture(string url, string name)
    {
        await Assert.That(PictureLinks.PictureName(url)).IsEqualTo(name);
    }

    [Test]
    [Arguments("https://cdn.example/cat.html")]
    [Arguments("https://cdn.example/view?file=cat.png")]
    [Arguments("https://cdn.example/.png")]
    [Arguments("https://user:pw@cdn.example/cat.png")]
    [Arguments("file:///tmp/cat.png")]
    [Arguments("ftp://cdn.example/cat.png")]
    public async Task AnythingElseIsNot(string url)
    {
        await Assert.That(PictureLinks.PictureName(url)).IsNull();
    }

    [Test]
    public async Task ALinkGainsAPictureAndKeepsItsTextAndTarget()
    {
        var line = PictureLinks.Apply(Linked("see https://cdn.example/cat.png now"), 10);

        var link = line.Spans.Single(s => s.Interaction is not null);
        await Assert.That(line.Text).IsEqualTo("see https://cdn.example/cat.png now");
        await Assert.That(link.Text).IsEqualTo("https://cdn.example/cat.png");
        await Assert.That(link.Interaction!.Kind).IsEqualTo(InteractionKind.Hyperlink);
        await Assert.That(link.Interaction.Target).IsEqualTo("https://cdn.example/cat.png");
        await Assert.That(link.Interaction.Image!.FromLink).IsTrue();
        await Assert.That(link.Interaction.Image.MaxRows).IsEqualTo(10);
        await Assert.That(link.Interaction.Image.Name).IsEqualTo("cat.png");
    }

    [Test]
    public async Task ZeroRowsChangesNothing()
    {
        var before = Linked("see https://cdn.example/cat.png");

        await Assert.That(PictureLinks.Apply(before, 0)).IsSameReferenceAs(before);
    }

    [Test]
    public async Task ACommandOrAServersPictureIsLeftAlone()
    {
        var picture = SpanInteraction.Link("https://cdn.example/cat.png") with
        {
            Image = new InlineImageRequest("https://cdn.example/cat.png", "cat.png"),
        };
        var line = new StyledLine(new[]
        {
            new StyledSpan("look", TextStyle.Default, SpanInteraction.Command("https://cdn.example/cat.png")),
            new StyledSpan("[image: cat.png]", TextStyle.Default, picture),
        });

        await Assert.That(PictureLinks.Apply(line, 10)).IsSameReferenceAs(line);
    }

    [Test]
    public async Task ALinkSplitByAColourIsOnePicture()
    {
        var url = "https://cdn.example/cat.png";
        var line = new StyledLine(new[]
        {
            new StyledSpan(url[..10], TextStyle.Default, SpanInteraction.Link(url)),
            new StyledSpan(url[10..], TextStyle.Default.WithForeground(TerminalColor.FromIndex(1)), SpanInteraction.Link(url)),
        });

        var marked = PictureLinks.Apply(line, 10);

        await Assert.That(marked.Spans.Count(s => s.Interaction?.Image is not null)).IsEqualTo(1);
    }
}
