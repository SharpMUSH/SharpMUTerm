using SharpMUTerm.Core.Automation;
using SharpMUTerm.Core.Commands;

namespace SharpMUTerm.Tui;

/// <summary>What will happen to a keystroke bound to a given descriptor.</summary>
internal enum MacroKeyDelivery
{
    /// <summary>The chord reaches the app's key handler and its macro runs.</summary>
    Fires,

    /// <summary>The terminal or the framework's input parser never produces this chord at all.</summary>
    NeverArrives,

    /// <summary>It arrives, but something else has already claimed it — the app, or the prompt.</summary>
    Taken,
}

/// <summary>
/// What a key descriptor is worth: whether a macro on it can ever run, and — when it cannot — the
/// reason, in the words the F4 screen prints beside the binding.
/// </summary>
/// <param name="Delivery">Which of the three answers this is.</param>
/// <param name="Reason">Why it will not fire, or empty when it will.</param>
internal readonly record struct MacroKeyVerdict(MacroKeyDelivery Delivery, string Reason = "")
{
    /// <summary>Whether pressing this chord actually runs the macro bound to it.</summary>
    internal bool Fires => Delivery == MacroKeyDelivery.Fires;
}

/// <summary>
/// One chord the application claims globally, and what it does with it — the two things F4 needs in
/// order to say <c>Ctrl+Q quits</c> beside a binding that will never run.
/// </summary>
/// <param name="Modifiers">The modifiers the shortcut is registered with (matched exactly).</param>
/// <param name="Key">The key it is registered on.</param>
/// <param name="Does">What it does, as a sentence fragment following the chord's own name.</param>
internal readonly record struct AppShortcut(ConsoleModifiers Modifiers, ConsoleKey Key, string Does);

/// <summary>
/// The bridge between a <see cref="Macro"/>'s descriptor and the keyboard this host actually has.
/// <para>
/// It exists because the two are not the same set, and pretending otherwise is how F4 came to list
/// nine bindings of which none could ever run. Three things narrow what a binding can be. SharpConsoleUI's
/// input parser only decodes some sequences: it produces <c>F1</c>–<c>F12</c> with modifiers (from
/// <c>ESC [ 1;5 P</c> and <c>ESC [ 15;5 ~</c>), Ctrl+letter from the raw control byte, Alt+anything from
/// the ESC prefix, and modified navigation keys — and it produces <see cref="ConsoleKey.NumPad0"/>
/// <em>never</em>, because it sends no DECKPAM and decodes no application-keypad SS3, so a numpad digit
/// arrives as a plain digit or is dropped. Then the app itself takes chords globally
/// (<see cref="AppShortcuts"/>), and a global shortcut runs before any window sees the key. Then the
/// prompt has the rest: an unmodified letter is typing, and a macro that swallowed it would be worse
/// than one that never ran.
/// </para>
/// <para>
/// <see cref="Descriptor"/> — what the dispatcher binds a keystroke to — is defined as
/// <see cref="Capture"/> filtered by <see cref="Verdict"/>, deliberately, so the screen's claim and the
/// dispatcher's behaviour cannot drift: F4 marks exactly the rows the app would refuse to act on.
/// </para>
/// </summary>
internal static class MacroKeys
{
    /// <summary>
    /// Every chord <see cref="SharpMUTermApp"/> registers as a global shortcut. It registers <em>from</em>
    /// this list rather than alongside it, so a key the app takes is a key the keypad screen knows is
    /// taken — there is one list, not two that agree until someone edits one.
    /// </summary>
    internal static IReadOnlyList<AppShortcut> AppShortcuts { get; } = BuildAppShortcuts();

    /// <summary>
    /// The window number a claimed <see cref="ConsoleKey"/> stands for, or null when the key is not one
    /// of the nine digits ⌥1–⌥9 are registered on. The one place the mapping is written down, so the
    /// registration, the F4 screen and the app's action cannot disagree about which digit is which
    /// window.
    /// </summary>
    internal static int? WindowJumpNumber(ConsoleKey key) =>
        key >= ConsoleKey.D1 && key <= ConsoleKey.D0 + CommandIds.WindowJumpDigits
            ? key - ConsoleKey.D0
            : null;

