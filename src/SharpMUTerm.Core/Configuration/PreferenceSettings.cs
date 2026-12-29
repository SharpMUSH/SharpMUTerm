namespace SharpMUTerm.Core.Configuration;

/// <summary>
/// Application-wide text rendering preferences — the settings the F7 "Text &amp; display" screen edits.
/// These are global rather than per world: they describe how *this terminal* draws what any world
/// sends, so a world's own <see cref="WorldDefinition.Encoding"/> and
/// <see cref="WorldDefinition.ContentFormat"/> stay where they are.
/// </summary>
public sealed class TextSettings
{
    /// <summary>Discard inbound SGR colour and render every line in the theme's default style.</summary>
    public bool StripIncomingColour { get; set; }

    /// <summary>
    /// Draw a dim wall-clock gutter ahead of every line a world sends — the output view's optional
    /// timestamp column.
    /// <para>
    /// It lives here, and so persists, because it is a preference about how this terminal draws text
    /// and not a property of a pane that only exists for this run. That is what separates it from the
    /// other ⌃P view toggles: freeze, zoom and the second command line describe a window you opened,
    /// while a reader who wants to know when a line arrived wants that tomorrow too.
    /// </para>
    /// <para>
    /// Its surface today is the ⌃P catalog's <c>Show timestamps</c> / <c>Hide timestamps</c> pair, which
    /// writes it and saves. The F7 screen is where the design puts it ("prefix lines with timestamps",
    /// beside the rows above and below this one) and is the natural home for a checkbox; adding that row
    /// is a change to a settings screen rather than to this setting, and is not done here.
    /// </para>
    /// </summary>
    public bool ShowTimestamps { get; set; }

    /// <summary>Honour the blink attribute rather than dropping it.</summary>
    public bool AllowBlink { get; set; }

    /// <summary>
    /// Hold every foreground this client paints to <see cref="Text.Contrast.Floor"/> against the plane
    /// it lands on — moving it the smallest distance that clears the floor, and leaving anything already
    /// legible byte-identical.
    /// <para>
    /// On by default, because what it replaces is not a stylistic state. On the default dark theme's
    /// focused pane the colours a MU* server sends constantly measure blue <b>1.34:1</b>, red
    /// <b>1.09:1</b>, black <b>1.75:1</b> and magenta <b>1.27:1</b> — very nearly the surface painted
    /// twice. Games are written for black terminals; this one is not black.
    /// </para>
    /// <para>
    /// It is a <em>render-time</em> decision, which is what lets it repaint history: the stored colour is
    /// untouched and only the markup a control is fed changes. That places it with the timestamp gutter
    /// rather than with <see cref="StripIncomingColour"/> and <see cref="DetectLinks"/>, which are
    /// ingest-time and reach only the next line.
    /// </para>
    /// <para>
    /// Off emits exactly the bytes this client emitted before the floor existed — for a reader who wants
    /// their game's own palette untouched, or a theme where the floor fights their taste.
    /// </para>
    /// </summary>
    public bool KeepTextLegible { get; set; } = true;

    /// <summary>
    /// How much of whatever is behind the terminal shows through the client's backgrounds, from 0
    /// (opaque, the default) to <see cref="MaxBackgroundTransparency"/> (fully clear).
    /// <para>
    /// <b>The level is only expressible on kitty</b>, and only while kitty's own window is translucent
    /// (<c>background_opacity</c> below 1, or <c>dynamic_background_opacity yes</c> — kitty creates an
    /// opaque framebuffer otherwise). There the client names its planes through kitty's color-control
    /// escape (<c>OSC 21 ; transparent_background_colorN=#rrggbb@opacity</c>) and kitty draws every cell
    /// of that colour at that opacity: pane bodies tinted or not, the backdrop, the command line, the
    /// header and the tab chips. Kitty holds seven such colours, so a screen showing more planes than
    /// that keeps the rest opaque, in the order the client ranks them.
    /// </para>
    /// <para>
    /// Any other terminal can only make translucent the cells written on its <em>default</em> background
    /// (<c>SGR 49</c>), at the opacity it was configured with, so there any level above zero hands the
    /// planes that carry no fact to the terminal — an untinted pane body and the backdrop — and the
    /// number itself cannot be honoured.
    /// </para>
    /// <para>
    /// Off by default, because whether it looks right is the terminal's configuration and not this
    /// client's. The legibility floor still measures against the theme's planes, for the same reason.
    /// </para>
    /// </summary>
    public int BackgroundTransparency { get; set; }

