using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SharpMUTerm.Core.Text;

namespace SharpMUTerm.Core.Automation;

/// <summary>The typed actions a matched <see cref="Trigger"/> performs.</summary>
public sealed class TriggerActions
{
    /// <summary>Suppress the line from output entirely. Settable so the F2 screen can flip it live.</summary>
    public bool Gag { get; set; }

    /// <summary>
    /// Recolour the matched region's foreground. Settable so the F2 screen's colour picker can change
    /// it live; nothing is derived from it, so there is no cache to drop the way
    /// <see cref="Trigger.Pattern"/> has.
    /// </summary>
    public TerminalColor? HighlightForeground { get; set; }

    /// <summary>Recolour the matched region's background. Settable for the same reason as its foreground.</summary>
    public TerminalColor? HighlightBackground { get; set; }

    /// <summary>
    /// Add these attributes to the matched region (e.g. bold). Settable so the F2 screen's attribute
    /// field can change it live; <see cref="TriggerEngine"/> reads it per match and derives nothing
    /// from it, so there is no cache to drop and a change applies to the next line.
    /// </summary>
    public TextAttributes AddAttributes { get; set; } = TextAttributes.None;

    /// <summary>
    /// Replace the whole line's text with this template (supports <c>$1</c>..<c>$9</c> and
    /// <c>${name}</c> capture references). Rewritten text starts from the default style — a rewrite is
    /// how a server's own colour is dropped as well as how its wording is changed — and then wears
    /// whatever <see cref="HighlightForeground"/>, <see cref="HighlightBackground"/> and
    /// <see cref="AddAttributes"/> this same rule asks for, across the whole of it. Null — which
    /// is what the F2 screen writes for a blank field — means the rule rewrites nothing; settable for
    /// the same reason <see cref="SpawnTarget"/> is, and with the same absence of any cached state.
    /// </summary>
    public string? Rewrite { get; set; }

    /// <summary>
    /// Send this command back to the server (capture references supported). Null or empty means the
    /// rule answers nothing. Settable so the F2 screen can edit it live; nothing is derived from it.
    /// </summary>
    public string? SendResponse { get; set; }

    /// <summary>
    /// Where this rule delivers the line, or null when it delivers it nowhere of its own — see
    /// <see cref="MainWindow"/> for the three states this field has.
    /// <para>
    /// Settable so the F2 screen's route-to list can re-point a rule live: the engine reads it per match
    /// and <see cref="TriggerEngine"/> keeps no routing table of its own, so a change applies to the
    /// next line. Capture groups are expanded (<c>Channel $1</c>), which is what lets one rule feed a
    /// pane per channel.
    /// </para>
    /// </summary>
    public string? SpawnTarget { get; set; }

    /// <summary>
    /// The reserved target naming <b>the session's own main window</b> — the window the line was going
    /// to anyway.
    /// <para>
    /// <b>It is a destination, and null is the absence of one.</b> Those are different things and the
    /// distinction is the whole of a reported defect. A null target means the rule adds nothing and the
    /// line goes wherever the other matched rules send it — which is what a highlight rule wants, and
    /// what "highlight it and leave it where it was" asks for. This target means the rule <em>delivers
    /// there</em>, which matters because <see cref="Gag"/> suppresses only the default delivery: a
    /// gagging rule routed here keeps the line in the main window, where before it deleted it, since
    /// <c>main</c> was a label on the absence of a route rather than a route.
    /// </para>
    /// <para>
    /// <b>Reserved, and safely so.</b> No window is titled <c>main</c> — a character's session window is
    /// titled after the character, and <c>main</c> is only the rail's label for it — so this collides
    /// with nothing. A configuration that already said <c>main</c> conjured a capture pane by that name;
    /// it now reaches the window whoever wrote it meant.
    /// </para>
    /// </summary>
    public const string MainWindow = "main";

    /// <summary>
    /// Invoke this named script callback (resolved by the scripting layer). Null or empty means the
    /// rule calls nothing. Settable so the F2 screen can point a rule at a callback live; the engine
    /// resolves the name per match, so nothing is cached from it.
    /// </summary>
    public string? ScriptCallback { get; set; }

    /// <summary>
    /// Ask for the player's attention when this rule matches while they are in another window: a desktop
    /// notification and a taskbar flash in the window, a notification or a bell in a terminal. Rate-limited and
    /// switched off by F7 ▸ <c>alert when away</c>; matched lines that are gagged still alert, since the rule asked.
    /// </summary>
    public bool Alert { get; set; }