    /// <summary>
    /// The open character a Ctrl+digit stands for where the host reports that chord whole: ⌃1–⌃9 are the first nine,
    /// ⌃0 the tenth (<see cref="CommandIds.CharacterJumpDigits"/>); null for any other key. Not in
    /// <see cref="AppShortcuts"/>, because that list is the same on every host and a terminal never delivers these
    /// (<see cref="DigitBytes"/>): claiming them there would have F4 call ⌃3 taken where it is really Escape.
    /// <see cref="Verdict"/> reports them taken only where <see cref="HostKeys.ReportsChordsWhole"/>.
    /// </summary>
    internal static int? CharacterJumpNumber(ConsoleKey key) => key switch
    {
        >= ConsoleKey.D1 and <= ConsoleKey.D9 => key - ConsoleKey.D0,
        ConsoleKey.D0 => CommandIds.CharacterJumpDigits,
        _ => null,
    };

    /// <remarks>
    /// The fixed claims are a local rather than a field: a static field initialiser runs in declaration
    /// order, so a field read from this method would still be null when the property above calls it.
    /// </remarks>
    private static AppShortcut[] BuildAppShortcuts()
    {
        var claims = new List<AppShortcut>(Fixed());

        // ⌥1–⌥9 — jump to a numbered window. Generated rather than written out nine times so the digit,
        // the window number and the sentence F4 prints are one expression; and claimed *here*, in the list
        // the app registers from, because the framework claims Alt+1–9 for its own top-level window
        // selector and that handler is not gated on anything we can switch off (see
        // SharpMUTermApp.JumpToWindow). Every one of the nine is claimed, in range or not — an unclaimed
        // digit would fall through to it.
        //
        // The numbered *pane* jump is not here: it is ⌃B N, a key on the prefix keymap rather than a
        // global shortcut, so it never reaches this list and F4 reports the bare digits as the prompt's.
        for (var n = 1; n <= CommandIds.WindowJumpDigits; n++)
        {
            claims.Add(new AppShortcut(ConsoleModifiers.Alt, ConsoleKey.D0 + n, $"goes to window {n}"));
        }

        return claims.ToArray();
    }

