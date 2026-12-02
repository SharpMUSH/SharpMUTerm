namespace SharpMUTerm.Core.Media;

/// <summary>
/// The sounds that come with the client, which a trigger names instead of a path (<c>confirmation_001</c>): Kenney's
/// Interface Sounds, CC0, embedded in this assembly (<c>Media/Sounds/README.md</c>). They are read from memory, so every
/// host and package has them and nothing is written to disk to play one.
/// <para>
/// <b>A name is looked up, never turned into a path.</b> Only a name this assembly carries is a built-in sound, matched
/// whole and ignoring case, so a trigger set from somewhere else cannot reach anything else through one.
/// </para>
/// </summary>
public static class BuiltInSounds
{
    private const string Prefix = "sound/";

    /// <summary>The extension every built-in sound has: what the device is told it is decoding.</summary>
    public const string Extension = ".ogg";

    /// <summary>Who made them, for a credit line.</summary>
    public const string Credit = "Interface Sounds by Kenney (kenney.nl), CC0";

    private static readonly Lazy<IReadOnlyList<string>> All = new(() => typeof(BuiltInSounds).Assembly
        .GetManifestResourceNames()
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(n => n[Prefix.Length..])
        .Order(StringComparer.Ordinal)
        .ToArray());

    /// <summary>Every built-in sound's name, in order.</summary>
    public static IReadOnlyList<string> Names => All.Value;

    /// <summary>The built-in sound <paramref name="source"/> names, as the list spells it, or null when it names none.</summary>
    public static string? Find(string? source)
    {
        var text = source?.Trim();
        return string.IsNullOrEmpty(text)
            ? null
            : Names.FirstOrDefault(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The bytes of the built-in sound <paramref name="name"/> names (see <see cref="Find"/>), or null.</summary>
    public static Stream? Open(string name) =>
        Find(name) is { } found ? typeof(BuiltInSounds).Assembly.GetManifestResourceStream(Prefix + found) : null;
}