    /// <summary>Fully clear: every plane the client names is drawn at opacity zero.</summary>
    public const int MaxBackgroundTransparency = 100;

    /// <summary>
    /// How many spaces a tab in server output is drawn as. Zero removes tabs entirely.
    /// <para>
    /// A tab used to travel the pipeline as one character, so the wrap, the pane width and
    /// <c>MarkupWidth</c> all counted it as <b>one cell</b> while the terminal painted it as a jump to
    /// the next tab stop — a disagreement of up to seven columns per tab between the layout and the
    /// screen. <c>StyledText.ExpandTabs</c> substitutes the spaces before anything measures the line.
    /// </para>
    /// <para>
    /// It is a fixed run of spaces, not a tab stop: a real tab's width depends on the column it starts
    /// in, and tracking that buys alignment nobody asked for on output where a tab is a crude separator
    /// rather than a layout instruction.
    /// </para>
    /// </summary>
    public int TabWidth { get; set; } = DefaultTabWidth;

    /// <summary>Four, the width a tab is written to mean in most MU* output and most editors.</summary>
    public const int DefaultTabWidth = 4;

    /// <summary>
    /// The widest a tab may be set to. A tab is a separator here, and one wider than this pushes the
    /// text after it off a narrow pane rather than lining anything up.
    /// </summary>
    public const int MaxTabWidth = 16;

    /// <summary>Underline MXP/Pueblo/web links so they read as clickable.</summary>
    public bool UnderlineHyperlinks { get; set; } = true;

    /// <summary>
    /// Make the <c>http(s)</c> URLs a world prints as plain text clickable — see
    /// <see cref="Text.UrlDetector"/>, which explains why the terminal's own detection cannot do this
    /// inside a pane.
    /// <para>
    /// It is read per line as the line is built, which puts it in the same family as
    /// <see cref="StripIncomingColour"/>, <see cref="TabWidth"/> and <see cref="EmojiSubstitution"/>:
    /// unticking it stops the next line rather than rewriting the ones already on the screen. That is
    /// deliberate and is not the timestamp gutter's situation — the gutter is glued on at the moment a
    /// control is fed, so it can repaint history, while a link is a property of the line's own spans and
    /// a pane's history is markup by then. Nothing here pretends otherwise.
    /// </para>
    /// </summary>
    public bool DetectLinks { get; set; } = true;

    /// <summary>
    /// Substitute emoji for shortcodes and emoticons in inbound text. The app-wide off switch over
    /// <see cref="WorldDefinition.Emoji"/>, which is where a world opts in and says which
    /// substitutions it wants — see <c>WorldSession.ApplyEmoji</c>.
    /// </summary>
    public bool EmojiSubstitution { get; set; } = true;

    /// <summary>
    /// How long the activity bar stays put after the reader has read past it, in seconds.
    /// <para>
    /// It exists because two conditions were not enough. The bar retires when its pane is back at its
    /// live tail <em>and</em> one input has landed since it was drawn — and on a shallow absence the pane
    /// is already at its tail the moment the reader returns, so the very next keystroke took the bar away
    /// a second or two after it appeared. That was reported as the bar going before it could be read.
    /// </para>
    /// <para>
    /// A floor in <em>time</em>, because that is the unit the complaint was in. A raised input count
    /// would be an hour on a quiet character and three seconds on a busy one — the same bug with a bigger
    /// number in it.
    /// </para>
    /// <para>
    /// It is only a floor: the other two conditions still have to hold, and the bar goes on the first
    /// check <em>after</em> it — the next keystroke or scroll, rather than a timer firing on its own. A
    /// client sitting untouched keeps its bar, which is the right answer for a reader who has walked away
    /// again. Zero restores the behaviour this replaced, exactly.
    /// </para>
    /// </summary>
    public int ActivityBarSeconds { get; set; } = DefaultActivityBarSeconds;

    /// <summary>
    /// Whether scrolling a pane back splits it: the history being read above, a band saying how far back it
    /// is, and the newest few rows still arriving below (F7 ▸ SCROLLBACK, on by default). The split is inside
    /// the pane, so it costs no cell of the pane's rectangle and reports no new size to a server. Off, a pane
    /// scrolls as a whole, as it always did. A display setting, read when a pane is next scrolled back.
    /// </summary>
    public bool SplitScrollback { get; set; } = true;