    private static AppShortcut[] Fixed() => new AppShortcut[]
    {
        new(ConsoleModifiers.Control, ConsoleKey.Q, "asks whether to quit"),
        // "the next tab in this pane", not "the next window", and the wording is the point. A tab *is* a
        // window — but ⌥N goes to a numbered window anywhere in the workspace, and this walks the strip of
        // the pane in front of you, so two keys described in the same noun read as two spellings of one
        // action. F4, --help, the ⌃P entry and the status row all say tab now; they said window here and
        // tab everywhere else, which is the drift the numbering vocabularies are kept apart to avoid.
        new(ConsoleModifiers.Control, ConsoleKey.N, "goes to the next tab in this pane"),
        // ⌃Tab is deliberately absent, and its absence is measured rather than assumed: a terminal writes
        // 0x09 for it, byte-identical to a bare Tab (read off a pty with `kitten @ send-key`), so the
        // parser reports ConsoleKey.Tab with no Control bit and this claim could never once have matched.
        // It is the ⌃H/⌃I/⌃M/⌃J trap one key over — and worse than dead, because Claimed is consulted
        // before anything else, so F4 was telling users a chord was taken that cannot arrive at all. The
        // byte is recorded in ControlBytes instead, which is what makes Verdict say so. ⌃N is the chord.
        new(ConsoleModifiers.Control, ConsoleKey.W, "closes the window"),
        new(ConsoleModifiers.Control, ConsoleKey.O, "cycles the panes"),
        new(ConsoleModifiers.Control, ConsoleKey.P, "opens the command surface"),
        new(ConsoleModifiers.Control, ConsoleKey.B, "arms the pane prefix"),
        new(ConsoleModifiers.Control, ConsoleKey.R, "searches the command history"),
        // ⌃F is find, which is what it means to everyone who has used a computer — the convention is
        // worth the Ctrl chord, and freeze moved to ⌥F to make room. ⌃R searches what *you* typed; this
        // searches what the *worlds* said, and the two chords sit one letter apart under one modifier.
        new(ConsoleModifiers.Control, ConsoleKey.F, "searches the output"),
        // The connection pair, and it is a pair: ⌥D disconnects, ⌥R reconnects. One modifier, two
        // letters that spell the two words, opposite actions that look opposite on the keyboard.
        //
        // Disconnect was ⌃D, and the justification given for the split was two separate ones bolted
        // together — "⌃D is the terminal's own hang-up chord" and "Alt+R is one modifier over from the ⌃R
        // the history surface already has". Each is fine alone; together they made a reader learn two
        // modifiers for one concept, which is what got reported ("It's 'CTRL-D' to disconnect, but
        // 'ALT-R' to reconnect? Why are they not both under Alt?"). A pair of opposite actions that do
        // not share a modifier is not a pair.
        //
        // ⌃D is *released* rather than kept as a second binding. A second key for one action has to be
        // advertised or it is a secret, and advertising it makes every surface that lists chords — F4,
        // ⌃P, --help — carry one action twice and read as two features. Letting it go also hands it back
        // to the user: Verdict("Ctrl+D") now says it fires, so a macro can be bound to it. Nothing in the
        // framework takes it — HandleMoveInput is gated on IsMovable, which this app sets false, and it
        // only acts on the arrows and X anyway — and InputBarControl's Ctrl table has no D.
        //
        // Both act at once; ⌃Q is the only key in this client that asks anything.
        new(ConsoleModifiers.Alt, ConsoleKey.D, "disconnects the focused character"),
        new(ConsoleModifiers.Alt, ConsoleKey.R, "reconnects the focused character"),
        // Freeze is ⌥F and not ⌃F, and it moved rather than gaining a second spelling. ⌃F means *find*
        // to everyone who has used a computer, and the search surface takes it; freeze keeps its letter
        // and changes its modifier, which is the smallest move that frees the chord. ⌥F is delivered as
        // `ESC f` — measured at a raw reader with `kitten @ send-key`, the same way ⌥D and ⌥R were — and
        // is claimed by nothing else here or in the framework.
        //
        // No ⌃F alias is left behind, for the reason ⌃D was released rather than kept: a second key for
        // one action is either a secret or a duplicate row on every surface that lists chords.
        new(ConsoleModifiers.Alt, ConsoleKey.F, "freezes the pane"),
        // The search repeat, so walking hits is one key rather than reopening the surface for each.
        //
        // It wraps forward and there is *no backward chord*, which was measured rather than chosen. The
        // obvious partner is ⌥⇧G, and the parser would decode it — `ProcessEscape` reads the Shift flag
        // out of `char.IsUpper`, so `ESC G` is Alt+Shift+G. The terminal does not send `ESC G`: read off
        // a pty with `kitten @ send-key`, kitty writes ⌥⇧G as `CSI 103;4u`, a kitty-keyboard-protocol
        // sequence `AnsiInputParser.DispatchCsi` has no case for and `UnixStdinReader` drops. It is
        // ⌥⇧1's story exactly (`CSI 49;4u`), one letter over. A decode test is not an arrival test.
        //
        // So ⌥G is the whole repeat, and no surface advertises a chord that goes back — going back is
        // ⌃F again, which is one keystroke more and is a key that exists.
        new(ConsoleModifiers.Alt, ConsoleKey.G, "goes to the next search hit"),
        // The layouts list (⌃P ▸ Layouts). ⌥M is `ESC m`, a printable byte after ESC, so it arrives as one Alt
        // chord like ⌥D/⌥R/⌥F; nothing in the framework or the command line's key table takes it, and the
        // window host does not keep it for itself (HostKeys.Reserved holds ⌥⏎ and the paste chords).
        new(ConsoleModifiers.Alt, ConsoleKey.M, "opens Layouts"),
        // The connection sidebar from the keyboard (⌃P ▸ Move into the connection sidebar). ⌥C is `ESC c`, a printable
        // byte after ESC, so one Alt chord in the terminal; the window reports it whole and keeps nothing on it
        // (HostKeys.Reserved is ⌥⏎ and the paste chords). C for CONNECTIONS, the sidebar's own heading.
        new(ConsoleModifiers.Alt, ConsoleKey.C, "moves the keyboard into the connection sidebar"),
        // The character cycle. Letters and not digits because the digit row is spent (⌥N windows, ⌃B N
        // panes) and there is no third digit-bearing modifier this terminal delivers: read off a pty,
        // kitty writes ⌥⇧1 as `CSI 49;4u` and ⌃⇧N as `CSI 110;6u` — kitty-keyboard-protocol sequences
        // this client's parser does not decode — while ⌥j and ⌥k are a plain `ESC j` / `ESC k`.
        // Down and up, because the rail lists characters down the sidebar and that is where the chords
        // are read off.
        new(ConsoleModifiers.Alt, ConsoleKey.J, "goes to the next character"),
        new(ConsoleModifiers.Alt, ConsoleKey.K, "goes to the previous character"),
        // The send group's line (⌃P ▸ Send to group). ⌥S is `ESC s`, one Alt chord like the rest; nothing here, in the
        // framework or in the window's HostKeys.Reserved takes it. S for send; ⌃S is the composer's own send.
        new(ConsoleModifiers.Alt, ConsoleKey.S, "sends the command line to the send group"),
        // F1 is the composer and not a settings screen, which is why it sits ahead of the F2–F9 block
        // rather than in it: those keys all open the same overlay from one table, and this one opens a
        // different surface. It is claimed here for the same reason they are — F4 reads this list to say
        // which chords a macro can never fire on, and a key taken elsewhere would make that answer wrong.
        new((ConsoleModifiers)0, ConsoleKey.F1, "opens the composer"),
        new((ConsoleModifiers)0, ConsoleKey.F2, "opens Triggers"),
        new((ConsoleModifiers)0, ConsoleKey.F3, "opens Aliases"),
        new((ConsoleModifiers)0, ConsoleKey.F4, "opens this screen"),
        new((ConsoleModifiers)0, ConsoleKey.F5, "opens Worlds"),
        new((ConsoleModifiers)0, ConsoleKey.F6, "opens Timers"),
        new((ConsoleModifiers)0, ConsoleKey.F7, "opens Text & display"),
        new((ConsoleModifiers)0, ConsoleKey.F8, "opens Input"),
        new((ConsoleModifiers)0, ConsoleKey.F9, "opens the character's log"),
        // F10 is Packages, the composer's case: a different surface, claimed so F4 says so.
        new((ConsoleModifiers)0, ConsoleKey.F10, "opens Packages"),
    };

