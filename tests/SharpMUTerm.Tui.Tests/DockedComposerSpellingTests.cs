using System.Security.Cryptography;
using System.Text;
using SharpConsoleUI.Drivers;
using SharpMUTerm.Client.Composer;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Layouts;
using SharpMUTerm.Core.Text;
using SharpMUTerm.Graphics;
using SharpMUTerm.Tui.Panels;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// Spelling in the pose composer (the docked COMPOSE panel): unknown words painted in the warning colour, its header
/// naming the dictionary or saying there is none, ⌥W offering one when there is none, and a dictionary installed from
/// that offer marking the panel at once.
/// </summary>
[NotInParallel]
public class DockedComposerSpellingTests
{
    private const int Width = 120;
    private const int Height = 32;

    private static readonly TerminalCapabilities Headless =
        new(GraphicsProtocol.None, supportsTrueColor: true, supportsKittyGraphics: false, supportsSixel: false);

    private static readonly Rgb Warn = new(0xff, 0x6b, 0x6b);

    private static ConsoleKeyInfo Key(ConsoleKey key, ConsoleModifiers modifiers = 0, char ch = '\0') =>
        new(ch, key, modifiers.HasFlag(ConsoleModifiers.Shift),
            modifiers.HasFlag(ConsoleModifiers.Alt), modifiers.HasFlag(ConsoleModifiers.Control));

    private static SpellChecker Dictionary() =>
        SpellChecker.FromStreams(
            new MemoryStream(Encoding.UTF8.GetBytes("3\nhello\nthe\nworld\n")),
            new MemoryStream(Encoding.UTF8.GetBytes("SET UTF-8\n")),
            "en_GB");

    private static readonly string WindowId = TerminalPanels.WindowId(PanelIds.Composer, "Quiet.Ann");

    private static async Task<SharpMUTermApp> Connected(Func<SpellChecker?>? spelling, string? dictionaries = null)
    {
        Console.SetIn(TextReader.Null);
        var config = new AppConfiguration();
        var world = new WorldDefinition { Name = "Quiet", Host = "quiet.example.org", Port = 4000 };
        world.Characters.Add(new CharacterDefinition { Name = "Ann", Logging = new LoggingSettings() });
        config.Worlds.Add(world);
        var app = new SharpMUTermApp(config, Headless, new HeadlessConsoleDriver(Width, Height), spelling: spelling, dictionaries: dictionaries);
        app.TelnetFactory = _ => new RecordingTelnetSession();
        await app.BindWorldWithoutConnecting(world).ConnectAsync();
        app.DispatchCommand("panel:composer");
        app.RenderNextFrame();
        return app;
    }

    private static Rgb? ForegroundOf(SharpMUTermApp app, string word)
    {
        var frame = app.RenderWholeFrame();
        var rows = FrameGrid.Decode(frame, Width, Height);
        var cells = FrameGrid.Cells(frame, Width, Height);
        for (var row = 0; row < rows.Count; row++)
        {
            var column = rows[row].IndexOf(word, StringComparison.Ordinal);
            if (column >= 0)
            {
                return cells[(row, column)].Foreground;
            }
        }

        throw new InvalidOperationException($"'{word}' is not on screen");
    }

    [Test]
    public async Task AnUnknownWordIsMarkedAndTheHeaderNamesTheDictionary()
    {
        var app = await Connected(Dictionary);
        app.SimulateComposerTyping("hello wrold");

        var composer = app.DockedComposerIn(WindowId)!;
        await Assert.That(composer.HeaderMarkup).Contains("en_GB");
        await Assert.That(composer.Model!.Marks).IsEquivalentTo(new[] { new SpellRange(6, 5) });
        await Assert.That(ForegroundOf(app, "wrold")).IsEqualTo(Warn);
        await Assert.That(ForegroundOf(app, "hello")).IsNotEqualTo(Warn);
    }

    [Test]
    public async Task AltWAddsTheWordAtTheCaret()
    {
        var checker = Dictionary();
        var app = await Connected(() => checker);
        app.SimulateComposerTyping("hello wrold");
        await Assert.That(ForegroundOf(app, "wrold")).IsEqualTo(Warn);

        app.SimulateKey(Key(ConsoleKey.W, ConsoleModifiers.Alt));

        await Assert.That(checker.Check("wrold")).IsTrue();
        await Assert.That(ForegroundOf(app, "wrold")).IsNotEqualTo(Warn);
    }

    [Test]
    public async Task WithNoDictionaryAltWOffersOneAndTheComposerKeepsTheKeyboard()
    {
        var app = await Connected(() => null);
        app.SimulateComposerTyping("wrold");
        var composer = app.DockedComposerIn(WindowId)!;
        await Assert.That(composer.HeaderMarkup).Contains(DockedComposer.NoDictionary);
        await Assert.That(composer.Model!.Keys.Single(k => k.Key == "⌥W").Label).IsEqualTo(ComposerModel.GetDictionary);

        app.SimulateKey(Key(ConsoleKey.W, ConsoleModifiers.Alt));
        await Assert.That(app.DictionaryOfferOpen).IsTrue();
        await Assert.That(composer.Body).IsEqualTo("wrold").Because("⌥W opened the offer; it typed nothing");

        app.SimulateHelpKey(Key(ConsoleKey.Escape, ch: '\x1b'));
        await Assert.That(app.DictionaryOfferOpen).IsFalse();
        await Assert.That(app.ComposerArmed).IsTrue();
        app.SimulateComposerTyping(" more");
        await Assert.That(composer.Body).IsEqualTo("wrold more");
    }

    [Test]
    public async Task ADictionaryInstalledFromTheOfferMarksTheOpenComposerAtOnce()
    {
        var folder = Path.Combine(Path.GetTempPath(), "smt-dict-" + Guid.NewGuid().ToString("N"));
        try
        {
            var installed = false;
            var app = await Connected(() => installed ? Dictionary() : null, folder);
            var aff = Encoding.UTF8.GetBytes("SET UTF-8\n");
            var dic = Encoding.UTF8.GetBytes("2\nhello\nworld\n");
            app.DictionaryToFetch = new DictionarySource(
                "en_TEST", "English (test)", "a test", "public domain",
                new Uri("https://example.org/en_TEST.aff"), Convert.ToHexStringLower(SHA256.HashData(aff)),
                new Uri("https://example.org/en_TEST.dic"), Convert.ToHexStringLower(SHA256.HashData(dic)),
                aff.Length + dic.Length);
            app.DictionaryFetch = (uri, _, _) =>
            {
                installed = true;
                return Task.FromResult<byte[]?>(uri.AbsolutePath.EndsWith(".aff", StringComparison.Ordinal) ? aff : dic);
            };

            app.SimulateComposerTyping("hello wrold");
            await Assert.That(ForegroundOf(app, "wrold")).IsNotEqualTo(Warn);

            app.SimulateKey(Key(ConsoleKey.W, ConsoleModifiers.Alt));
            app.SimulateHelpKey(Key(ConsoleKey.Enter, ch: '\r'));
            await (app.DictionaryTask ?? Task.CompletedTask);

            await Assert.That(app.DockedComposerIn(WindowId)!.HeaderMarkup).Contains("en_GB");
            await Assert.That(ForegroundOf(app, "wrold")).IsEqualTo(Warn);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
