namespace SharpMUTerm.Core.Media;

/// <summary>
/// The sound a trigger plays when it matches (<see cref="Automation.TriggerActions.Sound"/>): one of the client's own
/// sounds by name (<see cref="BuiltInSounds"/>), or a file on this machine, written as an absolute path or <c>~/…</c>,
/// with one of the extensions the audio device decodes (<see cref="MediaCache.Extensions"/>). Nothing on the web is fetched for it: a game's own sounds are MCMP's and MSP's.
/// <para>
/// <b>A trigger set is shared configuration</b> (an import, a package, a copy from a friend), so the rule is narrow: no
/// relative path, no URL, no control characters, a sound's own extension and a bounded length. A file that is missing when
/// the rule fires is said once in the message log and otherwise ignored.
/// </para>
/// </summary>
public static class TriggerSound
{
    /// <summary>The longest path accepted, in characters.</summary>
    public const int MaxLength = 1024;

    /// <summary>The extensions a sound file may have, with their dots.</summary>
    public static IReadOnlyList<string> Extensions { get; } = MediaCache.Extensions.Select(e => "." + e).ToArray();

    /// <summary>
    /// Why <paramref name="source"/> is refused, or null when it is accepted. Blank is accepted: it means no sound. The file
    /// is checked to exist when <paramref name="mustExist"/>, so a mistyped path is said while it is typed.
    /// </summary>
    public static string? Problem(string? source, bool mustExist = true)
    {
        var text = source?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (text.Length > MaxLength)
        {
            return $"a sound's path is at most {MaxLength} characters";
        }

        if (text.Any(char.IsControl))
        {
            return "a sound's path cannot contain control characters";
        }

        if (BuiltInSounds.Find(text) is not null)
        {
            return null;
        }

        if (IsNetworkPath(text) || Resolve(text) is not { } path)
        {
            return "name a built-in sound, or use a full path to a sound file on this computer";
        }

        if (!Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            return "the file needs to be a sound: " + string.Join(", ", Extensions);
        }

        return mustExist && !File.Exists(path) ? "there is no file there" : null;
    }

    /// <summary>
    /// The absolute path <paramref name="source"/> names (<c>~/</c> expanded), or null when it is not a full path. A built-in
    /// sound has no path (<see cref="BuiltInSounds.Find"/>).
    /// </summary>
    public static string? Resolve(string source) =>
        IsNetworkPath(source) ? null : Avatars.AvatarSource.ExpandPath(source);

    /// <summary>
    /// A URL, or a path that names another machine (<c>\\server\share</c>, <c>//server/share</c>, <c>\\?\UNC\…</c>). Refused
    /// before anything touches the file system: on Windows even asking whether such a file exists connects to that machine
    /// and offers it the player's credentials. A device path to a local drive (<c>\\?\C:\…</c>) is not one.
    /// </summary>
    public static bool IsNetworkPath(string source)
    {
        var text = source.Trim().Replace('/', '\\');
        if (source.Contains("://", StringComparison.Ordinal))
        {
            return true;
        }

        if (!text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        // \\?\C:\… and \\.\C:\… are local; anything else after two separators (a server, \\?\UNC\, a volume GUID) is not
        // a plain file on this machine's drives.
        return !(text.Length >= 6 && (text[2] is '?' or '.') && text[3] == '\\' && char.IsAsciiLetter(text[4]) && text[5] == ':');
    }

    /// <summary>The file's name without its folder or extension: what a caption or a message says.</summary>
    public static string Caption(string source) =>
        Path.GetFileNameWithoutExtension(source.Trim().Replace('\\', '/').Split('/')[^1]);
}