    /// <summary>The claimed chords by canonical descriptor, built once from <see cref="AppShortcuts"/>.</summary>
    private static readonly Dictionary<string, string> Claimed = BuildClaims();

    /// <summary>
    /// What the app's own global shortcut on this descriptor does, or null when no shortcut holds it. A macro
    /// on such a chord never runs: a global shortcut is tried before any window sees the key, which is why
    /// <see cref="Verdict"/> reports it <see cref="MacroKeyDelivery.Taken"/>.
    /// </summary>
    internal static string? ClaimedBy(string? descriptor) =>
        MacroKey.Canonicalise(descriptor) is { } canonical && Claimed.TryGetValue(canonical, out var does) ? does : null;

    /// <summary>
    /// What the client does with this chord <em>after</em> <c>DispatchMacro</c> has had it, or null when
    /// nothing does. A macro bound here runs and the client's own action does not — the chord is the user's
    /// once they bind it, which is why <see cref="Verdict"/> reports these as firing. F4 marks such a binding
    /// as a warning rather than a fault (<see cref="KeyClashes"/>).
    /// <para>
    /// The list is the main window's key chain below <c>DispatchMacro</c>, in its order: the pane resize
    /// (<c>TryResizeKey</c>), copy, pane selection (<c>TryFocusKey</c>), scrollback (<c>TryScrollKey</c>),
    /// recall (<c>TryRecallKey</c>), then the command line's own table (<c>InputBarControl.ProcessKey</c>).
    /// Unmodified keys are not here: a macro cannot be bound to one (the prompt has them).
    /// </para>
    /// </summary>
    internal static string? YieldedBy(string? descriptor) =>
        MacroKey.Canonicalise(descriptor) is { } canonical && Yielded.TryGetValue(canonical, out var does) ? does : null;

