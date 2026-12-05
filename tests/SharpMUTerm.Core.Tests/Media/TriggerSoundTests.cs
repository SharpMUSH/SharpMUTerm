using SharpMUTerm.Core.Automation;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Import;
using SharpMUTerm.Core.Media;
using SharpMUTerm.Core.Session;
using SharpMUTerm.Core.Tests.Session;

namespace SharpMUTerm.Core.Tests.Media;

/// <summary>A trigger's sound: which paths it accepts, when the session asks for it, and what an import keeps.</summary>
public class TriggerSoundTests
{
    private static string TempSound(string extension = ".wav")
    {
        var path = Path.Combine(Path.GetTempPath(), $"sharpmuterm-sound-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, [0x52, 0x49, 0x46, 0x46]);
        return path;
    }

    [Test]
    public async Task AFullPathToASoundThatExistsIsAccepted_AndBlankMeansNone()
    {
        var file = TempSound(".OGG");
        try
        {
            await Assert.That(TriggerSound.Problem(file)).IsNull();
            await Assert.That(TriggerSound.Problem("  ")).IsNull();
            await Assert.That(TriggerSound.Resolve(file)).IsEqualTo(Path.GetFullPath(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    [Arguments("bell.wav")]
    [Arguments("bell")]
    [Arguments("glass_001.ogg")]
    [Arguments("sounds/bell.wav")]
    [Arguments("https://example.com/bell.wav")]
    [Arguments("file:///tmp/bell.wav")]
    public async Task ARelativePathOrAnAddressIsRefused(string source) =>
        await Assert.That(TriggerSound.Problem(source)).IsEqualTo("name a built-in sound, or use a full path to a sound file on this computer");

    [Test]
    [Arguments(@"\\attacker.example\share\bell.wav")]
    [Arguments("//attacker.example/share/bell.wav")]
    [Arguments(@"\\?\UNC\attacker.example\share\bell.wav")]
    [Arguments(@"\\.\UNC\attacker.example\share\bell.wav")]
    public async Task APathOnAnotherMachineIsRefusedBeforeTheFileSystemIsAsked(string source)
    {
        await Assert.That(TriggerSound.IsNetworkPath(source)).IsTrue();
        await Assert.That(TriggerSound.Resolve(source)).IsNull();
        await Assert.That(TriggerSound.Problem(source)).IsEqualTo("name a built-in sound, or use a full path to a sound file on this computer");
    }

    [Test]
    [Arguments(@"C:\Sounds\bell.wav")]
    [Arguments(@"\\?\C:\Sounds\bell.wav")]
    [Arguments("/home/corvid/bell.wav")]
    [Arguments("~/bell.wav")]
    public async Task ALocalPathIsNotANetworkPath(string source) =>
        await Assert.That(TriggerSound.IsNetworkPath(source)).IsFalse();

    [Test]
    public async Task AFileThatIsNotASoundOrIsNotThereIsRefused()
    {
        var picture = Path.Combine(Path.GetTempPath(), "bell.png");
        var missing = Path.Combine(Path.GetTempPath(), $"sharpmuterm-gone-{Guid.NewGuid():N}.mp3");

        await Assert.That(TriggerSound.Problem(picture)).StartsWith("the file needs to be a sound");
        await Assert.That(TriggerSound.Problem(missing)).IsEqualTo("there is no file there");
        await Assert.That(TriggerSound.Problem(missing, mustExist: false)).IsNull();
        await Assert.That(TriggerSound.Problem("/tmp/a\u0001.wav")).IsEqualTo("a sound's path cannot contain control characters");
    }

    [Test]
    public async Task ACopiedTriggerKeepsItsOwnSound()
    {
        var trigger = new Trigger { Pattern = "x", Actions = { Sound = "/tmp/a.wav" } };
        var copy = trigger.Clone();
        copy.Actions.Sound = "/tmp/b.wav";

        await Assert.That(trigger.Actions.Sound).IsEqualTo("/tmp/a.wav");
    }

    [Test]
    public async Task TheSessionAsksForEachMatchedFileOnce_GaggedOrNot()
    {
        var telnet = new FakeTelnetSession();
        var set = new TriggerSet
        {
            Name = "s",
            Triggers =
            {
                new Trigger { Name = "a", Pattern = "bell", Actions = { Sound = "/tmp/bell.wav", Gag = true } },
                new Trigger { Name = "b", Pattern = "rings", Actions = { Sound = "/tmp/bell.wav" } },
                new Trigger { Name = "c", Pattern = "rings", Actions = { Sound = "/tmp/gong.wav" } },
                new Trigger { Name = "d", Pattern = "quiet" },
            },
        };
        var session = new WorldSession(new WorldDefinition { Name = "W", Host = "h", Port = 1 }, null, [set], _ => telnet);
        var asked = new List<string>();
        session.SoundRequested += (_, file) => asked.Add(file);
        await session.ConnectAsync();

        telnet.EmitLine("The bell rings.");
        telnet.EmitLine("It is quiet.");

        await Assert.That(asked).IsEquivalentTo(new[] { "/tmp/bell.wav", "/tmp/gong.wav" });
    }

    [Test]
    public async Task AMushclientTriggersSoundIsKeptOnlyWhenItIsOnThisComputer()
    {
        var file = TempSound();
        try
        {
            var xml = $"""
                <muclient><triggers>
                  <trigger enabled="y" match="*bell*" sound="{file}"></trigger>
                  <trigger enabled="y" match="*gong*" sound="C:\Sounds\gong-{Guid.NewGuid():N}.wav"></trigger>
                  <trigger enabled="y" match="*drum*" sound="C:\Sounds\drum-{Guid.NewGuid():N}.wav"><send>dance</send></trigger>
                  <trigger enabled="y" match="*hush*" sound="(No sound)"><send>shh</send></trigger>
                  <trigger enabled="y" match="*blank*" sound="   "></trigger>
                </triggers></muclient>
                """;
            var (result, problem) = MushclientImport.Parse(xml, "sounds.mcl");

            await Assert.That(problem).IsNull();
            var triggers = result!.Set.Triggers;
            await Assert.That(triggers.Count).IsEqualTo(3);
            await Assert.That(triggers[0].Actions.Sound).IsEqualTo(file);
            await Assert.That(triggers[1].Actions.Sound).IsNull();
            await Assert.That(triggers[1].Actions.SendResponse).IsEqualTo("dance");
            await Assert.That(triggers[2].Actions.Sound).IsNull();
            await Assert.That(result.Skipped.Any(s => s.Name == "*gong*" && s.Reason.Contains("only plays a sound", StringComparison.Ordinal))).IsTrue();
            await Assert.That(result.Skipped.Any(s => s.Kind == "part" && s.Reason.StartsWith("its sound drum", StringComparison.Ordinal))).IsTrue();

            // A blank sound is no sound: a trigger with nothing else to do is skipped, as it always was.
            await Assert.That(triggers.Any(t => t.Pattern.Contains("blank", StringComparison.Ordinal))).IsFalse();
            await Assert.That(result.Skipped.Any(s => s.Name == "*blank*")).IsTrue();
        }
        finally
        {
            File.Delete(file);
        }
    }
}