    /// <summary>
    /// How tall a split pane's live tail is (F7 ▸ SCROLLBACK, <c>live tail when split</c>): rows (<c>6</c>, the
    /// default) or a share of the pane (<c>25%</c>), read by <see cref="Configuration.ScrollTail"/> and held so the
    /// tail and the history above it each keep at least three rows. Read when a pane is next scrolled back.
    /// </summary>
    public string ScrollTail { get; set; } = Configuration.ScrollTail.Default;

    /// <summary>
    /// How many lines one notch of the mouse wheel moves a pane's scrollback (F7 ▸ SCROLLBACK, 10 by default). One
    /// notch, in both hosts: the window counts a touchpad's fractions into whole notches first.
    /// </summary>
    public int WheelLines { get; set; } = DefaultScrollLines;

    /// <summary>
    /// How many lines PgUp and PgDn move a pane's scrollback (F7 ▸ SCROLLBACK, 10 by default); 0 is a page, the pane's
    /// height less two rows of overlap.
    /// </summary>
    public int PageLines { get; set; } = DefaultScrollLines;

    /// <summary>What <see cref="WheelLines"/> and <see cref="PageLines"/> start at.</summary>
    public const int DefaultScrollLines = 10;

    /// <summary>The most lines a wheel notch may move.</summary>
    public const int MaxWheelLines = 100;

    /// <summary>The most lines a page key may move.</summary>
    public const int MaxPageLines = 500;

    /// <summary>
    /// Whether a trigger marked <c>alert</c>, or a world's name-and-pages alert, may tell the desktop while the
    /// player is in another window (F7 ▸ ALERTS, on by default). Nothing alerts until a trigger or a world asks for
    /// it, so on costs nothing; off silences every alert at once, including the window title's unread count.
    /// </summary>
    public bool AlertWhenAway { get; set; } = true;

    /// <summary>
    /// How tall a picture in the middle of a line may be drawn, in rows of text (F7 ▸ LINKS &amp; PICTURES, 2 by default):
    /// a custom emoji in a say, or a picture a world names mid-sentence with no cells laid out for it. The picture
    /// sits on the line in its place, as a browser draws an inline image, and its upper rows stand above the line.
    /// The client sizes it from the picture alone, never from the world's size hints; 0 puts such pictures under
    /// their line, as a picture on a line of its own is. Read when a picture arrives.
    /// </summary>
    public int InlinePictureRows { get; set; } = DefaultInlinePictureRows;

    /// <summary>
    /// How tall the picture a link points at is drawn under its line, in rows of text (F7 ▸ LINKS &amp; PICTURES,
    /// <c>pictures from links</c>); 0, the default, draws none. A link to a <c>.png</c>, <c>.jpg</c>, <c>.gif</c>,
    /// <c>.webp</c> or <c>.bmp</c> is fetched when it arrives and its text stays clickable. Off by default because any
    /// player can post a link, and fetching it tells that host the reader's address. Read when a line arrives.
    /// </summary>
    public int LinkPictureRows { get; set; }

    /// <summary>What <see cref="InlinePictureRows"/> starts at: an emoji a row taller than the text around it.</summary>
    public const int DefaultInlinePictureRows = 2;

    /// <summary>The tallest <see cref="InlinePictureRows"/> may be; a picture under its line is held to the same.</summary>
    public const int MaxInlinePictureRows = 24;

    /// <summary>Thirty seconds: long enough to read a screenful, short enough not to become furniture.</summary>
    public const int DefaultActivityBarSeconds = 30;

    /// <summary>Ten minutes. Past this a boundary marker is not a marker, it is a pin.</summary>
    public const int MaxActivityBarSeconds = 600;

    /// <summary>
    /// The readings the status row shows from the session's GMCP and MSDP data (F7 ▸ STATUS ROW). A meter
    /// whose value the server has not sent is not drawn, so the defaults cost nothing on a world without
    /// either protocol.
    /// </summary>
    public List<StatusMeter> StatusMeters { get; set; } = StatusMeter.Defaults();

    // There is deliberately no "ambiguous width" here. It was a setting with nothing behind it: every
    // column measurement in this app is SharpConsoleUI's (Helpers/UnicodeWidth.cs), which asks the
    // Wcwidth tables and offers no East-Asian-ambiguous policy to set. Honouring it needs an upstream
    // seam, and until there is one, the honest state is no control rather than a stored string.
}

