using SharpMUTerm.Core.Media;

namespace SharpMUTerm.Core.Tests.Media;

/// <summary>Kenney's Interface Sounds, carried in the assembly and named by a trigger.</summary>
public class BuiltInSoundsTests
{
    [Test]
    public async Task AllHundredSoundsAreCarriedInOrder()
    {
        await Assert.That(BuiltInSounds.Names.Count).IsEqualTo(100);
        await Assert.That(BuiltInSounds.Names[0]).IsEqualTo("back_001");
        await Assert.That(BuiltInSounds.Names).Contains("confirmation_001");
        await Assert.That(BuiltInSounds.Names).IsOrderedBy(n => n, StringComparer.Ordinal);
    }

    [Test]
    public async Task EverySoundIsAnOggStream()
    {
        foreach (var name in BuiltInSounds.Names)
        {
            await using var sound = BuiltInSounds.Open(name);
            await Assert.That(sound).IsNotNull();
            var head = new byte[4];
            sound!.ReadExactly(head);
            await Assert.That(System.Text.Encoding.ASCII.GetString(head)).IsEqualTo("OggS");
        }
    }

    [Test]
    [Arguments("confirmation_001", "confirmation_001")]
    [Arguments(" Confirmation_001 ", "confirmation_001")]
    [Arguments("GLASS_003", "glass_003")]
    public async Task ANameIsFoundWholeIgnoringCase(string source, string name) =>
        await Assert.That(BuiltInSounds.Find(source)).IsEqualTo(name);

    [Test]
    [Arguments("")]
    [Arguments("confirmation")]
    [Arguments("confirmation_001.ogg")]
    [Arguments("sound/confirmation_001")]
    [Arguments("../confirmation_001")]
    [Arguments("/home/corvid/confirmation_001")]
    public async Task AnythingElseNamesNoBuiltInSound(string source)
    {
        await Assert.That(BuiltInSounds.Find(source)).IsNull();
        await Assert.That(BuiltInSounds.Open(source)).IsNull();
    }

    [Test]
    public async Task ATriggerMayNameOneAndItHasNoPath()
    {
        await Assert.That(TriggerSound.Problem("Error_003")).IsNull();
        await Assert.That(TriggerSound.Resolve("error_003")).IsNull();
        await Assert.That(TriggerSound.Caption("error_003")).IsEqualTo("error_003");
    }
}
