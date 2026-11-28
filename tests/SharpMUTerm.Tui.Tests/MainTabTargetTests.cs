using SharpConsoleUI.Drivers;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Workspaces;
using SharpMUTerm.Graphics;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// F8 ▸ <c>main tab picks the target</c>. Off, ⏎ goes to whoever owns the window in front, so bringing Ann's Public
/// capture forward while playing Bob sends the next line as Ann. On, only a main window moves the command line: the
/// capture is shown and Bob keeps the keyboard.
/// </summary>
[NotInParallel]
public class MainTabTargetTests
{
    private const string Ann = "Convergence.Ann";
    private const string Bob = "Convergence.Bob";

    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    private static readonly string AnnPublic = Workspace.SpawnWindowId(Ann, "Public");

    [Test]
    public async Task OffACaptureInFrontSendsAsItsOwner()
    {
        var (app, ann, bob) = await Scene(on: false);

        app.SimulateWindowChange(AnnPublic);
        await Assert.That(app.ActiveWindowId()).IsEqualTo(AnnPublic);
        Send(app, "look");

        await Assert.That(ann.Lines).IsEquivalentTo(new[] { "look" });
        await Assert.That(bob.Lines).IsEmpty();
        await Assert.That(app.ActiveSessionKey).IsEqualTo(Ann);
    }

    [Test]
    public async Task OnACaptureInFrontLeavesTheCommandLineWithTheMainTabsCharacter()
    {
        var (app, ann, bob) = await Scene(on: true);

        app.SimulateWindowChange(AnnPublic);
        await Assert.That(app.ActiveWindowId()).IsEqualTo(AnnPublic);
        await Assert.That(app.ActiveWindowId()).IsEqualTo(AnnPublic).Because("the capture is still brought forward");
        await Assert.That(app.SendTargetKey).IsEqualTo(Bob);
        await Assert.That(app.ActiveSessionKey).IsEqualTo(Bob);
        await Assert.That(app.PrimaryPromptMarkup).Contains("Bob");

        Send(app, "look");

        await Assert.That(bob.Lines).IsEquivalentTo(new[] { "look" });
        await Assert.That(ann.Lines).IsEmpty();
    }

    [Test]
    public async Task OnAnotherMainTabStillMovesIt()
    {
        var (app, ann, bob) = await Scene(on: true);

        app.SimulateWindowChange(AnnPublic);
        app.DispatchCommand(CommandIds.Character(Ann)); // Ann's main window comes forward
        await Assert.That(app.MainTabOwner).IsEqualTo(Ann);

        app.SimulateWindowChange(AnnPublic);
        Send(app, "look");

        await Assert.That(ann.Lines).IsEquivalentTo(new[] { "look" });
        await Assert.That(bob.Lines).IsEmpty();
    }

    [Test]
    public async Task TurningItOnAppliesToTheTabAlreadyInFront()
    {
        var (app, ann, bob) = await Scene(on: false);

        app.SimulateWindowChange(AnnPublic);
        await Assert.That(app.SendTargetKey).IsEqualTo(Ann);

        app.Configuration.Input.MainTabTarget = true;
        await Assert.That(app.SendTargetKey).IsEqualTo(Bob).Because("the main tab last in front was recorded while it was off");
        Send(app, "look");

        await Assert.That(bob.Lines).IsEquivalentTo(new[] { "look" });
        await Assert.That(ann.Lines).IsEmpty();
    }

    [Test]
    public async Task OnAPromptLinkInACaptureBringsItsCharactersMainTabForward()
    {
        var (app, ann, bob) = await Scene(on: true);

        app.OnLinkClicked(AnnPublic, LinkPayload.PromptScheme + "page Bob=hi");
        await Assert.That(app.ArmedInputText).IsEqualTo("page Bob=hi");
        await Assert.That(app.SendTargetKey).IsEqualTo(Ann).Because("the text came from Ann's game, so ⏎ must send it as Ann");

        app.SimulateKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        await Assert.That(ann.Lines).IsEquivalentTo(new[] { "page Bob=hi" });
        await Assert.That(bob.Lines).IsEmpty();
    }

    [Test]
    public async Task TheSettingIsDeclaredOnF8AndOffByDefault()
    {
        await Assert.That(new AppConfiguration().Input.MainTabTarget).IsFalse();
        await Assert.That(SharpMUTerm.Client.Settings.BuiltInSettings.Input.Fields.Any(f => f.Id == "main-tab-target")).IsTrue();
    }

    private static async Task<(SharpMUTermApp App, RecordingTelnetSession Ann, RecordingTelnetSession Bob)> Scene(bool on)
    {
        Console.SetIn(TextReader.Null);
        var config = SpawnWindowPerSessionTests.Configuration();
        config.Input.MainTabTarget = on;
        var app = new SharpMUTermApp(config, Headless, new HeadlessConsoleDriver(160, 40));
        var ann = new RecordingTelnetSession();
        var bob = new RecordingTelnetSession();
        await Open(app, Ann, ann);
        await Open(app, Bob, bob);
        app.RenderNextFrame();

        ann.Receive("<Public> Ann hears, \"hello\"\n");
        app.RenderNextFrame();
        app.DispatchCommand(CommandIds.Character(Bob)); // playing Bob, Ann's capture behind a tab
        app.RenderNextFrame();
        return (app, ann, bob);
    }

    private static async Task Open(SharpMUTermApp app, string key, RecordingTelnetSession telnet)
    {
        app.TelnetFactory = _ => telnet;
        if (!app.DispatchCommand(CommandIds.Character(key)))
        {
            throw new InvalidOperationException($"the app would not switch to {key}");
        }

        await app.FindSession(key)!.ConnectAsync();
    }

    private static void Send(SharpMUTermApp app, string line)
    {
        app.SimulateKey(new ConsoleKeyInfo('\0', ConsoleKey.E, false, false, true));
        app.SimulateKey(new ConsoleKeyInfo('\0', ConsoleKey.U, false, false, true));
        foreach (var c in line)
        {
            app.SimulateKey(new ConsoleKeyInfo(c, ConsoleKey.NoName, false, false, false));
        }

        app.SimulateKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
    }
}