/// <summary>
/// Application-wide input preferences — the settings the F8 "Input" screen edits.
/// <para>
/// Spellcheck used to live here (<c>CheckSpelling</c>, <c>Dictionary</c>) and was removed with its
/// checkboxes: there is no speller in this client, so the two values described a feature that did not
/// exist. There is still no <c>NewlineKey</c>, but for the opposite reason to the one that removed it:
/// the command line wraps and grows now, so a newline <em>can</em> be typed — on one fixed chord this
/// host can actually deliver. Making it configurable would offer a field whose interesting answers
/// (Shift+⏎, Ctrl+⏎) no Unix terminal reports distinctly, which is the same empty promise again.
/// </para>
/// </summary>
public sealed class InputSettings
{
    /// <summary>The shortest a command line may be, and the floor both row settings clamp to.</summary>
    public const int MinRows = 1;

    /// <summary>The tallest a command line may be, whatever the configuration asks for.</summary>
    public const int MaxRowCeiling = 20;

    /// <summary>Echo typed commands into the output window.</summary>
    public bool LocalEcho { get; set; } = true;

    /// <summary>Keep an unsent draft per tab so switching windows doesn't lose typing.</summary>
    public bool KeepDrafts { get; set; } = true;

    /// <summary>
    /// Keep hand-typed login lines out of command history — <c>connect &lt;name&gt; &lt;password&gt;</c>
    /// and the other verbs <see cref="Input.HistorySecrets"/> lists. On by default, and the analogue of
    /// bash's <c>HISTIGNORE</c>: history is browsable and searchable (⌃R), so a password recorded in it is
    /// a password on display. Turning it off means those lines are recalled like any other; nothing is
    /// written to disk either way.
    /// </summary>
    public bool ExcludeCredentials { get; set; } = true;

    /// <summary>
    /// Whether only a character's main window chooses where a typed line goes. Off by default, and then ⏎
    /// sends to the character whose window is in front of the focused pane, whatever kind of window it is.
    /// On, bringing a capture, a panel, the map or the web view forward leaves the command line with the
    /// character whose main window was last in front; only bringing another main window forward moves it.
    /// </summary>
    public bool MainTabTarget { get; set; }

    /// <summary>
    /// How many lines tall the command line is before anything is typed into it. One by default: the bar
    /// grows a row at a time as a line wraps (up to <see cref="MaxRows"/>), so the rows it would hold empty at
    /// rest go to the output instead. A configuration that saved another value keeps it.
    /// </summary>
    public int Rows { get; set; } = 1;

    /// <summary>
    /// The most lines the command line grows to as it wraps. Past this it scrolls inside itself rather
    /// than taking any more of the output window. Clamped to no less than <see cref="Rows"/>.
    /// </summary>
    public int MaxRows { get; set; } = 8;

    /// <summary>
    /// Whether a window starts with its second command line shown. The bar is toggled per window
    /// (⌃B i) — this is only what a window that has never been told otherwise does.
    /// </summary>
    public bool SecondBar { get; set; }
}

/// <summary>
/// Game sound: whether it plays at all, the player's three levels, and whether a caption line is printed for
/// each sound. Edited on F7's SOUND rows. Levels are 0 to 100 and multiply: a sound's own volume, then its
/// kind's, then the master.
/// </summary>
public sealed class SoundSettings
{
    public const int MaxVolume = 100;

    /// <summary>
    /// Whether game sound plays. Off also stops the client telling a GMCP game it can play media, so a game
    /// that asks first sends none.
    /// </summary>
    public bool Enabled { get; set; } = true;

    public int MasterVolume { get; set; } = MaxVolume;

    public int SoundVolume { get; set; } = MaxVolume;

    public int MusicVolume { get; set; } = MaxVolume;

    /// <summary>
    /// Print a dim <c>♪ caption</c> line in the character's window when a sound starts: the game's caption, or
    /// the file's name. For a player who has sound off or cannot hear it.
    /// </summary>
    public bool Captions { get; set; }

    /// <summary>The levels as a queue mix; <paramref name="muted"/> is the session's ⌃P mute.</summary>
    public Media.MediaMix Mix(bool muted) =>
        new(MasterVolume, SoundVolume, MusicVolume, Muted: muted || !Enabled);
}

/// <summary>
/// Whether this copy looks for a newer release by itself, and which ones count (F7 ▸ Updates). Only an installed copy
/// can update (the Windows installer's, the AppImage); in any other the settings are kept and do nothing.
/// </summary>
public sealed class UpdateSettings
{
    /// <summary>
    /// Look for a newer release shortly after start and once a day after that, and say so when there is one. Nothing is
    /// downloaded until asked. ⌃P ▸ Check for updates asks either way.
    /// </summary>
    public bool Check { get; set; } = true;

    /// <summary>Count a release GitHub marks as a prerelease as newer.</summary>
    public bool Prereleases { get; set; }
}
