using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Protocols;
using SharpMUTerm.Core.Session;
using TelnetNegotiationCore.Gmcp;

namespace SharpMUTerm.Core.Tests.Session;

/// <summary>GMCP <c>mudstd.frame</c>: terminal frames shown as spawn windows.</summary>
public class GmcpFrameTests
{
    private static (WorldSession Session, FakeTelnetSession Telnet, List<FrameRequest> Requests) Create()
    {
        var telnet = new FakeTelnetSession();
        var session = new WorldSession(new WorldDefinition { Name = "T", Host = "h", Port = 1 }, sessionFactory: _ => telnet);
        var requests = new List<FrameRequest>();
        session.FrameRequested += (_, e) => requests.Add(e);
        return (session, telnet, requests);
    }

    [Test]
    public async Task AQueryIsAnsweredWithTabsOfTerminalText()
    {
        var (session, telnet, _) = Create();
        await session.ConnectAsync();

        telnet.EmitGmcp(GmcpPackages.MudstdFrameQuery, string.Empty);

        var sent = telnet.SentGmcp.Single(m => m.Package == GmcpPackages.MudstdFrameSupport);
        await Assert.That(FrameSupport.TryParse(sent.Json, out var support)).IsTrue();
        await Assert.That(support!.Types).IsEquivalentTo(new[] { FrameTypes.Tab });
        await Assert.That(support.Content).IsEquivalentTo(new[] { FrameContents.Terminal });
    }

    [Test]
    public async Task ATerminalFrameOpensUnderItsLabelAndIsWrittenTo()
    {
        var (session, telnet, requests) = Create();
        await session.ConnectAsync();

        telnet.EmitGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"top","type":"tab","content":"terminal","label":"Who"}""");
        telnet.EmitGmcp(GmcpPackages.MudstdFrameTerminal, """{"id":"top","ansi":"\u001b[32mAnn\u001b[0m\nBo\n"}""");

        await Assert.That(requests.Count).IsEqualTo(2);
        await Assert.That(requests[0].Kind).IsEqualTo(FrameRequestKind.Open);
        await Assert.That(requests[0].Window).IsEqualTo("Who");
        await Assert.That(requests[1].Kind).IsEqualTo(FrameRequestKind.Write);
        await Assert.That(requests[1].Lines.Select(l => l.Text)).IsEquivalentTo(new[] { "Ann", "Bo" });
        await Assert.That(requests[1].Clear).IsFalse();
    }

    [Test]
    public async Task AWebViewFrameIsRefusedAsClosedBySystem()
    {
        var (session, telnet, requests) = Create();
        await session.ConnectAsync();

        telnet.EmitGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"map","type":"tab","content":"webview","url":"https://x.example/"}""");

        await Assert.That(requests).IsEmpty();
        var sent = telnet.SentGmcp.Single(m => m.Package == GmcpPackages.MudstdFrameClosed);
        await Assert.That(sent.Json).Contains("\"system\"");
    }

    [Test]
    public async Task TextForAFrameNeverOpenedIsDropped()
    {
        var (session, telnet, requests) = Create();
        await session.ConnectAsync();

        telnet.EmitGmcp(GmcpPackages.MudstdFrameTerminal, """{"id":"ghost","ansi":"boo"}""");

        await Assert.That(requests).IsEmpty();
    }

    [Test]
    public async Task TwoFramesWithOneLabelGetTwoWindows()
    {
        var frames = new GmcpFrames();

        var first = frames.Read(GmcpPackages.MudstdFrameOpen, """{"id":"a","label":"Chat"}""");
        var second = frames.Read(GmcpPackages.MudstdFrameOpen, """{"id":"b","label":"Chat"}""");
        var again = frames.Read(GmcpPackages.MudstdFrameOpen, """{"id":"a","label":"Chat"}""");

        await Assert.That(first!.Window).IsEqualTo("Chat");
        await Assert.That(second!.Window).IsEqualTo("Chat (2)");
        await Assert.That(again!.Window).IsEqualTo("Chat");
    }

    [Test]
    public async Task TheSizeIsSentAsOpenedThenResizedAndOnlyWhenItChanges()
    {
        var frames = new GmcpFrames();
        frames.Read(GmcpPackages.MudstdFrameOpen, """{"id":"a"}""");

        var opened = frames.Sized("a", 80, 24);
        var same = frames.Sized("a", 80, 24);
        var resized = frames.Sized("a", 60, 24);

        await Assert.That(opened!.Resized).IsFalse();
        await Assert.That(opened.SizeChar.Width).IsEqualTo(80L);
        await Assert.That(same).IsNull();
        await Assert.That(resized!.Resized).IsTrue();
        await Assert.That(resized.SizeChar.Width).IsEqualTo(60L);
        await Assert.That(frames.Sized("nope", 80, 24)).IsNull();
    }

    [Test]
    public async Task ServerCloseRaisesCloseAndAnswersSystem()
    {
        var (session, telnet, requests) = Create();
        await session.ConnectAsync();
        telnet.EmitGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"a","label":"Who"}""");

        telnet.EmitGmcp(GmcpPackages.MudstdFrameClose, """{"id":"a"}""");

        await Assert.That(requests[^1].Kind).IsEqualTo(FrameRequestKind.Close);
        await Assert.That(requests[^1].Window).IsEqualTo("Who");
        await Assert.That(telnet.SentGmcp.Single(m => m.Package == GmcpPackages.MudstdFrameClosed).Json).Contains("\"system\"");
        await Assert.That(session.Frames.Open).IsEmpty();
    }

    [Test]
    public async Task ThePlayerClosingTheWindowSaysUserOnce()
    {
        var (session, telnet, _) = Create();
        await session.ConnectAsync();
        telnet.EmitGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"a"}""");

        session.ReportFrameClosedByUser("a");
        session.ReportFrameClosedByUser("a");

        var closed = telnet.SentGmcp.Where(m => m.Package == GmcpPackages.MudstdFrameClosed).ToList();
        await Assert.That(closed.Count).IsEqualTo(1);
        await Assert.That(closed[0].Json).Contains("\"user\"");
    }

    [Test]
    public async Task AReconnectForgetsEveryFrame()
    {
        var (session, telnet, _) = Create();
        await session.ConnectAsync();
        telnet.EmitGmcp(GmcpPackages.MudstdFrameOpen, """{"id":"a"}""");
        await session.DisconnectAsync();

        await session.ConnectAsync();

        await Assert.That(session.Frames.Open).IsEmpty();
    }
}