    private static readonly Dictionary<string, string> Yielded = BuildYielded();

    private static Dictionary<string, string> BuildYielded()
    {
        var yielded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string key, bool ctrl, bool alt, bool shift, string does) =>
            yielded[MacroKey.Describe(key, ctrl, alt, shift)] = does;

        foreach (var arrow in new[] { "Left", "Right", "Up", "Down" })
        {
            Add(arrow, ctrl: false, alt: true, shift: true, "resizes the pane");
            Add(arrow, ctrl: true, alt: false, shift: false, "moves between panes");
        }

        Add("C", ctrl: true, alt: false, shift: false, "copies the selection");
        Add("Home", ctrl: true, alt: false, shift: false, "scrolls to the oldest output");
        Add("End", ctrl: true, alt: false, shift: false, "goes back to live output");
        Add("Up", ctrl: false, alt: false, shift: true, "scrolls the pane");
        Add("Down", ctrl: false, alt: false, shift: true, "scrolls the pane");
        Add("Up", ctrl: false, alt: true, shift: false, "recalls history");
        Add("Down", ctrl: false, alt: true, shift: false, "recalls history");
        Add("Left", ctrl: false, alt: true, shift: false, "moves a word");
        Add("Right", ctrl: false, alt: true, shift: false, "moves a word");
        foreach (var key in new[] { "Left", "Right", "Home", "End" })
        {
            Add(key, ctrl: false, alt: false, shift: true, "selects in the command line");
        }

        Add("Left", ctrl: true, alt: false, shift: true, "selects a word in the command line");
        Add("Right", ctrl: true, alt: false, shift: true, "selects a word in the command line");

