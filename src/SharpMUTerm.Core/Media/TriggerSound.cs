namespace SharpMUTerm.Core.Media;

/// <summary>
/// The sound a trigger plays when it matches (<see cref="Automation.TriggerActions.Sound"/>): a file on this machine,
/// written as an absolute path or <c>~/…</c>, with one of the extensions the audio device decodes
/// (<see cref="MediaCache.Extensions"/>). Nothing on the web is fetched for it: a game's own sounds are MCMP's and MSP's.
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

        if (text.Contains("://", StringComparison.Ordinal) || Resolve(text) is not { } path)
        {
            return "use a full path to a sound file on this computer";
        }

        if (!Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            return "the file needs to be a sound: " + string.Join(", ", Extensions);
        }

        return mustExist && !File.Exists(path) ? "there is no file there" : null;
    }

    /// <summary>The absolute path <paramref name="source"/> names (<c>~/</c> expanded), or null when it is not a full path.</summary>
    public static string? Resolve(string source) =>
        source.Contains("://", StringComparison.Ordinal) ? null : Avatars.AvatarSource.ExpandPath(source);

    /// <summary>The file's name without its folder or extension: what a caption or a message says.</summary>
    public static string Caption(string source) =>
        Path.GetFileNameWithoutExtension(source.Trim().Replace('\\', '/').Split('/')[^1]);
}