    /// <summary>
    /// A sound file to play when this rule matches (<see cref="Media.TriggerSound"/>: a full path on this machine), or
    /// null for none. Played whether or not the line is gagged, at F7's sound level, and silenced by ⌃P ▸ Mute. Settable so
    /// the F2 screen can change it live; the engine reads it per match.
    /// </summary>
    public string? Sound { get; set; }

    /// <summary>
    /// A copy of these actions. Every field is a value or an immutable string, so a member-wise copy
    /// really is a deep one — but it has to be written out rather than shared, because
    /// <see cref="Trigger.Actions"/> is <c>init</c>-only and two triggers holding the same instance
    /// would silently share a gag flag and a route.
    /// </summary>
    public TriggerActions Clone() => new()
    {
        Gag = Gag,
        HighlightForeground = HighlightForeground,
        HighlightBackground = HighlightBackground,
        AddAttributes = AddAttributes,
        Rewrite = Rewrite,
        SendResponse = SendResponse,
        SpawnTarget = SpawnTarget,
        ScriptCallback = ScriptCallback,
        Alert = Alert,
        Sound = Sound,
    };
}

/// <summary>
/// A regex-driven trigger. Matching is done against the plain text of an output line;
/// actions may gag, highlight, rewrite, respond, spawn-route, or invoke a script.
/// </summary>
public sealed class Trigger
{
    private Regex? _compiled;
    private bool _caseSensitive;
    private string _pattern = string.Empty;
    private TriggerMatchType _matchType;

    /// <summary>
    /// What the rule is called, for the lists that show it. Settable so the F2 screen can rename a rule
    /// live; unlike <see cref="Pattern"/> and <see cref="CaseSensitive"/> nothing is derived from it —
    /// the engines match on the pattern and never look a rule up by name — so there is no cache to drop.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The .NET regular expression matched against a line's plain text. Settable so the F2 settings
    /// screen can edit it live; writing it drops the cached <see cref="Regex"/> so the next match
    /// recompiles against the new pattern rather than silently going on matching the old one.
    /// </summary>
    public required string Pattern
    {
        get => _pattern;
        set
        {
            if (string.Equals(_pattern, value, StringComparison.Ordinal))
            {
                return;
            }

            _pattern = value;
            _compiled = null;
        }
    }

    /// <summary>
    /// How <see cref="Pattern"/> is read — a regex (the default, and what every rule written before this
    /// existed means), or one of the plain-language kinds F2 offers first. Settable so the editor can change
    /// it live; writing it drops the cached <see cref="Regex"/> for the reason <see cref="Pattern"/> does.
    /// </summary>
    public TriggerMatchType MatchType
    {
        get => _matchType;
        set
        {
            if (_matchType == value)
            {
                return;
            }

            _matchType = value;
            _compiled = null;
        }
    }

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Match case exactly. Settable so the F2 settings screen can flip it live — the asymmetry with
    /// <see cref="Alias.CaseSensitive"/>, which F3 has always offered, was arbitrary. Writing it drops
    /// the cached <see cref="Regex"/>, because the casing is baked into that regex's options: without
    /// the drop the rule would go on matching with the old options, invisibly, until a line arrived.
    /// </summary>
    public bool CaseSensitive
    {
        get => _caseSensitive;
        set
        {
            if (_caseSensitive == value)
            {
                return;
            }

            _caseSensitive = value;
            _compiled = null;
        }
    }

    /// <summary>
    /// When true, later triggers are not evaluated once this one matches. Settable so the F2 screen
    /// can flip it live; the engine reads it per match, so a change applies to the next line.
    /// </summary>
    public bool StopProcessing { get; set; }

    public TriggerActions Actions { get; init; } = new();

    /// <summary>The compiled regex (built once, lazily), with a match timeout guarding against ReDoS.</summary>
    [JsonIgnore]
    public Regex Regex => _compiled ??= new Regex(
        TriggerPatterns.ToRegex(MatchType, Pattern),
        RegexOptions.Compiled | (CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase),
        AutomationDefaults.RegexMatchTimeout);

    /// <summary>
    /// A deep copy of this rule — the F2 screen's <c>duplicate</c> button is the caller. The
    /// <see cref="Actions"/> are copied rather than shared: an aliased copy would look right and then
    /// follow every later edit of its original's gag, route and highlight around. The compiled
    /// <see cref="Regex"/> is deliberately not carried over; the copy builds its own on first use, so a
    /// later pattern or casing edit on either rule cannot be seen by the other.
    /// </summary>
    public Trigger Clone() => new()
    {
        Name = Name,
        Pattern = Pattern,
        MatchType = MatchType,
        Enabled = Enabled,
        CaseSensitive = CaseSensitive,
        StopProcessing = StopProcessing,
        Actions = Actions.Clone(),
    };
}