        Add("A", ctrl: true, alt: false, shift: false, "selects the command line");
        Add("X", ctrl: true, alt: false, shift: false, "cuts the selection");
        Add("E", ctrl: true, alt: false, shift: false, "goes to the end of the line");
        Add("K", ctrl: true, alt: false, shift: false, "deletes to the end of the line");
        Add("U", ctrl: true, alt: false, shift: false, "deletes to the start of the line");
        Add("Z", ctrl: true, alt: false, shift: false, "undoes");
        Add("Y", ctrl: true, alt: false, shift: false, "redoes");
        return yielded;
    }

    /// <summary>
    /// The canonical descriptor for a keystroke, whatever it is worth — what the capture mode writes
    /// into a binding, before the field's validator has a word to say about it. Null when the key has no
    /// name this client can store (a lone modifier, an undecoded sequence arriving as
    /// <see cref="ConsoleKey.NoName"/>).
    /// </summary>
    internal static string? Capture(ConsoleKeyInfo key) =>
        Name(key.Key) is { } name
            ? MacroKey.Describe(
                name,
                key.Modifiers.HasFlag(ConsoleModifiers.Control),
                key.Modifiers.HasFlag(ConsoleModifiers.Alt),
                key.Modifiers.HasFlag(ConsoleModifiers.Shift))
            : null;

    /// <summary>
    /// The chords a new binding may be created on, in the order they are handed out: the function keys
    /// first, then their Ctrl variants. Every entry is one <see cref="Verdict"/> says fires, checked by
    /// test rather than trusted — a list of candidates that drifted from the verdicts would hand out
    /// keys that cannot be reached, which is the exact defect it exists to prevent.
    /// </summary>
    internal static IReadOnlyList<string> Bindable(HostKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var candidates = new List<string>();
        for (var f = 1; f <= 12; f++)
        {
            candidates.Add(MacroKey.Describe($"F{f}"));
        }

        for (var f = 1; f <= 12; f++)
        {
            candidates.Add(MacroKey.Describe($"F{f}", ctrl: true));
        }

        return candidates.FindAll(c => Verdict(keys, c).Fires);
    }

    /// <summary>
    /// The descriptor a keystroke should run a macro on, or null when this keystroke is not the app's to
    /// act on — because nothing could ever be bound to it, or because something else owns it. It is
    /// <see cref="Capture"/> filtered by <see cref="Verdict"/> so that the rows F4 draws as live are
    /// precisely the ones this returns for.
    /// </summary>
    internal static string? Descriptor(HostKeys keys, ConsoleKeyInfo key) =>
        Capture(key) is { } descriptor && Verdict(keys, descriptor).Fires ? descriptor : null;

    /// <summary>
    /// What a stored descriptor is worth on the host whose keys are <paramref name="keys"/>. Every answer is a
    /// fact about the host's input (what its terminal writes, or what its window reports), the chords the host
    /// keeps, the app's own shortcuts, or the prompt — never a guess — and the reason is short enough to print on
    /// the binding's own row. The terminal and the window differ: in a window ⌃digit, ⌃⇧letter and ⌥O arrive, and
    /// ⌥⏎ never reaches the client at all.
    /// </summary>
    internal static MacroKeyVerdict Verdict(HostKeys keys, string? descriptor)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (!MacroKey.TryParse(descriptor, out var parts))
        {
            return Never("not a key this client knows");
        }

        // The host acts on these before the client sees the key, so nothing the client holds can outrank them.
        if (keys.ReservedFor(parts) is { } reserved)
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Taken, $"{reserved.Chord.Glyph} {reserved.Action}");
        }

        if (keys.IsNewline(parts))
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Taken, $"{keys.Newline.Glyph} is the newline");
        }

        var whole = keys.ReportsChordsWhole;
        var canonical = MacroKey.Describe(parts.Key, parts.Ctrl, parts.Alt, parts.Shift);
        if (Claimed.TryGetValue(canonical, out var does))
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Taken, $"{canonical} {does}");
        }

        // ⌃1–⌃9 and ⌃0 go to a character where the host delivers them (SharpMUTermApp.RegisterCharacterJumps).
        if (whole && parts.Ctrl && !parts.Alt && !parts.Shift && IsDigit(parts.Key))
        {
            var number = parts.Key == "0" ? CommandIds.CharacterJumpDigits : parts.Key[0] - '0';
            return new MacroKeyVerdict(MacroKeyDelivery.Taken, $"{canonical} goes to character {number}");
        }

        if (parts.Key.Length == 4 && parts.Key.StartsWith("Num", StringComparison.Ordinal)
            && char.IsAsciiDigit(parts.Key[3]))
        {
            // A window reads the physical key (HostKeys.DeliversNumpad). A terminal is sent no DECKPAM and no
            // application-keypad SS3 is decoded, so its numpad either reports as the main row's digits or is
            // dropped. Either way this descriptor never arrives there.
            return keys.DeliversNumpad ? new MacroKeyVerdict(MacroKeyDelivery.Fires) : Never("no numpad key ever arrives");
        }

        if (parts.Ctrl && parts.Alt)
        {
            // A window hands Ctrl+Alt to the keyboard layout as AltGr, which types a character instead.
            return Never(whole ? "Ctrl+Alt is AltGr here: it types a character" : "Ctrl+Alt arrives as two keys");
        }

        if (IsFunction(parts.Key))
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Fires);
        }

        if (IsLetter(parts.Key) || IsDigit(parts.Key))
        {
            return Chord(parts, whole);
        }

        if (Navigation.Contains(parts.Key))
        {
            // Ctrl+Shift+←/→ is `kitty_mod+left`/`right` — previous_tab and next_tab — and kitty's
            // dispatcher consumes an action that returns nothing, so those two bytes are never written to
            // the pty at all. This is not the parser's doing (it decodes CSI 1;6 D perfectly, which is what
            // TerminalKeyArrivalTests checks) and no ordering in this app can reach a key the terminal kept:
            // the pane-resize chord was on it, was reported dead, and moved to Alt+Shift because of this.
            // The vertical pair is not listed: kitty_mod+up/down is scroll_line_up/down, which returns
            // "passthrough" while the alternate screen is up, so those do arrive.
            if (!whole && parts.Ctrl && parts.Shift && !parts.Alt && parts.Key is "Left" or "Right")
            {
                return Never("the terminal keeps ⌃⇧←/→ for its tabs");
            }

            return parts.Ctrl || parts.Alt || parts.Shift
                ? new MacroKeyVerdict(MacroKeyDelivery.Fires)
                : new MacroKeyVerdict(MacroKeyDelivery.Taken, "unmodified, this belongs to the prompt");
        }

        // A named key whose Ctrl form the terminal has already spent — Tab is the one that is not a
        // letter, and it is here rather than in Chord() because Chord() only sees letters and digits.
        if (parts.Ctrl && ControlBytes.TryGetValue(parts.Key, out var spentOn))
        {
            // A window reports ⌃Tab as itself.
            return whole ? new MacroKeyVerdict(MacroKeyDelivery.Fires) : Never($"the terminal sends {spentOn} instead");
        }

        return Never("only F-keys and Ctrl/Alt chords arrive");
    }

    /// <summary>
    /// What a letter or a digit is worth. Unmodified it is typing; with Ctrl it is a control byte, which
    /// carries no Shift or Alt of its own, which four letters cannot produce at all because the terminal
    /// spells those bytes Tab, Enter and Backspace, and which <em>no</em> digit produces usefully (see
    /// <see cref="DigitBytes"/>); with Alt it is an ESC prefix, except for the one letter the parser has
    /// already spent on its own SS3 introducer. Alt+digit is the one modifier the digit row does deliver,
    /// which is why the window-jump chords are on it — <see cref="AppShortcuts"/> then reports ⌥1–⌥9 as
    /// taken through <see cref="Claimed"/>, and ⌥0 stays free for a macro.
    /// </summary>
    private static MacroKeyVerdict Chord(MacroKeyParts parts, bool whole)
    {
        if (!parts.Ctrl && !parts.Alt)
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Taken, "plain keys type into the prompt");
        }

        // A window reports the key and its modifiers as pressed: no control byte, no ESC prefix, no SS3.
        if (whole)
        {
            return new MacroKeyVerdict(MacroKeyDelivery.Fires);
        }

        if (parts.Ctrl)
        {
            if (parts.Shift)
            {
                return Never("a Ctrl chord loses Shift");
            }

            if (DigitBytes.TryGetValue(parts.Key, out var digitSpelling))
            {
                return Never($"the terminal sends {digitSpelling} instead");
            }

            return ControlBytes.TryGetValue(parts.Key, out var spelt)
                ? Never($"the terminal sends {spelt} instead")
                : new MacroKeyVerdict(MacroKeyDelivery.Fires);
        }

        return parts.Key == "O"
            ? Never("Alt+O is the terminal's own prefix")
            : new MacroKeyVerdict(MacroKeyDelivery.Fires);
    }

    /// <summary>
    /// What a terminal actually writes for <c>Ctrl</c>+each digit — the reason the numbered-jump chord is
    /// <c>Alt</c> and not <c>Ctrl</c>, which is what was asked for.
    /// <para>
    /// There is no Ctrl+digit encoding to speak of. The digit row has no control bytes of its own beyond
    /// an accident of the ASCII table, so a terminal either sends the bare digit (1, 9, 0 — a chord the
    /// app cannot even tell from typing) or a byte that already belongs to another key. Three of those are
    /// keys this client cannot afford to lose: <c>Ctrl+3</c> is <c>Escape</c>, which is how every overlay
    /// here is closed and half of the Alt+⏎ reassembly; <c>Ctrl+8</c> is <c>Backspace</c>; <c>Ctrl+2</c>
    /// is NUL. Binding any of them would break the plain key rather than add a chord — the same trap
    /// <see cref="ControlBytes"/> records for Ctrl+H/I/J/M.
    /// </para>
    /// <para>
    /// Observed, not remembered: the bytes were read off a real pty by driving each chord at a raw-mode
    /// reader with <c>kitten @ send-key</c> — <c>ESC</c>+digit for every Alt+digit, and this table for
    /// Ctrl. A decode test could not have answered it, for the reason
    /// <c>TerminalKeyArrivalTests</c> spells out: what the parser makes of a byte sequence is a smaller
    /// claim than what the terminal sends.
    /// </para>
    /// </summary>
    private static readonly Dictionary<string, string> DigitBytes = new(StringComparer.Ordinal)
    {
        ["0"] = "a bare 0",
        ["1"] = "a bare 1",
        ["2"] = "NUL",
        ["3"] = "Escape",
        ["4"] = "0x1C",
        ["5"] = "0x1D",
        ["6"] = "0x1E",
        ["7"] = "0x1F",
        ["8"] = "Backspace",
        ["9"] = "a bare 9",
    };

    /// <summary>
    /// The keys whose control byte the terminal has already spent on another key. Every entry is a byte
    /// observed on a pty, not a guess: the four letters, and <c>Tab</c> itself — <c>⌃Tab</c> is
    /// <c>0x09</c>, which is what a bare Tab is, so it is the same trap wearing a different name and was
    /// claimed as a shortcut here until it was measured.
    /// </summary>
    private static readonly Dictionary<string, string> ControlBytes = new(StringComparer.Ordinal)
    {
        ["I"] = "Tab",
        ["M"] = "Enter",
        ["J"] = "Enter",
        ["H"] = "Backspace",
        ["Tab"] = "a bare Tab",
    };

    /// <summary>The keys that are navigation rather than text — bindable, but only as part of a chord.</summary>
    private static readonly HashSet<string> Navigation = new(StringComparer.Ordinal)
    {
        "Up", "Down", "Left", "Right", "Home", "End", "PageUp", "PageDown", "Insert", "Delete",
    };

    private static MacroKeyVerdict Never(string reason) => new(MacroKeyDelivery.NeverArrives, reason);

    private static bool IsFunction(string key) =>
        key.Length is 2 or 3 && key[0] == 'F' && key[1..].All(char.IsAsciiDigit);

    private static bool IsLetter(string key) => key.Length == 1 && char.IsAsciiLetterUpper(key[0]);

    private static bool IsDigit(string key) => key.Length == 1 && char.IsAsciiDigit(key[0]);

    private static Dictionary<string, string> BuildClaims()
    {
        var claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var shortcut in AppShortcuts)
        {
            if (Name(shortcut.Key) is { } name)
            {
                claims[MacroKey.Describe(
                    name,
                    shortcut.Modifiers.HasFlag(ConsoleModifiers.Control),
                    shortcut.Modifiers.HasFlag(ConsoleModifiers.Alt),
                    shortcut.Modifiers.HasFlag(ConsoleModifiers.Shift))] = shortcut.Does;
            }
        }

        return claims;
    }

    /// <summary>The descriptor name of a <see cref="ConsoleKey"/>, or null (see <see cref="Name"/>).</summary>
    internal static string? NameOf(ConsoleKey key) => Name(key);

    /// <summary>
    /// The descriptor name of a <see cref="ConsoleKey"/>, or null for one a binding cannot be written
    /// for. It is deliberately wider than what <see cref="Verdict"/> will accept — the numpad keys have
    /// names here even though none of them can arrive, because a configuration already holds those
    /// descriptors and a screen that could not spell them could not tell you they are dead either.
    /// </summary>
    private static string? Name(ConsoleKey key) => key switch
    {
        >= ConsoleKey.F1 and <= ConsoleKey.F24 => "F" + (key - ConsoleKey.F1 + 1),
        >= ConsoleKey.A and <= ConsoleKey.Z => key.ToString(),
        >= ConsoleKey.D0 and <= ConsoleKey.D9 => (key - ConsoleKey.D0).ToString(),
        >= ConsoleKey.NumPad0 and <= ConsoleKey.NumPad9 => "Num" + (key - ConsoleKey.NumPad0),
        ConsoleKey.UpArrow => "Up",
        ConsoleKey.DownArrow => "Down",
        ConsoleKey.LeftArrow => "Left",
        ConsoleKey.RightArrow => "Right",
        ConsoleKey.Home => "Home",
        ConsoleKey.End => "End",
        ConsoleKey.PageUp => "PageUp",
        ConsoleKey.PageDown => "PageDown",
        ConsoleKey.Insert => "Insert",
        ConsoleKey.Delete => "Delete",
        ConsoleKey.Enter => "Enter",
        ConsoleKey.Escape => "Escape",
        ConsoleKey.Tab => "Tab",
        ConsoleKey.Backspace => "Backspace",
        ConsoleKey.Spacebar => "Space",
        _ => null,
    };
}
