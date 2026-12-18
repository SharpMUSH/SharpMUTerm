# CLAUDE.md — SharpMUTerm agent brief

Guidance for any Claude agent working in this repository. Read this first, then read
[`docs/PLAN.md`](docs/PLAN.md) — the plan is the authoritative architecture + roadmap.

## What this project is

**SharpMUTerm** is a cross-platform TUI **MU\*** (MUSH / MUCK / MUD) client in **C# / .NET 10**,
targeting feature parity with [BeipMU](https://beipdev.github.io/BeipMU/), running inside
GPU-accelerated terminals (Kitty, WezTerm, Ghostty) on **Windows and Linux**.

"GPU acceleration" is a property of the terminal *emulator*, not this app. Our job is to emit
rich truecolor/styled text and use the **Kitty graphics protocol** (with Sixel + half-block
fallbacks) for inline images/maps.

## Locked decisions (do not relitigate without asking)

- **Target framework:** `net10.0`.
- **TUI base:** **SharpConsoleUI** (`nickprotop/ConsoleEx`, stable, net8/9/10) — a compositor-based
  framework with split layouts, tabs, resizable/mouse-draggable windows, Spectre-style markup, and
  a **native Kitty graphics protocol** (+ Sixel/half-block) for inline images. Replaced Terminal.Gui
  v2 (which was prerelease with an `[Obsolete]` mid-migration API); the switch is contained to
  `SharpMUTerm.Tui` because `SharpMUTerm.Core` is UI-agnostic.
- **Scripting:** Lua via **MoonSharp** (pure-managed, sandboxed).
- **Inline graphics:** in scope from day one (Kitty Unicode placeholders → Sixel → half-block).
- **Protocols:** aim for all common MU\* protocols. GMCP/MSSP/CHARSET/NAWS/MTTS/EOR via
  TelnetNegotiationCore; **MCCP, MSDP, MXP, and Pueblo are our own app layer.**
- **Config:** fresh JSON schema of our own (worlds hold characters; automation lives in shared
  named trigger sets), versioned with automatic migration between schema revisions.
- **The command line is the F1 composer's editor with the command line's rules laid over it**
  (`InputBarControl : MultilineEditControl`, plus `InputLayout` for the height arithmetic). It was our own
  control for a long time, on the grounds that a command line is not an editor; the maintainer chose to
  rebuild it on the editor once 2.7.8 was in, for undo/redo, word-aware wrapping and the editor's mouse
  handling. What the subclass adds is the part an editor does not do: ⏎ sends (the editor inserts on ⏎
  and declines every modified ⏎, so ⌥⏎ is handed to it as a *bare* ⏎); it grows between `MinRows`
  and `MaxRows` (`MeasureDOM` sets the editor's fixed viewport from the wrapped row count); the prompt is
  a **placeholder** (`PaintDOM` draws it on the first row while the bar is empty; the first character typed replaces
  it), so typed text has the whole row and only the host field's padding is a gutter; and the key table in front
  decides what the editor ever sees. The maintainer asked for that (the prompt used to be a gutter every row indented
  past, ~20 columns of `Corvid · Aetherfall ›`); which bar is armed is still the band, and whose it is the tint. Three things are load-bearing:
  - **Keys are filtered, never passed wholesale.** The editor's table is a document's — ⌃A select-all,
    ⌃C/⌃X straight to the system clipboard through a static helper nothing can substitute, ⌃D duplicate
    line, ⌥↑/↓ move line, ⇥ indent, Esc out of edit mode. None of those may reach it: ⌃C is
    `CopyFocusedSelection`'s through the window's `SelectionManager`, and a claimed Esc is one
    `TryAltEnter` never sees. ⌃A and ⌃X are the bar's own (the maintainer asked for both): ⌃A goes through
    `SelectRange`, because the editor's select-all never tells the `SelectionManager` and ⌃C would not find
    it; ⌃X hands the text to `CutTo` (the app's injectable clipboard) and deletes it only if that took it,
    so a client with no clipboard refuses rather than deleting. ⌃A used to be readline's start of buffer. `IInteractiveControl`, `IMouseAwareControl`, `ILogicalCursorProvider`
    and `ISelectableControl` are **re-implemented** on the subclass so the framework's calls arrive at the
    filtered members, not the editor's.
  - **The wrapped row count is read by reflection** (`GetWrappedLines(int)`), because the public measure
    wraps at the width of the *last* paint and so runs a frame behind every resize. It falls back to the
    public one if the method is renamed.
  - **A full last row gets a row under it**, and the caret is moved onto it. The editor draws a caret at
    the end of a full row one cell past the text, which on a bar as wide as the terminal is off screen.
    `ACaretAfterAFullRowIsOnTheRowBelowIt` reads that off the frame.
  An old behaviour changed with it: past the cap the overflow is shown by the editor's scrollbar rather than `▴`/`▾`.
- **License:** MIT.

## Repository state

**M1 delivered, plus substantial M2–M4 work.** `SharpMUTerm.slnx` builds all fifteen projects on
`net10.0`, with the full test suite passing. In place:

- **Core** — `MarkupLineParser` (MarkupString's `Decoder` with `WithVt`, `WithMxp` and `WithPueblo`, folded into
  `StyledLine`s), styled-line + `ScrollbackBuffer` model (a capped
  in-memory ring plus a **file-backed spill**, `FileScrollbackSpill`, so history deeper than memory is
  paged off an ephemeral per-session cache under `$XDG_CACHE_HOME`; absolute line indices, ranged
  reads capped at `MaxRangeLines`, and any disk failure degrades to memory-only. Emphatically **not**
  the session log — that stays `PlainTextLogSink`/`HtmlLogSink`, opt-in and kept),
  `TcpTransport` (TLS + IPv6), `TelnetSession` (wraps TelnetNegotiationCore — the version is
  `Directory.Packages.props` and is deliberately not restated here),
  trigger/alias/macro engines + `IntervalScheduler`, plain-text + HTML logging, versioned JSON
  config (worlds → characters + shared trigger sets, with migration),
  `Theme`/`ThemeLibrary`, and `WorldSession`/`SessionManager` orchestration.
  - **Automation is live, and that is a push rather than a read-through.** Each engine holds its rules in
    two lists: *configured* (what the active `TriggerSet`s contribute, swapped wholesale by
    `ReplaceConfigured`) and *runtime* (what the Lua bridge's `Triggers.Add` contributed, which a reload
    must not delete). `WorldSession.ReloadAutomation(sets)` re-points all three engines, and
    `SharpMUTermApp.SaveConfiguration` — the single funnel every settings screen commits through
    (`ScreenEdits`) — calls it, so adding a rule on F2 or assigning a set on F5 reaches a *connected*
    session on its next line. It is **not** read-through to the configuration: `Process` runs on the telnet
    read loop and those lists are mutated on the UI thread, so enumerating them there would throw. Reading
    a rule's own fields per match (`Trigger.Pattern` drops its compiled regex on write) is safe and is a
    different thing from reading its membership. A timer's *period* still applies at the next connect —
    re-periodising a running one resets every other timer's phase, and this runs on every committed change.
- **Graphics** — Kitty encoder + Unicode placeholders, Sixel + half-block fallbacks, capability
  probe, and `InlineImagePolicy` — the Kitty → Sixel → half-block → text degradation chain (no UI
  dependency). Inside the TUI the *pixels* are drawn by SharpConsoleUI's `ImageControl`; ours
  supplies the policy, because only the framework's renderer can put an image into compositor cells.
  **Sixel inside the compositor is blocked upstream:** at SharpConsoleUI 2.7.8 (not rechecked at 2.11.1) `IImageRenderer` is still
  `internal` and `ImageControl.ResolveRenderer()` is private, so no Sixel back-end can be injected —
  and the framework ships none. Reopening it needs an upstream PR making `IImageRenderer` public and
  `ResolveRenderer` overridable; nothing on our side unblocks it. `InlineImagePolicy` therefore
  degrades a Sixel-only terminal to half-block explicitly rather than pretending.
- **Scripting** — sandboxed MoonSharp `ScriptHost` (world/output/trigger/alias/timer/gmcp/log), run per
  session by `SessionScripts`. Every rule kind asks for its `script` through one event,
  `WorldSession.ScriptRequested`; the bridge tries a `trigger.add`/`alias.add` id first and then a global
  (dotted) function name, and a missing name is reported once per load. Decisions not to relitigate:
  - **Files come from `<config>/scripts` and nowhere else** (`SessionScripts.Resolve`, ordinal prefix check
    after `GetFullPath`). A trigger set is shared configuration and packages will bring them, so a set
    naming `/etc/passwd` or `../..` is refused out loud. `scriptsRoot:` is the fifth member of the
    `save:`/`logRoot:` family — null by default, so no test and no snapshot runs Lua.
  - **Lua runs on the thread that raised the request**, serialised by the host's `_gate`: the read loop
    for a trigger, the UI thread for an alias or macro, the scheduler for a timer. `world.send`/`print` go
    through the session, which is already safe from those threads. Not moved to the UI thread: a slow
    trigger script would then stall the screen instead of the socket.
  - **A rebuild clears the engines' runtime rules first** (`ClearRuntime`), or a reload doubles every
    `trigger.add`. `SaveConfiguration` rebuilds only when a session's file list changed (`SyncFiles`),
    since a rebuild restarts script timers; ⌃P ▸ *Reload scripts* always rebuilds and re-reads.
  - **Scripts are edited in the composer's script mode** (`ScriptFiles`, Scripting; `SharpMUTermApp.ScriptEdit.cs`;
    `ComposerEdit.Script`; ⌃P ▸ *Edit script…* / *New script…*, the console's ⌃E, `/script edit|new`; the `script-list`
    and `script-edit` views). The files are ⌃P entries (`script:open:<name>`, a family listed only once asked for, map
    find's rule). Names go through `ScriptFiles.Check` and then `SessionScripts.Resolve`; a save is a temp file in the same
    folder and a rename, refused through a link and outside the root. Lines verbatim (no `%r`, no escaping, no spelling,
    line numbers, monospace). ⌃S saves, reloads that character's scripts and says the first error (`file:line`) in the
    header and the console; the editor stays open. Esc keeps unsaved text per file for the run. `package:` scripts open
    read only. The demo saves nothing.
  - **The error's line is one model field, `ComposerEdit.ErrorLine`** (Client `ScriptErrors.LineIn`, the one reader of
    `file.lua:(N,…)`, also behind ⌃P's `! line N`; `ScriptEdit.Said(status)` sets it from a `! …` status naming this file
    and clears it on anything else). The cell editor puts that line on a band (`MultilineEditControl.SetLineHighlight`,
    `ComposeOverlay.ErrorBand`: warn 28% over the well — a syntax token carries a foreground only); the window numbers
    lines in a gutter (`ComposerView.LineGutter`, read off the `TextBox`'s own layout via `ComposerEditor.LineSpans`) and
    flags the line there and with a band over the text (`DrawMarks`). The gutter re-measures only when its digits or face
    change: the editor's layout raises `MarksMoved`, and measuring on each was an infinite layout loop.
- **GMCP and MSDP data is held per session in `GameDataStore`, and three things read it**: the status row's
  meters (`StatusMeter`, F7 ▸ `meters`), ⌃P ▸ *Show game data* (`GameDataOverlay`) and Lua (`gmcp.get`,
  `msdp.get`). GMCP packages are stored by name with objects merged key by key, because IRE and Aardwolf send
  partial `Char.Vitals` updates; MSDP variables are stored as `MSDP.NAME`, so one path syntax with `|`
  alternatives reads both. Payloads over 64 KiB and packages past 512 are dropped at the door.
  - **The client says `Core.Hello` and `Core.Supports.Set` only after the server agrees to GMCP**
    (`OnGMCPNegotiated`, `GmcpHandshake`). Before that a GMCP frame would be the unsolicited-option bytes
    the login rule above forbids. MSDP has no negotiated callback in the library, so `IAC DO MSDP` is
    spotted on the write path and the `REPORT`s follow it.
  - **A meter is drawn only once its value has arrived, and from then its fields are reserved** (value and
    max five cells each, `StatusMeter.Fit` scales past that). A world with no game data costs the row
    nothing; one with it never reflows the row as numbers change.
  - **Each meter has a colour** (`StatusMeter.Colour`, null = `DefaultColour(label)`: hp green, mp blue, mv gold, else the
    accent; no schema bump, absent means default; the one-line form writes ` @name`). Client `MeterColours` turns a palette
    name into a *meter shade* (the mockups' `#4cc38a`/`#5aa9e6`, not web green/blue), `VitalsMeter.Colour` and
    `VitalsTarget.Colour` (`#ff8a65`) carry it, and each host holds it on its own plane: the cell strip and card
    (`VitalsStripRenderer.Ink.For`/`Hold`) and the native gauges (`VitalsGauges.FillFor`) to 3:1 on the pane, the status row's
    label (`StatusMeterInk`) to 4.5:1 on the row. **Low is the warning red in all three** (`WorkspacePalette.Low` =
    `ScreenPalette.Warn` held to 4.5:1, every theme): it was the notice amber, which said nothing beside a gold movement bar.
    F7's meter table has a colour column (`auto` + the highlight palette, typed `#rrggbb` too) in both hosts.
- **Maps** (`Core/Mapping`: `WorldMap`, `MapRoom`, `PathFinder`, `MapStore`). Mudlet's room model (id, area,
  x/y/z, exits by direction and by command, room and exit weights, locks). `MapStore` keeps one file per
  **endpoint** under `maps/` (`MsspCache`'s reasoning), memory-only with no directory, never overwrites a
  newer client's file and moves an unreadable one aside. `PathFinder` is Dijkstra, not A*: coordinates are
  not a lower bound on cost once portals and nudged placements exist, and 10,000 rooms is milliseconds.
  - **Rooms come from `IRoomSource`s** (`GmcpRoomSource`: IRE/Aardwolf via TNC's typed `RoomInfo`, MUME's
    `id` + object exits + `Room.UpdateExits`; `TextRoomSource`: `MapSettings` patterns) into one
    `MapRecorder` per session. Sources raise on the read loop; the recorder applies on the UI thread
    (`Post`), in the same queue as `WorldSession.CommandSent`, which is how it knows the way a room was left.
    `CommandSent` carries player commands only — never the login line or on-connect commands.
  - Maps are written on disconnect, session removal and exit, not per room (`IsDirty`). MXP room tags wait
    for `<!ELEMENT>` (Phase 5a).
  - **The cell map names rooms on the grid when the level fits** (`MapRenderer.Labelling`): the column step becomes
    name + 6 (`[ ] name──[ ]`), the longest name up to 16 at which the whole level fits, the block centred rather than the
    room; else 8 on a grid ≥100 wide; else the plain `[ ]` grid (every test map is narrower than `LabelFromWidth`). The
    exits list is always under the grid, above the legend; the side column is edit mode's inspector only. Edit mode's
    keys are one laddered row at the foot (`KeysLine`, `KeyDrop`); `?` (in `MapEditing.Keys`) opens `/help` ▸ Maps
    (`HelpTopics.MapTopic`), which lists every key.
  - **The map window is a window, not a pane control** (`map:<SessionKey>`, `WindowKind.Auxiliary`, owned by
    the session; `MapRenderer`, Tui). It is drawn from the recorder on `Changed` and whenever its pane's box
    changes (`SyncMapSizes` on `PostBufferPaint`), never fed from a line buffer, so its control lives in
    `_mapControls` and not `_panes`. Its `LinkClicked` is its own and answers only `mux:map:<id>` —
    the output panes' handler never sees a map link, and the map's never sees a send.
  - **Both hosts draw the map from one `MapViewModel`, which carries the colours** (`MapAreaPalette`, Client;
    `MapRenderer` cells, `MapCanvas` native). Each area's colour is picked by a stable hash of its name (FNV-1a,
    so the same area is the same colour every run and in both hosts) from one of two eight-hue sets, dark-pane
    and light-pane (`WorkspacePalette.DarkPanes`), because no fixed hex clears 3:1 on both kinds of theme; every
    entry clears the floor on its themes' reading planes (`MapAreaPaletteTests`), and the cells still pass each
    colour through `Contrast.Legible`. `Areas` lists the drawn area first, then areas reached by an exit. A room
    carries `Up`/`Down` (an up/down exit or stub, or an exit to a room on another level) and `Elsewhere` (the
    other area an exit leads to). The cells draw a one-line legend on the last row from 6 rows up — words go
    first, then names shorten, then areas are counted (`+2`); it never wraps. The window opens fitted (`MapCanvas.Fit`: the
    rooms within 6 steps of the character's, up to a 90 px step, the mockup's) and refits on a new model until the player zooms or pans
    (`Fitted`; a double-click or another level or area fits again); rooms are the mockup's 32 px (`RoomTarget`) wherever the
    step leaves a line between boxes (`RoomSize`: at most 0.56 of a step). It names rooms whenever a step is 40 px or more
    (`NamesFromStep`), the current room always, plus the hovered name on a plate, stairs triangles, a halo on the
    current room and a legend plate. **Names are laid out, not centred blindly** (`Labels`/`LayOutNames`, cached per view):
    the character's room first, then nearest first, each whole (up to `NameMaxWidth`) at the first place covering no room,
    no placed name and no line the map draws, staying between the look buttons and the legend — under, over, beside, else
    pulled aside — then elided to the widest that fits one of those places, else hover only (under `NameMinWidth`). **A
    name never crosses a line** (wave 27): every exit of the view and every area spur is an obstacle (`ExitSegments`, not
    only the room's own or those on screen), tested on the plate as drawn (`PlateOf`) after snapping; `MapNameExitTests`
    lays out the demo streets and a dense 9×9 grid at five panes and five zooms and fails on any crossing.
  - **A speedwalk sends one step and waits for the map to say it arrived** (`Speedwalk`); it goes through
    `SendCommandAsync`, so the recorder sees the step. It stops off the path, on the world's
    `WalkFailurePattern`, after `StepTimeout` with no room, and on disconnect.
  - **Scripts reach the map through `WorldSession.Map` (`SessionMap`)**, and that is the one place the map is
    read off the UI thread: every such read takes `MapRecorder.SyncRoot`, which the recorder holds while it
    changes the map and never while it raises `Changed` (a handler can end in the alias engine, which takes
    the script host's lock). A change a script asks for (`map.walk`, a lock) is posted to the UI thread.
  - **The map names rooms, and is edited by hand in both hosts** (`WorldMap.Rename`/`SetArea`/`SetExit`/`Remove`/…, Core;
    `MapRecorder.Edit(label, touched, change)`, `LinkNext`, `Undo`; Client `MapEditing`, `MapEdit`; Tui
    `SharpMUTermApp.MapEdit.cs`; Avalonia `MapInspector`; the `map-edit` view; `map-level`, `map-area`, `map-find` and `map-mine` show looking up a level, another area, a find and
    a hand-renamed room in edit mode). The cell title is the current room's name,
    and `MapViewModel.Nearby` (each exit and where it leads) fills a side column from 64 cells or the rows under the grid
    from 18. Every edit is a `MapEdit` through `ApplyMapEdit` → `MapEditing.Apply` → `MapRecorder.Edit`, on the UI thread
    under `SyncRoot`, dirty and saved like a recorded room; undo snapshots the rooms an edit touches (10 deep, areas it
    created go too). **Selection is client state per map window and selecting takes the keys** in both hosts (⌃P ▸ Edit
    map, a cell click while editing, the canvas's right-click menu or click), so `SurfaceParityTests` compares
    `MapDigest()`. Cell keys are `MapEditing.Keys`; the ones that need words put a `/map …` command on the command line
    and put back what was being typed once it runs. "Next" on an exit links it to the next room walked into, never its
    own. Deleting the room you are in is refused.
  - **A hand edit is kept from the server** (`MapRoom.HandEdited`, `MapFields`: name, area, exits, position). Each edit
    marks the fields it changed; `MapRecorder` skips those fields on every later report (the rest still follow the
    server), and keeps each room's last report this run (`_served`). **Reset to server** (`MapEdit.ResetToServer`;
    inspector button, menu entry, cell `R`, `/map reset`) clears the marks through `Edit`, so it undoes, and re-applies
    that report at once if there is one; otherwise the next report wins. Undo restores the marks with the room.
    `MapStore` is format 2 (`handEdited` per room); a version-1 file migrates on read, and unknown field names are dropped.
  - **A map window can look at another level or area** (Client `MapLooking`, `MapViewpoint`, `MapLook`; Tui
    `SharpMUTermApp.MapView.cs`; `LookMap`, a `PanelOverlay` callback and a surface action). The look is client state per
    window (`_mapLooks`), handed to `MapViewModel.From(…, look)`, which anchors on the room there nearest the current
    room's x/y and sets `Viewing`, `Levels`, `LevelAbove`/`Below` and `AreaChoices` (64 at most). Looking where you are
    clears it. Walking still targets the real room. Ways in: cell title `▲ ▼ ⌂ here` and legend area links
    (`MapRenderer.LookPrefix`), edit keys PgUp/PgDn/`v`/`h`, the canvas's Up/Down/Areas/Back buttons and ⇧wheel,
    ⌃P `map:level-up`/`-down`/`next-area`/`here`, and `/map level|view|here`. Nearby is hidden while viewing.
  - **A room is dragged on the canvas while editing**: snapped to the grid, one `MapEdit.Move` per drop (the cells'
    ⇧arrows' edit), ghost outline while held; a drag outside editing still pans.
  - **`/map find <text>`** (⌃P ▸ *Find room…* puts it on the command line) lists up to 20 rooms by name, then area, as
    chrome lines in the session window with `/walk <id>`, and points the map at the first.
- **Sound** (`Core/Media`: `MediaCommand`, `MediaQueue`, `MediaCache`, `IAudioOutput`). MCMP's
  `Client.Media.*` is read with TNC.Gmcp's typed records into `MediaCommand`s (`WorldSession.MediaReceived`),
  and one `MediaQueue` per connection applies the specification's rules — priority halts and refuses lower,
  a key replaces a different file, music continues unless told not to, an empty stop ends everything — then
  drives an `IAudioOutput` the host supplies. MSP becomes the same `MediaRequest`s, flagged `Exclusive` for
  its one-sound-at-a-time rule. **`MediaCache` is where server text meets the disk**: http(s) only, relative
  names with no `..`, four extensions, per-file and per-world caps enforced while reading, files named by a
  hash of their URL; with no root it fetches nothing (the `mssp:` rule). A stop that arrives while a file is
  being fetched cancels it.
  - **The device is `SharpMUTerm.Audio`'s `DesktopAudio`** (SoundFlow 1.4.2 over miniaudio, plus NVorbis,
    because miniaudio reads no Vorbis: an OGG is decoded to a WAV in memory first). It reaches the app as
    `ClientHost.Audio`, a *factory*, null in a test, a snapshot and the parity harness; the app calls it on
    the first media command, never at start. Opening a device can print on stderr (ALSA, JACK), which in a
    terminal paints over the frame, so `TryCreate` points fd 2 at `/dev/null` while it opens. Playback is
    verified only against a PulseAudio null sink on Linux; nobody has heard it on Windows or macOS.
  - **`Client.Media 1` is advertised only when something can play** (`WorldSession.PlaysMedia`, read at
    connect): a host with a device and F7's `game sound` on. A game that checks first then sends nothing.
  - **Captions are chrome rows** (`AppendWindowLine`), not session lines, so they reach no transcript, no
    trigger and no restore log. With no device they are the only thing a sound becomes.
  - **⌃P ▸ Mute is per run and never saved**; F7 is the setting. The `♪ muted` status cell is volatile
    only by keystroke, so it needs no reserved width. The cache is `MediaCache.DefaultRoot`, beside the
    scrollback spill under the platform cache folder, not beside `config.json`.
  - **MSP triggers are read only on a connection that agreed option 90** (`MspTrigger`,
    `ITelnetSession.MspChanged`): a whole line `!!SOUND(…)`/`!!MUSIC(…)` becomes a `MediaCommand` and is taken
    out before the triggers; anywhere else it is text a player typed. The library's `MSPProtocol` is
    registered only when `PlaysMedia` is true (`TelnetSessionOptions.PlaysMsp`), because registering it is
    the statement that this client plays sound; otherwise the server's `WILL MSP` is refused. Its two
    callbacks raise `MspChanged`.
  - **A trigger can play a local sound** (`TriggerActions.Sound`; Core `TriggerSound`, `WorldSession.SoundRequested`; Tui
    `PlayTriggerSound` in `SharpMUTermApp.Sound.cs`; F2 `sound`, field 11, `TextRule.Sound`; the window's list editor adds
    Choose… and Play, `SettingsForm.PlaySound`). A full path or `~/…` with one of `MediaCache.Extensions`, nothing fetched,
    or a **built-in sound by name** (`BuiltInSounds`, Core: Kenney's Interface Sounds 1.0, 100 OGGs, CC0, embedded as
    `sound/<name>` resources, `Media/Sounds/README.md`). A name is looked up whole, ignoring case, never made a path; it is
    played from memory through `IAudioOutput.Play(Stream, name, start)`, so nothing is written to disk and every package
    has it. The field's `Suggest` is the names: F2's dropdown (`DeclaredFields.Item`), the window's editable combo.
    It goes straight to the device, not through a `MediaQueue` (no server rules apply), at master × sound level; F7's
    `game sound` does not silence it (that is the world's), ⌃P ▸ Mute does. One voice per file: a repeat restarts it. A
    missing or unplayable file is said once a run in the message log. F2's editor folds `set` onto its heading row only
    when a short pane still overflows after compacting, so taller frames are unchanged.
- **Packages** (`Core/Packages`: `PackageManifest`, `PackageArchive`, `PackageStore`; Tui `PackageScreen`,
  `ListOverlay`, `SharpMUTermApp.Packages.cs`). A `.zip` with `package.json` (id, name, SemVer version,
  `games` as `host[:port]`, `*.host` or `*`), `sets/*.json`, `scripts/**.lua`, `media/**`; anything else is
  listed as left out and never extracted. **The archive is server text meeting the disk**, so `Read` refuses
  traversal, absolute and backslashed names by never reading them, and counts sizes while decompressing
  (archive, total, per-file, per-text-file, entry count). Decisions not to relitigate:
  - **Package sets are never in `config.json`** (`AppConfiguration.Packages` is `[JsonIgnore]`) and are not on
    F2–F6. `ResolveTriggerSets(character, world)` appends the enabled ones for that world *after* the
    character's own, so an update replaces them wholesale and never touches the player's edits; `c` on F10
    copies them into the player's sets to edit. The only thing saved is `DisabledPackages`.
  - **The review is the consent step**: nothing is written until ⏎, and it leads with what can act as the
    player (rules that send, scripts that run). Downloads are https only, capped while streaming. The review is one
    `PackageReviewModel` (Client) drawn by both hosts, and F10 itself is declared in Client
    (`BuiltInSettings.Packages`); see *F10 is a package manager page* under the native settings window.
  - **Scripts are `package:<id>/<file>`** and `SessionScripts` resolves them only under that package's
    `scripts/`, through `PackageStore.ResolveScript`. They still need the scripts root, like any script.
  - One folder per package (`packages/<id>/`, beside `config.json`), swapped in through a `.id.new` staging
    folder; a snapshot's store has no folder and writes nothing. F10 is claimed (`opens Packages`); GNOME
    Terminal may take it for its menu, so ⌃P ▸ *Packages* is the way in that always works.
  - **A `ListOverlay` is as tall as its lines *wrapped*** (`ListOverlay.Rows`, measured by the framework's own
    `MarkupControl.MeasureDOM` at the modal's inner width), not as its line count: F10's header wraps at 80 columns,
    and counting lines made the modal a row short, so it scrolled its close key out of sight at 80×24. F10 always
    emits its two confirm rows (blank when idle), so the modal sized once at open still fits a confirmation.
  - **A consent screen's keys are pinned, not scrolled** (`ListOverlay.Open(footer:, scrollKeys:)`): the body goes in a
    `ScrollablePanelControl` and the footer rows are a sticky-bottom control, so a body taller than 80×24 scrolls under
    them (↑↓ PgUp PgDn Home End, answered before the caller's key handler). The import review uses it (`ImportReview.Footer`:
    passwords question + keys); `Lines` is body then footer. So does the package review (`PackageScreen.ReviewFooter`: a rule,
    then ⏎ install · ↑↓ scroll · Esc cancel laddered, the "nothing is written" note only where it fits); a modal with a
    footer stops 4 rows short of the desktop, so the command line stays in view at 80×24.
  - **The index** (`PackageIndex`; ⌃P ▸ *Browse packages*, `b` on F10) is `{"packages":[…]}`, each entry a
    manifest plus an https `url` and a `sha256`, at `AppConfiguration.PackageIndexUrl`. **It is fetched only
    when the player opens it, never at start.** An entry that breaks a rule is dropped and counted, not
    fatal to the list. The archive is checked against the entry's SHA-256 *and* its id and version before
    the review opens, so the review is never shown for bytes the index did not name. The focused window's
    world (its session's, else its owner's, never `_active`) sorts its own packages first; a `*` package does
    not count as the world's own. The default index repository does not exist yet.
- **Worlds and automation can be imported from MUSHclient, Mudlet and TinTin++** (`Core/Import`: `ClientImport`,
  `MushclientImport`, `MudletImport`, `TinTinImport`, `ImportPlan`; Client `ImportReviewModel`/`ImportReviewSession`;
  Tui `SharpMUTermApp.Import.cs`, `ImportReview`; Avalonia `ImportReviewView`; `/import <path>`, ⌃P ▸ *Import from another
  client…*, the welcome's last row; the `import-review` view). Formats: a MUSHclient `.mcl`, a Mudlet XML package or
  profile save, a Mudlet profile folder (newest `current/*.xml` plus its `url`/`port`/`login`/`password` files), a
  `.mpackage`/`.zip` (read in memory, never extracted), and a TinTin++ script. Decisions not to relitigate:
  - **The file is untrusted text meeting the configuration.** Read by sniffing content, not the extension; XML with no
    DTD and no resolver; bounded (16 MiB, 5,000 rules, 100 worlds, 4 KiB a field, 512 zip entries, depth 32). A rule
    that cannot be carried over exactly is skipped and listed with its reason (`ImportSkip`), never approximated: script
    code (Lua, VBScript, a MUSHclient `script=`, a Mudlet chain or colour trigger, a TinTin `#` command in a body) is
    listed as left out and never executed; a rule whose command survives keeps it and lists its script as a `part`.
  - **Nothing is written before ⏎, and nothing is overwritten.** `ImportPlan.For` decides on the client's thread what
    is new: a world at an existing endpoint gains only characters it lacks, a clashing name gets ` (2)`, and the rules go
    into one new set `Imported from <client>` (suffixed if taken), listed on the *new* characters only. `Apply` re-plans
    and refuses if the configuration moved since the review. Saved through `SaveConfiguration`.
  - **Passwords are off unless asked.** The review says how many the file holds; `p` (the window's check box) stores
    them on the new characters, which the vault then takes. They never appear in a model, a notice or a log.
  - **The review is the package review's shape**: `WHAT CAN ACT AS YOU` first, then `WHAT IT ADDS`, then `LEFT OUT (n)`;
    one model drawn by `ImportReview.Render` (cells, a `ListOverlay`) and the native card (`SurfaceCatalog.Import`).
  - **`ClientHost.FilePicker` (`IFilePicker?`, required)** is the window's native open dialog; null in the terminal and
    headless, where ⌃P puts `/import ` on the command line instead. `--plain` answers with `/import yes|no|passwords`.
  - Not done: Potato and BeipMU (formats not verified), MUSHclient time-of-day timers and colour-changing triggers,
    Mudlet multi-line/colour/chain triggers, TinTin `#regex`/`#if` blocks.
- **The shared client shell** (`SharpMUTerm.Client`; `ContributionRegistry`). UI-agnostic, references Core only
  (`ClientAssemblyTests` fails on a SharpConsoleUI or Avalonia reference). The registry holds six kinds —
  commands, panels, settings sections (field descriptors only), status cells (reserved width, drop order),
  overlays, output decorators — each with a stable id unique within its kind and an owner (built-in or a
  package id, so `RemoveOwnedBy` takes a package's contributions with it). Order is registration order unless
  the kind defines one, ties by registration. Only **commands** are live so far:
  - **⌃P's catalog is the registry's.** `BuiltInCommands.Register` (Client) says what each entry is called,
    its group, its key per host (`KeyHint`, `HostKey.Newline` resolved from `HostKeyGlyphs`) and when it is
    offered; the work is the Tui's `RunBuiltInCommand`, handed in as `run`. `CommandPalette`, the pointer menu
    (`AddCommands`, key from the contribution) and `DispatchCommand` all read `SharpMUTermApp.Contributions`.
    Entries generated from live state (characters, windows, panes, settings screens, the send group) are a
    `CommandFamily` owning an id prefix; a single command's id may not fall under one. Dispatch ignores
    availability (a rail row or the other half of a stateful pair still runs). A new ⌃P command is a
    contribution in `BuiltInCommands` plus a case in `RunBuiltInCommand`; Core's `CommandCatalog` keeps only
    `CharacterCycle`.
- **⌃P's ranking and grouping are the Client's, so both hosts list the same rows** (`CommandPaletteModel`,
  `FuzzyMatch`, `RecentCommands`, `KeyGlyphs` in `Client/Palette`; the Tui only draws, `CommandSurfaceRenderer`).
  Core's `CommandMatcher` is gone. The surface is called *Command palette* everywhere (title, the native header's
  search box, its automation name), and the group of output commands is `OUTPUT`. Decisions not to relitigate:
  - **Matching is subsequence, word by word, in order**, scored per character: +1 matched, +8 at a word start,
    +6 straight after the previous match, +4 on the first character, −1 per skipped character (−4 at most
    per gap), +20 when the title starts with the whole query. Each word is aligned by dynamic programming,
    falling back to the earliest-ending alignment. **A query word of `FuzzyMatch.StrictLength` (5) letters or
    fewer must start at a word start and continue in runs or at word starts** (`layo` no longer finds "Clear
    window, say you"; `scene` no longer finds Import or Packages); a longer word may match as any subsequence. A title match always
    lists above a match on the detail, the key or the group's name; ties keep catalog order. Groups keep
    their headers but are ordered by their best entry, so the best match is the first row.
  - **An empty query lists RECENT, then SUGGESTED, then the groups**, each entry once. SUGGESTED is read off
    `CommandContext` flags alone (selection → copy and make-a-trigger, frozen, scrolled back, walking,
    zoomed, clashes) — not a guess at habit, which is RECENT's job. ⌃P refuses over the composer and the
    settings screens are modal, so there is no "screen open" mode for it to adapt to.
  - **Recents are in memory for the run** (eight, newest first, `SharpMUTermApp._recentCommands`). The only
    view state that outlives a run goes into `config.json`, and which menu entries were clicked is not
    configuration; command-line history, the nearest relative, is in memory too. Recorded when chosen on ⌃P
    (`CommandPalette.Commit`, `RunFromPalette`), never on a key or a rail click.
  - **A `CommandItem` carries `Key` and `Detail` apart from `Subtitle`**; `Subtitle` stays the joined line
    for the pointer menu and the tests that read it. Keys are shown through `KeyGlyphs.Normalize`, so the
    host's `Alt+⏎`/`Ctrl+⏎` read `⌥⏎`/`⌃⏎` in the column while `--help` keeps the words. The key column is
    right-aligned at the widest key; a narrow surface drops the detail, then elides the title, never the key.
  - **The cell palette is as tall as what it lists** (`CommandPalette.FitHeight`): the whole catalog's height (capped above
    the command line) while the query is empty, the matching rows' once something is typed, at least `FilteredMinHeight` (10)
    and never taller than it opened; the top edge stays put, so the prompt does not move.
    **Its rows scroll in a panel of their own under the prompt** (`_list`, the window `IsScrollable = false`), and every
    ↑↓/PgUp/PgDn scrolls the least that shows the selected row (`KeepSelectionInView`; the first entry goes to the top, an
    entry under a heading brings the heading). The window used to scroll as a whole, taking the prompt with it, and nothing
    followed the selection off the bottom. A catalog taller than the palette widens it a column for the bar. The
    `menu-scrolled` view; `PaletteScrollTests` and the window's `NativePaletteTests.ArrowingThrough…` read every step.
  - **Clashes come from `MacroKeys`, never a second table** (`KeyClashes`, Tui). `ClaimedBy` (a global
    shortcut: the client wins, `Verdict` already says Taken) and `YieldedBy` (what the main window does with a
    chord only after `DispatchMacro` declined it: the binding wins, a warning). `YieldedBy`'s list mirrors the
    window chain below `DispatchMacro` and the bar's key table, and must move with them. Two bindings on one
    chord resolve as `MacroEngine.Resolve` does — the first answers even disabled. F4 marks a binding that wins
    with an amber `△` (`ScreenPalette.Caution`) in the key's own well, a loser with `▲`, and says which side
    wins in the footer; ⌃P lists `Key clashes (N)` only while N > 0, and it opens F4.
- **Tui** — **SharpConsoleUI** app: a `TabControl` of output windows (main + trigger-routed **spawn
  windows** + web view, with unread badges), each a `MarkupControl` in a `ScrollablePanelControl`
  viewport (PgUp/PgDn, Shift+↑/↓, ⌃Home/⌃End, wheel; unread badges count output arriving below a
  scrolled-back viewport), fed StyledLine → Spectre-style
  markup via `MarkupFormatter` (clickable `[link=…]` MXP/Pueblo/web spans); an `InputBarControl`
  command line (wrapping, auto-growing, per-window drafts, plus an optional per-window second bar),
  status line, `Ctrl+Q` quit, per-pane NAWS (every connected session is told its own pane's output
  rectangle, on every resize and layout change, rate-limited to four writes a second with a trailing
  flush). The tab/pane set is driven by the tested `Core.Workspaces` model, with **splits** (a thin
  single-cell divider column side by side; stacked, a divider row only where nothing else marks the
  boundary — see *No divider row where a tab strip or a strip panel already marks it* below) and the **connection rail** now rendered as well — and **clickable**: a world,
  character or window row switches to it, dispatched through the rail control's *own* `LinkClicked`
  (never the output panes' handler, so a world cannot drive the client's UI from the wire).
- **Panes come back after a restart, and the log that does it is keyed by *window*** (`RestoreLog`,
  Core; `restore/` beside `config.json`, one `0600` file per window, 500 lines each). This is the third
  thing in the repository that puts session text on disk and it is none of the other two: the spill is
  an ephemeral cache purged next launch, the transcripts are opt-in files a user keeps, and this is a
  small bounded tail nothing but startup reads. **It cannot be built on `WorldSession.Scrollback`** — a
  spawn window's lines never go there (`ProcessOutputLine` raises `SpawnLine`, and a gagging capture
  rule keeps the line out of the transcript entirely), so a session-keyed restore refills the main
  windows and leaves every channel pane empty, which is the exact failure it exists to remove. It is
  therefore fed from the shell, at `OnLine`/`OnSpawnLine`, and **not** from `AppendWindowLine`: that
  seam also carries the client's own chrome and the restore *replay*, so logging there would have each
  launch re-record its own history. Payload is `StyledLineCodec`, not markup, so the game's colours and
  a span's interaction survive and the current theme still renders them. Appends flush to the OS per
  line (a crash loses nothing; there is deliberately no `fsync` per line), the bound is in **lines**
  and never bytes, and space is reclaimed by compaction — a byte-range copy through an atomic rename.
  Restored content is closed off by one `RestoreBarRenderer` row and the lines themselves are left
  alone. Restoring 3,000 lines costs ~18 ms before the first frame. `restore:` is the third member of
  the `save:`/`logRoot:` family — **null by default, so no test and no snapshot owns one**.
- **`⌃F` searches the output the client is holding** (`OutputSearch`, Core; `SearchPrompt`/`SearchSurface`
  + `SearchBarRenderer`, Tui). A modal results surface — the `⌃R` idiom, and the same pure-prompt/host
  split — over the pane buffers, with `⌥E` for regex, `⌥A` to widen from the focused window to every
  window, `⏎` to go, and `⌥G` to walk to the next hit. Decisions worth not relitigating:
  - **What is searched is the pane buffer**, not `WorldSession.Scrollback` and not the file-backed spill.
    `RestoreLog`'s reasoning one layer over: a spawn window's lines reach neither, so a session-keyed
    search would find nothing in exactly the windows people search hardest. The bound is *stated* —
    `12 found · 4,812 lines held` — so a reader who cannot find an old line sees why rather than
    concluding the search is broken.
  - **Only windows a pane holds are searched**, `Workspace.WindowsFor`'s rule and for its reason: `⏎`
    takes the reader to the hit, and `ActivateWindow` refuses a window no pane holds. `_lines` is wider
    than the workspace deliberately — `RestorePreviousSession` buffers a restore log the workspace cannot
    place under its own id, so its pane refills if that channel speaks again — and such a window has no
    `WorkspaceWindow` to be titled from, so `WindowTitle` handed back the raw
    `spawn:24:World|Character:Target` id. That was the reported "the results take up a small amount of
    room": a sixty-cell window column of blank against a twenty-cell result. `GoToSearchHit` now honours
    `Activate`'s answer as well, rather than inserting its bar into a buffer nothing paints.
  - **Both dimensions are the room there is.** There is no unfiltered list to size to — an empty query
    matches nothing — so the width used to be measured against the only content an empty surface has,
    which is its own footer, and the surface opened at eighty-odd cells on any terminal while eliding
    every result to fit a window sized by a key hint. The height always took the desktop; the width does
    now too. `SearchPrompt.MaxLabelWidth` bounds the window column on top of that, because a title is not
    this client's text to trust and every row is padded to the widest one.
  - **`PaneLine.Plain` is held, not derived.** Matching runs over the visible text so a colour change
    mid-word cannot split a match and `#ff0000` cannot find every red line (`UrlDetector`'s rule, one
    layer down) — and it is computed once at append, because the surface refilters over every line of
    every window on every keystroke. Chrome rows carry none, so a search cannot find its own bars.
    It is the line's span text (`StyledLine.Text`), not the stripped markup: the `▌ ` a highlight rule draws
    is markup only, so `^\[public\]` matches in ⌃F and in F2's live test as it does in the engine.
  - **Case is ignored in both modes**, matching `HistorySearch`; `(?-i)` is the way back, which is why
    there is no third toggle. An invalid pattern is a *state* (a regex is unparseable most of the time it
    is being typed), and there is a match timeout, because this runs on the UI thread per keystroke.
  - **`⏎` goes through `Activate`**, the one activation path, so a hit in a background pane brings the
    pane, the tab and the session forward together rather than scrolling something nobody is looking at.
    One bar client-wide; `⌥G` moves it rather than leaving a trail.
  - **`⌥G` removes the bar before re-running the search.** The bar is itself a row, so a search run
    around it returns indices in a buffer about to lose one and every hit below it lands a row early.
  - **Escape does not clear the bar.** A claimed Escape does not set `_escapeAt`, and `TryAltEnter` pairs
    an unclaimed one with a following Enter to make `⌥⏎` — binding it here would break the newline chord
    for as long as a bar was on screen, which nobody would connect to search.
  - **There is no backward chord, and that was measured.** `⌥⇧G` would decode (`ProcessEscape` reads
    Shift out of `char.IsUpper`), but kitty writes it as `CSI 103;4u` — a kitty-keyboard-protocol
    sequence `DispatchCsi` drops. `⌥⇧1`'s story one letter over; a decode test is not an arrival test.
  - **Two kinds of client chrome now live in the line buffers**, so `InsertChromeRow`/`RemoveChromeRow`
    are the one place that fixes up everything indexing into one — the freeze point, the pending
    boundary, the activity bar and the search bar move together or none of them do.
  - **A bar's rule is sized to its pane** (`BarRule.Fit`): each bar's `Bar` closure reads `BarWidth(windowId)` (the
    viewport width) when drawn, the label elides before the rule shrinks, and `SyncChromeBarWidths` (on
    `PostBufferPaint`) redraws a window's bars in place when its width moves. Width 0 (not arranged) draws 48 cells.
    ⌃F's footer is a drop ladder (`SearchPrompt.HintLadder`), so the surface fits from 44 columns.
  - **⌥H searches older history too** (`ScrollbackSearch`, Core; `SharpMUTermApp.DeepSearch.cs`; `ScrollbackViewModel`,
    Client; `ScrollbackViewSurface`, Tui; `ScrollbackView`, Avalonia; the `search-older` and `search-history` views). Only
    a session window has any: its session's `ScrollbackBuffer`, ring and spill, walked newest first in ranged reads of
    `MaxRangeLines` off the UI thread (inline headless, so frames are deterministic), cancelled by the next query or by
    closing, `OutputSearch.Match`'s timeout per line, at most 500 hits. Lines the pane still holds are skipped by
    reference (a session window's `PaneLine.Source` is the ring's instance). Older rows list after the pane's, their
    window column saying how far back (`SearchModel.AgeLabel`: `1.6k lines ago` — the scrollback keeps no clock) and the
    pane's rows `here` (`SearchModel.LabelFor`, both hosts). **Both counts are one row** (`CountText`: `this window 3 of 39 ·
    older 4 of 6,000`, `older 2… 1,200 of 6,000 read` while it reads; `OlderFound`/`OlderSearched`/`OlderTotal`); the note
    says only what is not a count (an error, captures keep no older history). ⏎ on one goes to the pane if it holds the
    line, else opens the **history view**: a modal page, every move a ranged read, never inserted into a pane buffer. ⌥G
    stays pane-only. The wheel moves the page F7's lines per notch in both hosts (`ScrollbackViewModel.Wheel`; cells via `WheelHistoryView` ahead of the overlay check). **The page size is the model's** (`ScrollbackViewModel.PageRows`, from `PageRowsFor(rows, columns)` at
    open: the modal ends above the command line, 13 at 80×24, at most 20), title and position on two rows below 100 columns
    (`TwoTitleRows`), keys pinned with `ListOverlay.Open(footer:)` (`KeysLadder`); the window reads the same page. It opens
    **centred on the hit** (`TopFor(…, page)`, clamped at the ends), and `Role(line)` makes the `ContextRows` (3) either side
    context: body ink behind a `│` in cells, a rule in the window; the rest of the page muted/dim. The demo's history is
    stamped 18:00–22:59 and only moves forward (`DemoHistoryStamp`).
  - **⌥H is offered on the status line, not in a modal, only while the pane cap trimmed what ⌃F searched**
    (`SearchModel.OlderLines`/`OlderSource`/`OffersOlder`: a query, ⌥H off, and the session scrollback holding lines the pane
    does not). `OlderHintLadder` is four rungs, all starting `⌥H`; the cells take the longest that fits beside the count
    (`NoteFor(room)`, chord in bold accent), the window shows the first in words, accent, and a click on it is ⌥H. Nothing
    trimmed, nothing said. `FooterFitTests` pins the offer and the count on one row at 80×24.
  - **The demo scene loads with `_watching` off.** It pours a spawn window's whole history in before the
    first frame, and every line would otherwise count as missed — so any frame that later made such a
    window visible carried an activity bar reporting the client's own setup as news.
- **A pane's output can be selected with the mouse and copied with `⌃C`, and almost all of it is the
  framework's** (`MarkupControl.EnableSelection`, shipped since 2.5.14 and **off by default**).
  Drag, double-click word, triple-click line, drag-autoscroll through the `ScrollablePanelControl` each
  pane already sits in, one-selection-per-window arbitration and a wrap-aware copy all come from the
  package. This is the rare case where the answer was to *switch something on* rather than build it; what
  had to be ours is the colour, the clipboard, and what happens to a selection when the buffer moves.
  - **The terminal's own selection cannot do this job, which is `UrlDetector`'s argument one layer over.**
    Under `?1003` — which this client needs for the wheel, tab and rail clicks and pane drag-and-drop — a
    plain drag belongs to the application, and the emulator's escape hatch (kitty's ⇧-drag) selects a
    terminal **row**: on a vertical split that row crosses the divider into another pane's output, and
    since a pane is narrower than the row a logical line wraps and comes back with newlines injected at
    the wrap points. The framework's copy walks the painted cells and breaks a line only where a row is
    not a soft-wrap continuation. There is no partial retreat from `?1003` that keeps the wheel.
  - **The selection band is one pair per theme, and for a different reason than `ReadingPlane`'s.** There
    it is cost; here it is meaning. A pane's plane already says whose connection this is (hue) and where
    the keyboard is (luminance), and a selection is neither — it is the client answering a gesture being
    made *now*, in exactly one pane at a time, so a highlight that changed colour with whose pane it
    landed in would report a fact nobody asked about. `WorkspacePalette.SelectionBand` is `ReadingPlane`
    pushed *further* in the direction of travel — brighter on a dark theme, darker on a light one — then
    leaned toward `Theme.Prompt`, the same anchor `ArmedBand` uses. It is held to a **fill** floor against
    every plane a pane can wear (1.5:1) and `SelectionInk` to `Contrast.Floor` on the
    band, which matters more here than anywhere: the highlight replaces the world's *foreground* too, so
    that one ink is what all selected output is read in.
  - **The clipboard writer is caller-supplied and null by default** — the `save:`/`logRoot:`/`openUrl:`
    family, and here it also buys a *single* copy path. The framework's own ⌃C writes straight to the
    system clipboard through a static helper no caller can substitute, so a test run would replace
    whatever the developer had copied and the one path that could not be injected would be the one under
    test. `CopyEnabled = false` on the pane controls and the chord is answered by
    `SharpMUTermApp.CopyFocusedSelection` instead; `Program` supplies `ClipboardHelper.SetText`, which
    covers OSC 52 *and* the platform tool, so a copy lands locally and over ssh alike.
  - **⌃C is claimed in the main window's key chain, not in `MacroKeys.AppShortcuts`.** A global shortcut
    runs ahead of *every* window including the composer, whose `MultilineEditControl` has its own ⌃C and
    is a real editor. Being in the chain also puts it after `DispatchMacro`, so a macro bound to ⌃C wins —
    the same relationship ⌃←/→ has with pane selection, and the reason `Verdict` needs no special case.
  - **A selection is dropped whenever the rows under it move, and the clear belongs in `FeedRange`** — the
    one function that actually replaces a pane control's content. `RepaintPane` is *not* the only caller:
    `BuildFrozenContent` feeds both halves of a frozen pane and `ToggleFreeze`'s thaw branch pours the whole
    buffer back, so clearing at the repaint site alone left freeze and thaw re-feeding under a live
    selection. The thaw is the case with teeth — freezing leaves the live control empty, so a stale anchor
    merely yields nothing, while after a thaw the rows exist again and ⌃C hands over real text nobody
    dragged across (`FreezingAndThawingDropsTheSelectionRatherThanReAnchoringIt` copied `The Grand Plaza…`
    before this moved). **`MarkupControl.SetContent` does not clear a selection** — only its append path
    does (`OnContentAppended`) — so this cannot be left to the framework.
  - **The copy asks the window's `SelectionManager`, never the focused pane.** That manager owns the one
    active selection and clears the previous owner when a new one starts. The focused pane is the wrong
    question: pane selection moves on ⌃arrows, ⌃O and a tab click, and a press in a pane's *body* moves
    none of them — so a drag in the pane beside the focused one left the copy looking elsewhere and
    reporting `nothing selected`, which reads as a feature that does not work. It also retires the special
    case for a frozen pane: one selection, one owner, whichever control that is.
  - **A pane id and a window id are different namespaces that are both strings**, and this is where that
    bites: `PaneOutputRects` is keyed by *pane*, while `SimulatePaneDrag` and `PaneSelection` take a
    *window*. `PaneWindows()` maps between them, and exists because a test that passed a pane id to the
    drag seam selected nothing — indistinguishable from the feature being broken.
  - **`NewPaneControl` is the one place a pane's control is made**, and it exists because enabling
    selection on `PaneContentFor` alone left the **main** window — the pane most people are looking at —
    unable to select anything. That control is built in the constructor, before a workspace exists; every
    other one is built on demand. Two creation paths, and the trap announced itself immediately.
  - **`SimulatePaneDrag` is the test seam**, for `SimulatePaneClick`'s reason: the framework registers its
    driver-mouse handler inside `Run()`, which no test calls. The drag flag rides *with* the button flag,
    because SGR encodes motion-while-held as `Button1Pressed | Button1Dragged` and a seam sending the bare
    form would exercise a path the terminal never produces. The `selection` view is the frame, and it is
    in `FrameContrastTests`' list — a colour nothing renders is a colour nobody checks.
  - **The copy is the framework's, spaces at a wrap included.** Through 2.7.8 its copy closed up the spaces
    a word-wrap broke at (`runs onpast`) and a `SelectedText` of ours re-parsed the line by reflection to put
    them back; 2.11 fixed it upstream and that is gone. `PaneCopyTests` holds the framework to the fix.
  - **Not fixed, and known**: chrome rows live in the same buffer and are selectable (a terminal selection
    would take them too); OSC 52 caps at ~74 KB and `Osc52.BuildSequence` returns null past it, so a very
    large copy lands locally and **silently** does not travel over ssh; GNU screen has OSC 52 disabled
    upstream; tmux needs `allow-passthrough on`. The Windows mouse path is a separate ad-hoc parser in
    `NetConsoleDriver` and nothing here can verify it — treat Windows drag-select as unproven.
- **The command line can be selected and copied too, and it joins the panes' one selection rather than
  adding a second** (the editor's own selection, registered with the window's `SelectionManager`; the
  `input-selection` view). ⇧←/→ and ⇧Home/End extend from the caret through the same moves the bare keys make; a drag or a
  double-click does it with the mouse; typing, paste, Backspace and Delete replace what is selected; any
  bare move drops it. ⇧↑/↓ stay the scrollback keys, so a selection across rows is ⇧Home/End, ⌃A or the
  mouse. ⌃X cuts it.
  The bar registers with the window's `SelectionManager` exactly as a pane's `MarkupControl` does, so
  starting a selection in one clears the other and `CopySelection` needed no change at all — **do not give
  the bar its own ⌃C path**. The band is `WorkspacePalette.InputSelectionBand`: `SelectionBand`'s recipe
  stepped off the *armed input band*, because the pane band measured against the bar it sat on was 1.7:1.
  A bare Pressed elsewhere mid-drag is a new press (`PaneDragTracker`'s auto-repeat rule).
- **History recall is per character, per bar** (`SharpMUTermApp._histories`, keyed by `HistoryOwner()` and
  `InputBar`). The owner is resolved the way the bar's colour is — `SendTarget`, else the window's recorded
  owner, never `_active` — so a disconnected character keeps their list and gets it back with their window;
  an unowned window (the web view) shares the empty key. A global list put the line just sent to one
  character under ↑ in another's window, one ⏎ from misdelivery. ⌃R says whose list it is showing.
- **Coming back to a window you were not watching leaves a bar where you left off, and that covers two
  different absences.** The *window* one is `NEW` and is the common case: a line lands while the window
  is not `Workspace.IsCaughtUp` — visible **and** at its live tail — and `_missedFrom` records the index
  of that first line, exactly, at the moment it happens. `MarkMissedLines` draws it when the window is
  caught up again, from the only two places that can make it so (`Activate`, and `SyncScrollbackState`,
  where every scroll route lands). Three things not to relitigate. **`IsCaughtUp` and not `IsVisible`**,
  because that is already the unread badge's rule and one fact behind both means a badge showing a count
  always has a bar under it saying where the count begins — "the badge said 3 and nothing said which 3"
  was the report. **The reveal is only for *arriving*:** a pane bottom-anchors, so a deep absence's bar
  is drawn far above the fold and nothing on screen would change without the jump — but ⌃End is an
  explicit *take me to the live tail*, and scrolling somewhere else in answer to it is the "attention on
  one pane, keystrokes to another" defect wearing a different hat (`CtrlEndGoesBackToFollowingTheLiveTail`
  is the pin; the pane is re-pinned after the insert instead, because a whole-buffer re-feed leaves the
  offset a frame behind and the newest line would blink off screen). **Nothing accrues before the
  constructor finishes** (`_watching`): until the workspace is laid out, "not visible" means "no pane
  built yet", and `RestorePreviousSession` pours a previous run through the same seam into windows that
  already sit under a `RestoreBarRenderer` bar.
  - **The bar retires on three conjuncts, and the third is a floor in time.** At the live tail, one input
    since it was drawn, **and** `TextSettings.ActivityBarSeconds` elapsed (F7 ▸ ACTIVITY, default 30, `0`
    is the old behaviour exactly). Two were not enough: a shallow absence leaves the pane at its tail, so
    the next keystroke took the bar a second or two after it appeared. Time and not keystrokes because
    that is the unit the complaint was in — a raised input count is an hour on a quiet character and
    three seconds on a busy one. It is a **floor, not a timer**: nothing fires on its own, so the bar
    goes on the first of these checks after it passes, and an untouched client keeps its bar. Measured
    off the app's existing `TimeProvider`, so tests move the clock rather than racing it, and
    `AwayDividerTests` sets the floor to zero so each suite asserts one rule.
- **Coming back to the terminal leaves a bar where you were** (`AwayBarRenderer` + `TerminalFocusWatcher`,
  Tui). The *other* absence, and the harder one, because a terminal reports focus-in and not focus-out —
  so this boundary is reconstructed from the input before the last, where the window one above is
  recorded forwards. Where a window has both, the **older wins**: a reader who typed after lines landed
  in a window they could not see has a terminal boundary at the end of that buffer, claiming they missed
  nothing, and the window's own boundary knows better. Still one bar per window.
  Third of the boundary bars, and it earns its row the same way `FreezeBarRenderer` and
  `RestoreBarRenderer` do: mark the *boundary*, never restyle the content. The signal is real terminal
  focus reporting (`CSI ?1004h`) and **both halves of getting it are workarounds**, which is why they are
  in one file. No released SharpConsoleUI asks for focus (verified against 2.5.18's string heap: `?2004`
  is there, `?1004` is in no version), `IConsoleDriver` has no focus event, and `UnixStdinReader`
  dispatches only key/paste/mouse. So we ask through `IConsoleDriver.WriteClipboardOsc52`, which is named
  for its first customer and is really a verbatim raw write under the renderer's own `_consoleLock` — the
  only public write serialised against frame painting — funnelled through one `EmitTerminalMode` so a
  version that starts validating that payload is one line to fix. And focus-**in** is recognised as the
  **bare Tab keypress that `AnsiInputParser.DispatchCsi` mistranslates it into** — `:511` reads a
  trailing `I` as Tab, which is right for `ESC [ 1;5 I` = Ctrl+Tab and wrong for the bare form. Tab is
  claimed through
  `RegisterGlobalShortcut`'s **declining** overload, deliberately *not* through `MacroKeys.AppShortcuts`:
  it declines nearly every Tab it sees, and listing it would tell F4's readers a key was gone that is not.
  - **The watcher listens to the driver, so its `Input` runs on the driver's reader thread — and the app
    marshals.** The framework's own key path does not run there (its driver handler only enqueues,
    `ConsoleWindowSystem.cs:970-973`, and `InputCoordinator.ProcessInput` drains on the main loop), so
    every other key handler here is on the UI thread and this one cannot be: a queued key arrives too
    late to measure the gap in front of a focus-in Tab. `NoteInput` keeps its timestamps on the reader
    thread; both subscriptions go through `OnUiThread`, because everything past them — pane buffers,
    away marks, the controls they repaint — is the UI thread's. **Marshalling reorders, so the input is
    numbered** (`InputCount`, carried by `Input`; `AwayMark.DrawnAfter` is the stamp): a note raised
    before the return that drew a bar can be delivered after it, and would otherwise set `InputSince` on
    a bar nobody has seen, retiring it to the keystroke that produced it.
  - **Telling that Tab from a real one is a question about time, and the comparison must be against the
    input *before* it.** The disguised focus-in is itself a `KeyPressed`, raised before `InputCoordinator`
    reaches the global shortcuts, so measuring from the latest timestamp finds a gap of zero on every
    return and the feature never fires — a bug indistinguishable from the terminal not supporting `?1004`.
    **The same trap bit the boundary**, one field over: that keypress had already moved `_awayPending` to
    the end of a buffer full of unseen lines, so `_awayBoundary` keeps the value from the input before it.
    `SimulateReturnFromAway` notes an input first for that reason — a seam that skipped it would read a
    boundary the shipping path never reads.
  - **Focus-out is not recoverable.** `ESC [ O` has no case and is dropped as an `UnknownSequenceEvent`,
    so a departure cannot be timestamped; the boundary is the last input event instead, which is seconds
    off. **Unix only** — the Windows branch is a `Console.ReadKey` loop with its own reassembly, so
    `?1004` must not be enabled there — and inert headless, because a harness pressing Tab must get a Tab.
  - **A bar off the fold is scrolled to** (`RevealAwayBar`), and without that the feature is invisible in
    the case that matters most — the reported defect. Come back to more lines than the pane holds and the
    bar is drawn far above the viewport, so *nothing on screen changes*; nothing else covers for it either,
    because a window visible and at its live tail throughout an absence accrues no unread badge. A bar
    already in view is left alone: scrolling a shallow absence would take a pane off its tail to reveal
    what is already on it. `ScrollVerticalBy` and not `ScrollToTop` — it re-syncs metrics from the arranged
    bounds before clamping (so a scroll straight after mutating content is not clamped against a stale
    viewport) and detaches `AutoScroll` on the way up, which a jump that left it armed would have undone
    on the next repaint.
  - **A buffer index is not a viewport row, and conflating them is a bug this has already had.** The
    panel's offset counts *display* rows and a buffer line wraps into as many as it needs, so in a narrow
    pane scrolling to the index landed hundreds of rows adrift, in content from a previous session. The
    height is **measured**, by the framework's own `MarkupControl.MeasureDOM` through a throwaway control
    at the pane's `ViewportWidth`, so it wraps the way the real control will — and only the *tail* is
    measured, from the bar to the newest line, then subtracted from the panel's authoritative
    `TotalContentHeight`. Never re-derive wrapping by counting characters; word breaks, zero-width markup
    tags and wide characters all change the answer.
  - **Consumption is two conjuncts, and `Workspace.IsCaughtUp` is not one of them.** A pane bottom-anchors,
    so it is already "visible and not scrolled back" the instant you return with two hundred unread lines
    above the fold; clearing on it clears the bar before a word is read. It goes when the pane is at its
    *live tail* and *one input* has landed since it was drawn. What makes the first mean anything is the
    reveal: the pane was taken **off** its tail whenever the bar was not on screen, so arriving back at the
    bottom is having read down through what you missed rather than never having left. The second is what
    stops a shallow absence clearing in the frame it appears in. Insert and remove are mid-buffer, so each
    costs one `RepaintPane`; affordable for the timestamp toggle's reason, bounded by a deliberate event
    rather than by lines or frames.
  - The bar is chrome: it never badges unread, never reaches the restore log (already free — that is fed
    from the session's line handlers, not the append seam), and a trim that takes it drops the mark with
    it. A window that gained nothing gets no bar.
  - **`SimulateKey` used to discard a global shortcut's result** and swallow the key either way. Harmless
    while every claim returned true; wrong the moment one declined, and it now honours the decline.
- **Scrolling a pane back splits it** (`SharpMUTermApp.ScrollSplit.cs`, `ScrollSplitBarRenderer`; F7 ▸
  SCROLLBACK ▸ `split the pane when scrolled back`, on by default; the `scrollback-up`/`scrollback-split` views).
  History on top, a band (`── scrolled back 120 rows · End returns · ⌥F freezes ──`), the live tail below.
  Decisions not to relitigate:
  - **It is freeze's layout, not a third way of drawing a pane** — one more arm of `BuildTabContent`, the same
    two-viewport grid as `BuildFrozenContent`. But the halves are the other way round: the window's *own*
    control and its *own* `_paneScrolls[windowId]` viewport stay on top, so the scroll position, the
    scrollback keys, the wheel, `ScrollTarget`, `RevealSearchBar`/`RevealAwayBar` and the status row's segment
    all keep addressing the viewport they always did. The bottom (`tail:<id>`) is a *copy* of the buffer's
    last `TailLines` (64) lines, re-fed by `RefreshScrollTail` wherever the window's control is told about a
    change (`AppendWindowLine`, `RepaintPane`, `InsertImageRows`). It indexes nothing, so no chrome row, trim
    or picture has a split point to move — which is why it is not built on `_freezePoints`.
  - **Opened and closed in `SyncScrollbackState`**, where every scroll route lands: open while the window's
    viewport is detached (`!AutoScroll`) and scrollable, closed once it re-attaches — scrolling the history down
    to where the live tail begins (`MeetsTail`: the rows below the history fit under the band and the tail; waiting
    for the history's own end made the reader scroll through rows the tail already showed), ⌃End, or bare End. **Bare End is claimed only while a split is open and the command line's
    caret is already at its end** (`CaretAtEnd`), where End has nothing left to do in the editor and where a
    caret rests after typing; anywhere else End is the editor's and a second press returns. Also closed by ⌥F
    (freeze takes over and splits at its freeze point, as it always does), by a frozen pane, and with the setting off.
  - **The tail is F7 ▸ `live tail when split` (`TextSettings.ScrollTail`, read by Core `ScrollTail`: rows, `6` by
    default, or a share of what the band leaves such as `25%`; `TextRule.ScrollTail` in both hosts), held to at least 3 rows with the history keeping at least 3**
    (`TailRowsFor(rows, band)`; wave 25, after both mockups, which give the arriving rows at least the history's room;
    it was 30%); a pane shorter than 7 rows does not split. Fixed when the split opens (a `Cells` row), not re-derived
    per frame.
  - **The history is a plane of its own** (`WorkspacePalette.History`: ×0.87 on a dark plane, toward white on a light
    one, so it only widens the contrast `ReadingPlane` guarantees; the terminal mockup's `#1a1a20` over `#1e1e24`). A light
    plane with under 3 L* of room above it (Light's white focused pane, its L* 96 unfocused one) steps *down* ×0.96 instead
    (wave 27: the history was the pane); only near-white panes lack the room, the reading plane never does, so it is never
    passed (`TheHistoryIsAVisibleStepOffEveryPaneAndNeverPastTheReadingPlane`, all three themes). The
    history viewport is wrapped in a grid wearing it (`_scrollHistorySurfaces`, re-coloured in `RefreshPaneFocus`); the
    tail keeps the pane's plane. Where the host keeps a gutter, `PaintScrollHistoryGutters` paints the blank gutter and
    pad-row cells beside it after the frame.
  - **The window's scrollbar measures a split pane as if it were whole** (`ScrollbarViewportRows`: the track is the pane,
    the viewport the rows it had before it split), so the split opening or closing moves the thumb not at all; the history
    cannot scroll further down than that before `MeetsTail` closes the split. **A held thumb holds the split**
    (`PaneScrollbar.Held`, `HoldScrollbar`, `_scrollbarHeld`): while the window's thumb is dragged `SyncScrollSplit` opens
    and closes nothing, and catches up on release. A split opened mid-drag rebuilt the pane under the pointer and moved
    the track (reported).
    **The bars are drawn over the native views** (`ScrollbarLayer`, in `DesktopLayer` above the pane views; `TerminalView`
    draws them itself only with no layer), so the band does not hide the track's foot, and the band's button keeps clear of
    the bar's press zone (`ScrollBandView.ClearRight`, from `TerminalView.ScrollbarZones`). Once a split's history viewport
    is arranged its height is read live (`SplitHistoryRows`), so a resize while split keeps the bar and `MeetsTail` agreed.
  - **The window's band is 40 px at every text size** (`ScrollBandView.BandHeight`): the client gives it whole rows
    (`ScrollBandRows` reads `IPointerPresenter.ScrollBandRows`, the window's `ScrollBandView.RowsFor(cell, interface
    scale)`; 2 where nothing measured, 1 in the cells), and the view draws the band at the foot of them with what is left
    above in the history's plane, read off the cell over it. Published across the gutter with `ScrollBandOverlay.Inset`,
    so `ScrollBandView` lines its words up with the output and keeps its button as far from the right edge. Still `rows`,
    not the mockup's `lines`: a buffer index is not a viewport row.
  - **The wheel and the page keys move F7's lines** (`TextSettings.WheelLines`/`PageLines`, 10 each; `PageLines` 0 is a
    page less two rows of overlap), in both hosts: the window's wheel arrives as notches through the same driver path.
  - **Inside the pane rectangle, so NAWS never moves**: the band and the tail are rows of the tab's content;
    `PaneOutputRects` is unchanged (`ScrollingBackSplitsThePane…` pins it).
  - **A split pane is not "scrolled back" for the workspace** (`SetScrolledBack(…, !AutoScroll && !split)`):
    its new lines are on screen in the tail, so they badge nothing and record no `NEW` boundary.
  - **The band's count is the status row's figure** (display rows below the history viewport, capped through
    `UnreadBadge` in a reserved field), refreshed on `PostBufferPaint` with the status row repainted beside it
    when it moves, so the two surfaces never disagree. It says *rows*, not lines: a buffer index is not a
    viewport row.
- **Below 100 columns the layout is narrow** (`SharpMUTermApp.Narrow.cs`; `NarrowColumns`, `ShortRows`;
  `NarrowLayoutTests`). The rail folds itself to its strip, and below 100 columns *or* 30 rows an empty command line
  is one row (`SyncInputHeights`: `MinRows` becomes `InputSettings.MinRows`; it still grows to `MaxRows` as it wraps).
  At 80×24 that is a 72-column pane instead of 60 and two more output rows. **`InputSettings.Rows` now defaults to 1
  too**, so a fresh client's command line is one row everywhere and grows as it wraps; a saved value is kept.
  **The window's native sidebar folds by the same rule** (verified under Xvfb at `--size 60x24` and on a live resize): at
  `--size 80x24` the window is ~102 columns wide with its sidebar, so it stays open and the pane is the 80 columns the
  rule protects. Decisions not to relitigate:
  - **100 because of the server's wrap width**: the open rail and its divider cost ~20 columns, so 100 still
    leaves the pane 80; below it a world's 80-column text orphans a word on every other row. 30 rows because above it
    the output keeps 24 rows with a three-row bar. Height never folds the rail.
  - **The automatic fold acts only on a crossing** (`_narrowSeen`) and once at start, never on a resize that stays on
    one side, so ⌃B b / ⌃P / the window sidebar's fold button win until the width next crosses 100. It is the same
    `_railCollapsed` those toggle, published as `SidebarModel.Collapsed`, so whichever rail is drawn folds.
  - **The window measures its whole width, not its cells** (`LayoutColumns`; `IPointerPresenter.WindowColumns`, set by
    `TerminalView` before each grid resize as the view's width plus its margin, in cells). Folding a sidebar the host
    draws widens the cells; measured on them, the fold would cross back over the line and undo itself. A host that
    says nothing (the terminal, every test presenter) is measured on its cells.
  - **A growing bar takes back the editor's scroll** (`InputBarControl.MeasureDOM`, `_verticalScrollOffset` by
    reflection). The editor scrolls to keep the caret on a row the viewport does not have yet and never scrolls back
    when the viewport grows, so a newline in a one-row bar drew the new row and a blank. The three-row floor had hidden
    it; `NewlineKeyTests` caught it.
- **A cell key row never wraps; it ladders** (`KeyLadder`, `LadderKey`, Tui). Rungs: full labels, parentheticals cut,
  `Short` labels, then keys dropped lowest `Drop` first (reading order is not drop order); `LadderKey.Keep` (the way
  out, the accept) is never dropped. F1 (`ComposeOverlay.FooterKeys`; the header no longer repeats the `⌥W` chip), the
  script console (per state: Del is named only on the store list), the map's edit row, the import review and F10's
  header use it. `FooterFitTests` renders every cell modal/footer view at 80×24 and fails unless its first and last
  hints share one painted row — add a view there when it gains a key row. Settings screen headers go through it too
  (`ScreenChrome.Hints(…, room)`, `HeaderRoom`): `{F}/Esc close` and an edit's ⏎/Esc are `Keep`, the pane and select
  keys go first; `FooterFitTests.SettingsHeaders` fails on a `…` in any F2–F10 header at 80×24.
- **Wave 19's terminal sweep** (every `SnapshotViews.All` view at 80×24 and 120×32, Dark and Light; `TerminalAuditWave19Tests`).
  Cell pop-ups take `WithPadding(1, 0, 0, 0)` (ListOverlay, quit, ⌃B, ⌃F, ⌃R, game data, messages; not ⌃P, whose `├`
  headings join the frame): each already laid its lines out a cell or two narrower than its inside, so the padding spends
  that slack, and ⌃F/⌃R grew one column where they had none. A `ListOverlay` with pinned keys (`footer:`) is at most `desktop − 4`
  rows, so a centred one never covers the command line; one without keeps `desktop − 2`, since its keys are its last rows. The `❄ FROZEN` bar is sized to its pane like every other bar (`_freezeBars`, redrawn
  in `SyncChromeBarWidths` and on a theme switch). The header's brand is `SharpMUTerm` unless the row would then not fit,
  where it is `muterm` (`BrandWord`/`ShortBrandWord`). A notice whose words already name its action's way gets no
  `· ⌥R Reconnect` after them (`NamesWay`).
- **The status row names the keys of the mode you are in** (`ModeHints`/`StatusMode`, Client;
  `SharpMUTermApp.ModeHints.cs`). Composer armed > search bar in the focused window > frozen > split > scrolled back;
  while one holds, its hints replace `FocusHints` (`End returns · ⌥F freezes`, `⌥F thaws`, `⌥G next hit · ⌃F searches
  again`, `⌃S sends · Esc releases · F1 full screen`). The keys are `KeyHint`s resolved through the host's
  `HostKeyGlyphs` and written through `KeyGlyphs.Normalize`; `HostParityTests.TheStatusRowNamesEachModesKeysAsThisHost…`
  reads each mode's row once per host at 80 and 120 columns. The longest candidate goes in that fits once as few of the
  encoding and `⌃P palette` cells as it needs are given up; meters and the scrollback segment are never given up for
  it, and nothing may wrap the row (the D1 lesson). A change of mode alone repaints the row: `SyncStatusMode` rides
  `PostBufferPaint` as well as freeze, the composer's bands and the scroll path.
- **F5 ▸ `join wraps` joins the lines a server hard-wrapped** (`ServerWrapJoiner`, Core; `WorldSession.Reflow`;
  `WorldDefinition.JoinWrappedLines`, off by default; the `reflow` view). **A false join is worse than a missed
  one**, so every condition is a reason not to join: the wrap column is known (third-longest of the last 128
  non-blank lines, at least 8 seen, at least 40); neither line is a prompt, blank, rule-coloured, interactive
  (MXP), or holds a three-space run (a column layout); the first row is *full* — within `Slack` (max(8, col/6))
  of the column, no longer than it, and the next line's first word would not have fitted (one cell of
  tolerance) — and ends in a letter, digit or comma (never a hyphen); the next starts unindented with a
  lower-case letter; the style at the break is the same on both sides. Joined with one space; a paragraph
  chains, each decision against the previous *physical* row. Decisions not to relitigate:
  - **Ingest-time, in Core, before the triggers** — so a trigger matches the line the player reads, including
    a phrase the server split. Like `strip incoming colour`, it changes the next line and never history.
  - **A full row is held until the next line says whether it continues**, and released after
    `ReflowHold` (250 ms) of quiet, by a prompt, a blank line, a parser swap or a disconnect — so nothing is
    shown out of order and only the last full row of a burst is ever late (a paragraph's last row is short and
    never held). The read loop and that timer share `_ingestGate`; nothing on the UI thread or in a script takes
    it, so it cannot close a cycle with the script host's lock. Rebuilt per connection, like the parser.
  - **Suggested, never switched on** (`SharpMUTermApp.JoinWraps.cs`). While a pane reported to a server is more than
    two columns narrower than its wrap column (`NoteRaggedWraps`, on each NAWS report; `RaggedWrap`, Core), ⌃P lists
    *Join server wraps for <world>* under SUGGESTED (`CommandContext.RaggedWraps`) and F5's `join wraps` row reads
    `off · recommended · wraps at 78, pane is 60` (the `join-wraps`/`join-wraps-f5` views); the once-per-world notice
    stays. Joining, or the pane catching up, clears it.
- **Every server's MSSP report is kept, and the INFO screen reads it** (`MsspCache`, Core; `mssp.json`
  beside `config.json`, keyed by `host:port`; F5 ▸ `i`). Fourth of the `save:`/`logRoot:`/`restore:`
  family with **one deliberate difference**: the constructor parameter is null by default like the
  others, but the *field* never is — a `MsspCache` with no path is memory-only **by construction**, so
  the "a snapshot writes nothing" guarantee is a property of the object rather than a null check at
  each use site, and the screen needs no "is there a cache" branch. Three decisions worth not
  relitigating. **Keyed by endpoint, not world**: MSSP describes a *server*, a world name is a
  user-editable label two entries may share, and a rename must not lose a report. **A second report
  replaces the first**: MSSP is not a delta protocol — a server sends its whole table once per
  connection — so a merge would keep variables it has stopped publishing and would leave a report that
  is a snapshot of no moment that existed. **Two timestamps**, because there are *three* states and two
  would only separate two: `ConnectedAt` is written on the `Connected` transition and `ObservedAt` only
  when a report arrives, so "never dialled", "dialled and publishes nothing" and "here is the report,
  as of…" are three different screens. Report capture is bounded at the door
  (`MaxVariables`/`MaxValuesPerVariable`/`MaxValueLength`), not only at the renderer — a value only the
  screen trimmed would still be full size on disk and in memory on every later launch.
- **This client asks no server to enable an option the server has not offered, and that rule was bought
  with a login** (`UnsolicitedNegotiationTests`, Core). `TelnetSession` used to write `IAC DO MSSP`
  straight to the transport on connect — legal telnet (RFC 854 has either party initiating, and requires
  a response even to a refusal), and the way to reach the many servers that support MSSP but never
  volunteer it. **Refusing an option means consuming its three bytes, and a server that implements
  neither leaves them in its line buffer, where they are prepended to the next line the client sends —
  which is always the auto-login.** The server reads `\xFF\xFD\x46connect Name password`, redisplays its
  connect screen and logs nobody in; the transcript shows the welcome screen twice, with no reason for it,
  because the login line is deliberately not echoed or logged. Measured on a live game: with the request
  the login line was never evaluated, without it the same line reached the game, and only the *first*
  line after the request dies — which is why typing the login by hand always worked and the auto-login
  never did. Two things follow. **We are not in a position to know which servers parse telnet properly**,
  and the one that does not is exactly the one whose login we break. And **negotiation is the library's
  to conduct**: TelnetNegotiationCore would never have sent that `DO` — its client-side MSSP answers a
  server's `WILL` and initiates nothing (`MSSPProtocol.OnWillMSSPAsync`) — so a hand-written negotiation
  byte, written around it to avoid `IAC` being escaped as data, is a negotiation nothing keeps state for.
  The `RequestOptions` mechanism is deleted rather than left empty, so there is no seam to reach for.
- **A launch connects nothing unless it is told to** (`StartupConnections.Resolve`, Core). A host on the
  command line wins outright; otherwise it is every character with `ConnectAtStartup` (F5's `at start`),
  in configuration order; otherwise none, and the client says which of the two empty states it is in.
  There is **no migration** marking anybody — the old behaviour (first world, first character,
  unconditionally) is precisely what the setting removes. `StartAsync` builds the windows sequentially
  in that order and then dials them **concurrently**: focus is taken by the first before any packet
  leaves, so several auto-connects always land you in the same place, and a black-holed host cannot hold
  the other worlds' windows hostage. `ConnectAtStartup` is *not* `AutoLogin` — one opens the socket, the
  other sends the connect line once one is open, and either is useful alone. **`StartAsync` runs once per app**
  (`_startupRan`): the window's demo lays out a scene that may itself start up (the welcome does) before `Run` schedules
  startup, and running it twice said every startup notice twice — two identical toasts.
- **A client with no worlds opens on a welcome, and the first connect of a new configuration leaves a key tour**
  (`WelcomeSurface`, `SharpMUTermApp.Welcome.cs`; `/welcome`, ⌃P ▸ *Welcome* / *Key tour*). The welcome is a
  `ListOverlay` over a pure model (the `QuitPrompt` split): *Connect to a host* (a form: host, port 4000, TLS, an
  optional character, a password reminder), *Browse worlds* (mu*index, below; with no https
  `WorldDirectoryUrl` it says so on the row instead), *Open settings* (F5), the
  `/connect` example, and a starting layout. Decisions not to relitigate:
  - **Its words live on `WelcomeModel`** (headings, intro, field labels, key rows), so both hosts say the same thing;
    the client calls a game a *world* on every surface of it.
  - **The form goes through `ConnectCommand`**, with a `shape` callback that adds the character — so it can do
    nothing `/connect` cannot. Esc on the form goes back to the menu; on the menu it closes, leaving
    `NoWorldsNotice` (short enough for an 80-column row, and it names `/welcome`), and nothing reopens it that
    run. The menu and the form are drawn at **one height in one window**: reopening the overlay to resize it
    worked headlessly and left the old window in front under the window host's loop.
  - **The layout row's default is *suggested*, which writes nothing**, so `LayoutSuggester` still applies at the
    first connect; Roleplay or Combat is written to `WorldDefinition.Layout`. It applies to the first world a
    configuration gains however it is added, so a `/connect` typed under the welcome gets it too.
  - **`--plain` gets lines, not a modal** (`ClientHost.ScreenIsSeen`, false only there): a modal on a screen
    nobody reads would take the reader's typing. The choices are announced as commands, and `/welcome layout
    roleplay|combat|suggested` stands in for the arrows. A host with an announcer hears the lines either way.
  - **The tour is owed, not "shown"** (`AppConfiguration.KeyTourPending`): set on the way to a save
    (`PersistConfiguration` → `NoteFirstWorld`) once a configuration that started the run empty has a world, and
    cleared when the tour row is put up on the next `Connected`. A configuration from before the tour has
    worlds and never gets it, with no migration; a new player who quits before connecting still gets it next
    run. The row is chrome (`AppendWindowLine`), found again by its markup, and hidden or shown by ⌃P ▸
    *Key tour* — not by a link, because the panes' link handler is scheme-tagged server text and a client action
    there would be a new trust path.
- **Browse worlds lists mu*index, and a pick only fills in the welcome's connect form** (`WorldDirectory`, Core
  `WorldIndex/`; `WorldBrowseModel`/`WorldBrowseSession`, Client; `WorldBrowseSurface`, `SharpMUTermApp.WorldBrowse.cs`,
  `DemoWorldDirectory`, Tui; `WorldBrowseView`, Avalonia; the welcome's Browse row, ⌃P ▸ *Browse worlds…*, `/browse
  [words]`, `/browse N`, `/browse N M`; surface `browse-worlds`; the `browse-worlds`, `-failed`, `-picked` and `-endpoints`
  views). Decisions:
  - **Asked only when opened**, through `worldFetch:` (the `save:` family: null in tests and snapshots, which say they asked
    nothing; `Program` passes `WorldDirectory.DownloadAsync`; the demo answers from `DemoWorldDirectory`, made-up worlds on
    `.example` hosts). https only (`AppConfiguration.WorldDirectoryUrl`, default `https://mu-index.com/api`), 2 MiB capped
    while streaming, 15 s, 200 rows, 8 addresses a game; an answer from a stale request (newer question, or closed) is
    dropped by generation. Every list asks `unnamed=!yes` (MUIndex's facet that leaves out games listed only by host:port).
  - **The directory is the authority on its own data; the client does not second-guess it.** Rows are shown in its order,
    archived, repeated, unnamed or id-less included (an id-less pick says so), with its player count and its label (`~`
    declared, `?` unlabelled); addresses in its order, leaving out only `gone` and kinds this client cannot dial (websocket,
    http). What stays is safety: the caps above, and every text is server text, bounded and stripped of control, format
    (bidi), private-use and unassigned characters (`WorldDirectory.Clean`).
  - **A pick asks `GET /games/{id}`.** One address goes straight to the form; several are a choice in the same surface
    (`WorldBrowseModel.Choosing`, a `WorldGame`): `host:port`, TLS or plain, active or stale, the first connectable one
    selected; Esc goes back to the list (`LeaveWorldChoice`), ⏎ is `ChooseWorldEndpoint`. An address `ConnectEndpoint.Parse`
    refuses is listed `not connectable` and refused out loud, never put in the form. Then Browse closes and the welcome's
    form opens prefilled (`WelcomeSurface.Prefill`: host, port, TLS, `WorldName`, `Encoding`); nothing is saved or dialled
    until its ⏎, which goes through `ConnectFromWelcome` → `ConnectCommand` and names the world as listed (name and encoding
    dropped if the host is edited).
  - **Charset is the game's, not an address's.** mu*index's `GameView` has no per-endpoint charset; the only one is
    `fields.CHARSET` (the precedence winner of a game field: handshake-measured or MSSP-declared, with `source`/`measured`
    beside it). The choice says it once, for the whole game. A world is saved with an encoding only when that names a charset
    F5 offers that is not UTF-8 or ASCII (`WorldDirectory.EncodingFor`: ISO-8859-1, CP1252, CP437); otherwise `auto`.
  - ⏎ on a search none of the held rows match asks the directory (`AsksDirectory`). Every listing shows the CC BY 4.0
    credit (`AttributionLine`). `--plain` says the rows as numbered lines; `/browse N` says the `/connect` line, or the
    addresses numbered when there are several, and `/browse N M` says address M's.
  - *Browse packages* is unchanged; the welcome no longer leads there. The live API has not been exercised from here.
- **The URLs a world prints as plain text are marked up by this client, because the terminal's own
  detection cannot survive a pane** (`UrlDetector`, Core; F7 ▸ `detect links in output`, default on).
  Kitty, WezTerm and Ghostty all find URLs in the cells they paint — across the terminal **row**. A pane
  is narrower than the row, so a wrapped URL is `https://exa` on one row and `mple.com/page` on the next
  with a divider and possibly another pane's output between them; neither half is a URL, neither is
  clickable, and nothing says so. Marking the span ourselves moves the decision to the layer that knows
  where the line really ends: `MarkupParser` splits a `[link=…]` across every row it wraps onto
  (`MarkupParser.cs:1272-1296`) and `MarkupControl` hit-tests each row. **OSC 8 is not an option** — the
  compositor's cells carry no such attribute.
  - **It runs over the whole line, never span by span.** A server may change colour mid-URL (a highlight
    rule, or a game that paints the scheme differently), and matching per span finds two half-URLs and
    produces two links to two truncated targets — the same defect as the wrap, one layer down. Same
    shape as `EmojiSubstitutor.ApplyToLine`, and for the same reason.
  - **It runs after the emoji substitution, and both feed the spawn dispatch.** After, so a link's target
    is exactly the text under it: a span whose visible text and destination differ is the shape of a
    phishing link, and this client should not manufacture one. `ProcessOutputLine` computes the shown
    line once and hands the *same* line to `SpawnLine` and to `Print` — a capture used to get
    `result.Line` while the main window got the substituted one, so one line read differently in the two
    panes it landed in.
  - **A run overlapping an existing `SpanInteraction` is skipped.** What MXP marked up is MXP's; this may
    neither replace a `<SEND>` nor wrap one in a second link.
  - **The setting is ingest-time, and that is stated rather than papered over.** It joins
    `strip incoming colour`, tab width and `emoji substitution`: unticking it stops the next line and
    leaves history alone. It is *not* the timestamp gutter's situation — the gutter is glued on when a
    control is fed, so it can repaint history, while a link is a property of the line's spans and a
    pane's history is markup by then.
  - **Two schemes only, `http://` and `https://`, spelt out.** No `www.`, no bare host, no `mailto:`.
    The output of this detector is eventually handed to the desktop, so what it can name is a security
    property. Trailing `.,;:!?'"` and *unbalanced* closers are given back to the sentence (a wiki URL
    keeps its parentheses); a scheme inside a URL does not start a second link; there is a length cap.
- **Every http(s) link clicked in a pane opens in the desktop's browser; the built-in web view is
  reached by its own anchors and by `/web <url>`** (`ExternalBrowser`, Tui). `LinkAction.Web` is routed
  **by the surface the click came from**, not by the payload: `windowId == WebWindowId` navigates the
  view, anything else launches. Without that split the built-in browser would eject you to Firefox on
  its first in-page link. The window id is a trusted parameter set where the handler is subscribed —
  never server text — which is the same reasoning that makes that handler take one at all.
  - **The scheme gate is at the moment of opening, and that is the security boundary.** `UrlDetector`
    only ever produces http(s), but this path also carries what a *server* marked up: an MXP
    `<A HREF="file:///…">`, a `javascript:`, or one of the schemes a desktop registers to applications
    (`ms-msdt:` and relatives). Handing any of those to `xdg-open`/`ShellExecute` is letting the world
    choose which program runs on the machine. The URL is launched as `ProcessStartInfo.FileName`, never
    composed into a shell string, and what is launched is `Uri.AbsoluteUri` — what .NET parsed, not a
    second reading of the same bytes.
  - **The launcher is caller-supplied and null by default**, the fourth member of the
    `save:`/`logRoot:`/`restore:` family: **a snapshot and a test start no browser**, and an app with no
    opener refuses out loud (`AutoLinkTests.AnAppWithNoOpenerLaunchesNothingAndSaysSo`).
- **F1 is the composer: a full-screen editor for writing a post, sent as one command**
  (`ComposeOverlay`, Tui; `ComposeMessage`, Core; ⌃P ▸ *Compose a post*; `--view compose` /
  `compose-literal`). The command line is the same control with ⏎ taken over; here ⏎ inserts, as the
  editor intends, so undo, find, selection, mouse and a caret over wrapped rows all come free.
  - **The buffer is the whole command**, verb and all — nothing is prepended and nothing is guessed at —
    and its line breaks are joined with `%r`, because a MUSH stores a post as one string and renders the
    breaks itself. Blank rows at the ends are where the caret was left and are dropped; interior ones are
    paragraph breaks and become `%r%r`.
  - **⌥L switches escaping, and the escaping runs *before* the join.** In `literal` the body's `%`, `[`,
    `]`, `{`, `}`, `;` and `\` are escaped so the post shows what was typed; in `as typed` nothing is.
    Escaping after the join would produce `%%r` — the characters "%r" posted into the body instead of a
    line break, on every line of every literal post. The mode travels with the draft.
  - **It is modal, and that is what makes it possible at all.** `PinFocusToArmedBar` would fight an editor
    needing real focus for ever — except it stands down while the main window is inactive, which a modal
    guarantees. Same reason the settings screens are modal.
  - **Paste is the framework's here, and must stay the only path.** `SettingsOverlay` takes paste off the
    *driver* because its screens have no focusable target, and its own remarks warn that a focusable
    `IPasteTarget` would make both fire. `MultilineEditControl` is one. That is why F1 **refuses over an
    open settings screen** (and why two modal windows with two `PreviewKeyPressed` handlers could not be
    driven headlessly anyway).
  - **The editor is sized from the driver, not by `Fill` alone.** `VerticalAlignment.Fill` reads arranged
    bounds only once arranged, and the first frame is laid out against the control's ten-row default — a
    maximised window with a ten-row editor and the footer immediately under it. `FitEditor` sets
    `ViewportHeight` from `ConsoleDriver.ScreenSize`, and re-runs on `ScreenResized`. Its colours must set
    **both** pairs: the control paints from the *focused* pair, and it always has focus here, so setting
    only `BackgroundColor` leaves the framework's grey on screen.
  - **Drafts are per character and in memory only**, for the life of the run. Not on disk deliberately: a
    post is a few minutes' work, and a file would be a fourth thing this client writes, a purge entry, a
    `--help` line and somebody's unsent post in their home directory. Keyed by the *window's* owner, never
    `_active`; a window belonging to no connection keeps none. The header names that owner even while it is offline. **`Close()` raises `Closed`, which is what
    stores the draft, so a send must close first and forget after** — the other order posts the text and
    hands it straight back next time the window opens.
  - **F1 is claimed in `MacroKeys.AppShortcuts` but is not a settings screen**, so `ShortcutAction` answers
    it *before* the screen lookup — an arm reached only on a miss would make every future unclaimed F-key
    silently open the composer. Claiming it takes it off `MacroKeys.Bindable` automatically, which is why
    a macro test that used F1 as "a free function key" had to move to F12.
  - **The footer names ⌃S, ⌥L, ⌥W and Esc and nothing else.** No `⌃F find`: the control has a find *API* and
    no chord bound to it, and this screen is held to the same honesty rule as the settings screens. ⌥W is
    named only while a dictionary is open.
  - **Spelling is a colour, not an underline** (`SpellChecker`, Core; `SpellingHighlighter`, Tui). The marks
    go through `MultilineEditControl.SyntaxHighlighter`, whose tokens carry a foreground and nothing else;
    an underline needs a styling hook upstream (the window's native editor draws a real one, see below). Hunspell via WeCantSpell.Hunspell, **no dictionary
    bundled**: `dictionaries/` beside `config.json`, then the system folders, chosen by the POSIX locale
    variables — not `CultureInfo`, because the build is `InvariantGlobalization` and every culture is the
    invariant one. The dictionary is opened the first time F1 opens, never at startup, and the app takes a
    `Func<SpellChecker?>` that is null by default, so a test and a snapshot read none and their header says
    `no dictionary`. A MOO edit is not checked (its buffer is code as often as prose). `%`-codes, a word
    before `(`, and any word with a digit or an inner capital are skipped. ⌥W appends to
    `dictionaries/user-words.txt`. With no dictionary F1's header reads `no dictionary · ⌥W gets one` (the docked panel
    says only `no dictionary`), and the window's chip is a button (`ComposerView.DictionaryChip`) that opens the same
    offer through `ComposerSession.GetDictionary`. **A command token is skipped** (one starting `+ @ & /`, up to its first `=`), and so
    is **every name the client knows** (`SpellChecker.KnowNames`: configured worlds and characters, each session's
    `CompletionIndex.Names()`), refreshed each time F1 opens and held for the run, never written to disk.
  - **With no dictionary, ⌥W offers to download one** (`DictionaryDownload`, Core; `DictionaryOfferModel`, Client;
    `DictionaryOffer`/`SharpMUTermApp.Help.cs`, Tui; `DictionaryOfferView`, Avalonia; ⌃P *Get a spelling dictionary…*;
    the `dictionary-offer` view). F1 closes (keeping the draft), the offer says what is fetched from where and saved
    where, and F1 comes back when it closes. **Only on ⏎**, https only, each file capped at 8 MB while streaming, and
    both checked against a **pinned SHA-256** before anything is written (LibreOffice's `en_US`/`en_GB` at tag
    `libreoffice-24.8.4.2`; `For(locale)` picks GB for en_GB/IE/AU/NZ/ZA/IN). Written as `.new` and renamed, `.aff`
    first. `dictionaries:` is a constructor root of the `save:`/`logRoot:` family, null by default, so a test and a
    snapshot fetch nothing and the offer says nothing can be saved.
- **An MXP `<IMAGE>` is drawn in the output pane as rows of markup under the line that named it**
  (`MxpParser.HandleImage` + `MxpImageSource`, Core; `InlineImageHost`/`InlineImageRows`/`InlineImageLayout`,
  Tui; the `mxp-image` view). The parser emits a `[image: name]` span whose `SpanInteraction.Image` carries
  the request; the span keeps an enclosing `<SEND>`'s action (the spec's own `<SEND showmap><IMAGE …>` example)
  and otherwise links to the picture. That span **is** the text-only fallback, so logs, search, triggers and a
  terminal with no graphics all see the same thing. **Once the picture is drawn it takes the label's place on
  screen** and carries the label's link, so clicking the picture opens it or sends the `<SEND>`
  (`PlaceInlinePicture`, `Linked`); a line that was only the picture becomes the picture's first row. This
  happens when the picture *arrives*, never at append time, because a picture that fails keeps its label as
  the only thing standing for it. `PaneLine.Plain` keeps the label, so ⌃F still finds a picture by name.
  **A picture under a line inside a box carries the box's edges down either side of it** (`BoxEdgesAround`)
  and is held to the blank columns between them. That is a figure the server could not size in time, sent as
  one row of description; without the edges its rows cut the box open for as many rows as it is tall.
  Decisions not to relitigate:
  - **A picture is pane rows, never a control.** Kitty placeholders (`U+10EEEE` + row/column diacritics, the
    image id in the foreground) and half-blocks are both plain markup a `MarkupControl` already draws, so a
    picture scrolls, clips, freezes and trims with the text around it and nothing that indexes a pane buffer
    had to learn a new kind of row. The web view's `ImageControl` blocks could not be reused: a pane is one
    control, and splitting it would break every index into its buffer.
  - **The rows bypass `MarkupFormatter`.** Its legibility floor moves a dark foreground, and a placeholder's
    foreground is the image id — a "corrected" one names a different image.
  - **Rows find their line by `PaneLine.ImageAnchor`, not by index.** A picture lands after its line, by
    which time trims and bars have moved it; `InsertImageRows` moves every index at or past the insertion
    point (freeze, away, missed, search) so a boundary never splits a picture from its line.
  - **Kitty goes through `IGraphicsProtocol.TransmitRawRgb`** (zlib, `q=2`, virtual placement), under the
    driver's own lock, on the UI thread just before the rows are painted. Ids start at `0xC00000` so they
    never meet the framework's own (numbered from 1). Repeats of a picture reuse the transmitted id.
  - **"Kitty" means Unicode placeholders, and only kitty, Ghostty and Rio implement them** (Rio added later, by
    `TERM_PROGRAM=rio`) (checked October
    2026: WezTerm's support is an open PR, wezterm#7924; Warp's is warp#16312; xterm.js has an open issue).
    WezTerm, Konsole, iTerm2 and Warp answer the `a=q` query and accept direct placements, but draw
    placeholder cells as literal glyphs, so `CapabilityProbe` names only kitty, Ghostty and Rio and an `a=q`
    answer is never taken as enough. The framework's own `ImageControl` (the web view) still trusts that
    answer — an upstream issue.
  - **`SHARPMUTERM_GRAPHICS=kitty` overrides the driver's flag, not just ours** (`TerminalCapabilities.IsForced`,
    `GraphicsSurface.Compositor(driverTransmits, driverReportsKitty, caps)`). SharpConsoleUI's
    `SupportsKittyGraphics` comes from its own probe, which **never runs on Windows**, so the flag is false
    in every Windows terminal; gating on it alone made the override a silent no-op there. Without an
    override the driver keeps its veto. The web view's `ImageControl` still reads the framework flag.
  - **Sixel and iTerm2 inline images are not offered in the cells**, for the reason Sixel is blocked above:
    both paint at the cursor outside the cell model. Making `IImageRenderer` public would not change that —
    a renderer only fills a `CharacterBuffer`. WezTerm, foot, Konsole and the rest get half-blocks.
  - **Windows Terminal gets a Sixel *overlay* on top of the half-blocks** (`SixelOverlay`; on with
    `WT_SESSION` or a forced `SHARPMUTERM_GRAPHICS=sixel`, `TerminalCapabilities.SupportsSixelOverlay`).
    It exists because Windows has no other way to a sharp picture: kitty and Ghostty do not run there, and
    ConPTY drops Kitty's APC (tested in Rio: blank cells, misaligned rows). On `PostBufferPaint` the frame is
    scanned for runs of `▀` cells in a registered picture's exact colours, and the Sixel is written
    **queued** (`EnqueueOnUIThread`), because `PostBufferPaint` runs before the frame is flushed and its
    cells would land on top. The overlay switches the driver to `DirtyTrackingMode.Cell`: the default
    (Smart) rewrites a whole row once enough of it changed, and any cell written under a Sixel erases that
    part of it, so busy rows erased the picture and the overlay redrew it every frame — the flicker seen on
    Windows Terminal. With changed cells only, a picture found where it was last sent has not been written
    over, so it is sent again only when it moves, when a frame did not show it whole, and after the main
    window is (de)activated. A send is wrapped in a synchronized update (`CSI ?2026h`, written in
    `PostBufferPaint` before the frame; `?2026l` after the Sixel), so the half-blocks are never shown on
    their own in between. Never drawn on the last screen row, where an ending Sixel scrolls. Cell size is
    Windows Terminal's virtual 10×20 (`SHARPMUTERM_SIXEL_CELL` overrides).
    **`PixelBuffer.Resize` sizes what we send.** Through 2.7.8 it clamped each side to 500 pixels without
    saying so (a 114-column Sixel came out 500 px wide) and we carried `PixelScale`; 2.11 dropped the clamp
    and averages when shrinking, so it is gone. `PixelResizeTests` holds the exact size.
  - **Nothing is fetched unless something can be drawn**, nothing is fetched from a restore log, only http(s)
    and `data:` are fetched (`WebImageLoader`'s rules), two fetches run at once and sixteen lines may wait.
    `IMAGE` is a secure tag, so a player cannot make the room's clients fetch a URL.
  - **A picture the server left cells for is drawn in them, never under its line** (`InlineImageRequest.Reserved`,
    `PictureSlots`; the `mxp-figure` view). A server that lays pictures out — a figure inside a box — sends the
    tag sized in cells both ways (`W=16c H=8c`) followed by that many blanks, and leaves the same columns
    blank on the rows under it. Inserting rows under the line there split the box, and the label *added to*
    the blanks pushed its right edge off the line; that was the reported "box drawing around the image is not
    right". So the parser lets the label **take the place of** blanks (elided to the width) and marks the
    request reserved only once it has really consumed them — text where the blanks should be means nothing
    was left, and the picture goes under the line as before. The pane line is held in pieces around the
    cells (`MarkupFormatter.ToMarkupPieces`) so the picture replaces exactly the blanks; each following line
    takes its row while those columns are blank, and the first that is not ends the picture. The picture can
    land before its lower rows do, so a reservation remembers what arrived and draws the rest as they land.
  - **A picture in the middle of a line of text sits in it, standing above it** (`RisingPictureLayout`,
    `SharpMUTermApp.RisingPictures.cs`; F7 `pictures in a line, tallest (rows)`, `TextSettings.InlinePictureRows`, 2 by
    default, 0 = under the line; the last line of the `mxp-image` view). A browser's inline image: the picture's last
    row replaces its label on the line, its other rows go on pane lines inserted above, at the same column. **The
    client sizes it, never the world**: the request's `W=`/`H=` are dropped and the picture is fitted to the setting's
    rows. Laid out once, when every picture on the line has arrived or failed (`InlineImageHost.Load`'s `done`).
    **Rows above a picture stand above the wrapped row it lands on**, so the line is wrapped by the framework's own
    `MarkupParser.ParseLines` (each picture stood in for by plane-15 private-use characters, the timestamp gutter and
    trigger rule included) and cut into pane lines before each wrapped row holding a picture taller than a row; the
    spaces a cut broke at are dropped. A wrap whose rows do not match the line rune for rune, or that splits a picture,
    puts the pictures under the line instead. The first cut keeps the line's anchor, `Plain` and stamp; its rows above
    get a blank stamp so the gutter keeps them aligned. A line of only pictures, a box, or a line with reserved cells
    is unchanged.
  - **Known and not fixed**: rows are sized to the pane when they arrive and are not re-laid out when it
    narrows, so a later split wraps them; a cell is assumed 8×16 px because the framework owns the input
    stream a `CSI 16 t` reply would arrive on; `ISMAP`/`ALIGN`/`HSPACE`/`VSPACE` are read and ignored.
- **Every `[link=…]` payload a pane carries is scheme-tagged by `InteractionKind`** (`LinkPayload`:
  `mux:send:` / `mux:prompt:` / `mux:web:`), and the panes' handler takes the *window id* the click
  came from. Both are security properties, not tidiness. The tagging is disjoint because the
  **parser** decides the kind (`<SEND>` → `SendCommand`, `<A HREF>` → `Hyperlink`) and a world cannot
  choose that — while the hyperlink case passed `href` through bare, `<A HREF="mux:send:@shutdown">`
  was byte-identical to a real `<SEND>` and the click sent it. Never re-introduce a bare passthrough,
  and never add a "probably a URL" fallback for an untagged payload. The window id is what stops a
  link clicked in a background pane sending to whichever character is focused.

- **No colour this client paints is left below a legibility floor, and the floor is applied where the
  colour meets the plane it lands on** (`Contrast`, Core; `ChromeInk` + `WorkspacePalette.ReadingPlane`,
  Tui; F7 ▸ `keep text legible`, default on). The reported defect — "Freeze being purple against a blue
  background" — was one cell of a grid: the bar took its accent from the theme's index 5 and painted it
  on the pane, and `#800080` on a `#36363d` focused pane is **1.27:1**. Measured across the grid, **six of
  the F2 picker's sixteen names fail 3:1 on the dark theme, nine fail on the light one, and only `grey`
  clears both** — which is the finding the whole design turns on: *a palette of fixed hexes cannot serve
  two themes*, so the resolution has to happen at the moment of painting rather than the moment of
  picking.
  - **`Contrast.Legible(fg, plane)` moves a foreground the smallest distance that clears the floor and
    returns anything already legible byte-identical.** Direction is the **plane's**, not the colour's — a
    dark plane lifts, a light plane darkens — which is what lets one function serve all three themes; the
    pivot is relative luminance against 0.18, because `#808080` looks like half way written down and is
    0.216. Hue survives while there is headroom and then **desaturates**, and it has to: pure `#0000ff`
    has a relative luminance of 0.0722 and tops out at 1.88:1 on a dark pane *at full blue*, so a rule
    holding hue absolutely would leave the commonest unreadable colour in MU\* output unreadable.
  - **The floor is 3.0:1 and deliberately not 4.5.** A game's own de-emphasis is spoken in exactly the
    colours a 4.5 floor would erase — bright black for asides, `dim` for a status line nobody is meant to
    read twice. Three is where a colour stops being invisible, which is the complaint; four and a half is
    where it stops being quiet, which is not.
  - **The plane handed to `MarkupFormatter` is per *theme*, not per pane.** A pane's plane depends on its
    character's tint and on focus, and resolving against *that* would re-format a whole buffer on every
    focus move — the expensive path this file reserves for one deliberate keystroke. `ReadingPlane` is the
    **extreme of the twenty-two** a pane can wear, in the direction of travel, and that is the worst case
    rather than an approximation of one: once the foreground is past the background's luminance the ratio
    is monotone in the background, so clearing the extreme clears all of them.
  - **A span carrying a background is measured against *it*.** That plane is known exactly and a
    highlight's pair must be judged as a pair; a span with the default background emits none and takes
    the pane, so it is measured against the reading plane. `reverse` swaps first.
  - **`ScreenPalette` is not built this way either, but it does follow the theme** (`ScreenTheme`, Tui;
    defect D6). The settings screens are their own backdrop, so their inks are measured against their own
    planes rather than a pane's; but the planes themselves move with the theme. See the *settings screens
    follow the theme* entry below. `ChromeInk` is the other four — `Accent`, `Notice`,
    `Draft`, `Marker` — and it carries **the plane it was resolved against**, so a renderer can hold a
    colour it was *handed* (a world's accent) to the same floor.
  - **A fill is not text.** A ribbon segment's accent, a pane tint and F2's swatch are identity or
    sample, and lifting them would flatten the thing they exist to say; what has to clear the floor is
    the *ink on* them, measured against the fill. `ChromeInk.On` is that, and the header ribbon is where
    both rules appear side by side.
  - **The audit that found most of this is a test** (`FrameContrastTests`): every emitted SGR pair over
    24 views × 3 themes. Reading the source found four of the offenders; the paint found nine. It exempts
    the powerline wedges and box-drawing rules (fill boundaries and dividers), the solid blocks (a swatch
    is a colour sample shown as the *pane* will paint it), and nothing else. **The half blocks
    are not exempt** — `▌` is the trigger left-rule and the focus marker, and one of them was a real
    defect this caught.
  - **The framework's `[dim]` is no longer exempt.** It is faint on the inherited ink, or a fixed `#808080`
    with none; it once measured 2.52:1 on Solarized Dark's focused pane. The panes have since deepened, the
    status row swaps it (`StatusInk`), and a light settings screen rewrites a bare `[dim]` to a held grey
    (`ScreenTheme.Tag`, light planes only, so Dark and Solarized frames are unchanged), so every `[dim]` cell in
    every view clears the floor. A new one that does not fails like any other ink. The workspace's own `[dim]`s
    (rail, popups) were not swept, because they did not need to be.
  - **Small text on a light settings screen is held to 4.5:1** (`ScreenTheme.FloorOn`, `LightTextFloor`); 3:1
    stays the floor on dark planes. Light's L*-mirrored greys left labels at about 3.2:1, which read as disabled.
    `ScreenThemeTests.ALightSettingsScreensTextClearsBodyTextContrast` walks the frames.
- **The settings screens follow the theme, and the renderers do not know it** (`ScreenTheme`, Tui; defect
  D6). `ScreenPalette`'s constants are *roles* spelt as the Dark theme's values; renderers keep writing
  `[{Label}]…` in them, and the views resolve the markup and every control colour through one immutable
  `ScreenTheme` the app builds from its theme (`ScreenTheme.For`, held in `_screens`, handed to
  `SettingsOverlay`, `ComposeOverlay`, `ListOverlay` and `EditReviewOverlay`, and to every `*ScreenView.Build`
  as a **required** parameter). Decisions not to relitigate:
  - **Resolve at the view, not in the renderers.** A palette parameter on every renderer function is every
    screen and every renderer test rewritten for a value only the last step needs; a mutable `ScreenPalette`
    is global state the parallel suites race on. `ScreenChrome.Panel`/`Band`/`VerticalRule(scheme)` and
    `ScreenTheme.Colour` are the only ways a role reaches a control. A view that hands a renderer's lines
    straight to a `MarkupControl` is a dark island on Light — legible, so `FrameContrastTests` cannot see it;
    `ScreenThemeTests.NoLightSettingsFramePaintsADarkPlane` can.
  - **Dark resolves to the constants byte for byte** (`IsIdentity`), so no Dark frame moved. A dark theme
    keeps each role's lightness and takes its background's hue shift; a light one mirrors L* (100 − L*) and
    keeps the tint, the menu shadow is placed below the darkest plane, and every ink is then held to
    `Contrast.Floor` on the planes it is drawn on (`PlanesUnder`: a label never sits on the menu's selected
    row). The wells are the *lightest* thing on a light screen — the input-field convention there.
  - **`Paint` rewrites colours and nothing else**: escaped `[[`/`]]` and `link=` targets are text; a run of
    `█░▒▓` is a colour *sample* and keeps its hex even when it equals a role's (F2's swatch of a highlight
    that happens to be `#00f5b7`); a foreground that is no role (a world's accent) is held to the floor on
    the plane it lands on, except on Dark, which stays as it was.
  - A bordered modal's title, border and unstyled text are the framework's cyan and `#eeeeee`, 1.4:1 on a
    light backdrop; `ScreenTheme.Frame` recolours them off Dark, and on Dark gives the border and title the label/value
    inks (the terminal mockups' grey frame, wave 23) while the text stays the framework's. **The workspace popups follow it too** (⌃P, quit, ⌃B panel,
    search, game data, message log, history): each has a `Scheme` the app sets in `SchemePopups()` (on
    `ApplyTheme`), paints its plane with `Scheme.Colour(MenuBg)`, its lines with `Scheme.Lines` and its frame
    with `Scheme.Frame`; ⌃P's prompt well takes `EditBg` off Dark. Dark is byte for byte unchanged.
  - **The header's fills are derived per theme** (`WorkspacePalette.HeaderFill`/`HeaderInk`/`HeaderMuted`): on a
    light theme a segment's fill is deepened until light ink clears 4.5:1 on it, and the muted right cluster is
    held to 4.5:1 on the status plane; a dark theme's fills are as they were. The native header reads the same
    inks through `ChromePalette.BrandInk`/`HeaderMuted`. The low-vitals cue is `WorkspacePalette.Low`: the notice
    ink on dark, a deep orange held to 4.5:1 on light, in the status row, the vitals strip and the gauges.
- **A trigger's `route` says three things, and the third is "nothing"** (`TriggerActions.MainWindow`,
  Core; F2's `route` list). `SpawnTarget = null` has always meant *this rule adds no destination — the
  line follows whatever the other matched rules decided*, which is exactly what a highlight rule wants.
  F2 labelled it `main`, so it read as a destination, and "highlight it and leave it where it was" looked
  like something the screen could not express. It is `(none)` now, and it is what a new rule defaults to.
  - **`main` is a real destination** — the matching session's own window. It earns a **reserved word**
    rather than being spelt as the window's title because one trigger set is shared by every character
    that lists it and a title can only name one of them; nothing collides, since a character's session
    window is titled after the character and `main` is only the rail's label for it.
  - **Gag suppresses the *default* delivery and nothing else.** Every destination a rule asked for
    survives it — always true of a spawn pane (`route: Chat` + gag has always meant "only in Chat"), and
    now true of `main`, so `route: main` + gag keeps the line where it used to delete it.
  - **Destinations are deduplicated.** They were not, and `WorldSession` raises one `SpawnLine` per
    entry, so a highlight rule pointed at the same pane as its capture rule delivered every line twice.
  - **A highlight rule needs no route to reach the pane a capture rule sent the line to.** There is one
    line and one set of destinations, and every matched rule's highlight is on it. Do not "fix" that into
    a per-rule delivery.
- **A prompt reaches the pane again, and everywhere a line reaches** (`WorldSession.OnOutputReceived`,
  Core; `fix(prompt)`, `cd06e8b`). `22bd97f`'s header/status-bar rewrite deleted the one render that ever
  read `CurrentPrompt`, so a prompt was parsed and stored but shown nowhere. **A prompt is now an ordinary
  line through `ProcessOutputLine`**, the same function every other line of output runs through, so it
  reaches scrollback and the spill, `PlainTextLogSink`/`HtmlLogSink`, `RestoreLog`, `OutputSearch`, the
  trigger/alias/macro engines, and the unread/activity/away bars, exactly as a line the server terminated
  with its own newline would. **On a MUD that prompts after every command, this is one extra line per
  command** — the cost of the fix, not a defect in it; Mudlet does the same, and it is what
  "searchable and trigger-visible" requires. Two decisions not to relitigate.
  **It lands exactly once.** `ProcessOutputLine` is handed the pre-emoji `raw` line, not the
  already-substituted one built for `CurrentPrompt`/`PromptChanged` — handing it the substituted line
  would run emoji substitution twice. **A prompt boundary with no printable run prints no line.** A burst
  that ends in bare SGR (`ESC[0m`) or an erase sequence and then goes quiet for the hold buffers nothing in
  `AnsiParser`, so `Flush()` returns null; `CurrentPrompt`/`PromptChanged` still update, but
  `ProcessOutputLine` is not called — that is a boundary, not a blank line the server sent, and is the
  opposite case from `fix(line)`'s genuinely blank line, which does print. Getting this backwards means a
  blank line lands in every buffer once per prompt, forever.
  - **The line carries `StyledLine.IsPrompt`**, set once at the end of `ProcessOutputLine` on the line
    actually delivered — not threaded through `StripColour`/`ExpandTabs`/the trigger engine/emoji
    substitution. It travels through `LinePrinted` and `SpawnLineEventArgs` for free, since both already
    carry a `StyledLine`, and round-trips through `StyledLineCodec` (a previously-unused flag bit, so no
    `RestoreLog` format-version bump). **Wired, not yet acted on**: nothing today gags, logs, restores,
    searches or badges a prompt any differently from an ordinary line because of this bit.

- **The same client runs in a desktop window, on a console driver of our own** (`SharpMUTerm.Avalonia`,
  `sharpmuterm-window`; prototype). `AvaloniaConsoleDriver` implements SharpConsoleUI's `IConsoleDriver` and
  `IGraphicsProtocol` — both public, and nothing in the framework casts to a concrete driver — so
  `SharpMUTermApp` runs unchanged: the framework writes cells into a `CellGrid`, `Flush` publishes an immutable
  `ScreenFrame`, and `TerminalView` paints it with Skia. It exists for Windows, where ConPTY drops Kitty
  graphics. Things not to relitigate:
  - **It reports Kitty and is the terminal at once.** The client sends a picture exactly as it would to kitty
    (`TransmitRawRgb` plus `U+10EEEE` placeholder rows); the driver keeps the pixels (`PictureStore`) and
    `CellRenderer` draws each placeholder cell as its slice of the picture. Nothing on the client side knows a
    window is involved, so a picture scrolls, clips and freezes with its pane as it does in kitty.
  - **Keys follow `AnsiInputParser`'s spellings field for field** (`KeyMapper`) — Ctrl+letter carries its
    control byte, Alt+letter the letter — because every key table here was written against them. Printable
    keys come from `TextInput`, never the physical key, so layouts, dead keys and the IME work. Clicks are
    *synthesised* (`MouseMapper`) in `UnixStdinReader`'s shapes, including the 100 ms press repeat.
  - **The client loop runs on its own thread**; `ConsoleWindowSystem.Run` blocks, and Avalonia must keep the
    main one. They meet only in the driver. Closing the window sends ⌃Q, so it goes through `QuitOverlay`.
  - **`Program.RunLive` is the one composition root for both hosts** (`ClientHost` says what differs; see
    *One client, several hosts* below): same files, same save on exit. `--demo-config` in the window builds the app the snapshot way, saving nothing.
    Focus reporting is off: its focus-in is a disguised Tab, and a window would only misread real Tabs.
  - **A snapshot scene on a non-headless driver does not wait for its pictures** (`AwaitSnapshotPictures`):
    the Kitty transmit is UI-thread work, queued until the loop runs, so waiting before `Run` deadlocked.
  - **Block elements, box lines, rounded corners and powerline wedges are drawn as shapes** (`Shapes`), and
    the cell is whole device pixels; a font draws them to its own ascent, which leaves seams. Icons in the
    Private Use Area are looked up in a Nerd Font **by name** before the platform fallback, which on Linux can
    pick a face that draws PUA code points as hex boxes. No font is bundled: with no Nerd Font installed the
    chrome's icons are tofu.
  - **The window has no title bar** (`MainWindow.DecorationsFor`: `None` on Linux and FreeBSD, `BorderOnly` elsewhere; `--title-bar` restores it). The client's
    header is the top of the window. A drag on a *blank* header cell moves it and a double-click maximises
    (`WindowChrome`); a press on header text is still the client's. Resizing is a 5-pixel band at each edge,
    done by us with `BeginResizeDrag`, because a borderless window on Linux gets a border only from some window
    managers. There is no close or minimise button: ⌃Q quits. **⌥⏎ maximises and restores** (Windows
    Terminal's chord), which takes the client's ⌥⏎ newline in this host. The newline is ⌃⏎ or ⇧⏎ here: a
    window reports both modifiers, so they reach `InputBarControl`'s existing modified-⏎ arm with no change on
    the client side (`NewlineKeyTests`). The client's surfaces name each host's own newline: ⌃P and `--help`
    read `ClientHost.Keys`, so the window's say ⌃⏎ and the terminal's say ⌥⏎ (`HostParityTests`).
  - **stdin is detached at start** (`Console.SetIn(TextReader.Null)`, as `--snapshot` does). A window has no
    stdin, and the framework reads a redirected one behind a modal "Reading input" dialog that stays up while the
    pipe is open. **On Windows `--help`/`--render-png` borrow the parent console** (`AttachConsole`) when output is
    not already redirected, because a `WinExe` has none.
  - **On Linux the window is undecorated, and that is the Wayland fix.** Avalonia 12 has no Wayland back end, so a
    Wayland desktop runs it through XWayland, where `BorderOnly` puts Avalonia in forced-decoration mode: it draws its
    own border, grips and a ~9 px shadow *inside* the X window and publishes no `_GTK_FRAME_EXTENTS`, so the compositor
    counts the shadow as window and the content stops short of every edge (measured under Weston: X window 1230×850,
    content 1213×833; undecorated, 1212×832 both). `None` there, a 1 px `Edge` hairline of our own while windowed,
    resizing already ours. Windows keeps `BorderOnly`, whose border is the system's and outside the window.
  - **Full screen (F11) and windowed full screen (⇧F11) are the window's** (`ClientHost.WindowModes` → `IWindowModes`,
    null in the terminal and headless; Avalonia `WindowModes`, `MainWindow.SetMode`/`ToggleMode`; Tui
    `SharpMUTermApp.WindowModes.cs`; Core `WindowMode`). Both chords are in `HostKeys.Reserved`, acted on by
    `TerminalView` and the native composer. Full screen is `WindowState.FullScreen`; windowed full screen is a Normal,
    undecorated window placed on the screen's `Bounds` (`_windowedFullScreen`), because a maximised window stops at the
    taskbar. The same key goes back to what came before (windowed or maximised, `_beforeFullScreen`); ⌥⏎ from either
    leaves it for maximised; the window manager maximising or full-screening ends windowed full screen. While either
    covers the screen nothing resizes or moves the window. ⌃P `window:full-screen`/`window:windowed-full-screen`
    (titled *Leave …* while in it) and the output's right-click menu list them only while `CommandContext.WindowMode`
    is set, and F7's *Window* page (`BuiltInSettings.Window`, registered only where the host has modes, not in `All`)
    sets `AppConfiguration.WindowStart`, applied when the window opens, never live.
  - **The window opens where it was last closed** (`AppConfiguration.Window`, Core `WindowPlacement`: ordinary bounds in
    screen pixels plus `Maximised`; `MainWindow.NotePlacement`, `WindowFit.Remembered`). Nothing persisted it before, on
    any OS. The window writes the record into the shared configuration 500 ms after the last move, resize or state change,
    only while ordinary or maximised (a minimised Windows window reports −32000), and the client's save on exit keeps it.
    On open it is clamped to the screens there are now (`FloatingBounds.ClampTo`, with `RememberedSlack` so a snapped
    window's invisible Windows border does not creep it inward) and sized in the landing screen's logical pixels.
    `WindowStart` *as last closed* (`Windowed`) also re-maximises; `--size` skips the record for the run. It is not a
    settings edit (`SettingsHistory.NotSettings`). Verified under Xvfb + openbox; not yet run on Windows.
  - **Restoring re-applies the remembered normal size by hand** (`MainWindow.OnPropertyChanged`). On X11 a
    `BorderOnly` window's border is Avalonia's own (`DecorationInset`, part of the window only while it is not
    maximised); a restore laid out before the window manager's restored size arrives pushes the *maximised*
    `Width` back with the border added, and the window "restores" larger than the screen — about one in three
    quick toggles under openbox. The size is recorded only once a state change has settled (500 ms).
  - **The client's main window is not scrollable** (`_window.IsScrollable = false`, in the Tui, so it holds in a
    terminal too). A frameless scrollable window reserves a scrollbar column whenever its content is taller than
    it; a shrink passes through that state for a frame, the column narrows the status line into a second row,
    and the extra row keeps the column — a stable layout one column short with the input bar a row up. That was
    the "maximise does not work" report, seen on restore. `ClientResizeTests` grows and shrinks a live client.
  - **`--render-png`** draws a demo frame through the real loop, driver and renderer with no window, and CI
    checks it carried a picture. `TerminalViewTests` drive a headless Avalonia window with the Skia renderer.
  - **Not done**: no cursor blink, no IME composition preview, no window title from the session, cell-level
    selection only (it is the framework's), no bundled font, never run on Windows or macOS by a person.
- **The client says what is under the pointer; a host only shows it** (`Tui/Pointer/`: `TargetAt`,
  `PointerMenu`, `IPointerPresenter`; `ClientHost.Pointer`). Every mouse frame is also marshalled to
  `OnPointerFrame` on the client's thread, which works out the target (divider, rail row, tab, link, output,
  command line) with its pointer shape and tooltip, and hands the host a hover, a right-click menu or the
  panes' scroll positions. Nothing in it consumes a frame: the framework and `PaneDragTracker` see every
  frame as before. Decisions not to relitigate:
  - **The divider cues are cells, so both hosts have them.** A pane divider recolours to
    `WorkspacePalette.RuleHover` under the pointer and while dragged; a drag moves the border to the pointer
    (`PaneResize.DragBorder`, which changes only the two children either side), a double-click evens the
    split (`PaneResize.Even`). A recolour costs no cell and moves no pane rectangle — the NAWS rule. While a
    drag is held the 100 ms bare-press repeat is read as "the pointer is here".
  - **No divider row where a tab strip or a strip panel already marks it** (`PaneExtent.DividerRows`, read by
    `LayoutSolver`, `PaneExtent`, `PaneResize.Minimum` and `BuildLayoutNode` alike). Stacked, there is no row
    above a pane that draws its own tab strip (`PaneNode.DrawsHeader`, host-derived by `PanelSizing.Apply`
    like `FixedRows`, false until then): that strip is the boundary, and its empty run past the last tab is
    registered as the divider (`DividerSlot.HeaderPaneId`, `HeaderFill`) — the same hover, `DragBorder` drag,
    double-click and tooltip, lit by recolouring those cells after the paint (`PaintHeaderDividers`; the
    control's own background is what its content inherits, so it cannot be set there). A tab, its `×` and the
    `│` between tabs stay the framework's, and `PaneDragSurface.IsDragHandle` keeps the run from starting a
    window drag. There is no row either side of a fixed strip panel; it sits flush, and an *unfocused* strip is
    recessed (`SurfaceToneIn`), so it is never the same plane as an unfocused pane. `WorkspacePalette.Recessed`
    is the backdrop's step on a dark plane and a shallower 0.90 on a light one (`LightRecessScale`, about L* 87
    under Light's L* 96 panes, twice the light backdrop's step), so Light's background chips and strips are not
    the deep grey a dark theme's step gives. Side by side, nothing changed. The
    freed row went to the panes, which is the point and a NAWS change; `StackedDividerTests` and the
    `split-stacked` view are the pins.
  - **A panel's heading band is a boundary too, in the cells** (`PaneNode.DrawsHeading`, set by `ApplyHeadingPanes`
    after `ApplyAll` for a lone composer or who-here pane, `PanelSizing.DrawsHeadingBand`; `HeaderPanes` counts it).
    Roleplay's composer over who-here has no divider row; the HERE band's empty run is the handle (`HeadingFill`),
    **read off the paint** (`MeasureHeadingRuns`, before `PaintHeaderDividers`: the longest blank run on the band's or
    the lit rule's plane), because three renderers lay their headings out three ways. Who-here draws its band before
    the roster arrives, so the boundary never comes and goes. **Not in the window** (`HostChrome.Strips`): its native
    panels lie over that row and take its presses, so it keeps the divider row. `HeadingDividerTests`.
    **Under `Strips` the cells draw no band at all** (`PanelHeadingInk` is null, the bare accent label): the window
    paints each half of a divider row in the plane read off the cell beside it, so a band under a native panel's heading
    was read as that pane's plane and drew a filled bar across the seam (wave 23's regression).
  - **The rail is `rail │ panes`: the spacer column after the rule went to the panes in wave 24** (NAWS +1 column).
    Measured, not preferred (`RailEdgeTests`): the mockup lets the planes carry the rail's edge (~6 L*), but here an
    unfocused pane is 2.9 L* above the backdrop on Dark (a tinted one less) and the rule 15.9, so the rule stays and
    the rail-coloured spacer beside it separated nothing. Pane text meets the rule as at any pane divider.
  - **The menu is the ⌃P catalog's own entries** (`AddCommands`), so it cannot offer an action the keyboard
    lacks, and each says its key (`ShortHint`). A right-click on a link or output focuses that pane first,
    and on a tab activates it, so the entries act on what was clicked.
  - **Link and tab hit tests read the framework's private paint geometry** (`FrameworkHitTests`:
    `MarkupControl._cachedRowLinks`/`GetRowPaintX(int)`/`_cachedOriginY`, `TabControl.GetTabIndexAtX`).
    A rename costs the hover and nothing else; `PointerTests.TheHitTestsTheHoverNeedsAreStillInTheFramework`
    fails on the release that does it.
  - **The window** (`WindowPointer` on the driver; `TerminalView`): the cursor from the target's shape (a
    window edge first), a tooltip after 500 ms, a faint plate over a link, tab or rail row, a native
    `ContextMenu` in the client's theme variant, and **overlay scrollbars** drawn over each pane's right
    edge — never in a column of it, which would make the pane narrower than in a terminal and change what
    NAWS reports. A press on a bar is the window's and never reaches the client. A right press is sent as a
    whole click, because the menu takes the pointer and the release would never arrive.
  - **The terminal** (`TerminalPointer`): pointer shapes over OSC 22 on kitty, Ghostty and foot, through the
    same raw write `?1004` uses. No tooltips, menus or scrollbars: nothing in a terminal can draw over cells
    without taking them.
  - Screenshots of the window's cues come from a real window under Xvfb, driven with XTest; `--render-png`
    has no pointer and cannot show them.
- **The window draws native views over the cells, and the cells stay** (`DesktopLayer`, `HeaderButton`,
  `VitalsGauges`, `MapCanvas`, `WhoHereList`, `QuickBarButtons`, `NativeMenu` in Avalonia; `SharpMUTermApp.Desktop.cs`;
  Client `VitalsModel`, `MapViewModel`, `WhoHereModel`, `QuickBarModel`, `LayoutCommands`). A Layouts button in the
  header, native vitals gauges, a native map, a native who-here list and native quick-bar buttons. Decisions not
  to relitigate:
  - **An overlay, never a cell.** The layer is a `Canvas` above `TerminalView` in the window's root panel; the
    client paints every cell exactly as in a terminal underneath, so no pane rectangle moves (NAWS), the parity
    test (which compares cells) does not see it, and a host that draws nothing native loses nothing. A native
    view covers its pane's output rectangle and paints the pane's own plane, read off the frame's cell there, so
    tint and focus show through without the client saying them twice.
  - **The channel is `IPointerPresenter`**, the one the scrollbars ride, with two default-implemented members
    (`Panels`, `HeaderActions`) so the terminal and the test presenters need no change. `PublishPanels` runs on
    `PostBufferPaint` and publishes only on change; a panel is on screen when its window is a realised pane's
    front tab **and no modal is open**. A settings screen, ⌃P or F1 is drawn in cells over the panes and a native
    view would sit on top of it; a modal covering the whole window leaves the main window unpainted, so
    `ModalStateService.StateChanged` publishes too (`TheEditLinkDispatchesTheF4ScreenAndNoNativePanelCoversIt`). The map's model is rebuilt only when `RenderMap` has run since (`_mapRevisions`), and its walk
    callback is one instance per window so an overlay compares equal frame to frame.
  - **Data is a view-model both hosts draw.** `ReadVitals` builds the `VitalsModel` that `VitalsStripRenderer`
    draws as cells and the gauges draw natively; `VitalsModel.LowShare` is the one low threshold
    (`StatusMeterRenderer.LowShare` reads it). `MapViewModel.From` is the current room's area and level, nearest
    first, at most 1,500 rooms, names bounded. `ReadWhoHere` builds the `WhoHereModel` and `QuickBarEntries` the
    `QuickBarModel` that `WhoHereRenderer`/`QuickBarRenderer` draw as cells; row or item N is the same person or
    binding in both, and the empty/unknown sentences and the `F4 edits keys` hint live on the models.
  - **The window never builds a command.** The Layouts menu is `LayoutsMenuItems()`, built on the client's thread
    (`HeaderAction.Menu`), each entry a registry dispatch: `layout:lib:apply:<id>`, `…save`, `…save-new`,
    `…use-world`, `…use-character` (a `CommandFamily` that lists nothing on ⌃P — ⌥M is the keyboard's list), plus
    `layout:layouts` for *Manage layouts…*. Those ids run the ⌥M list's own methods, which now return a
    `LayoutActionResult` the list shows as its status and a command shows as a notice. A map click is
    `PanelOverlay.WalkTo` → `WalkFromMap`, the method a cell map's `mux:map:` link ends in. A who-here or quick-bar
    click is `PanelOverlay.Pick(index)`: the client reads row N back from the overlay it *published* for that
    window (out of range is nothing) and runs `OfferLook` / `RunQuickMacro`, the cell links' own methods, on the
    window's own character. `F4 edits keys` is `PanelOverlay.Dispatch(QuickBarModel.EditCommand)`
    (`screen:keypad`). One pick callback per window (`_panelPickers`), for the map walker's reason.
  - **Input, by view.** The header button is the window's alone: press, release, wheel and movement stop at it,
    a right press included, and nothing reaches the client (`ThePressOnTheLayoutsButtonNeverReachesTheClient…`).
    It never takes focus. It sits over the header's last three cells, which the header always leaves blank
    (`right` ends in three spaces), clear of the 5 px resize band, and stands down if any of them holds text.
    The vitals gauges are `IsHitTestVisible = false`: every pointer event goes to the cells, so focus, the
    pane's menu and selection are the terminal's. The map takes the pointer (wheel zooms about the pointer,
    drag pans from the character's room, double-click re-centres, click walks) and hands a right click on to
    the client as a right click on the cell (`TerminalView.ForwardRightClick`). The who-here list and the quick bar
    take the pointer the same way (hover plate, tooltip, left click is a pick, right click forwarded, wheel
    swallowed) and are `Focusable = false`, as the map is: the keyboard stays on the client's command line. The
    quick bar lays out the cells' rule in pixels — the link first, then bindings in order, `+N` for the rest, whose
    `NativeMenu` entries pick by the same index. Every binding is drawn alike; only a key that does not fire is dim.
  - **Gauges choose their arrangement from the pane's height alone**: stacked blocks when every meter and the
    target fit as name-over-bar, else side by side, where the words shrink (`Mana · low 23 / 120`, then
    `mp! 23/120`, then `mp 23`) before a bar goes under 24 px. The UI font, not the cell font: this is the window's
    presentation. `hp`/`mp`/`mv` read as Health/Mana/Movement (`VitalsMeter.Title`).
  - **Not done**: no animation on a
    gauge change; the map draws one level and area (other levels show only as stairs marks, other areas only as
    a coloured spur), with no room symbols beyond the game's own; the button's icon is the only header action. The window's menu is Avalonia's `ContextMenu`, which needs a second
    click under a WM-less X server to take the first item (seen under Xvfb only).

- **The header and the sidebar are data, and the window draws them natively beside the cells** (Client
  `Chrome/HeaderModel`, `Chrome/SidebarModel`; Tui `Hosting/ClientHost.cs` `HostChrome`, `Pointer/SharpMUTermApp.Chrome.cs`,
  `ChromeOverlay`; Avalonia `NativeChrome.cs`: `NativeHeader`, `NativeSidebar`; `DesktopLayer`'s `NativeLayout`).
  Decisions not to relitigate:
  - **One model per surface, and the cells render from it.** `BuildHeaderModel()` feeds `HeaderMarkup(model)`;
    `BuildSidebar()` feeds `BuildRail()` (`SidebarModel.Rows()` is Core's `RailModel.Build` over the same tree).
    `SidebarModel` wraps Core's `RailWorld`/`RailCharacter`/`RailWindow` tree rather than duplicating it, adding the
    selected window, collapsed, targets and value equality. It is not called `RailModel` because Core's `RailModel`
    is the row projection. The header's presence dot reads `ConnectedCharacters()`, the same answer as the rail's
    dot and the fraction. While ⌃B is armed `HeaderModel.Prefix` carries `PrefixPanel.Entries` (key, title, why it
    is blocked) and the exit, so the native header shows the keymap where the cell header shows its strip.
  - **The window's character pill opens a menu; it does not go anywhere** (`HeaderModel.CharacterMenuTarget`,
    `HeaderCharacterMenu`, `NativeHeader.OpenCharacterMenu`). Going to the character in front went where the reader
    already was. The menu lists every configured character by world (the one in front checked and disabled, ⌥J/⌥K on its
    cycle neighbours), then Connect/Disconnect, Worlds & characters (F5), Add a world. Every entry is a ⌃P command, asked
    for and answered over the sidebar's row-menu channel (`RowMenu`/`RunSidebarMenuEntry`, so an entry not offered is
    refused). The cell header's character is not a link; ⌃P, ⌥J/⌥K and the rail's row menu are the terminal's way.
  - **`ClientHost.Chrome` (`HostChrome(Header, Rail, Tabs)`, required) says which chrome the host draws, and the client
    leaves no cell for it.** `HostChrome.None` for the terminal, the snapshot, `--plain` and the tests;
    `Desktop` (header, rail, status row and field) for the window (`WindowHost.Create`, from `WindowOptions.Chrome`; `--cell-chrome` and
    `Native` (header, rail and tab strips) for the window (`WindowHost.Create`, from `WindowOptions.Chrome`; `--cell-chrome` and
    `--render-png` say None). It is a flag per part, not a size: the space is the host's own business (44 px, 244 + 8 px,
    `NativeLayout`), and the client is only told the part is not its to draw. With `Header` the header control is
    `Visible = false` — a hidden sticky band takes no row — and `ChromeRows()` counts no header row, so the
    input-height veto (`SyncInputHeights`) and the layout agree. With `Rail` `BuildWorkspaceRow` builds the pane area
    alone (no rail column or divider; `_railColumn` is null, so `ApplyRailWidth` does nothing). Everything
    else follows from arranged bounds: `PaneOutputRects` and so per-pane NAWS are the panes the cells really hold.
    `HostChromeLayoutTests` pins rows, rectangles, NAWS and the veto at 80×6.
  - **The window moves the cells out of the way; nothing native sits over a cell.** `DesktopLayer` spans the window
    and sets `TerminalView.Margin` to `NativeLayout.Insets` (header height on top, sidebar width plus an 8 px gutter of
    the sidebar's plane on the left; the slim width while `Sidebar.Collapsed`), so the view, the grid it hands the
    driver and every pane are what is left. `MainWindow` sizes the window as the `--size` grid plus the insets.
    Panels and the cell-mode header buttons are placed from `DesktopLayer.CellOrigin`; scrollbars, hovers, tooltips
    and pointer-to-cell mapping are the view's own coordinates and needed no offset. The window's resize band is
    measured against the *window* (`TerminalView.EdgeAt` translates), so it works over the header and sidebar too
    (`ResizeFromChrome`, `EdgeCursorFromChrome`); a blank cell on row 0 moves the window only while
    `CellsHoldHeader` (row 0 is a tab strip otherwise). The native palette (`PaletteOverlay`) is the root panel's last
    child and centres over the whole window, its card starting under the header (`ThePaletteCentresOverTheWhole…`).
  - **The channel is `IPointerPresenter.Chrome(ChromeOverlay)`**, published only to a host whose `Chrome.Any`, on
    `PostBufferPaint`, the main window's `Activated`/`Deactivated`, and every `RefreshHeader`/`RefreshRail`/`ToggleRail`
    (`PublishHostChrome`): with no cell of either a change may paint no frame. Only on change. It carries no
    rectangles; `ChromePalette` carries the planes (`HeaderPlane`, `RailPlane`, `Ink`) and the notice voice, because
    there is no cell to read them off.
  - **A click hands back a target the client put in the model**, and `ActivateChromeTarget` refuses one the last
    overlay did not offer (a rail target is offered only when `Drawn.Rail`). Rail targets go to `DispatchRailTarget`,
    the search box and brand to `HeaderModel.PaletteTarget` (opens ⌃P, never toggles it shut), *Add a game* to
    `term:welcome`, the header's sidebar toggle to `SidebarModel.CollapseTarget` (`ToggleRail`, what ⌃B b runs). Never
    `OnLinkClicked`, and the host spells no command.
  - **A modal does not hide the chrome.** ⌃P, a settings screen, the composer and the quit prompt are drawn in the
    cells, which no longer reach under the header or sidebar, so the chrome stays where a desktop app's stays, under
    a veil, and takes no click (`ChromeOverlay.Interactive`, `MainWindowInFront`; refused client-side too). The
    settings screens and F1 size to the driver's screen, which is the cell area, so they fit and centre there.
  - **The fold button is the header's** (wave 33, `NativeHeader.Toggle`): a 16 px sidebar glyph (column shaded while open) in a
    28 px square left of the brand, centred over the folded strip, offered only under `Drawn.Rail`, open or folded.
  - **Folded, the sidebar is a 48 px strip**: an accent mark per world, a disc with the initial
    per character (filled while connected, an unread dot), "+" at the foot; names in tooltips.
    The cell rail's folded strip marks each world with an accent `▌` row and gives characters two letters where two
    share an initial (`RailRenderer.CollapsedWorldMark`, `InitialLength`).
  - **Input**: every press, release and wheel over the native views is the window's (`NativeChromeView`); a right
    press does nothing (there is no cell under it to forward to), and nothing is focusable. A left press on empty
    header space calls `TerminalView.WindowGestureFromChrome`: edge band resizes, the rest moves the window,
    double-click maximises. The header leaves the header buttons' slots clear; with a native header the buttons sit
    in it, 30 px, right-aligned.
  - **Parity is cells against cells under the same `HostChrome`.** `HostParityTests` draws every view three times inline —
    both hosts told `None`, `HeaderAndRail`, then `Native` (tabs too) — and the looping pass with `Native`, comparing every
    cell. Telling both hosts the same arrangement keeps the comparison a comparison of drivers (the guarantee it
    exists for), and covering both arrangements means the layout a person actually runs in the window is held to
    the terminal's cell for cell, rather than compared below an offset or skipped. What the native header and
    sidebar *say* is held to the cells by the shared models (`NativeChromeModelTests`), not by pixels.
  - **An overlong sidebar scrolls** under the title and above the foot button, with the wheel or the panes' overlay
    bar (4 px, 8 px under the pointer, dragged by its thumb); rows are laid out unscrolled, the scroll clamped, and
    a row half under the title is clickable only where it shows (hit areas intersect the list).
  - **⌥C moves the keyboard into the sidebar, in both hosts** (`SharpMUTermApp.RailKeys.cs`; `SidebarModel.Cursor`;
    ⌃P `layout:rail-keys`; the `rail-keys` view). ↑↓ Home End walk `NavigableRows()`, ⏎ goes where a click goes
    (`DispatchRailTarget`), Esc or ⌥C hands the keys back, and any other key hands them back *and* does what it does
    on the command line. Focus never moves: the cursor is client state `HandleWindowKey` reads first (`TryRailKey`),
    the way an armed ⌃B is, and every other global shortcut leaves it before acting. The cell rail draws the row on
    the armed band padded to the rail's widest row (no cell spent; inks re-held to the floor on the band,
    `RailRenderer.OnBand`); the native sidebar draws an accent ring and scrolls the row into view. ⌥C because it
    is `ESC c` (one Alt chord in a terminal), C names CONNECTIONS, and nothing claimed it — not `AppShortcuts`, the
    bar's table, nor the window's `HostKeys.Reserved`. **While the sidebar holds the keys both command lines wear the
    idle band** (`SyncComposerBands` reads `_railCursor`, and `UpdateInputChrome` repaints the prompt to match): ⏎ goes
    to a row, not to the game. The window's command line is cells, so it follows with nothing of its own.
  - **A right click on a sidebar row opens the client's menu for that row** (`SidebarRowMenu`, `RunSidebarMenuEntry`;
    `ChromeOverlay.RowMenu`/`RunRowMenu`; the cell rail's pointer menu reads the same method). Entries are registry
    commands with their keys (switch, connect/disconnect, edit in F5/F9, go to, close, clear), each offered only if
    the registry resolves it; running one brings the row forward first, and an id the menu did not offer is refused.
  - **Not done**: no animation when the sidebar folds; the command line keeps its armed band while the sidebar holds
    the keys; the terminal has no row menu (no pointer menus there), its entries are ⌃P's.

- **Characters and worlds can carry a picture** (`CharacterDefinition.Avatar`, `WorldDefinition.Avatar`; Core `Avatars/`:
  `AvatarSource`, `AvatarPicture`; `TextRule.Image`; Tui `AvatarStore`, `AvatarKittyImages`, `DemoAvatars`; Avalonia
  `AvatarBitmaps`; the `avatars`/`avatars-collapsed` views). A source is an absolute path or `~/…` to a picture file, or
  `https://` (no user info, bounded length, no control characters), read capped at 4 MiB with a 15 s timeout (a file at 32 MiB, `MaxFileBytes`: a phone photo is cut to a copy). The reader is
  `avatarFetch:` (the `save:` family: null by default, so tests and snapshots read nothing; `Program` passes
  `AvatarSource.LoadAsync`). Each source is read once a run, cut to a centred square, scaled to 64² and kept as one
  `AvatarPicture` instance, so a model carrying it compares equal frame to frame; a failure is remembered. `BuildSidebar`
  resolves character, then world, then none (`RailCharacter.Avatar`). **The cells spend no cell on it**: a picture
  replaces the dot and its space (two Kitty placeholder columns, a greyed copy when offline) and only where
  `CanPlaceKitty`; else, and in the send group, the dot stays. The window draws it round, with a presence mark, in the open
  and folded sidebar and the header pill; F5's field has a Choose… button (the platform picker).
  **A picture is kept as a copy** (Core `AvatarLibrary`, `AvatarCrop`, `AvatarCropStage`, `PngWriter`; Tui
  `SharpMUTermApp.Avatars.cs`; `avatarCopies:`, the `save:` family, so tests and snapshots copy nothing): on each
  `SaveConfiguration` and at start, every source that is not already a copy is read, cut to its crop (centred unless the
  window's crop step chose one, `SettingsForm.PictureCropped` → `ChooseAvatarCrop`), written as a 128² PNG to
  `avatars/avatar-<guid>.png` beside `config.json` (`.new` then rename), and every setting naming it is re-pointed through
  `PersistConfiguration`. A failed read keeps the source. Copies nothing names are deleted at start only (`Prune`), so an
  undo in the run never points at a deleted file. The crop step is the settings window's `AvatarCropView` over the page
  (drag, wheel, slider, arrows, ± zoom 1–4×; Enter uses, Esc cancels and does not close the window). Choose… always goes
  through it: the picture is decoded at most `CropDecodeSide` (2048) a side, and one it cannot open is not set (the box says why).
- **The window draws each pane's tab strip and the scrolled-back band natively, over rows the cells keep**
  (`HostChrome.Tabs`, `HostChrome.Native` = all three, the window's default; Client `TabStripModel`/`TabChipModel`,
  `ScrollBandModel`; Tui `Pointer/SharpMUTermApp.PaneChrome.cs`, `PaneChromeOverlay`; Avalonia `PaneChromeViews.cs`:
  `NativeTabStrip`, `ScrollBandView`; surfaces `tab-strip` (`NativeChrome`) and `scroll-band` (`CellsUnderNative`)).
  Decisions not to relitigate:
  - **Unlike the header and rail, the strip keeps its cell rows.** One cell grid cannot be inset per pane; the client
    paints the strip rows blank in the pane's recessed plane after the frame (`BlankNativeTabStrips`, `PostBufferPaint`)
    and the native strip lies on them. **Under `Tabs` a strip is two rows** (`TabHeaderStyle.Separator`, `TabStripRows`),
    the mockup's ~40 px with 14 px labels centred in the tabs; `PaneOutputRects` reads `TabHeaderHeight`, so NAWS is the
    pane less two rows, never a native view over a row of output. The band needs no blanking: its cells stay under it.
  - **`HostChrome.PaneGutter` (the window) gives every pane two blank columns either side** (`tabs.Margin`,
    `PaneGutterColumns`) **and a blank row above an output window's first line** (the content's `Margin`,
    `PaneGutterRowsFor`; none for a panel or a map, drawn natively over the whole pane), in the pane's plane, so output
    starts the mockup's ~20 px in from the pane's edges rather than one cell's 8.
    The columns are lost by the pane: `PaneOutputRects` subtracts the margin and NAWS follows. A native panel is
    published over its output rectangle *and* the gutter (`PublishPanels`), since those cells hold nothing and the panel
    pads itself. The terminal has no gutter. `NativeTabStripTests.TheStripTakesTwoRows…` pins both against the cells.
  - **The selected tab is the mockup's card** (wave 33, `NativeTabStrip.Render`): the pane's plane, a hairline on three
    sides, radius 8 at the top, open onto the pane; no accent bar. In the focused pane that hairline is `NativeTokens.Focus`
    (the command line's focus edge), the only focus cue the strip adds: the pane's plane already says it, but two strips side
    by side read alike. Underline, accent top edge and pill looks were tried in a real window and dropped
    (`ux-wave33b/tabs/`).
  - **One model per strip, and the cells title from it**: `BuildPaneTabs`/`RetitlePane` build `StripModelFor` through
    `Drawing(TabStrip, paneId, …)` and `TabTitles.Strip` writes the titles; the band is recorded in
    `RefreshScrollSplitBar`. Published through `IPointerPresenter.PaneChrome` (default member) on `PostBufferPaint`
    and modal changes, only on change, never while a modal or the native F1 covers the panes. Bands go to every host
    with a presenter; strips only where `Tabs`.
  - **Every gesture ends in the cell one's method, and is refused unless offered**: a tab → `ActivateStripTab` (what
    `OnTabChanged` runs), its × → `CloseStripTab` (what the cell × runs; only where `Closable`), a right click →
    `OpenTabMenu` (`AddTabMenu`, the cell tab's menu), `+N ▾` → `OpenTabOverflow` with the recorded `MenuModel`, the
    band's button → `ReturnToLiveTail` (End's and ⌃End's path).
  - **Presses**: the views hit only their tabs and buttons (`ICustomHitTest`); a press on the strip's empty run goes to
    the cells, where the strip row is the stacked divider (`HeaderFill` returns the whole row under `Tabs`) and
    `TakesNativeStripPress` strikes the button flags after the client's own handlers, so the framework never selects
    or closes a tab under the native one. `PaneTargetAt` says Nothing on a strip row.
  - **A native tab drags** (`SharpMUTermApp.TabDrag.cs`; Avalonia `DesktopLayer.TabDrag.cs`, `TabDragView`; Client
    `TabDragModel`, `TabDragStep`). A press pulled 5 px off a tab hands the pointer to the *layer* (the client tears the
    strips down for its drop preview, which would lose a strip's capture); each move goes to `TabStripOverlay.Drag` as a
    desktop cell, plus the slot among the strip's tabs (frozen at begin) while over that strip — the only thing the window
    works out. The client does the rest with the cell drag's pieces: frozen `PaneSnapshot`, `DropZones`, the cells' drop
    preview (the target pane drawn blank under `Tabs`, so the native wash is the only zone; `BuildDragPane`) and
    `DRAG … → …` prompt, and on release `DropWindowOnPane` (the cell commit's method too: edge splits, centre
    joins). Over its own strip it is `ReorderStripTab` → `ReorderFocusedTab`, the method ⌃B &lt;/&gt; end in (declared
    `CellsVia: prefix`, the ⌃B keymap's `< >` row). A slot is used only on that strip's row and in range; a drag the strip
    did not offer is refused; Esc abandons it. What it would do is published back (`PaneChromeOverlay.Drag`): the layer
    washes the zone (`TabDragModel.ZoneOf`: the half a split takes, or the pane) with the prompt's words, carries a card
    under the pointer, and the strip draws an insertion bar. `SurfaceParityTests` holds a native drag to an edge against
    the terminal's mouse drag, and a reorder against ⌃→ then ⌃B &gt;, by `WorkspaceDigest()`.
  - **Not done**: a cell tab still drags only to panes (no reorder by dragging in a terminal: ⌃B &lt;/&gt;); no hover
    plate on the empty run.

- **Layouts are realised as panes, one per panel that has data** (`Core/Layouts`: `LayoutFold` →
  `LayoutRealiser` → `WorkspaceLayout.ReplaceTree`, `LayoutCapture` for the way back; Tui `SharpMUTermApp.Layouts.cs`,
  `TerminalPanels.cs`; ⌥M / ⌃P ▸ *Layouts*; F5 `layout` rows; the `layouts`, `layout-combat` and `layout-roleplay` views). The layout's
  name is shown nowhere on the main screen. Decisions not to relitigate:
  - **A panel is a window.** `output` is the session's window, `chat` its spawn windows, `map` `map:<key>`, and
    every other panel a window `panel:<panelId>:<key>` (`TerminalPanels.WindowId`) whose control comes from the
    factory registered for that id (`Panels.Register(id, ctx => control)`, from `partial void
    RegisterTerminalPanels()`), built once and re-parented like the map's. So panels get tabs, focus,
    `Activate`/`SendTarget` (a panel window is owned by its session) and persistence for nothing.
  - **A panel window is furniture, not a destination** (`WindowKind.Panel`). `Workspace.WindowsFor` leaves it out,
    so it has no `⌥N` and pushes no map or capture window to a later digit; `BuildRailWindows` lists no row for it;
    ⌃P has no `Go to …` entry for it, because each panel's own entry (*Show vitals*, *Dock the composer*) goes to it.
    ⌃O, the ⌃arrows and a click still reach it — it is a pane like any other.
  - **A strip is as tall as its content** (`PanelSizing`, `PaneExtent`; `PaneNode.FixedRows`/`MinRows`). Vitals and
    the quick bar are one row; the composer has a floor (`PanelSizing.ComposerMinRows` plus its tab strip). Region
    shares are proportional, so the height is a pane property instead: `BuildWorkspaceRow` derives it from each
    pane's tabs on every rebuild (never persisted — a strip handed an ordinary window stops being one), the grid
    gives a fixed child `GridLength.Cells` and a floored one `Star(min:)`, and `LayoutSolver` shares rows the same
    way (`PaneExtent.DistributeRows`; if every child is fixed the last shares, in both). A pane holding **one panel and
    nothing else draws no tab strip** (`PanelSizing.ShowsTabStrip`, applied as `PaneNode.DrawsHeader` →
    `TabControl.ShowTabHeader`, which `PaneOutputRects` already reads) and offers no drag handle: every panel titles
    itself (COMPOSE, HERE, VITALS, a strip's row), as the mockups draw the composer and who-here columns, and the row
    goes to the panel. A panel pane holding a window or a second tab keeps its strip; the map is a window and keeps it. Only
    rows: a strip's width is a share. No divider row is drawn beside a fixed pane (it sits flush, on a recessed
    plane), and a drag of that border returns `PaneResizeOutcome.FixedSize`, and ⌥⇧↑/↓ take rows from a sharing pane beyond the strip or
    pass to the next split up, refusing out loud when only a strip could pay.
  - **The built-ins are the mockups' arrangements** (`BuiltInLayouts`). Roleplay: the output with chat as tabs behind
    it, and a side column (35%) of the composer (3) over who-here (2). Combat: the output with the quick bar under it,
    and a side column of the vitals card over the map, chat collapsed behind the map (a collapsed panel never joins a
    strip's pane, `LayoutRealiser`). **Below 100 columns a built-in folds its narrow arrangement**
    (`BuiltInLayouts.ForWidth`, same id and name; `ApplyLayout`/`RefoldLayout` read `IsNarrow()`, and
    `SyncNarrowLayout` re-folds on a crossing): Roleplay's composer goes under the output, Combat's vitals become a
    one-row strip across the top so the column's rows go to the map. Only `IsBuiltIn` layouts swap; a saved copy of
    a built-in (a new id) is drawn as saved, and an old copy keeps the old arrangement.
  - **A vitals pane under half the window's width is a card** (`PanelSizing.ApplyAll`, `WidthShares`,
    `CardBelowWidthShare`; `VitalsCardRows` = 2 a meter + 6: heading, the target's rows reserved): it draws its own VITALS heading
    (no tab strip, above), the cells draw name and numbers over a full-width bar (`VitalsStripRenderer.RenderCard`, chosen by box
    height ≥ 3), and at 20 px rows the window's gauges stack in it, headed. Decided from the tree on every rebuild, so a
    player's own layout gets it too; the terminal mockup's top strip is the narrow arrangement, not the wide one.
    **Where the host draws strips (`HostChrome.Strips`, the window) the card is as tall as its gauges**
    (`VitalsGaugeCardRows` = 2 a meter + 4, + 2 only while a target is named; `SharpMUTermApp.MapColumn.cs`), so the map
    gets the rows. **The window answers the rows from the gauges' pixels** (`IPointerPresenter.VitalsCardRows`, default null;
    `WindowPointer` from the cell height `TerminalView` writes, `VitalsGauges.CardRows` = `NeededHeight` rounded up), and
    the gauges spread the rest of the last row over their gaps (`GapGrowth`, ≤ 8 px a gap), so the last bar ends 16 px
    (the mockup's padding) above the map; with no view measured (tests, the parity harness) the row rule stands; a target arriving or a meter appearing re-lays the pane area (`ResizeVitalsCard`, on the panel's game
    data change, only when the rows differ). The column is beside the output, so no NAWS moves. The terminal keeps the
    reserved card. **There too a pane holding the map window alone draws no tab strip** (`ApplyLoneMapPanes`, under
    `HostChrome.Tabs`): the native map's heading names it. The terminal keeps its strip (the cell map's drag handle and ×).
  - **The status row leaves its meters out while the vitals strip shows them** (`VitalsStripShowing`: the status
    row's character's vitals window is the front tab of a drawn pane, zoom included). `SyncStatusMeters` repaints
    the row only when that flips (on a rebuild or an activation), so a notice is not displaced for nothing. The
    rest of the row's width rules are untouched: the meters were already the optional part. An id with no
    factory counts as having no data (`DrawableAvailability`), so an unbuilt panel is *Waiting* and costs no cell.
  - **Applying never closes a window.** Windows no panel places stay in the pane they were in if its id survives,
    else in the output pane; a collapsed panel's windows are background tabs of the first pane in its region.
  - **A restored workspace wins at startup.** The first bind of a character whose windows the resumed workspace
    holds keeps that arrangement; any other bind applies the resolved layout; ⌥M ⏎ always applies. Only the live
    entry point applies on its own (`autoLayout:`, the `save:`/`logRoot:` family), so no test or snapshot that
    binds a session has its panes rearranged.
  - **A panel the player closes stays closed** (`CharacterDefinition.ClosedPanels`, the world's for a session with no
    character; null by default and left out of the file, no migration). `CloseWindow` records a panel window or the map
    (`NoteClosedPanel`) and saves the workspace with it; `LayoutAvailability` counts a closed panel as having no data, so
    every apply (bind, re-fold, narrow crossing, suggestion) leaves it out. It comes back only when asked for: `OpenPanel`
    and `ShowMap` reopen that one, and an explicit apply (⌥M ⏎, the Layouts menu, ⌥M w/c, a layout chosen on F5) reopens
    them all (`ReopenClosedPanels`). Before this a closed composer returned on the next connect or launch the restore did
    not cover. `LayoutRestartTests`, in both chromes.
  - **`_screens` is set before the panes are built**: a resumed workspace builds its panels in the constructor, and the
    docked composer paints from that scheme; set after them, a saved composer pane threw on the next launch.
  - **Re-folding is gated twice.** Inputs (game data, the map recorder, a new spawn window) arm one 500 ms timer
    (`LayoutRefoldDelay`), and the re-fold rebuilds only if `LayoutRealiser.FoldShape` changed — a burst of GMCP
    that draws the same panels reflows nothing (`PaneAreaRebuilds` is the pin). It stands down for good once the
    tree's shape (`TreeShape`: pane ids and nesting) is not the one it applied: the player split, closed or
    moved a pane and the arrangement is theirs. A divider dragged is not a shape change and is reset by the next
    re-fold. A new spawn window goes into the live layout's chat pane, not the focused one.
  - **⌥M renames (`r`) and deletes (`d`, then `y`) saved layouts** through `LayoutLibrary.Rename`/`Delete`; both
    are refused for a built-in and the footer names them only over a layout of the player's own. The name is typed
    in the list itself; Esc leaves the rename or the question before it closes anything (`ListOverlay`'s `escape:`
    hook). Every footer row is always emitted, blank when idle, because the modal is sized once when it opens.
    Deleting the live layout hands the panes to the player (`_liveLayout = null`) rather than re-folding them.
  - **Saving captures geometry, not intent.** `LayoutCapture` reads regions off the solved rectangles (above the
    output = top strip, right of it = side, below = bottom); panels not on screen keep their old placement.
    Saving changes to a built-in saves a copy and points the character (or the world using it) at the copy.
  - **Layout saves go through `PersistConfiguration`**, never `SaveConfiguration`, which re-periodises timers.
    F5's rows commit through `SaveConfiguration` like every screen and it re-applies a live layout whose owner
    now resolves differently.
  - **The suggestion is taken once per world** (`AcceptedLayoutSuggestion`), 5 s after a connect or at once when
    vitals arrive, said in one notice, and only by the live entry point.
- **Four panels plug into that seam** (`SharpMUTermApp.Panels.cs`, `Tui/Panels/`: `WhoHereRenderer`,
  `VitalsStripRenderer`, `QuickBarRenderer`, `DockedComposer`; Core `RoomOccupants`, `CombatTarget`; ⌃P `panel:*`;
  the `panel-who`/`panel-vitals`/`panel-quickbar`/`panel-composer` views). The first three are one `MarkupControl`
  each, drawn from the session's stores on change and sized from `PaneOutputRects` on `PostBufferPaint`
  (`SyncPanelSizes`), so a panel's content is a function of its own pane and moves no other cell. Decisions:
  - **A panel's links are its own.** Each panel control has its own `LinkClicked`, the payload is an *index* into
    what that panel last drew (`mux:who:N`, `mux:quick:N`), and the action runs on the panel's own session
    (`context.SessionKey`), never `_active` — the map window's rule. A who-here click puts `look <name>` on the
    command line through `PlaceGrab` and sends nothing (the name is the game's text); a quick-bar click runs
    `WorldSession.HandleKeyAsync(descriptor)`, the path the key itself takes.
  - **The roster is server text, bounded** (`RoomOccupants`: 200 rows, 64-character names, no whitespace or
    control characters in a player name, so a click cannot become a second command). `Room.Players` replaces,
    `AddPlayer`/`RemovePlayer` edit, and creatures come from `Char.Items.*` with `location: room` and an `m`
    attribute. Cleared on connect with the game data.
  - **The vitals strip reserves every field**, the status row's rule: value and max `StatusMeterRenderer.ValueWidth`
    each, the low mark's cells whether shown or not, the target name padded. The level of detail (bar length,
    word or `!` low mark, gap, target bar, then percentages) is chosen from the width alone, so it changes only
    when the pane does. It reads F7's meters through `StatusMeterRenderer.Read`; the meter model is unchanged.
  - **The quick bar lists every bound key and never wraps** (`QuickBarRenderer.Entries`, `QuickBarItem.Group`/`Short`): function keys, then other chords, then the keypad in pad order, a rule between runs. Full wording, then short (`nw`, `Num 7 nw  8 n`), then without `F4 edits keys`, then `+N`; the cells' `+N` is a link to a list of the hidden keys (`OpenQuickBarMore`), the window's a menu. A key the host never delivers is dim but its name stays body ink.
  - **The docked composer shares F1's draft** (`_composeDrafts`, per character, in memory) and sends through
    `ComposeMessage.Build`, so ⌃S, ⌥L and the `%r` join are F1's exactly. F1 from it opens the same buffer full
    screen; F1's close writes the draft back into the docked copy (`SyncDockedComposers`).
  - **Composer focus is one fact: *armed*.** Armed means the focused pane's front window is a composer and it has
    not been released (`_composerReleased`). While armed, `PinFocusToArmedBar` pins the framework's focus to the
    *editor* instead of the bar — so typing, paste and the caret all land there by the pin's existing rule — and
    both command lines wear the idle band. `HandleWindowKey` hands an armed composer's keys to
    `HandleComposerKey` (macros, resize, ⌃C/⌃X, ⌃S, ⌥L, Esc, the ⌃arrows, else the editor). **Esc releases and goes
    back** (`LeaveComposer`, both hosts): the window in front before the composer took the keyboard (`_windowBeforeComposer`,
    say Chat) is activated, so the bar arms there and ⏎ sends from *that* window's command line; leaving the focus on the
    composer's pane gave the main window's bar, which read as "Esc goes to the first tab". The ⌃↑/⌃↓ ladder releases too; **arriving** at the
    composer's pane (⌃O, ⌃arrows, a tab, a click in the editor — `ArmClickedComposer` on `FocusChanged`, guarded by
    `_pinningFocus` so the pin's own focus moves never count) arms it again. `ArmBar` does **not** release: it is
    re-asserted on every layout change, and releasing there disarmed the composer the moment its pane was built.
    ⌥⏎ arrives as Esc then Enter, so an Enter within 50 ms of the releasing Esc re-arms and inserts a newline
    (`TryComposerAltEnter`, which activates the composer's window again first). `DockedComposerTests` covers each of these.
  - **A lone composer pane draws no tab strip, so its heading carries a close** (`DockedComposer.CloseLink`, a `×` link only
    its header answers, the last cell but one of the band; the window's `ComposerView` close button →
    `ComposerSession.ClosePanel`). Both end in `CloseDockedComposer` → `CloseWindow`, which records the panel closed and keeps
    the draft; closing any composer window re-pins the focus to the command line (it was left on the gone editor).
- **The window can pop a native panel out into a window of its own** (map, vitals, who-here, quick bar;
  `SharpMUTermApp.Floating.cs`, Avalonia `FloatingPanels.cs`: `FloatingPanelPresenter`, `FloatingPanelWindow`,
  `PopOutButton`; Core `FloatingBounds`; Client `PanelFloatCommands`, `FloatingPanelModel`; ⌃P `panel:popout:<window>`
  and `panel:dock:<window>`; the `floating-panel` surface). Three ways out — the button in the docked view's top-right
  corner, the pane's right-click menu, ⌃P — and three ways back: the floating window's Dock, closing it, ⌃P. Decisions:
  - **Floating is a fact about the panel's *window*** (`WorkspaceWindow.Floating`, screen pixels; `Unplaced` = the host
    picks), so it is saved with the workspace, and a layout says the same per panel (`PanelPlacement.Floating`,
    captured by `LayoutCapture` from `FloatingPanelsOf`). **The fold never reads it**: region, order and size stay the
    place it docks back to, and a host that cannot float folds the layout exactly as if it said nothing.
  - **The host fact is `ClientHost.FloatingPanels` (`IFloatingPanels?`, required, null in the terminal and headless)**,
    not `HostChrome`. `HostChrome` says which chrome a host draws *instead of cells*; floating is a channel the client
    publishes to (models out, moves and docks back), the `IPointerPresenter`/`INativeModals` shape, and a null member
    is the one "this host cannot" every other optional channel already uses. `CanFloatPanels` reads it; ⌃P's families
    list nothing without it (`CommandContext.Floats` null), the pane menu adds no entry, a docked overlay carries no
    `PopOut`, and `PopOutPanel` refuses out loud. The catalog's actions say `OnlyOn: Window` with `CellsVia` the ⌃P id.
  - **The pane goes through the workspace's own operations, and no cell is spent.** While the live layout owns the
    panes, a pop out or a dock re-applies it (`RearrangeLiveLayout` → `ApplyLayout(adoptFloating: false)`) with the
    floating window withheld (`DockedWindows`), so the panes are exactly the layout without that panel — the rectangles,
    and so NAWS, are equal (`APoppedOutPanelLeavesThePanesALayoutWithoutItWouldHave`). Otherwise `RemoveWindow`/`AddWindow`
    (back into the pane it left). An explicit apply takes the layout's floating state (`AdoptFloating`); a re-fold keeps
    what is floating now. `OpenPanel`/`ShowMap` dock a floating panel: asking for it in a pane means the pane.
  - **A floating panel is published like a docked one, from the same function** (`OverlayFor(…, docked: false)`): the
    same model and the same callbacks, so a walk, a look or a quick key from the floating window runs the same method
    on the panel's own character. Its control is made if it never had a pane (`EnsureFloatingControl`), and a redraw of
    it republishes (`PanelView.Refreshed`, `RenderMap` → `NoteFloatingContent`), since no frame paints for it.
  - **Resumed by either host**: `SettleRestoredFloating` takes a floating window out of its pane where the host floats,
    and puts one back in a pane where it cannot, keeping the flag for the next host that can. A floating window has no
    rail row (it would read `closed`).
  - **The window**: owned by the main window, `ShowActivated = false`, not in the taskbar; first placed beside the main
    window (left when the right has no room), later where the player left it, **clamped to the screens there are now**
    (`FloatingBounds.ClampTo`: unchanged when wholly on a screen, else the screen holding most of it or the nearest, shrunk
    to fit). Moves are reported after 300 ms of quiet. Every key and every typed character goes to `TerminalView`'s
    handlers, so typing lands on the command line. Its plane is the character's pane tint on the theme, its ink the
    theme's text. Closing it docks; the client closing it (a dock, the main window going) docks nothing.
  - **Fixed on the way**: `PaneOutputRects` called before the main window existed threw, so a resumed workspace holding
    any panel or map pane threw in the constructor; it now answers "nothing arranged yet".
  - **Not done**: one floating window per panel window, not per panel kind across characters; no snapping or
    always-on-top choice; the composer does not float; positions on a mixed-DPI desktop are assumed to be in the main
    window's scaling.

- **Wave 18 tidy-up.** The script entries (reload, console, edit, new, the files) are under HELP & SETUP; Edit and New
  and the file entries are offered together, only while scripts are on or the files are listed (`ScriptsEditable`). The
  cell ⌃P stops above the command line (`CommandPalette.KeepClearBelow` = `InputBandRows`), so at 80×24 its border is a row
  above the prompt. F5's columns are fitted with `MarkupText.FitVisible` (elided with `…`, trailing blanks cut silently),
  and `highlight names`' help inks each colour in itself, held to the floor. An overflowed tab keeps 3 letters and `…`
  (`TabStripFit.MinimumName` 4); the tab the chip would leave shorter than that (`ChipReserve`) is counted under the chip.
  In the window a pop-out button shows only while the pointer is over its panel (`DesktopLayer.SyncPopOutHover`), and a
  one-row strip gives the button its right end (`ReservesPopOut`: the native control is narrowed, the corner painted the
  pane's plane), so the button never sits on a strip's text.
- **Wave 22 combat strips (`HostChrome.Strips`, the window's `Desktop`; terminal frames unchanged).** The quick bar is
  `PanelSizing.QuickBarStripRows` (3) rows there (`ApplyAll(…, quickBarRows)`), drawn as 34 px buttons (`QuickBarButtons.ButtonHeight`,
  key cap in `KeyFace`, a rule on top). `Macro.Danger` (F4 `style`: normal/danger, presentation only; the engine never reads it) is
  `QuickBarItem.Danger`, drawn in `ScreenPalette.Warn` held legible (`DangerInk`) in both hosts. A collapsed panel gets a pane of
  its own (`LayoutRealiser.Realise(collapsedAsBars:)`, `collapsed:<panel>`, below its region's first pane) drawn as a bar
  (`SharpMUTermApp.CollapsedBars.cs`, `CollapsedPanelModel`, `CollapsedBarRenderer`, `CollapsedBarView`; surface `collapsed-panel`):
  `CollapsedBarRows` (1 under `Input`, else 2), no tab strip, its windows marked scrolled back so the unread reads `N new`. A click,
  or `Activate` of a window in it, is `ExpandCollapsedBar` (for the run; an explicit apply clears it). `DesktopLayer.BelowGrid`
  stretches a native view at the foot of a column over the field reserve where the band does not reach.
- **Wave 23 terminal (cells only; the window's native views are unchanged).** A docked panel's heading is a band
  across the panel (`HeadingBand.Row`, Tui `Panels/`; `WorkspacePalette.HeadingBand` = the rule leaned 0.2 toward
  `Theme.Prompt`, `HeadingInk` and the accent held to 4.5:1 on it): `HERE`, `COMPOSE` (the armed `▌` in the band's first
  cell) and the vitals card's `VITALS`. The renderers take the band as an optional `Ink` member, so a renderer test with
  none still gets the bare accent label. The scrolled-back band is filled with the same band (`ScrollSplitBarRenderer.Bar(…,
  fill)`): it divides two viewports rather than sitting in a buffer, unlike the freeze/away/NEW bars, which stay rules.
  The header's character is ` ● Corvid` in the world's colour on the band, no chip (`HeaderChip` is gone). The vitals
  card draws its rule only above a target. The welcome's `/connect` example is in the accent.
- **Wave 29 terminal audit (cells; both hosts' cells move together, the window's native views are unchanged).** Measured
  against the four `Terminal-*.dc.html` mockups at their own grid (138×34: 1160 px of 14 px JetBrains Mono, 20 px rows) and
  at 80×24 (`ux-wave29/terminal-audit/`). The rail's heading is `  CONNECTIONS` and a world row a bold name in the ▸
  column, with no `┌ ⏻` and no `▚` spine (the world's accent is its characters' dots). Under a heading band who-here's
  rows and the vitals card's blocks keep a cell of margin either side (`MarginFromWidth`/`CardMarginFromWidth` 16; a
  renderer with no band is unchanged); the quick bar keeps one at each end from 24 cells, its keys in the held muted ink
  (`HeaderMuted` on the reading plane) and the names in the body ink, not bold accent. A bar's empty part is solid `█` in
  `WorkspacePalette.Rule` (a fill, exempt like every solid block), not lifted `░`. The docked composer's text is on the
  well (`FieldBg`), a cell in from the rule. The filled scrolled-back band says everything in the band's ink. With no
  world the header reads ` no connection` after the brand, where the row has room (dropped before the brand shortens).
  The settings search's nav has a `SECTIONS` heading, titles in the body ink, the tally before the key, and a query
  well 24 cells wide (narrowed to what the hints leave). **`ScreenChrome.Split`'s body runs to the action bar**, so the
  hairline is full height on every two-column screen (it ended under a short list). Left as they are: the output's left
  padding (a cell there is NAWS; the terminal has no gutter, decided), the rail's own width and cell 2 indent, the
  Combat mockup's top vitals strip and no rail (the narrow arrangement; ⌃B b folds the rail), the map tab strip beside
  Chat (a pane with two windows keeps its strip), area-coloured map rooms (`MapAreaPalette`), `rows` not `lines`, the
  `Corvid · Aetherfall` spelling, `›` as the resting prompt, the cell settings screens having no permanent nav (only the
  search lists sections). The nav's plane came in wave 30 (below).
- **Wave 30 terminal map and nav (cells; both hosts' cells move together, the window's native map is unchanged).**
  Measured against `Terminal-Combat`'s map and `Terminal-Settings`' nav (`ux-wave30/terminal-map-and-nav/`). The cell map's
  title is a heading band where the panels have one (`MapRenderer.Ink.Band` = `PanelHeadingInk()`, null under
  `HostChrome.Strips`), its look controls at the band's far end in the band's accent. A plain grid takes the mockup's
  `[ ]───[ ]` step (`WideCellWidth` 6) when every room of the level lands in the box centred on the current room, else
  `CellWidth` 4; a plain way west fills the gap too, a stub stays one cell, a diagonal sits mid-gap. From
  `InsetFromWidth` (24) the title, exits, hint and legend keep a cell from the pane's edge. A tall pane (≥
  `UnderFromHeight`) says `MapViewModel.Hint` over the legend, only whole. The settings search's section list is on
  `ScreenPalette.NavBg` (`#141822`, a text plane `ScreenTheme` mirrors and holds inks on; `ScreenChrome.Nav` pads it to
  the body's rows so the plane reaches the action bar), the selected section bold in the value ink. Left as they are:
  area-coloured rooms (decided), the map's tab strip beside Chat, the title naming the room rather than `MAP` (decided),
  the solid one-cell `Split` rule (shared by every two-column screen), and the mockup's target `◆` (no model carries it).
- **Wave 19 panels and welcome (window only; the cells are unchanged).** Each docked native panel draws a heading from
  its model (`PanelHeading.For`, Client; `PanelText.Heading`); `VitalsModel.Source` names where the meters came from
  (`SourceOf`, set in `ReadVitals`), a mixture names nothing. The docked composer's footer (summary, Preview, Send) ends
  in `ComposerSession`: Preview is `PreviewDocked` → F1 with `_composer.Preview` on (surface action `preview`). The quick
  bar and the vitals row leave 22–30 px at the right for the pop-out button. The native welcome is a page
  (`WelcomeView`): its Find card attaches a `WorldBrowseSession` to the welcome (`WelcomeSession.FindWorlds` →
  `FindWorldsInWelcome`, actions `find`/`add`), fetched only on Show worlds, forgotten when the welcome closes; Add is the
  browse pick, which reopens the welcome with the form filled.
- **Wave 25 first run: both welcomes are drawn to `Desktop-FirstRun`/`Terminal-FirstRun`.** The window's is a **full page**
  (`IModalView.FullPage`, default false): `ModalOverlay` paints `Well` over the whole window, header and sidebar included,
  with no card, edge or scrim, and a press on its ground (`ModalOverlay.GroundTag`) moves the window, resizes it at an
  edge, double-click maximises — never dismisses. The page is a 1,040 px column 56 px down, cards on `Card` at 3 : 2,
  the first world row `Raised` with the `Focus` edge, the chosen layout `Raised` with a 2 px accent edge; `Display` is 28.
  The cells' is a `ListOverlay` opened `flush` on `plane: PanelBg` (both additive parameters, popups unchanged): no frame
  title and no padding, the heading on a `HeaderBg` band and the keys on a `FooterBg` band edge to edge
  (`WelcomeSurface.Render`, body indented 2), the frame in `Rule`, the selected row on `CursorBg`, and the layout note
  beside the chips once the row holds both (`PreferredWidth` 78, so from 82 columns). Not taken from the mockups: their
  genre chips and *Package* tag (mu*index gives neither), example data (port 4201, TLS on), the "games" noun, and the
  mockup's suggested-layout card (nothing is known before the first connect, so *suggested* stays a third state).
- **Wave 31 first connect: welcome → Browse → address → form → connect, walked in both hosts** (`ux-wave31/first-connect-flow/`).
  The raised world row is the one selected (`WelcomeView._worldSelected`), so ↑↓ in the search move it and ⏎ adds it (`FindOrAdd`;
  a query the held rows do not match still asks the directory). In an address choice the keyboard is on the address row (focus
  posted at `Loaded`, since rows are not in the tree until laid out), not on Back. A form a pick filled in starts in Character
  and says which world it is and its charset (`FormIntroLine`, both hosts). **Every Esc goes back one step** in the cells: from a
  picked form to the list as it was left (`ReturnToWorldBrowse`, which re-uses the last model and fetches nothing), and from a
  Browse the welcome opened to the welcome on its Browse row (`_browseFromWelcome`; from ⌃P it still closes). **The tour row
  goes under `connected to …`** (`ShowOwedKeyTour`, on the `ConnectionNoted` CONNECT note, because `StateChanged` Connected
  comes before that row). The `welcome` demo scene starts empty (`_startedEmpty`), so it owes the tour as a real first run does.
  Cell notes wrap to two rows rather than eliding (`WorldBrowseSurface.AddNote`); the form's intro wraps to the frame.
- **Wave 32 first connect at 80×24 and 60×20 (cells, both hosts; terminal frames moved)** (`ux-wave32/terminal-first-connect-80x24/`).
  **The tour row ladders** (`KeyTourKeys`, `KeyTourMarkup(width)`): it is a bar row (`PaneLine.Bar`, redrawn at the pane's width
  by `SyncChromeBarWidths`, found again by its bar delegate `_tourBar`), full where it fits, short labels then ⌥M, F5, F1 given
  up; ⌃P and `hide: ⌃P ▸ Key tour` stay. As chrome it is no longer found by ⌃F. **The welcome fits the desktop**
  (`WelcomeSurface.MaxRows` = desktop − 6, so centred it clears the command line): every sentence is broken to the body, a
  choice's detail is elided to its row, and over the rows spacers then the `/connect` example go (`Line.Drop`). Browse's
  notes take up to 3 rows from the list (never below 3 list rows, `NoteRows`), and a refusal wraps. The header drops its
  connected count when the shortened brand still does not fit (60 columns wrapped it); `NoWorldsNoticeFor(width)` shortens
  the empty notice's words, never its commands. `FooterFitTests.TheFirstConnectViewsFitA60x20Terminal` and
  `WorldBrowseTests.TheFirstConnectFitsASmallTerminalAtEveryStep` (real keys, 80×24 and 60×20) are the pins.
- **Wave 32 window welcome backtrack (window; terminal frames unchanged)** (`ux-wave32/window-welcome-backtrack/`). Esc goes back
  one step in the window too, through the cells' method (`StepBackFromWelcome`, surface action `back`): a form native Browse
  filled in goes back to that list as it was left (`WorldBrowseSession.Place`/`StartAt`, `WorldListPlace`: query, order, row;
  `ReturnToWorldBrowse` reopens it without fetching); a pick from the page's own list fills the form *in place* (the list stays),
  so Esc gives the pick back (`WelcomeSurface.ForgetPick`) and the keyboard returns to the search; a hand-typed form's Esc goes to
  the search; only then does Esc close. Native Browse opened from the welcome has a Back button and Esc back
  (`ReturnToWelcomeWith`, `CanReturnToWelcome`, `WelcomeKeys`; action `welcome` → `ReturnToWelcome`, now both hosts). The find
  card's heading has *Browse all worlds* (`WelcomeModel.BrowseAllButton`), the page's door to it. The page fits without a scroll:
  bottom margin `Space16`, and a compact tier (`WelcomeView.FitPage`: top 24, gaps 16/12, card padding 18) when the natural
  height would not fit (the default window). The added-world notice is one model (`WorldNotices.Added`): F5 once (no key chip,
  the words name it), the encoding in brackets when one was saved, and no endpoint (the CONNECT rows say it; with one the row did not fit 60 columns).
- **Wave 33 client text at 80 and 60 columns (cells, both hosts; terminal frames moved)** (`ux-wave33/terminal-client-text-80/`).
  Text the client words is fitted by **choosing a shorter wording, never by eliding**: `FirstFitting(room, forms…)` (notices:
  `NoticeRoom(chip)` is the row less a key chip or source label; `NothingAtStartNoticeFor`, `SwitchedNotice`, `NothingToSendTo`,
  the no-session notice, the map's edit-keys notice), `DropHint` for the move/drag prompts (⏎ and Esc last), `BarRule.Fit(fixed,
  forms, width)` for bars and client rows (NEW, AWAY, RESTORED, `ReconnectLines`; `AppendClientRow(…, params forms)`), F1's header
  as a ladder of headers (field words, then spelling), and the docked composer's keys through `KeyLadder` (⌃S, Esc kept). Every
  form keeps every key and command; a form may drop the owner's name. The key tour already fit with the timestamp gutter on: a
  bar carries no stamp, so the gutter costs it nothing (pinned). `ClientTextFitTests` reads each fixed row off the frame at
  80×24 and 60×20. Left as they are: a list row's detail column (⌃P, help, Browse, F10, the welcome's choices: it gives way by
  design), server and mu*index text, a script error's engine text in the script header, the message log's rows, F5's world
  column and trigger-set descriptions at 80×24, and the settings action bar's context line and F7's search/undo header at 60
  columns (the settings screens are held to 80×24).
- **Wave 33 B display scaling (window only; terminal frames unchanged)** (`ux-wave33/window-display-scaling/`; Xvfb with
  `AVALONIA_GLOBAL_SCALE_FACTOR` 1, 1.25, 1.5 on 1920×1080). **A first size fits its screen** (`WindowFit`): the main window
  is the `--size` grid plus every inset (the footer's 28 px was left out) and, if that is more than the working area less
  `ScreenMargin` (24) each side, loses whole columns and rows and is centred (`MainWindow`, after `TerminalView.PrepareScale`,
  so the cell is measured at the screen's scale; `Screens.Primary` is null under Xvfb, so the first screen); the settings
  window is clamped the same way (`WindowFit.Within`, never under its minimum). **A hairline the view draws is one device
  pixel** (`TerminalView.DeviceHairline`: dividers, the strip's top rule, the field's edge), never the scale (1.5 px blurred
  two rows). **The grid's leftover pixels** (the view less a whole number of cells, under one cell) belong to the last
  column: a tab strip, band, panel or pop-out button ending there is widened over them (`DesktopLayer.RightOfGrid`), a
  field band ending there measures its right inset from the view's edge (`FieldRect(…, viewWidth)`), and a stacked divider
  reaching it runs on over them (`DrawDividers`; the cells' last background, the rule's, showed as a block at the edge). The docked composer's
  summary is a `FittedText` (`ComposerModel.SummaryForms`: the longest wording that fits, else `N words`), and the view
  draws no overlay scrollbar over a window a native panel covers (`TerminalView.CoveredWindows`). The welcome has a third,
  short tier (`WelcomeView.Short`: the `/connect` example and the layout cards' details go, the details into tooltips).
  `DisplayScalingTests`. Not fixed: under Xvfb an Avalonia `ContextMenu` at 1.25/1.5 opens a popup a few pixels smaller than
  the menu and scrolls (seen before this wave; not reproducible off X11 here).
- **Wave 34 terminal completion audit (cells, both hosts; terminal frames moved)** (`ux-wave34/terminal-completion-audit/`).
  Every `SnapshotViews.All` view read off the frame at 120×32 and 80×24, the four terminal mockups at 138×34, Light and
  Solarized samples. **A `ListOverlay` with pinned keys lays its body out one column narrower** (`_barColumns`): the scroll
  panel's bar takes a column, and laid out at the full inner width every line that filled it wrapped (the history view drew
  each line twice and a scroll bar at 80×24, and wrapped its title at 120). **A web page is laid out at its pane's width**
  (`WebRenderWidth`: the web window's viewport, else the focused pane's), not the screen's less 4, which wrapped it twice.
  Every settings screen's title is one cell in (the list screens had two; F7/F8 and the mockup one). **A cut plain text gives
  back the blanks before its mark** (`MarkupText.ElidePlain`, which the map, Browse, F10, game data, the options screens and
  the history view now share: `Aetherfall…`, never `Aetherfall …`). The deletions question has the popups' left cell. The
  settings search's section titles take the cells the row had spare (`width - 10`), so `Triggers & spawn routing` is whole at
  80×24. `TerminalAuditWave34Tests`. Left as they are: list detail columns, F5's descriptions and the message log at 80×24,
  server text, the map's room labels and legend (laddered by design), ⌃P's reserved key column and its scroll bar on the
  frame (the window is the framework's scrollable one), F4's capture prompt widening its row (`CaptureWidth`, decided), the
  tab strip's grey `─` (upstream), and a number and its unit split by a wrap (the framework breaks at any space).
- **Wave 34 A window completion audit (window only; terminal frames unchanged)** (`ux-wave34/window-completion-audit/`, 1440×900
  and 1280×800 at 125%: the four mockups plus ⌃P, F1, ⌃F, a toast, quit, two tinted characters, Light). The sidebar is the
  mockups': `CONNECTIONS` tracked (`NativeSidebar.Tracked`, letters one by one, since `FormattedText` has no spacing), a world
  is its name alone, a character a 4 px dot in the world's accent (ring offline), a window's chord in mono `Small` at the
  right with its unread count as bold accent text before it, not a pill. ⌃P rows share one pitch (`ModalParts.ChipHeight`
  floor). A card's content is clipped inside its edge (`ModalParts.InsideEdge`), so a foot band no longer covers the rounded
  hairline; ⌃P/⌃F/⌃R/help's band sits flush under the list rule. **The field stays drawn under a native modal**
  (`InputBandNow` drops it only for a *cell* modal). F1's title is `Compose`/`Edit`/`Script`/`Read only` as the docked one,
  its chips outlined and its key row `ModalParts.Chip` caps. The welcome's key line sits under its column. Left as it is:
  a panel's heading rule or a strip's seam stops ~4 px short of a divider's hairline, because the hairline is centred in
  the divider cell and a native view covers only its pane; moving the hairline or the view fails where both sides are
  native, or narrows the divider's grab area.
- **Wave 16 groups** (F5 headings, ⌃P groups, scene mark, client rows, map find). Decisions not to relitigate:
  - **F5's world column is drawn in the declaration's order under its `Group` headings** (`WorldsScreenRenderer.DetailColumn`
    walks `BuiltInSettings.World.Fields`), so the cell screen and the window group alike; `WorldFieldOrder` (⇥ order and the
    ordinals tests navigate by) follows it, security checkboxes excepted. Labels are the declared ones, not shortenings.
  - **⌃P's groups are `CommandGroup`'s nine** (Go to, Connection, Output, Writing, Map, Panels, Windows & panes, Help & setup,
    Settings); `PaletteGroupsTests` keeps OUTPUT at 16 or fewer. `CommandContext.NewConfiguration` (no worlds, or a tour
    owed) puts Help, Welcome and Import first in SUGGESTED.
  - **`/map find` is a ⌃P family, not links in a pane** (`map:walk-to:<id>`, `CommandContext.MapFound`; the palette opens on
    `walk to `). A link in a pane is answered by the panes' handler, which is scheme-tagged server text; a palette entry is
    the client's own list, in both hosts, with no new trust path. `--plain` gets client rows instead.
  - **What the client says in a session window is a client row** (`ClientRowRenderer`, `AppendClientRow`: a bar function
    and no `Plain`), never a `***` session line: reconnect countdowns and stops reach no transcript, restore, scene log or ⌃F.
    Core's own connection notes are too: `WorldSession.ConnectionNoted` (`ConnectionNote`: CONNECT/FAILED/LOST/CLOSED)
    replaces the `*** Connecting/Connection lost/failed` lines, `BindSession` draws them as client rows and announces them.
  - **The status row names a notice's action** (`NoticeActionHints`): `⌥R Reconnect` when the command has a key, else
    `⌃P ▸ <palette title>`, else the action's shorter label; added whole after ` · ` only if the row still fits, never cut.
  - **Help topics are blocks** (`HelpPage`, Client): a paragraph or line opening `Label: ` is a heading, keys are spans
    (glyph runs, F-keys, Esc, PgUp…), two-space-indented lines stay rows. The cells draw bold headings and accent keys;
    the window draws headings and key chips (`NativeKeys.Words`). The cell topic header is one elided row.
  - **F5's world column at 80×24 drops its group headings** when the fields do not fit, naming the top row's group on the
    column's first row (`├ WORLD · CONNECTION`, `⌃ 12 more · MAP`) — re-read at every scroll step from the first field
    shown, which `SearchAndScriptWaveTests` walks with ⇥ (checked in wave 18: it was already right); while a world field is focused the character form and
    trigger sets are capped to a third of the height. ⇥ order is unchanged. An open `highlight names` edit draws the
    syntax and colours under its well (`NamesHelpRows`; `ScreenChrome.Window(…, keepBelow)` keeps them on screen); the
    window's field help is `HighlightColours.NamesHelp`, the same words.
  - **The native modal scrim is `NativeTokens.Scrim`, shared with ⌃P and settings**, raised to 0x73 dark / 0x4d light;
    `NativeModalTests.EveryModalIsVeiledByTheOneScrimOverTheWholeWindow` pins it.
  - **A scene recording is marked** (`● REC` status cell, `HeaderModel.Recording`), and the saved notice carries two actions
    (`NoticeModel.Second`): `scene:open:N` and `scene:copy:N`, by index into this run's saved scenes, never a path. Open goes
    through `ClientHost.OpenFile` (required; null headless), which takes only an existing absolute `.html/.htm/.txt/.log`
    (`ExternalBrowser.TryParseOpenableFile`), and only under the log root.
  - **`Notice(..., toast: false)`** draws the status row without a toast: map edits that worked and map hints use it.
  - The parity harness's window host has `FloatingPanels = null`, like the terminal, or ⌃P's catalog differs by the pop-out entries.

## One client, several hosts — and how they are kept the same

The terminal (`sharpmuterm`), the desktop window (`sharpmuterm-window`) and the headless snapshot all run the
one `SharpMUTermApp`; a host is only the place it runs. What differs between hosts is a **`ClientHost`**
(`src/SharpMUTerm.Tui/Hosting/`): driver, capabilities, clipboard, URL opener, file opener, focus reporting, keys
(`HostKeys`: the newline chord, and the chords the host keeps for itself), whether there is a main loop,
the Sixel cell size, and what it does with the pointer (`IPointerPresenter`, null for none), whether it draws the declared settings natively (`INativeSettings`, null for the cell screens), and whether it
draws ⌃P natively (`INativePalette`, null for the cell popup), whether it draws the composer with its own editor (`INativeComposer`, null for cells), whether it draws the quit prompt, ⌃F, ⌃R, ⌥M, the welcome, help and the dictionary offer itself (`INativeModals`, null for cells), where the title for what is in front goes (`IWindowTitle`: the window's title bar, the terminal's OSC 2, null headless), whether it can pop a panel out into a window of its own (`IFloatingPanels`, null for none), whether it has a native file picker (`IFilePicker`, null for none), how it asks for attention while the player is elsewhere (`IAttention`, null headless), and which chrome it draws itself beside the cells (`HostChrome`: the header and the rail, which the client then leaves out of the grid). Built by `ClientHost.Terminal`, `ClientHost.Headless`/`Snapshot` and
`WindowHost.Create` (Avalonia). Four things keep a feature from landing in one host only:

- **Every `ClientHost` and `HostKeys` member is `required`**, so a member added there does not compile until
  every host states its value, null included. A new fact that differs between hosts goes there — never as an
  optional constructor parameter with a terminal default, which is how the window inherited a newline chord
  it does not have. `ClientHostContractTests.EveryMemberOfTheHostContractIsRequired` pins it.
- **The app may not ask where it is running.** `Microsoft.CodeAnalysis.BannedApiAnalyzers` makes it a build
  error in `SharpMUTerm.Tui` to name `NetConsoleDriver`/`HeadlessConsoleDriver`, read an environment
  variable or ask `OperatingSystem`/`RuntimeInformation` which platform it is
  (`src/SharpMUTerm.Tui/BannedSymbols.txt`, enabled by that folder's `.editorconfig`). `Hosting/` has its own
  `.editorconfig` turning it off; that folder is where such a question is allowed, and the answer goes onto
  `ClientHost`. Don't use `WarningsAsErrors` for it: that ignores the folder's `severity = none`.
- **Every snapshot view is drawn through both drivers and compared cell for cell**, glyph and background
  (`HostParityTests.EveryViewDrawsTheSameCellsInTheWindowAsInTheTerminal`, Avalonia suite), with the same
  capabilities, keys and `HostChrome` — with the chrome in cells, with the header and rail drawn by the host, and with
  the tab strips drawn by it too, as the window runs — so a difference can only be the driver. The list is `SnapshotViews.All`, and
  `EveryViewTheSnapshotKnowsIsInTheParityList` reads `RenderSnapshot`'s source and fails when it learns a
  view the list does not name. The harness drag goes through `IMouseInjector` so `drag` draws in both. A second
  pass (`EveryViewDrawsTheSameCellsWhenTheWindowsLoopIsRunning`) draws each view with the window's loop
  running, because inline is not how a person runs it: a modal opened *before* `Run` (the `--view` demo path)
  came out as an empty frame — ⌃P and F1 blank — while the inline pass was green. The scene is now queued for
  the loop's first tick (`ClientLaunch.Demo`). That pass skips the bottom row (a live client has been through
  startup) and the two timestamp views (a loop reads the clock).
- **Every native view is a declared surface, drawn from the model the cells drew** (`SurfaceCatalog`, Client
  `Surfaces/`). A surface (header, sidebar, the folded rail strip, the armed ⌃B keymap, each panel, settings, the
  Layouts menu, ⌃P) is declared once: id,
  Client model, actions (each naming the client method it ends in), per host `Cells`/`Native`/`Both`, its cell
  renderer and its native views. Three suites hold the hosts to it: `SurfaceCatalogTests` (Client: the
  declaration's own rules), `SurfaceCellTests` (Tui: the renderer takes the model, every action's method exists,
  every command resolves) and `SurfaceParityTests` (Avalonia: every `Control` in the window assembly is declared;
  each native model equals `DrawnModel` — what the cell renderer recorded through `Drawing(...)` in the same frame;
  each native action and its cell link leave two identical clients in the same state, and not the state before).
  A door only the native view offers says where the cells offer it (`CellsVia`: another surface or a ⌃P command —
  which is why the sidebar's fold button has `layout:toggle-rail` beside ⌃B b). The ⌃B keymap is one model
  (`PrefixPanel.Model` → `HeaderPrefix`) for the cell panel and the native header, exit hint included.
  The window never builds a command: a menu is a `MenuModel` of entries the client offered, and a choice comes
  back through `HeaderAction.Dispatch` and is refused if it was not offered. **To add a native surface**: put its
  model in Client, draw its cells from it through `Drawing(...)`, publish the same instance to the host, declare
  it in `SurfaceCatalog.All`, and add its model and action probes to `SurfaceParityTests`, whose coverage guards
  fail until you do.
- **A notice is a model, drawn as the status row's text in both hosts and as a toast in the window**
  (`NoticeModel`/`NoticeSeverity`/`NoticeAction`, Client `Chrome/`; a notice carries a chord `Key` *or* a `Source`
  label from `NoticeModel.Sources` — Packages, Map, Sound — drawn `Sound:` on the row and as a caption on a toast, never
  in the key chip; a lowercase word passed as `key:` is a test failure; `SharpMUTermApp.Notices.cs`; `NoticeToasts`,
  Avalonia; surface `notice`, `CellsUnderNative`; the `notices` view). `Notice(...)` builds one model per call
  (`Drawing`), draws the row from it with the same markup as before (`NoticeMarkup`; terminal frames are
  byte-identical) and publishes it through `IPointerPresenter.Notice`. Decisions not to relitigate:
  - **The window keeps the status-row copy in cells.** The toast is an overlay above the cells, never a
    replacement: `HostParityTests` compares cells, the row is what a screen reader and a keyboard user read
    (the announcer speaks the same notice), and the row has rules of its own (reserved fields, drop order) a
    toast must not fork. The cost is one notice said in two places in the window, for six seconds.
  - **A toast never takes focus and nothing on it reaches the client**: not focusable, every press on a card is
    the window's, a press beside the stack goes to the cells. The stack is bottom-right inside the cell area,
    ending above the row the pane area ends at (`NoticeOverlay.AboveRow`), newest at the bottom, four at most.
    It fades after `NoticeModel.Duration`, held while hovered (plus a 2 s grace). Right click dismisses.
    **While the pointer is on a toast the stack is frozen** (`NoticeToasts.Frozen`): every toast keeps its place as the
    ones around it fade, so the card under the pointer never slides out from under it; a toast arriving meanwhile
    stacks above, and the freeze ends when the pointer leaves or the window resizes. **The stack is lifted clear of
    the map's legend** (`NoticeToasts.Avoid`, from `MapCanvas.LegendRect`), which sits in the same corner.
  - **An action is a registry command the client offered**: a click runs `NoticeOverlay.Run` →
    `RunNoticeAction`, which refuses a command no recent notice carried, then `DispatchCommand`. The cells' way to
    the same door is ⌃P (`CellsVia: term:messages`). Three notices carry one so far: the layout suggestion
    (*Change layout*), "switched to … · offline" (*Reconnect*) and the orphan trigger-set notice (*Open F5*).
  - **Severity is mapped from `MessageSeverity`**: Info → info, Error → warning (a failure), Warning → refusal
    (the default voice of `Notice`). The card is `NativeTokens.Card` (rule `Edge`, text `Text`) of the theme the overlay
    carries (`NoticeOverlay.Theme`); the edge colours — accent, `ScreenPalette.Warn`, the notice ink — are held to
    `TextFloor` on that card, because they also ink the key chip and the action line (`NoticeToasts.ColoursOf`).
  - The message log (⌃P ▸ *Show client messages*) stays the history; a toast keeps nothing.
  - **A notice said again while it is still on the row is said once** (`Notice` compares text, key, severity and action
    with `_noticeShown`): the timer restarts, nothing is logged, announced or published twice. That was the audit's
    "notices show twice" — the row-plus-toast pair is the design above, the repeat was not.
  - **The row is elided to its width in both hosts** (`StatusModel.Fit` in `PaintStatus`), so no notice can wrap it
    (`NoticeFitTests`, 80×24 down to 40×12).
  - **Toasts stay off what is being used and are hidden under a modal.** Besides the map's legend, `SyncToasts` avoids the
    native quick bars and docked composers; `DesktopLayer.ToastsHidden` (set by `MainWindow`: settings window, ⌃P, a
    native modal or the quit prompt) hides the stack rather than leaving it clipped under a window. F1 keeps them (it
    sits under the layer). The toast keeps its clock while hidden.
- **The window draws the status row and the command line's field too** (`HostChrome.Status`/`Input`, `HostChrome.Desktop`
  = all four, the window's default; `SharpMUTermApp.Footer.cs`; Client `StatusModel`; Avalonia `NativeFooter`, `TerminalView`'s
  field; surface `status`). Decisions not to relitigate:
  - **The model comes first and the cells are drawn from it**: `StatusBarRow`, `NotConnectedRow`, `NoticeSegment` and the
    move/drag prompts build a `StatusModel` (left and right `StatusSegment`s with a `StatusRole`, each a list of
    `StatusRun`s; a null ink is the row's own, so the cells write no tag for it), `PaintStatus` records it (`Drawing`) and
    writes `StatusRowMarkup(model.Fit(width))`, and the footer draws the same instance. Terminal frames are byte for byte
    what the markup-first row wrote; there is no markup parser. The palette hint and a notice's action hints carry targets. `IPointerPresenter.Status`, published from `PaintStatus` and `PostBufferPaint`, only on change.
    A click is `ActivateStatusTarget`: refused unless offered, the palette through `OpenMenu`, an action through
    `RunNoticeAction`. With `Status` the row is `Visible = false` and `ChromeRows` counts none. Toasts sit above it.
  - **The command line stays the cell editor; the host draws the field around it.** The bars get `HostFieldPad` (4)
    band-coloured columns either side (`InputBarControl.LeadingPad` + right margin), the client publishes an `InputBand`
    (rows, pad, prompts, hint) on `PostBufferPaint`, `Flush` snapshots it into the `ScreenFrame` it belongs to, and
    `TerminalView` draws the rows above it, the strip, a rounded field filled with the band colour read off the cells (so
    armed, idle and the tint are the cells'), the bars' rows `FieldTop` px lower inside it, an empty bar's placeholder in
    Inter over its cells (clear of the caret on its first cell) and the newline hint over blank cells. The grid gives up `FieldReserve` px, never a row, so panes and
    NAWS are a terminal's told the same chrome. Null under a modal. Rebuilding it on a `TextBox` would fork every key rule
    above.
  - **A placeholder and typed text never share a row**, so nothing is drawn shifted: `InputPrompt.Text` is the placeholder
    while the bar is empty and empty once it holds text, and a press on a field cell is that cell.
  - **In the window the command line is a row of the output's column** (`HostChrome.InputInColumn`, on in `Desktop`;
    `InputColumn.Target`/`Anchor`, Core; `WithInputBars`/`DetachInputBars`). The prompt row and both bars leave the window's
    sticky band and become Auto rows of a grid wrapped round one node of the pane tree, so the side column runs to the
    status row as in the mockups. The node: from the root, into the anchor's child of a side-by-side split unless another
    child holds a character's own window (two characters share the bars), into a stacked split only through its last child,
    else that split (the output and its quick bar). The anchor is the live layout's output pane, else the first pane holding
    a `Main` window — **never focus**, so moving the selection moves no pane (`InputColumnLayoutTests`).
    **The column has a floor** (`InputColumn.MinimumColumns`, 54: pad 3+3, a 22-cell prompt, 26 to type): the walk never goes
    into a side-by-side child narrower than that (measured with `LayoutSolver.Distribute` over `PaneAreaColumns()`), and the
    split is the answer — the widest node on the way that fits, else the root. Half the default 120-column grid keeps its
    column; the wave-25 three-pane drop (29 each) gives the bars the left half. It reads widths, never focus; `SyncInputColumn`
    (on `OnResize`) rebuilds when a resize crosses it. A rebuild takes the
    bars out of the old grid before it is disposed. `InputBand` carries `Left`/`Columns`; the view draws the strip, the
    field, the row shift and the press mapping only in those columns, and carries the panes and dividers beside it down
    through the `FieldReserve` pixels. NAWS is the arranged rectangles. The terminal keeps the full-width band (`None`),
    so its frames and the parity harness (which tells both hosts the same chrome) are unchanged.
  - **At rest the footer draws the row's compact form** (wave 22; `StatusOverlay.Compact`/`Shown`, `CompactStatus`): left the
    identity segment (the cell row's instance), `UTF-8` (`CompactEncoding`) and `Log off`/`Log html` (`HeaderLogFormat`,
    `StatusRole.Log`); right scrolled back (not in a split, whose native band says it), `● REC`, `♪ muted`, then one hint —
    the mode's keys (not `SplitScrollback`) else `2 new in Chat` (`UnreadHint`, `StatusRole.Activity`, the active
    character's windows by unread). A notice or a move/drag prompt sets it null and the footer draws `Model` whole. The cells
    keep the full row (meters, room, count, focus keys): the window draws those as panels, tabs and its search box. `Model`
    is still what `Drawing` recorded; parity probes compare it, `TheFootersCompactRowIsTheRowsFactsInTheMockupsWords` pins
    the compact one. **The native header draws no counts** (`1/3 characters · LOG off`): the brand, the sunk search box
    (`NativeChromeView.Sunk`) and the character pill, as the mockups; `HeaderModel` still carries them for the cell ribbon.
- **The native map is the mockup's** (wave 22, `MapCanvas`). Rooms are the pane's plane a step lighter (`Mix(plane, text,
  0.07)`) with a rule round them (`RuleColour`, 0.24), half a step wide; exits are that rule; the character's room is the
  accent at 20% with a 2 px accent ring and `@` (`YouGlyph`) in mono when the game gives no symbol. The area colour is the
  heading's mark, the legend and the spurs only. The look buttons are `ControlHeightSmall` with `RadiusControl`. The
  legend is a wrapped strip at the foot above `MapViewModel.Hint` (`WalkHint`/`EditHint`, Client, null while walking or with
  one room), and the fit reserves both and the buttons (`TopReserve`/`BottomReserve`), so nothing covers a fitted room
  (`TheFittedRoomsAreClearOfTheButtonsTheLegendAndTheHint`). The current-room line under the heading is gone (its name is
  under its box). The cell map is unchanged.
- **The window draws pane dividers as the panes meeting at a hairline** (`IPointerPresenter.Dividers`,
  `PaneDividerOverlay`, `DividersNow`; `ScreenFrame.Dividers`; `TerminalView.FrameDraw.DrawDividers`). The client publishes
  each divider control's cells and whether it is lit (never a tab strip standing in for one, nothing under a modal) on
  `PostBufferPaint`, `Flush` keeps them with the frame, and the window paints each half of the cell in the plane beside it
  (read off the frame) with `NativeTokens.Rule` 1 px in the middle; lit, the cells' own `RuleHover`, 3 px. The cells, the
  hit area and NAWS are the terminal's.
  - `HostParityTests` draws every view under `none`, `header-rail` and `desktop`.
  - **Rules meet the hairline** (wave 35, `SeamRules`/`IEdgeRules`; `ux-wave35/divider-seams/`). A native view covers only its
    pane, so its full-width rules (strip foot, scroll band, panel headings, strip seams, collapsed bar) stopped half a divider
    cell short; each view says its rules (`EdgeRules(size)`) and an unhittable `SeamRules` layer draws the half cell to
    `TerminalView.VerticalHairlines()`. `DrawDividers` runs a horizontal divider and the field strip's top rule on to a vertical
    hairline the same way. Presses there are the cells' (grab area unchanged); no cell or NAWS moves. `DividerSeamTests`.
- **Zoom and text sizes are client settings the window draws at** (Core `DisplaySettings`/`ZoomLevels`,
  `AppConfiguration.Display`; Client `BuiltInSettings.TextSize`, page *Text size & zoom*; Tui `SharpMUTermApp.TextSize.cs`,
  `ClientHost.TextSize` → `IWindowTextSize`, null in the terminal, headless and the parity harness; Avalonia `WindowTextSize`,
  `NativeScale`/`NativeScales`, `MainWindow.ApplyTextSizes`). Decisions not to relitigate:
  - **The zoom is the whole window's, as a browser's** (steps 50–300%, `ZoomLevels.Steps`), saved through
    `PersistConfiguration` (a zoom is pressed in runs; the funnel re-periodises timers). The window's Ctrl+=/−/0, Ctrl+wheel
    (`TerminalView.ZoomForWheel`, exactly Control) and its right-click menu *ask* (`TerminalView.ZoomRequested` →
    `WindowTextSize.RequestZoom` → `StepZoom`); the client saves and says the sizes back (`SyncTextSizes`, on change only, from
    `SaveConfiguration` and `PostBufferPaint`). ⌃P has zoom in/out/reset and *Text size & zoom…* (`CommandContext.TextZoom`,
    `TextSizePage`).
  - **The cells keep a real font size** (`TerminalView.SetCellZoom`: output points ÷ launch points × zoom; `--font-size` given
    for a run wins over the saved points), so glyphs stay crisp and NAWS follows. **Every native view is scaled, not
    re-sized**: `NativeScale.Cover` lays a view out at its area ÷ scale with a `ScaleTransform` (no layout rounding, or it
    draws half a pixel past its area) — the header, sidebar, footer, strips, bands, toasts and buttons at *interface* × zoom,
    panels and pop-out buttons at *panels* × zoom; dialogs (`ModalOverlay`, `PaletteOverlay`, the settings window, floating
    panel windows) through `NativeScale.Wrap`, a `LayoutTransformControl`, read when each opens (presenters' `Scales`);
    `NativeMenu.Scale` sizes menus. Chrome insets are `NativeLayout.Scaled` (a multiple of 4; exact at 1), so at 100% nothing
    moves. Hairlines stay one device pixel (`NativeScale.DeviceScale` multiplies every ancestor's transform). The composer's
    text is the cells' size × *composer* (`ComposerView.TextScale`, over the panel scale when docked).
  - **A terminal lists none of it**: its text is its emulator's, and nothing a program writes resizes it. `/help` ▸ Text size
    says to use the terminal's zoom. `--emulated` keeps the zoom and has no page (no native settings; output size by
    `--font-size`), and its native views are none, so `SizesAreas` is false.
  - **A panel laid out at the panel scale is told the cell height ÷ that scale** (`DesktopLayer` → gauges, who-here, quick
    bar), and the vitals card's rows are the gauges' height at it (`VitalsGauges.CardRows(…, scale)`, `WindowPointer.PanelScale`,
    read from the sizes last said); `SyncTextSizes` re-checks every card (`ResizeVitalsCard`) after saying new sizes. A
    larger panel wraps the map's look buttons and drops the docked composer's Preview (F1 keeps it) rather than clip them.
  - Not done: a dialog or floating window open during a zoom change keeps its scale until reopened.
- **The window bundles its faces** (`BundledFonts`, Avalonia; `Fonts/README.md`). Inter 4.1 (four static weights, 1.67 MB)
  and JetBrains Mono are registered as `fonts:SharpMUTerm`, Inter is Avalonia's default family and the bare names map onto
  the bundle, so every view resolves them from the file on every OS; installed faces are only the fallback for glyphs the
  bundle lacks (emoji, CJK, neither bundled). One token each: `NativeTokens.UiFont`/`MonoFont`/`CellFace`. The cells default
  to the bundled JetBrains Mono at 10 pt unless `--font` names an installed family; `--line-height` (default 1.12) adds
  leading by making the cell taller and centring the glyph, so a row is still one cell. No F7 face picker: the cell face is
  a launch option of the window, read before the client exists, and not a declared setting. **The eight faces are made
  once per process** and every `BundledFonts` adds the same `GlyphTypeface`s, re-implementing `IDisposable` as a no-op:
  the headless suite sets up an app (and a font manager that disposes its collections) per test, and remaking and
  disposing the faces per test is what made a test now and then fail to find Inter.
- **A pane narrower than its server's wrap is told about join wraps, once per world per run** (`SuggestJoinWraps`,
  `SharpMUTermApp.JoinWraps.cs`; `WorldSession.ServerWrapColumn`, now learnt whether or not the world joins). Checked on
  every pane-size report; the notice's action is `world:join-wraps:<world>`. **Suggested, never on by default**: a false
  join is invisible and worse than a missed one, and whether a world's output is prose is the player's call.
- **A strip that cannot draw every tab shows `+N ▾` at its right edge** (`SharpMUTermApp.TabOverflow.cs`;
  `SurfaceCatalog.TabOverflow`, a `MenuModel`). Hidden tabs are read off `FrameworkHitTests.TabAt` over the strip just
  painted, and the chip is painted after the frame over the strip's own last (clipped) cells, so no cell, pane or NAWS
  moves. A click opens a native menu in the window (`IPointerPresenter.ShowMenu(cell, MenuModel, dispatch)`) and a cell
  list (`_sendMenu`, digits) in a terminal; each entry is `win:<id>` through `RunTabOverflowEntry`, which refuses what
  the list did not offer. The keyboard's way to a hidden tab is ⌃P *Go to …* or ⌃N. **A press on the chip is taken
  away from the framework** (`TakesTabOverflowPress`, in `OnDriverMouseEvent` on the input thread): the chip can sit
  over the tail of a tab the framework drew, name or `×`, and the framework (subscribed later, inside `Run()`) would
  select or close it on the same click. The button flags are struck from the shared list, leaving a movement; the chip
  rects are a snapshot array published per frame. Both hosts go through that handler (`AClickOnTheChipDoesNotAlso…`).
- **A post is a command field and a text, in one model** (`ComposerModel.Verb`, `HasCommandField`, `HeadingVerb`;
  `ComposeMessage.Build(command, body, escaping)`/`Join`/`CleanCommand`, Core; Tui `ComposerCommandRow`, a one-row
  editor F1 and `DockedComposer` place above the text; `ComposeResult.Verb`; `ComposerSession.EditedCommand`; Avalonia
  `ComposerView`'s command box). The body is built exactly as before and the command is put in front **unescaped**, one
  space between (none after `=` or a lone punctuation shorthand); a blank command is the old single buffer, so a text
  starting with its verb still sends as it did. ⇥/⇧⇥ move between the fields and ⏎ in the command moves to the text
  (`DockedComposer.InCommand`/`Focused`, which the focus pin and `HandleComposerKey` follow; where the caret is is never
  in the model). The command survives a send (`ForgetComposeText`), so a verb-only draft is kept and the quit prompt
  does not count it. An edit has no command field. The window's docked panel is the mockup's: Command over its box,
  Text over the well (both shown from 232 px), summary without the chars (in its tooltip). `SurfaceParityTests` sends
  the same post from both hosts' two fields.
- **The composer says how long the post is as sent, and ⌥P shows it** (`ComposerModel.Characters`/`SentLength`, the
  escaped and `%r`-joined command; a MOO edit counts its text). F1 and the docked panel carry the `N chars` cell in both
  hosts; ⌥P toggles an *as sent* band under F1 (`ComposeOverlay.Preview`, run-wide, shared with the native editor via
  `ComposerSession.TogglePreview`; not for a MOO edit). The `compose-preview` view.
- **Every surface that names a key is read once per host** (`EverySurfaceNamesThisHostsKeys`): ⌃P and
  `--help` must name the host's newline and none of the chords the host keeps (`HostKeys.Reserved`, which
  `TerminalView` acts on, so the window's chords and the list are one). The help page is one writer
  (`ClientUsage`) with the client's options in one table (`ClientOptions`); a launcher adds only its own
  sections. An option that takes a value is listed in `ClientOptions.TakingValues`, so its value is never read
  as the host (`--name Corvid host` used to dial Corvid).

**`sharpmuterm --window` hands off to `sharpmuterm-window`** (`WindowHandoff`, in `Hosting/`): it starts the
window exe with every other argument unchanged and exits with 0, or 1 and a message naming where it looked
(beside the running program first, then `PATH`). There is no in-process switch: the terminal does not load
Avalonia. The window ignores the flag. **Every release package ships both executables side by side**
(`release.yml`; `packaging/`): the Linux `.tar.gz`, the AppImage, and the Windows installer and portable `.zip`. The AppImage
starts the window; `--terminal` as its first argument runs the terminal instead, and `--terminal --window` is
turned into the window by `AppRun` itself rather than by the hand-off, because an AppImage is unmounted when the
program it started exits and the hand-off exits at once. The AppImage and the Windows packages are Velopack's (`vpk pack`;
`docs/PACKAGING.md`); Setup installs per user under `%LocalAppData%\SharpMUTerm`, and the window's install hooks
(`VelopackHooks`) put `current\` on PATH, register the toast id and install the Nerd Font, which the Inno Setup installer
used to do. Windows no longer registers `telnet://` links.

**Three modes, three entries** (`LaunchShortcuts`, Avalonia; `packaging/linux/sharpmuterm.desktop`, `AppRun`; docs/PACKAGING.md):
GUI (the window, default; `--gui`), Emulated (`--emulated`: `WindowHost.Create(…, emulated: true)` gives the client
`HostChrome.None` and no native settings, palette, composer, modals, floating panels or file picker, and
`WindowPointer.CellsOnly` drops panels, header buttons, pane chrome, toasts and hairline dividers; pointer shapes,
tooltips, the right-click menu and overlay scrollbars stay the window's) and Native (the terminal). Windows' install hook
adds *SharpMUTerm (Emulated)* and *(Native)* beside Velopack's own shortcut, plus a Windows Terminal fragment; the
AppImage's desktop entry has them as actions, and `AppRun --terminal` with no tty opens a terminal (kitty, Ghostty first).
Native is last on Windows: no Windows terminal draws Kitty graphics. `sharpmuterm --emulated` hands off like `--window`.

**An installed copy updates itself, through Velopack** (`ClientHost.Updates` → `IUpdates`, null in tests, snapshots, the
parity harness and any copy not laid out by an installer; `VelopackUpdates` in `Hosting/`; `SharpMUTermApp.Updates.cs`;
⌃P `app:check-updates`/`app:update`; F7 ▸ Updates). Decisions not to relitigate:
  - **The feed is the GitHub release itself** (`GithubSource`, `releases.<channel>.json` + a full `.nupkg` attached by
    `release.yml`), nothing hosted. `Detect` looks for the installed layout on disk (`sq.version` beside the program, plus
    `..\Update.exe` on Windows or `$APPIMAGE` and `UpdateNix` on Linux) before asking Velopack anything, because its
    locator writes a log file as it is made.
  - **Nothing is downloaded until the player asks.** The timer (30 s after start, then daily, F7 ▸ `check for updates`)
    only checks, and says a release once per version; the notice's action and ⌃P download; once downloaded, the same
    action restarts.
  - **An update is put in place only after the loop ends and the configuration is saved** (`Program.RunLive`,
    `UpdateToApply`), never while the client runs. The restart goes through the quit prompt (asking *Restart to update…*)
    when anything would be lost or the host has a `RestartNote`, else at once.
  - **How each host comes back**: the window through Velopack's `WaitExitThenApplyUpdates(restart: true)`; the Linux
    terminal runs `UpdateNix --silent apply` itself, waits, then `execv`s the new AppImage with `--terminal` and the same
    arguments, so it returns in the same terminal; the Windows terminal applies after it exits and says to run it again
    (a console cannot be handed on). A launch that followed a link restarts with no arguments.

**F4 and the quick bar read the host's keys** (`MacroKeys.Verdict(HostKeys, …)`, threaded through `ScreenField`,
`KeyClashes`, the keypad renderer and `QuickBarRenderer`). `HostKeys.ReportsChordsWhole` says whether the host
delivers a modified key as itself (the window: ⌃digit, ⌃⇧letter, ⌃Tab and ⌥O fire) or as the terminal's bytes;
a chord in `HostKeys.Reserved` or the host's newline is *Taken* with the host's own reason (the window's ⌥⏎
maximises). `SurfaceCellTests.F4TellsTheTerminalsTruth` and `SurfaceParityTests.F4TellsTheWindowsTruth` pin each.
`HostKeys.DeliversNumpad` (true in the window, whose `KeyMapper` maps `NumPad0–9`) makes a `Num…` binding fire there;
the terminal still says *no numpad key ever arrives*. F4 and the quick bar print keys through `KeyGlyphs.Normalize`.

**A character is named one way on every surface: `Corvid · Aetherfall`** (Client `CharacterNames`; Tui
`DisplayName(sessionKey)`, open sessions first, then the configuration, so a dotted world still splits). The quit
prompt, ⌃P's *acting on*, ⌥M, F10, refusals and notices read it; the dotted session key is an address and is never
shown. The prompt (`Corvid · Aetherfall ›`, `StatusFormatter.NameSeparator`, which `CharacterNames.Separator` reads),
the window title (`Corvid · Aetherfall — SharpMUTerm`) and a tab's owner prefix (`Corvid · Chat`,
`CharacterNames.Window`) use the same spelling; there is no `@` or ` - ` left (`WindowTitleTests`).

## Building and testing

- **.NET 10 SDK**: install via `apt-get install -y dotnet-sdk-10.0` (the Microsoft CDN is often
  blocked; Ubuntu's repo works). NuGet (`api.nuget.org`) is reachable.
- **Tests are TUnit on Microsoft.Testing.Platform** (`Exe` projects, not xUnit). `dotnet test` does
  **not** work — .NET 10 dropped VSTest. Run each suite directly, and keep the `</dev/null`: it
  detaches stdin so the test host doesn't hang waiting on it.
  ```bash
  dotnet run -c Release --project tests/SharpMUTerm.Core.Tests </dev/null
  ```
  There are seven: Core, Client, Graphics, Scripting, Web, Tui, Avalonia. Primary signal is
  `dotnet build SharpMUTerm.slnx` plus all seven green and warning-free.
- **Building against the local SharpConsoleUI clone surfaces 2 NuGet advisory warnings** for
  AngleSharp. They are the framework's, not ours; a build against the package has none.

## Visual verification — the snapshot pipeline

A headless environment can't run `NetConsoleDriver` or render Kitty graphics, but the TUI is *not*
therefore unverifiable: it renders real frames headlessly.

```bash
dotnet build -c Release SharpMUTerm.slnx                     # -c Release, or --no-build lies to you
dotnet run -c Release --project src/SharpMUTerm.Tui --no-build -- \
  --snapshot --demo-config --view <name> --size 120x32 --out frame.ansi
python3 tools/ansi_frame_to_image.py frame.ansi frame.html   # or .svg
```

- **`--theme <name>` renders a frame in a built-in flavour** (`Dark` / `Light` / `Solarized Dark`). It
  exists because the client's chrome is derived from the theme and held to a legibility floor against it,
  and **every frame in the gallery renders Dark** — which is exactly how the Light theme's accent
  (1.42:1), draft pen (1.26:1) and notice (1.73:1) stayed unreadable without anybody ever seeing them.
  It sets `ThemeName` *and* `Theme`: `ResolveTheme` treats an inline theme whose name disagrees with
  `ThemeName` as a *customised* one and prefers it, so setting the name alone would be overruled by the
  Dark theme still sitting in `Theme`.

- **`-c Release` on the build, and it is not a formality.** A bare `dotnet build` produces *Debug*,
  `--no-build` runs the *Release* output, and nothing warns you: the snapshot renders happily from a
  binary that predates your change, so a new view comes out byte-identical to the default frame and a
  changed one shows the old behaviour. That reads exactly like a feature that does not work, and it
  has cost real time. Either build Release first, or drop `--no-build` (`--no-build` is only there to
  keep the render fast). Running the test suites also refreshes Release, which is why the trap hides
  whenever you happen to have just run them.
- **`--demo-config` is not optional for verification work.** Without it the snapshot renders
  whatever config is on the machine, and a saved `~/.config/SharpMUTerm/` quietly replaces the demo
  worlds — you end up checking your own data and calling it the demo.
- **The demo has no live session, so anything a session *writes* has to be written into `DemoScene` by
  hand — and it has to match.** Its saved main-window title is `Corvid` because that is what
  `BindSession` writes (`SessionTitle(session)`); it used to say `main`, and that one word of divergence
  hid the rail repeating the world's name under the character for as long as the rail has existed. Three
  separate bugs have now hidden in this gap. `RailWindowRowTests.TheDemoScenesMainWindowIsTitledTheWayA…`
  holds the two sides together; when you add state the demo fakes, pin it against the live writer the
  same way.
- **Views:** `worlds`/`settings`, `triggers`, `route`, `highlight`, `aliases`, `timers`, `keypad`,
  `set`, `textansi`, `input`, `settings-search` (F7, `/`, `meter` typed: the search with its section
  list and match counts), `settings-themes`/`settings-themes-solarized`/`settings-themes-used` (F7's theme
  picker with the cursor on Light and on Solarized Dark — the screen painted in the previewed theme — and Light
  used with ⏎), `settings-meters`/`settings-meters-pick` (the meter table over the demo's game
  data, the cursor on a meter with the received-data box under it, and the same meter's value path open with
  its dropdown of received paths), `settings-undo` (that, then ⌃Z: the header saying `Undid tab width (spaces).`), `settings-changed` (F7 after two real edits: the `● changed` marks and
  `r reset`), `logging`, `password`, `startup`, `freeze`, `spawn`, `split`,
  `split-stacked` (the same split stacked through the real ⌃B -, where the lower pane's tab strip is the
  boundary and no divider row is drawn), `move`, `drag`,
  `history`, `history-search`, `history-search-filter`, `draft`, `draft2`, `menu`, `menu-split`,
  `menu-fuzzy` (`trig sel` typed into ⌃P after a real drag, so the trigger builder's entry is offered — the
  frame showing a two-word fuzzy match highlighted), `menu-recent` (⌃P opened empty after two commands ran
  through the palette's own path, `RunFromPalette` — RECENT at the top, newest first, listed once),
  `messages`, `notices` (two notices with a refusal and a `Sound` source notice between them, the first carrying an action — the window shows them as toasts over the same cells), `quit`, `connections` (**two connections on one world** — the one view where the header's
  fraction, the rail's dots and the quit prompt's count are all visible together and all have to agree;
  every other view has at most one character connected per world, which is what hid a header dividing
  connections by *worlds* and a quit prompt reducing them to distinct world names), `characters` (**two
  characters genuinely open** — the one state the rail's ⌥J/⌥K column can be seen in, and the one thing
  `connections` cannot fake: that view marks dots connected and opens no session, while the cycle walks
  the sessions this client holds), `tint` (**two characters' panes in two different colours**, one
  focused and one not — the one frame where the per-character pane tint can be seen doing its job, since
  a single tinted pane cannot answer "whose pane is this", and the one that shows the two cues are on
  separate channels: identity in hue, focus in luminance. It writes the colours onto the real
  `CharacterDefinition`s; the **demo config carries none**, because `PaneTint.None` is the default and a
  tinted demo would make every other frame in the gallery show a state most clients are not in) and
  `tint-input`/`tint-input-moved` (the same scene with **both command lines up**, before and after a real
  ⌃→ — the only geometry that can show the *bar* wearing the focused character's colour beside a pane
  wearing it, an armed tinted band over an idle tinted one, and the colour travelling with the focus.
  The moved frame is also the one that shows a bar wearing a character's hue while its prompt reads
  `no connection ›`, which is the composition rule stated in paint: hue says whose, not whether),
  `tint-tabs` (the same two tinted characters with **no split**, so one pane holds both their windows as
  tabs — the only geometry where an idle chip can be seen wearing a colour the pane behind it is not,
  which is the whole of the per-tab chip),
  `deletions`,
  `moo-edit` (the composer holding a MOO verb from MCP simpleedit — `EDIT`, the name and its type in the
  header, `⌃S save` and no escaping in the footer),
  `compose`/`compose-literal` (the F1 composer in each of its two escaping modes — the pair exists
  because ⌥L changes what is *sent* and only the header says which way it is set; the demo has no
  session, so the target is handed in and pinned against the live writer by `ComposeWindowTests`),
  `mssp`/`mssp-none`/`mssp-never` (the **three** states of the F5 ▸ `i` server-information report —
  a report, a server that answered and publishes none, and a world nothing has dialled; all three
  reached by driving the real `i` into a real F5, and all three needed because the two empty ones are
  the pair it is easy to conflate), `web`,
  `rail-long`, `scrollback`, `scrollback-up` (now the split opening, since split scrollback is on by default),
  `scrollback-split` (the split doing its job: scrolled back, then more output arriving in the live tail under
  the band while the history stays put), `reflow` (one room as a server wrapping at 78 sends it, then the same
  rows through `ServerWrapJoiner` — ragged short of the edge at 120 columns, wrapping twice at 80),
  `freeze-scrollback`,
  `links` (a URL too long for the pane it arrived in — a split, so the pane is narrower than the
  terminal, which is the whole defect; the frame shows one underlined span running to the pane's edge
  and continuing on the next row), `away`/`away-scrollback` (the bar marking where the reader was when they tabbed away from the
  *terminal* — the shallow absence, where the bar and everything below it are on screen at once and the
  pane is left on its live tail, and the deep one, where more arrived than the pane holds and the client
  has scrolled the pane to the bar itself; the second is the only frame that can show a bottom-anchored
  pane being "caught up" while nothing has been read, and the only one that would catch a scroll landing
  at the wrong row), `search`/`search-regex`/`search-all`/`search-landed` (the ⌃F surface: a plain
  query with its hits marked, the same query read as a *pattern* — the header is the only place
  either state is said, which is why they are a pair, `compose`/`compose-literal`'s reasoning — the
  widened scope, where the window column appears and a background pane's hit is listed under it, and
  what ⏎ leaves behind. The last is over a **split**, so the pane is narrower than the terminal:
  that is the geometry that catches a landing scrolled to the wrong row, since a buffer index is not
  a viewport row), `activity-bar` (the *other* absence — a window the reader was not watching: three
  lines land in the main window while Chat is in front of it, and picking main back lands on the `NEW`
  bar with those three under it. Separate from `away` because the two are separate facts with separate
  wording, and this is the one that happens many times an hour),
  `mxp-image` (an MXP `<IMAGE>` inside a `<SEND>`, through the real parser and pane path, with a line
  arriving after it — the link alone with no graphics, the picture under its own line with
  `SHARPMUTERM_GRAPHICS=halfblock`),
  `mxp-figure` (a figure inside a box, the way a server that lays pictures out sends it — the tag sized in
  cells and those cells left blank, text beside them — so the frame shows the picture drawn in the box with
  both edges intact, or the label sitting in the cells with no graphics),
  `input-selection` (a real drag across the command line's draft, through the bar's own mouse handler — the
  only frame carrying `InputSelectionBand`, and in `FrameContrastTests`' list for that reason),
  `selection` (a real ⌃-drag across the main window's output, through `SimulatePaneDrag` and the control's
  own hit test rather than a highlight posed by hand — the only frame carrying `WorkspacePalette.SelectionBand`,
  which is why it is in `FrameContrastTests`' list: the band is the one plane this client invents rather
  than derives from a pane, and its ink replaces the world's own on every selected cell),
  `trigger-builder` (a real drag across a line of output and the real ⌃P *Make a trigger from the
  selection*, so F2 opens on the suggested wildcard rule with its regex and the live test counting),
  `prefix-panel` (the ⌃B which-key
  panel — the state `prefix` becomes a few hundred milliseconds later, if no key has arrived),
  `focus`/`focus-moved` (a split *and* a second command line — the one geometry showing a focused pane
  beside an unfocused one and an armed bar above an idle one, before and after a real ⌃→),
  `tabs` (**two tabs in the pane that does *not* hold the focus** — the one geometry that can show a
  strip saying which tab is in front, since every other view has at most one tab in an unfocused pane.
  It opens a third window for itself alone, and re-activates the main window before splitting, because
  opening brings a window to the front and a split carries the tabs that are not),
  `tabs-many` (**more tabs than the strip can hold** — five of one character's captures in a split pane,
  which is the state every other tab view is too small to reach. Without eliding, that pane draws two
  tabs and half of a third and says nothing about the rest), plus the
  `layouts` (the ⌥M list over the demo, through the registered shortcut), `layout-combat` (the Combat layout
  applied over the demo's game data and recorded streets: a one-row vitals strip across the top, the map beside
  the output with Chat as a tab under it, a one-row quick bar under the output, and no meters on the status row)
  and `layout-roleplay` (the Roleplay layout over the demo's room roster: who is here beside the output with Chat
  behind it, and the composer under the output at its floor), `panel-who`/`panel-vitals`/`panel-quickbar`/`panel-composer`
  (each panel in a pane of its own over the demo's game data; the composer over who-here, armed, with a draft
  typed through its real key path), `welcome`/`welcome-connect` (the first-run welcome over an **emptied**
  configuration and a main window alone — `--demo-config` has worlds, and the welcome never opens over them — and
  its connect form filled in by real keys), `tour` (the key tour row at the end of the demo's main window), `reconnect` (Corvid dropped, the second try
  counting down on the status row),
  `help`/`help-topic` (in-app help's list, and its *Reading output* page), `dictionary-offer` (the spelling dictionary
  offer, in a run that keeps no folder), `browse-worlds`/`browse-worlds-failed`/`browse-worlds-picked` (Browse worlds over
  the demo's directory, one whose directory does not answer, and the connect form a pick leaves) and `join-wraps`/`join-wraps-f5` (a ragged world suggested on ⌃P, and
  recommended on F5 — the row is under `14 more` below about 50 rows), plus
  the default workspace
  (no `--view`). Any settings screen also takes a `-edit` suffix, which opens it and drives real
  keys in so the frame shows a field mid-edit. State toggles: `collapsed`, `prefix`, `timestamps`,
  and `timestamps-toggled` — the same column reached the *other* way, by dispatching the real ⌃P entry
  after the scene is already on screen, over a split so one frame carries a session window beside a
  spawn window. The pair has to match cell for cell; when it did not, that was the reported bug.
- **A snapshot never writes configuration.** `SharpMUTermApp` takes its `save` action from the caller and
  the snapshot path passes none, so an app that isn't the live entry point owns no file. That matters
  because the settings screens persist each committed change as it is made: without the gate, a
  `--demo-config` frame that drove a key into a field (`logging-edit`, `keypad-edit`, `deletions`) would
  write the demo worlds straight over your own `config.json`. It now also protects a **second** file:
  character passwords are saved in `secrets.json` beside the config (`SecretsStore`, `0600`), with
  `config.json` carrying only a meaningless `passwordRef` GUID, so a save writes a secret-bearing file too.
  `CommandSurfaceSettingsTests.AnAppWithNoSaveActionPersistsNothing` is the pin.
- **A snapshot writes no session log either, and neither does a test.** Same shape, same reason:
  `SharpMUTermApp` takes its `logRoot` from the caller and only `Program` supplies one, so an app that
  isn't the live entry point owns no log directory. It used to resolve the directory of
  `ConfigurationStore.DefaultPath` unconditionally, and the demo scene's `Aetherfall.Corvid` is
  `Logging.Format = Html` with no directory — so *every headless run that opened a session for it* created
  a real file under `~/.config/SharpMUTerm/logs`, beside genuine transcripts and the diagnostics log. 277
  empty ones had piled up. **Null means no logging at all, not "no default location"**: a character's
  explicit `Logging.Directory` is refused too, because the root is the app's answer to *may I write
  transcripts* and the character's directory only ever chose *where* within that — read the other way,
  every fixture naming a path is free to write outside itself. Nothing may then claim otherwise: the
  header's `LOG` cell reads `LOG off` (`HeaderLogFormat`, the same reasoning as
  `WorldSession.CurrentEncoding` — a configured value is a *preference* and a status cell may not report
  one as in force, which is why the `--demo-config` frames now read `LOG off`), and ⌃P ▸ *Start logging*
  refuses out loud. **The pin is a file count, not a mock** (`LogRootTests` +
  `LiveLogDirectoryGuard`, which lists the real log directory before the first test and after the last):
  the old code was internally consistent and still wrote those 277 files, so anything asserting on
  `LogFolder` or a fake sink would have passed all along. It also let a pile of per-test
  `character.Logging = new LoggingSettings()` workarounds be deleted — with them gone the suite exercises
  the gate, and an unfixed build leaks seven files a run instead of three.
- **Five views have more output than a pane holds** — `scrollback`, `scrollback-up`, `scrollback-split`,
  `freeze-scrollback` and `away-scrollback`. Name them, rather than saying "the `scroll*` views": the
  prefix has now twice lagged behind the set it claimed to describe, and a reader looking for a
  long-output view goes by the list. (`away` is the shallow one and fits.) Every other view fits too,
  which is exactly why no snapshot caught the panes being unable to scroll at all. Reach for one of
  these (or `LoadLongScene`) whenever a change touches the output area.
- **Send the user the `.svg`.** For your *own* inspection render the `.html` — Chromium clips the
  bottom of a bare `.svg` through aspect-ratio scaling, which will make you chase a layout bug that
  isn't there.
- **Decoding a frame precisely:** the `.ansi` is cursor-addressed SGR. To check exact column widths
  or which background band covers which row, walk it into a `{row:{col:ch}}` grid tracking
  `48;2;r;g;b` (background) — note `48`, not `38`, or you will read foreground and conclude wrongly.

## SharpConsoleUI — the traps that cost the most time

Package `SharpConsoleUI`, repo `nickprotop/ConsoleEx`, pinned at **2.11.1**. **Always the package** —
there is no source-reference path and no switch. A sibling clone at `../SharpConsoleUI` used to be
detected and preferred *by default*, which meant merely having it on disk changed what this repo
compiled against, silently and differently from CI; that is gone. Clone it and read it, and never wire
it into this build.

App shape: `ConsoleWindowSystem(new NetConsoleDriver(RenderMode.Buffer), new ConsoleWindowSystemOptions())`;
fluent `WindowBuilder`/`Controls` factories; `AddControl` is builder-time, so keep refs and mutate at
runtime. Marshal background work with `system.EnqueueOnUIThread`; global keys via
`RegisterGlobalShortcut`; `system.Run()` blocks, `RequestExit(code)` ends it. Text is Spectre-style
markup (`[bold #rrggbb on #rrggbb]…[/]`, `[[`/`]]` escaping, `[link=url]…[/]` → `LinkClicked`).

- **A headless frame is captured by lifting a suppression the driver sets, by reflection**
  (`HeadlessFrameCapture`). Until 2.6 `HeadlessConsoleDriver`'s buffer leaked every frame to
  `Console.Out` and the snapshot simply redirected that. 2.6 closed the leak (`19c3810f`,
  `ConsoleBuffer.SuppressConsoleOutput`) and `OutputHistory` is documented as no longer populated, so
  no public read of a frame is left. The capture sets the buffer's private `_consoleBuffer` field's
  suppression off for the one redirected render and back on after. If it breaks, every frame test fails
  on "too few painted cells" at once; a public frame accessor on the headless driver is the upstream fix.
- **Image decoding is StbImageSharp since 2.7** (`0e10ef8d`), and ImageSharp is no longer a transitive
  dependency. Tests that need real PNG bytes encode them with `StbImageWriteSharp` (`TestPng`).
  **StbImageSharp reads no WebP**, and the bump silently turned every WebP picture (all of SharpMUSH's)
  back into its label. `ImageDecoder` is the one decode path for panes and the web view: the framework
  first, then ImageSharp 3.1 configured with the **WebP module only and metadata skipped**. That narrowing
  is what keeps the 3.1.12 advisories (TIFF codecs including the fax tile decoder, ICC/EXIF) unreachable
  and is why they are `NuGetAuditSuppress`ed by id (`Directory.Packages.props`; a new one is NU1903 until listed); 4.x fixes them but will not build without a Six Labors license key.
- **Controls default to `HorizontalAlignment.Left`, which self-sizes to content** instead of filling
  the slot. This is the single biggest cause of "why doesn't this fill the width?" Use
  `.WithAlignment(HorizontalAlignment.Stretch)`. A `.Flex(n)` column only fills if the grid is
  arranged at full width *and* the child in it is Stretch.
- **Nothing focuses a control for you, and nothing keeps it focused.** A click in the output pane, a
  click on a tab strip, ⇥, and every overlay's `SetIsActive` all move focus. Typing is routed
  explicitly from `PreviewKeyPressed` and so survives that; **paste is not — it follows
  `FocusManager`**, which is why paste broke after any click while typing appeared fine.
  `FocusChanged → PinFocusToArmedBar()` makes "which bar ⏎ sends from", "what the framework pastes
  into" and "where the caret is drawn" one fact. Keep the pin; don't re-sync three places.
- **A caret assertion must read the frame, not the function.** `InputBarControl.GetLogicalCursorPosition`
  is where a caret bug lives, so a test built on it (`SharpMUTermApp.CaretReported`) agrees with the code
  while the screen disagrees. `CaretOnScreen()` reads the cell the *driver* was handed — it goes through
  `ConsoleWindowSystem.ProcessOnce` because `ForceRender` paints and stops, and the cursor pass
  (`UpdateCursor`) is a separate, `internal` step of the real loop. `FrameGrid.Decode` turns a frame back
  into cells so "where the text is" is read off the paint.
- **The caret was placed from a rectangle only the *mouse* refreshed — an upstream bug, fixed in 2.6
  (`1dbc33f0`), and a whole class of defect no test here can see.** `ControlBounds.ControlContentBounds` is
  written by `WindowEventDispatcher.UpdateControlLayout()` and by nothing else, and that has exactly one
  caller: `ProcessMouseEvent`. Both cursor readers preferred it and fell through to the layout node's
  (always fresh) `AbsoluteBounds` only while it was still `Rectangle.Empty` — so the caret was correct
  until **the first mouse event the window ever saw**, which populated the cache and froze the caret at
  wherever the pointer had last seen the control. Every later layout change (the input bar growing on
  F8, the second bar showing or hiding) then moved the text and left the caret behind, permanently:
  typing does not fix it, and leaving the terminal and coming back does, because that crosses it with
  the pointer. Fixed upstream (`CursorBoundsStalenessTests`) by preferring the node in both readers,
  and in the package since the 2.7.8 bump. **Nothing**
  in our suite can catch this class of bug: the framework only registers its driver-mouse handler inside
  `Run()`, which no test calls, so `ControlContentBounds` is never populated headlessly and every caret
  test here silently exercises the *fresh* path. A caret report that our tests cannot reproduce is
  evidence for looking upstream, not evidence that it is not happening.
- **Ask the driver for the terminal size, never a literal.** `_system.ConsoleDriver.ScreenSize` is
  correct from the moment the window system exists — before any window does. Chrome built in the
  app constructor against a literal wrapped the header on the first frame of any narrower terminal,
  and snapshots never saw it because every render path rebuilds the header on the way past. Same
  shape as gating chrome on `headless`: right in a snapshot, wrong in a terminal. Test the class of
  bug by reading chrome width off a *freshly constructed* app.
- **Vertical space at the window root is sticky-first, Fill-last** (`Layout/WindowContentLayout.cs`).
  Sticky-top and sticky-bottom children are measured first and then trusted; Fill children divide
  what remains. A flow control therefore *cannot* starve a sticky one — so "the workspace is greedy
  and squeezed the input bars" is a diagnosis this layout cannot produce. But there is no
  `MinHeight` concept and **nothing checks the two sticky bands fit each other**: at 80×6 they
  over-commit and the status line is arranged off-screen. `SyncInputHeights`' veto counts chrome
  rows to prevent it, and `PaintStatus` re-runs it because the status line's length changes at
  runtime. Assert layout with **arranged bounds** (`ActualHeight` after a real frame), not arithmetic.
- **The desktop panels are off unconditionally** (`ShowTopPanel: false, ShowBottomPanel: false`).
  They restate our own header and trim window titles to fifteen cells — on this app, one row reading
  `SharpMU...lient`. They were once hidden in headless only, so no snapshot showed them and the
  truncated title survived to a real terminal.
- **`WindowBuilder.Centered()` must come *after* `WithSize()`** — it reads `_bounds` and falls back
  to 80×25, so centring first positions the window as if it were that size.
- **Output wraps at spaces** (`LineBreaking`, Tui: a module initializer sets `MarkupParser.LineBreakPolicy` to
  `WhitespaceLineBreakPolicy.Default`, so every host, snapshot and test wraps the same from the first frame). The
  framework's default is UAX #14, which breaks after punctuation such as `.` before `"` and left a closing quote alone
  on a row; MU\* output is prose. A row with no space still breaks at the default's places (`state-of-` / `the-art`),
  and a word wider than the row is cut. The policy is a global static of the framework; it is set once and never
  changed at run time. `LineBreakingTests`.
- **`PromptControl` is not the command line** — `InputBarControl` is, built on `MultilineEditControl`.
  2.7 gave `PromptControl` an opt-in multiline mode (`Multiline`, `MinRows`/`MaxRows`, `EnterBehavior`),
  but it has no undo and no gutter for the prompt.
- **Settings are declared in Client, and F7 and F8 are drawn from the declarations**
  (`SharpMUTerm.Client/Settings/BuiltInSettings.cs`; `SettingBinding`, `SettingsSearch`; Tui
  `OptionsScreenRenderer.FromSection`, `SettingsSearchSurface`, `SharpMUTermApp.Settings.cs`). A section is a
  settings screen (id, title, key, order) registered in `ContributionRegistry.SettingsSections`; every screen
  F2–F10 is one, and the screen table (`SettingsScreens`) reads its titles from them, so ⌃P, the header and the
  search say one name. **To add a field**: add a descriptor to its section with a `Group` (a heading, never a
  screen) and a `SettingBinding<T>` over the configuration property. The screen draws it, `/` finds it, and
  `● changed` and `r reset` work on it with nothing else written. Things not to relitigate:
  - **A default is never written in a declaration.** It is what the binding reads off a fresh
    `AppConfiguration`, so the configuration types stay the one place a default is decided; a list default is
    re-read per reset, so two configurations never share one.
  - **`r` resets, and only where it would do something.** A row carries a reset only while it differs from
    its default (`ScreenRow.Reset`), so the header names `r reset` exactly there. It goes through
    `ScreenEdits.Apply`, the save funnel. On the meter table `r` resets the whole list (the field is the list).
  - **`/` is the overlay's, not a screen's**, and only while the screen is navigating — inside a field it is a
    character. The search is drawn in the same window in place of the screen (content-swapping, the
    `_behind` reason); Esc puts the screen back untouched, ⏎ goes through `SettingsOverlay.Show`, which swaps
    the screen in place. It matches label, group, help and keywords, and a section's title only when none of
    its fields matched, so an undeclared screen is still found by name.
  - **The meter table is F7's one non-row field.** A meter is a row of three fields (label, value path,
    maximum path); `now` reads `SendTarget()`'s game data (never `_active`'s); Delete on a meter row is a hidden
    trailing Remove button added only while the cursor is on one; the received-data box shows only while the
    cursor is in the table; path fields offer the received paths with their values as `ChoiceNotes`.
  - F7 and F8 are windowed to the screen height (`ScreenChrome.Window`), because F7 is taller than 24 rows. F5 too:
    the window centres on the *caret* (an open edit or a key capture) before the cursor band, because on F5 the band
    stays on the WORLDS row while a world field is typed in (`WorldFieldScrollTests`, 120×32 and 80×24;
    `--view settings-edit` edits the deepest field).
  - **F5's world fields and F9's character fields are declared, with scoped bindings** (`BuiltInSettings.World`
    and `.Character`; `SettingScope`, `SettingTarget`, `SettingBinding<T>.ForWorld`/`ForCharacter`;
    `WorldFieldValues`, `TextRules`; Tui `DeclaredFields`). A binding reads a `SettingTarget` (the configuration
    plus a world and a character, implicitly just the configuration), and a section's `Scope` says which it needs.
    A target that does not reach the scope reads as default, shows `per world`/`per character`, and resets nothing.
    Defaults come off a fresh `WorldDefinition`/`CharacterDefinition`, the rule above. Identity fields (name, host,
    port, character name, password) are declared not resettable. **The cell F5 is not drawn by `FromSection`**: its
    world row, security checkboxes and character row are built from the declarations through `DeclaredFields`, in
    the order `WorldFieldOrder`/`SecurityFieldOrder`/`CharacterFieldOrder` name, because ⇥ order and the field
    ordinals tests navigate by are the cell screen's, while the declaration's order is the window's grouping. A
    `TextRule` (Required, Name, Pattern, Secret, Defaulted) is the one rule both the cell field and
    `SettingsForm.SetText` apply. In the cells the lists (characters, trigger sets, adding and deleting) are the cell
    screen's; in the window they are the Worlds & Characters page's (below).
    `DeclaredWorldSettingsTests` holds the two surfaces' field lists together.
  - **The theme is F7's first field, a `ThemeField`** (`ThemeChoices`, `ThemePreview`/`ThemeCard`, Client;
    `ThemePreviews`, `SharpMUTermApp.Theme.cs`, Tui; `ThemeCardView`, Avalonia). One Client model per theme: three
    panes (ANSI, focused with a tab strip, tinted) and the armed command line, every colour resolved by
    `ThemePreviews.Preview` the way the workspace paints it and held to the floor. The cell picker draws a row per
    theme (an `Apply` button: `ScreenButtonKind.Apply`, `[⏎] Use`) and a seven-row preview of the theme under the
    cursor; the window draws the same cards natively. **Moving the cursor previews by painting the screen in that
    theme** (`OptionsScreen.Preview` → `SchemeFor`), so Esc closing with nothing committed is the revert; ⏎ commits
    through `ScreenEdits.Apply`. F7 opens with the cursor on the theme in force. **A theme change is noticed in
    `SaveConfiguration`** (`ApplyThemeIfChanged`, by colour signature) and `ApplyTheme` re-derives the chrome, the
    formatters, every overlay's `Scheme` and the panes' planes. **Output already in a pane is repainted too**
    (`RestylePaneLines`, the `theme-switched` view): a `PaneLine` keeps the `StyledLine` it was formatted from
    (`Source`) and a chrome bar the function that draws it (`Bar`), and the switch formats each again against the new
    reading plane *in place*, so no index moves — freeze point, away/missed/search bars, picture anchors (a reserved
    picture's pieces through `PictureSlots.Cuts`/`Restyle`) — and the selection is kept (`keepSelection`), since only
    colours changed. Rows nothing holds a source for (a picture's own rows, the restore replay) keep their markup.
    Measured at the 2,000-line pane cap: ~106 ms for the switch, ~743 KiB of `StyledLine`s for a window whose lines
    are not shared with the session's ring (a spawn window; a session window shares the ring's instances).
    Space on a theme row does what ⏎ does (`SettingsSession.Toggle` on an `Apply` button). A customised theme replaced by the picker is kept in `AppConfiguration.CustomThemes` (no schema
    bump), and listed. Unstyled text on a settings screen takes the scheme's ink (`ScreenChrome.Panel`/`Band`
    set `ForegroundColor`), not the window's, because the window is still the theme in force while one is previewed.
  - **F2, F3, F4 and F6 are list sections** (`SettingsCollection`/`SettingsCollection<TItem>`, `SettingsContext`,
    `SettingsItemGroup`, Client; `BuiltInSettings.Triggers`/`Aliases`/`Keypad`/`Timers` in `BuiltInLists.cs`). A
    list section has `Scope = SettingScope.Item` and a `Collection`: the noun, the item fields (ordinary descriptors
    whose bindings are `SettingBinding<T>.ForItem`, reading `SettingTarget.Item`, defaults off a fresh item), and how
    to list, make, copy, rename, add, delete, move within a set (`Move`) and move to another set (`MoveTo`, a
    `ChoiceField` with `MovesItem`). Every list operation **replaces** the set's list rather than editing it, the
    reads-cross-threads rule below. New kinds for item fields: `DecimalField` (timer interval), `HighlightField`
    (`HighlightColours`, the palette F2's picker offers), `FlagsField` (`FlagWords`), `KeyField` (a chord), and
    `TextRule` gains `RequiredPattern`, `TriggerPattern` (checked against the rule's own match kind), `Template`,
    `Lines` and `Window`. `TextField.Suggest` gives the route its windows and the script its callbacks. Decisions:
    - **A package's set is listed, read-only, and never written.** `SettingsForm.Groups` lists the player's sets,
      then each installed package's (`set · Package`), and every write to one of those items is refused
      (`ReadOnlyRefusal`); `CopyToEdit` copies the set into the player's own through the commit, F10's `c`.
    - **What a list needs from the host is a `SettingsContext`** built on the client's thread (`ListContext`): the
      route targets, the panes' recent lines (`TriggerTestLines`, so `SettingsForm.Preview` is the cell live test's
      `TriggerPreview` over the same corpus), and the host's own answer to which chords a binding can have
      (`MacroKeys.Verdict(Host.Keys, …)`, `MacroKeys.Bindable(Host.Keys)`). F4's key field is refused in the window
      for what the *window* cannot deliver; `SetKey` also refuses a chord another binding holds.
    - **The cell screens build their rows from the declarations** (`DeclaredFields.Item`, which maps each
      descriptor to the cell field it always was), in the order `RowFieldOrder`/`EditorFieldOrder` name, so the
      ordinals, ⇥ order and every frame are unchanged: F2's match kind is still field 10 on the heading row.
      `DeclaredListScreensTests.EachCellScreenDrawsExactlyTheDeclaredFields` holds the two lists together.
    - **⌥↑/⌥↓ move an item within its set on the cell screens** (`ScreenRow.Move`, `ScreenLists.Mover`,
      `SettingsSession.Reorder`), saved only when it moved, the cursor following; a `⌥↑↓ moves …` hint row sits
      under `Del removes …`. That is the one cell row this added. Order is meaning for a trigger (first stop wins).
    - The search searches item fields too (`SettingsSearch.Searchable`), F10's package fields included.
- **In the window, a declared section opens a native settings window, generated from the declarations**
  (`ClientHost.NativeSettings` → `INativeSettings`; Client `SettingsForm`; Avalonia `SettingsWindow`,
  `SettingsPresenter` on the driver; `OpenSettingsScreen`/`TryOpenNativeSettings` in `SharpMUTermApp.Settings.cs`).
  The terminal, the snapshot, the tests and the parity harness pass null, so their cells do not change. Decisions
  not to relitigate:
  - **The frame is the window's own** (`WindowDecorations.None`: title, ✕, Esc, drag the title to move), **so is the
    resize border**: `WindowChrome.WithResizeBands` lays a 5 px band along each edge that begins `BeginResizeDrag`, the
    main window's rule. The size the player leaves the centred window at is reused for the run
    (`SettingsPresenter.RememberedSize`, never saved); docked beside the output (trigger builder) is not remembered.
    Opening or closing it calls `OpenedOrClosed` → `DesktopLayer.Sync`, so toasts hide and return at once (another OS
    window paints no frame here). Under Xvfb with no window manager `BeginResizeDrag` does nothing; untried under a WM.
  - **Every way in goes through `OpenSettingsScreen`**: the F-key, ⌃P's `screen:` entries and the cell search's ⏎
    (`GoToSetting`). A section with fields goes native and any open cell screen is closed first. A section with
    none is a cell screen as before. In the window's list it carries `↗`, and choosing it calls
    `SettingsForm.OpenScreen`, which closes the window and opens the cell screen through `GoToSetting`.
  - **The window only draws; the client commits.** `SettingsForm` reads values through each field's
    `SettingBinding` and sends every write through one delegate. The app's delegate runs
    `ScreenEdits(SaveConfiguration).Apply` on its own thread (`OnUiThread`), so a native edit is saved and re-syncs
    bars, panels and automation exactly as an F7 edit does. `Changed` is raised after the change lands, and the
    window re-reads values and marks. A number is clamped to its field's bounds and a text to its length, the cell
    field's rules. Reset is `binding.Reset`, the default `r` uses.
  - **Reads cross threads, so lists are replaced and never edited.** The window reads the live configuration on
    Avalonia's thread. A declared value is a scalar or a list, so `SetMeters` builds a new list every time.
  - **The meter table reads the game data of the window focused when the form opened**, captured on the client's
    thread. `GameDataStore` is locked, but the focus is not safe to read from another thread. The `now` column is
    re-read each second (`OptionsScreenRenderer.NowText`). The received paths feed each path box's auto-complete
    and a list below it; clicking a path fills the path box last used.
  - **F5 and F9 are one native page, Worlds & Characters, and the window never opens the cell F5** (Client
    `SettingsForm.Worlds.cs`: `WorldEditing`, `WorldListEntry`, `SetAssignment`, `SettingsForm.PageOf`; `ServerInfoModel`,
    which the cell INFO screen `MsspScreenRenderer` now draws from too; Avalonia `SettingsWindow.Worlds.cs`). A tree of
    worlds with their characters (presence dot from `SettingsForm.ConnectedKeys`, a volatile snapshot refreshed in
    `RefreshRail`) and its buttons (+ World, + Character, Copy, Delete with an inline yes, ↑/↓ and ⌥↑/↓, Del), then the
    chosen world's characters (Connect / Go to, through `SettingsForm.Connect` → `char:<key>`, which closes the window
    first), its declared field cards and its server information; or the chosen character's trigger sets (tick to use,
    numbered and reordered in the order that decides a clash, a package's set read only, *Edit their rules* → F2) and its
    declared fields. **F9 is folded in** (`PageOf("logging") == "worlds"`): no nav row, its search hits count under the
    page, F9 opens the page on the character. Every change is one `Commit` with a name for the undo history, replacing
    the list it changes. The page runs exactly two commands (`SettingsForm.Run`: Browse worlds, the import); anything else
    is refused. There is no subject picker and no door: `OpenSectionScreen` only serves a section that declares no
    fields, and a declared one asked for from the window reopens the window (`TheWindowNeverOpensTheCellF5`). **The
    terminal keeps its cell F5**, which is still drawn from the same declarations. A text the rule refuses is put back
    with the reason as a tooltip. A field may carry a per-world note the cell row shows
    (`SettingsForm.WorldNotes`, by field id then world, built on the client's thread; `Note` shows it only while the
    field is at its default): `join wraps` carries `recommended · wraps at 78, pane is 60`, one string from
    `WorldFieldValues.JoinWrapsAdvice` for both hosts.
  - **Search is `SettingsSearch.Find` and nothing else**, so the two surfaces always find the same fields. While
    searching, the page shows only matched fields, and if the section on show has none it moves to the first that
    has some.
  - **Fluent is applied to this window only** (`Styles.Add(new FluentTheme())`), and `RequestedThemeVariant`
    follows the client's theme (`SettingsForm.IsDark`, read live), so a theme card clicked here flips the window's
    variant and rebuilds the page. The rest of the window stays on the Simple theme the native menu and tooltips
    were built against.
  - **A list section is a master-detail editor** (`ListEditorView`, Avalonia; `SettingsWindow.ListEditor`): the
    sets and their items on the left (an enable check box per item, `+ Add`/`Copy`/`Delete`/`↑`/`↓` over it, ⌥↑/⌥↓,
    Delete and Space on the list), the item's declared fields on the right, grouped. It fills the page below the
    title and scrolls in its two halves. A package's set is drawn read-only with *Copy to edit*. F2's pattern field
    has the live test under it, re-run on every keystroke, each matching line with the match marked. A text field
    with suggestions (F2's route) is an editable `ComboBox` listing them all, so the windows are seen without typing. The trigger
    builder opens it on the rule it made (`TryOpenNativeSettings(section, item)`); with no window it opens the cell
    F2 as before. **Each list keeps its selection for the run** (`SettingsForm.Selections`, the app's
    `_listSelections`, by section id; never saved): switching section and back, or closing and reopening the window,
    lands on the item last chosen while it still exists. An item the form was opened on wins.
  - **The window takes the keyboard when it opens and gives it back when it closes** (`SettingsWindow.FocusFirst`
    on `Opened` and when an open window is reused; `SettingsPresenter.Refocus` → `DesktopLayer.FocusArmedComposer`
    after `Owner.Activate()`), as a cell screen does.
  - **F10 is a package manager page** (`PackagePageView`, Avalonia; Client `PackageCollection`, `PackageManager`,
    `PackageReviewModel`, `PackageBrowseModel`; `SharpMUTermApp.Packages.cs`). F10 is declared as a list of
    installed packages (`SettingsSectionContribution.Packages`): one `BoolField` (`enabled`, whose binding replaces
    `DisabledPackages`, the one thing it writes) and read-only `InfoField`s (name, version, games, by, about, sets,
    scripts, media, update, characters), plus four actions (Space, `c`, Del, `b`). The cell modal
    (`PackageScreen.List`) and the page draw the same fields in the same order
    (`PackagePageTests.ThePageDrawsTheDeclaredFieldsTheCellScreenDraws`). Decisions:
    - **Every gesture goes to the client** through `IPackageHost` (`PackageHostCalls`, marshalled with `OnUiThread`):
      on/off (`SetPackageEnabled`, one `SaveConfiguration`), remove, copy sets, fetch the index, install, accept,
      cancel. The page writes nothing; `PackageManager` is what the client publishes for it to read
      (`PublishIndex`/`PublishReview`/`PublishStatus`, `Changed`).
    - **One consent path in both hosts**: `ReviewPackage` checks the SHA-256, id and version, then builds one
      `PackageReviewModel`; the cell overlay draws it with `PackageScreen.Review`, the window as a card over the page.
      Both end in `AcceptPackage(model)`, which refuses a model that is not the pending one, so a stale review
      cannot install. It leads with `WHAT CAN ACT AS YOU`.
    - **The index is fetched only from the Browse tab's button** (or `b`/⌃P ▸ *Browse packages*, which bring the tab
      forward through `BrowseRequests`), never when the page opens. The browse list is `PackageBrowseModel`, the
      focused world's packages first, as on the cells.
    - The `--demo-config` scene installs two fake packages and serves a fake index from memory (`DemoFetch`, real
      SHA-256s); screenshots `ux-wave8/packages-window-*.png` and `packages-terminal-*.png`.
  - **A settings `--view` opens the native window when the host has one** (`RenderSnapshot`: a declared screen with
    no `-edit` goes through `TryOpenNativeSettings`, as do `packages`/`package-browse`/`package-review`). The parity
    harness passes `NativeSettings = null`, so its cells are still compared.
  - **Committed edits undo per section, for the run** (Client `SettingsHistory`; `ScreenEdits.Track`/`Undo`/`Redo`;
    `SettingsForm.CommitAs`/`UndoRedo`/`HistoryNote`/`Showing`; the `settings-undo` view). `ScreenEdits` captures the
    configuration as JSON before each change and records it after the save, under the section it was made on (the cell
    overlay's F-key, the window's page); 50 a section, a new edit clears redo, a no-op is not recorded. An undo writes the
    *before* values back only at the paths that step changed, onto the configuration as it is now (an F5 edit made since
    survives an F7 undo), merged into the live objects: an unchanged list element stays its instance, a changed list is
    replaced. The snapshot carries the password (an ignored scalar), never `lastSession`/`version`/`keyTourPending`. It is
    saved through the funnel. A deletion undone leaves the closing review; redone, it rejoins it. F10's on/off switch is
    recorded under `packages` too (`SetPackageEnabled` → `PackageEdits`, saved through `SavePackageChange`, which re-syncs
    the packages; the cell F10 list takes ⌃Z/⌃Y itself, `StepPackageHistory`). Cells: ⌃Z / ⌃Y (⌃⇧Z
    where reported) only while navigating, the note in the header in place of the verbs until the next key, `⌃Z undo` a
    low-drop ladder key (F10's list header too, while a package is listed). Window: a tunnel handler leaves the chord to a
    `TextBox` only while it has typing **not yet committed** — every change landing empties the focused box's own history
    (`ForgetTyping`), so after ⏎ or with a value the page put there Ctrl+Z is the section's, and a step taken from a
    focused box refreshes that box too (`Rewritable`, `ListEditorView.Refresh(focusedToo)`). The
    footer reads `Undo Ctrl+Z · Redo …` (the mockup's) and shows the note on the left.
  - Not done: the window is not modal. Screenshots come from a real window under Xvfb, driven with XTest
    (`ux-wave4/native-settings-*.png`, `ux-wave6/settings-themes-window-*.png`, `ux-wave7/lists-*.png`).
- **In the window, ⌃P is a native palette over the window, listing the cell palette's rows** (`ClientHost.NativePalette`
  → `INativePalette`; Client `PaletteSession`; Avalonia `PaletteOverlay`, `PalettePresenter` on the driver;
  `SharpMUTermApp.NativePalette.cs`). The terminal, the snapshot, the tests and the parity harness pass null. Decisions
  not to relitigate:
  - **One funnel**: `ToggleMenu` (⌃P, the header ☰ link) and `OpenMenu` (the native header's search box and brand
    through `ActivateChromeTarget`, the pointer menu's last entry *More commands…*, the `menu*` snapshot views) ask
    `TryOpenNativePalette` first. ⌃P is a toggle in both. The composer refusal is `ToggleMenu`'s, so it holds for both.
    `PaletteIsOpen` (either palette) feeds `AnyOverlayOpen`, `OpenOverlayName`, `MenuIsOpen` and the header's caret.
  - **The session is captured on the client's thread** — catalog, recents, suggestions, `acting on`, dark or light,
    an opening query — so the window filters with `CommandPaletteModel.Build` on its own thread and locks nothing.
    The rows are therefore the cell palette's for the same query (`NativePaletteTests.TheRowsAreTheModelsForTheSameQuery`).
  - **Running goes back through the session**: `Run` closes, then the client runs `RunFromPalette` on its own thread,
    so recents are recorded exactly as from the cells. A session runs once and closes once; a session an earlier
    opening left behind is ignored when it reports closing.
  - **It is an overlay, not a window**: `PalettePresenter.Attach(root, refocus)` from `MainWindow`, and the overlay is
    added as the root panel's *last* child when it opens, so it lies over the cells, `DesktopLayer`'s panels and the
    native chrome. A scrim covers the rest; a press on it closes. Closing gives the keyboard back to `TerminalView`,
    which is the client's command line by the focus pin. Fluent is applied to the card alone (`ThemeVariantScope`),
    in the client's variant.
  - **Keys are words** (`NativeKeys.Words`, the rule every native surface follows — see below). A sequence (`⌃B |`)
    is one chip per key.
  - **Hover selects on movement only** (`PointerMoved`, not `PointerEntered`), so the row that opens under a resting
    pointer is not chosen. ↑↓ wrap as in the cells; PgUp/PgDn stop at the ends.
  - Screenshots from a real window under Xvfb, driven with XTest (`ux-wave5/native-palette-*.png`).
- **In the window, the composer is a native editor: F1 over the cells, and the docked panel over its pane**
  (`ClientHost.NativeComposer` → `INativeComposer`; Client `ComposerModel`, `ComposerMarks`, `ComposerSession`;
  Avalonia `ComposerView`, `ComposerEditor`, `ComposerOverlay`, `ComposerPresenter` on the driver;
  `SharpMUTermApp.NativeComposer.cs`). A `TextBox`: wrapping, undo and redo, selection, IME, paste and the platform's
  caret, with a monospace face by default and a proportional one from its right-click menu (for the run). Decisions
  not to relitigate:
  - **One model, both hosts.** `ComposerModel` (target, draft, escaping, MOO edit, dictionary, marks as ranges, the
    key row) is what the cell F1 (`ComposeOverlay.Render(model)`), the cell panel (`DockedComposer.Render(model)`) and
    the native views draw. `ComposeOverlay.ModelFor` is the F1 model in both hosts; `DescribeDocked` is the panel's,
    recorded as drawn (`SurfaceCatalog.Compose`, `PanelIds.Composer`). The marks are `SpellChecker.Misspellings` per
    line, the call the cell highlighter makes, so both hosts mark the same words.
  - **F1 goes through one funnel** (`OpenComposer`/`CloseComposer`): the key, ⌃P, a MOO edit arriving and the demo
    views. With an available host editor it opens there and the cell modal is never built; `ComposerOpen` (either)
    feeds every refusal the cell modal fed (`AnyOverlayOpen`, the quit facts, `MainWindowInFront`, the panes being
    covered). Closing keeps the draft through `KeepComposeDraft`, exactly as the cell window's `Closed` does, so a send
    still closes first and forgets after. `Available` is false until the main window attaches the presenter, so
    `--render-png`, the parity harness and any test without a window get the cells.
  - **Every gesture goes back through the session**, on the client's thread (`OnUiThread`): ⌃S to `SendComposed` /
    `SendDocked` (a MOO edit saves its lines), ⌥L, ⌥W (the word at the caret, `ComposerMarks.WordAt`), Esc (F1 closes
    keeping the draft; the panel releases to the command line), a click (the panel arms, `ArmComposer`). A session the
    client has ended passes nothing on. The window never builds a command.
  - **The draft is the client's; the editor keeps its own caret.** The host hands its text back as it changes; the
    client's text replaces the editor's only when `ComposerModel.Revision` moved — a send clearing it, F1 closing over
    the panel, a key the cells took. `DockedComposer.SetFromHost` writes without moving it.
  - **The docked editor lies over its cells, which stay the draft** (`CellsUnderNative`): it rides the panel channel
    (`PanelOverlay.Composer`/`ComposerSession`) and `DesktopLayer` places it like any panel. It takes the keyboard when
    the model says armed and gives it to `TerminalView` when it says not. It hands the client the chords it has no
    use for (`ComposerView.ReachesTheClient`: F-keys, ⌃P, ⌃O, ⌃↑/↓, ⌃←/→, ⌥J/K, ⌥digits) through the driver, as its
    cells would receive them; ⌃A/C/X/V/Z/Y, word movement and typing stay the editor's. While F1 is open natively the
    panels are not published, so F1 is never under a docked editor.
  - **F1 is an overlay over the cell area, under the desktop layer**, so the native header and sidebar stay (inert, as
    under a modal) and a toast is still seen over it. ⌥⏎ is the window's (it maximises); ⏎, ⌃⏎ and ⇧⏎ are newlines.
    ⌃Q in F1 goes to the client and leaves F1 open: the native quit prompt is drawn in front of it, and Stay comes back
    to the post. (A host with the native F1 but no native modals closes F1 first, keeping the draft, so the cell prompt
    is not hidden — `ToggleQuit`.)
  - **The misspelling is a real wavy line**, drawn by a layer over the editor (`ComposerView.MarkLayer`) from the
    editor's own text layout (`TextLayout.HitTestTextRange`), so it follows wrapping and scrolling. The right-click menu
    offers WeCantSpell's suggestions (`SpellChecker.Suggest`, six at most), Add to dictionary, the editor's edits and the
    face. Its colour is the settings screens' warning, which the cell editor marks in (`ComposerInk`).
  - **Parity**: `HostParityTests` builds both drivers with no attached presenter, so the cells it compares are the cell
    composer's in both. The native side is held by `SurfaceParityTests` instead — F1's model equals the cell window's
    for `compose`, `compose-literal` and `moo-edit`, the panel's equals the cells' in `panel-composer`, and ⌃S from the
    native session puts the same command on a `RecordingTelnetSession` as the cell keys do, as typed and literal, one
    line and several paragraphs. `NativeComposerRoutingTests` (Tui) and `NativeComposerTests` (Avalonia, headless)
    drive the routing and the editor.
  - **The face is the character's** (`CharacterDefinition.ComposerProportional`, false by default with no migration):
    the right-click menu's choice goes `ComposerSession.ChooseFace` → `ChooseComposerFace`, which saves through
    `PersistConfiguration` (a view preference; `SaveConfiguration` would re-periodise timers), and each composer reads
    it live (`ComposerCallbacks.Proportional`), so F1 and the docked panel of one character agree.
  - Screenshots from a real window under Xvfb, driven with XTest (`ux-wave7/composer-*.png`). `--demo-config` in the
    window opens the installed dictionary read-only. Not done: no find bar, and
    the window's ⌥W adds to the run's dictionary in the demo only (a live client writes `user-words.txt` as F1 does).
- **Help is one Client model drawn by both hosts** (`HelpModel`/`HelpSession`, `SlashCommands`, `HelpTopics`, Client;
  `HelpSurface`, Tui; `HelpView`, Avalonia; `/help [words]`, ⌃P ▸ *Help*; surface `help`). Rows: how-to pages, then
  the slash commands from **`SlashCommands.All`, the one table `--help` prints too** (`ClientUsage`), then every
  registry command with a key for this host (`KeyGlyphs.Normalize`) and the host's own chords (`HostKeys`). The search
  is `HelpModel.View` in both hosts (every word, in a row or in a page's text). ⏎ on a slash command **places** it on
  the command line (`PlaceGrab`) and sends nothing; on a key it runs the registry command; on a how-to it opens the
  page (Esc back). `--plain` says the matching rows instead. Native as an `INativeModals` session like ⌃F. Pages are
  `HelpTopic.Lines` joined into `Paragraphs` and wrapped by each host. `HelpTests.EverySlashCommand…` ties the table
  to the command line's handlers.
- **In the window, the quit prompt, ⌃F, ⌃R, ⌥M and the welcome are native modals** (`ClientHost.NativeModals` →
  `INativeModals`; Client `Modals/`: `ModalSession`, `QuitModel`/`QuitSession`, `SearchModel`/`SearchSession`,
  `HistoryModel`/`HistorySession`, `LayoutsModel`/`LayoutsSession`, `WelcomeModel`/`WelcomeSession`; Avalonia
  `ModalPresenter` on the driver, `ModalOverlay`, `QuitView`, `SearchView`, `HistoryView`, `LayoutsView`, `WelcomeView`,
  `ModalParts`; `SharpMUTermApp.NativeModals.cs`). Decisions not to relitigate:
  - **One host member for five modals**, not five. What they share is the hard part — stacking (the quit prompt in
    front of everything), giving the keyboard back, the theme — and one presenter decides it once. A session per modal
    carries its model and the gestures; `Available` is false until the main window attaches it, so `--render-png`, the
    parity harness and every test without a window get the cells.
  - **The model is the cell modal's.** `QuitPrompt.Render(QuitModel)`, `SearchPrompt.Render(SearchModel)`,
    `HistorySearchPrompt.Render(HistoryModel, …)`, `LayoutsListLines(LayoutsModel)` and `WelcomeSurface.Render(WelcomeModel)`
    draw the same records the views draw. ⌃F's hits come from one function (`SearchModelFor`, which the cell surface
    asks too); ⌃R's rows are `HistoryModel.View` (= `HistorySearch.Match`) in both.
  - **Every gesture ends in the cell key's method**: Y → `Quit`; ⏎ on a hit → `GoToSearchHit(model, index)`; ⏎ in ⌃R →
    `InsertHistoryEntry`; every ⌥M key and button → `RunLayoutsVerb`, which returns the `LayoutActionResult` both lists
    show as their status; the welcome's choices → `RunWelcomeAction`, and its form → `WelcomeSurface.Submit(form)` →
    `ConnectFromWelcome` → `ConnectCommand`. The views read keys through the pure prompts' `Interpret`, so a key means
    the same in both hosts; ⌥M's ↑↓ stop at the ends as the cell list does.
  - **The quit prompt is never refused and always ends in front.** `ModalPresenter` adds it last, moves it back to the
    end when anything is added to the root after it (⌃P, F1, a toast), activates the main window over the settings
    window, and opens any other modal under it. ⌃Q from inside another modal is forwarded to the client, which opens
    the prompt over it; Stay returns to what was open. The client funnels are `ToggleQuit`, `ToggleSearch`,
    `ToggleHistorySearch`, `ShowLayouts`, `ShowWelcome`; each closes its own native modal on its chord.
  - **Fluent scoped to the card** (the palette's rule), in the client's dark or light variant (`ModalColours.Dark`/
    `Light`, the palette's colours and accent). A press on the scrim is Esc (the quit prompt: Stay). Focus goes back to
    what had it when the modal opened if it is still on screen, else to the cells, whose pin puts it on the command line.
  - **Parity**: `HostParityTests` has no presenter attached, so it compares the cell modals. `SurfaceParityTests`
    holds the native side: the session's model equals the cell modal's for `quit`, `search`, `search-regex`,
    `search-all`, `history-search` (and the filtered rows), `layouts`, `welcome` and `welcome-connect`; and quit Y/N,
    search ⏎ / ⌥A / ⌥E, history ⏎, layouts apply / save as new / rename / delete, and the welcome's connect and
    layout+settings end in the same `Outcome` as the cell keys. `NativeModalRoutingTests` (Tui) and `NativeModalTests`
    (Avalonia, headless) drive the routing, the stacking and the views. The `search*` and `history-search` snapshot
    views open the native surface when there is one (that is how the window's screenshots are taken):
    `history-search-filter` opens ⌃R with its query typed (`HistorySession.InitialQuery`), and `search-landed` lands
    through the native search's own close and `GoToSearchHit`, so the cells it leaves match the terminal's.
  - Screenshots from a real window under Xvfb, driven with XTest (`ux-wave8/modals-*.png`).
  - **⌃B's panel, Client messages and Game data are native modals too** (`PrefixPanelSession` over `HeaderPrefix`,
    `MessageLogModel`, `GameDataModel`, Client; `PrefixView`, `MessageLogView`, `GameDataView`; `SharpMUTermApp.NativeForms.cs`).
    The window opens ⌃B's panel in `ArmPrefix` at once (`TryOpenNativePrefixPanel`); the cells keep the 400 ms which-key wait.
    Every key or click ends in `ConsumePrefixKey`; More/Less in `StepMessageLevel`. **No window key, command or button may
    open a cell form while the host has a native one**: `WindowOpensNoCellFormTests` runs every ⌃P command (fresh and in four
    demo scenes) and every app chord and F-key against a fake native host and fails on `CellSurfaceOpen`.
- **The window has one design language: `NativeTokens`** (Avalonia). Planes (card, raised, selected, scrim), edge
  and rule, inks (text, dim, header, accent, warn, notice, accent and key inks), radii `RadiusS/M/L` 4/8/12 and
  the type ramp `Small/Body/Title/Heading` 11/13/14/18 (`Miniature` 9 only for a theme card's preview). Derived
  from the client's `Theme` the `ScreenTheme` way: a canonical Dark (the mockup's: `#171b24` card) and Light (white) set, the
  theme background's hue shift added, every ink held to `TextFloor` 4.5:1 on each plane it is drawn on; the
  accent is the client's teal, never Fluent's blue. `Apply` sets the Fluent keys on a scope and `ApplySimple`
  the Simple theme's (menus). The settings window, list editor, package page, theme cards, menus, palette and
  modals all read it; sessions carry the theme (`ModalSession.Theme`, `PaletteSession.Theme`,
  `SettingsForm.Theme`). `NativeTokenTests.NoViewWritesALiteralFontSizeOrColour` fails on a literal
  `FontSize =` number or `Color.Parse("#` anywhere in the window's assembly outside `NativeTokens.cs`; widen its
  allow-list only with a reason. A quiet line is the `Dim` ink, never an opacity (an opacity is not floor-checked).
  - **The floating surfaces are the mockup's cards** (wave 19, `ux-mockups/Main.dc.html`). Dark's canon is the mockup's
    palette: card `#171b24`, raised `#1d2333`, `Well` `#10131a` (the ground an input sits in), `Edge` `#2c3447`, `Focus`
    `#3a4f73`, selected `#1f3a3a`, ink `#d7deec`/`#9aa4b8`, `#0f1620` on the accent. Every ⌃P and modal search box is sunk
    (`ModalParts.Sunk`: the well, a rule turning to `Focus`, a magnifier); a key is a cap in the cells' mono
    (`ModalParts.Chip`, `NativeTokens.KeyFace`); a selected row is the selected plane plus a `MarkWidth` accent bar on its
    left (`ModalParts.Mark`); a modal's key line is a band on the card's foot in the well (`ModalParts.Footer`). Toasts are
    rounded on `ShadowSmall` with the severity as an inset bar, still on the client's `NoticePalette` plane; menus take
    the palette's row height, keys in the mono and the dim ink, and the popup's own window shows the card's plane in the
    rounded corners where it cannot be transparent.
  - **The settings window is the palette's modal**: undecorated with its own title bar (title, ✕, Esc, drag to
    move), the tokens' card and edge, and a scrim over the main window (`SettingsPresenter.Scrim`; a press on it
    closes). Opened from the trigger builder (`SettingsForm.BesideOutput`) it is docked to the main window's right
    half with no scrim, so the line the rule came from stays in view. Still a separate OS window, not an overlay.
  - **It is laid out as the Desktop-Settings mockup, on page tokens** (`NativeTokens.Page` → `PageTokens`, in
    `NativeTokens.Page.cs`: ground, nav, card, rule, field, focus edge, button, popup, inks, link, search mark; the Dark
    set is the mockup's hexes, Light mirrors it, other themes get the card's shift, every ink held to `TextFloor` on
    every page plane; `PageTokens.Apply` lays them over `Apply` for Fluent). A 56 px header (title, search box with
    glass and `N settings`, the scoped section's subject as *Applies to*, ✕), a 232 px nav (accent row for the section
    in front, counts while searching, a note at its foot), a 36 px footer, and the page: a 20 px title, a line saying
    what it shows (*Showing settings that match “x”. Show all N*, which clears the search; F5/F9's door is a link
    there), then **one card per declared group** with its fields as rows (label in the label weight with search words
    marked, `● Changed`, help under it; *Reset to default* link and the control on the right). A group whose name is its
    only field's label draws no heading, nor does a one-field card while searching (the mockup's result cards; the meter
    table's label then heads the card at `CardTitle`). List and package pages put both halves in cards. Still generated
    from the declarations; nothing is placed by hand. Fonts are inherited (the window sets no UI family).
    **Wave 28 measured it against the mockup at 1440×900** (`ux-wave28/settings-audit/`): the nav is 232 px *inside* its
    padding (252 with the window's edge, so the page title sits at x 293 as the mockup's), the search box is 480 px plus
    padding 16 px after the title with the mockup's 24-unit glass at 14 px, small text (count, column headings, row help,
    `Changed`, reset link, nav note, footer) is `PageSmall` 12, the meter grid is inset 4 px with rows 12 px apart (label
    box 32, path boxes 34, padding 8), the received-paths panel is 360 px under the value column with `x = v` and the
    focused path box's alternatives marked, and a live value wears its meter's colour (low: `WorkspacePalette.Low`) held on
    the card (`PageTokens.OnCard`). A list or package page is sized from the measured title, so the page never scrolls
    beside the editor. Left as they are: section titles (the declared names the cells and ⌃P share), the drag handle
    (meters have no reorder), the Colour column (the mockup predates meter colours), `412/500` unspaced (the cells' text),
    *Open config.json* (no client action), the mark's rounded padding (a `Run` has none).
- **The window lays out on one spacing scale and on device pixels** (`NativeTokens.Spacing.cs`; wave 21B). Insets are
  `Space2…Space32` (a 4 px grid plus the mockups' 6/10/14 control half-steps; nothing odd, an odd logical pixel is half a
  device pixel at 150%), `PanelInset` (16: the header's brand, the sidebar's title, world names and foot button, every
  panel's heading, rows and footer, the quick bar's first button), `ModalInset`, `PageInset`; heights `ControlHeight` 32,
  `ControlHeightSmall` 28, `FieldHeight` 38 (the command line's field and the welcome's inputs and Connect). Decisions:
  - **Chrome sizes are multiples of 4** (`NativeLayout`: header 44, sidebar 232 + 8, footer 28, the field's strip 40 +
    rows), because 4 logical pixels are whole device pixels at 100/125/150/200%: the cells start on a device pixel at
    every Windows scale, so a view placed from `CellOrigin` meets them with no blended row. The old 42 px header put
    every rule below it on a half pixel at 125%.
  - **A drawn hairline is one device pixel, filled**: `NativeTokens.HorizontalRule`/`VerticalRule`/`StrokeRect`/
    `HairlinePen` read the visual's `RenderScaling`; the header's rule, the tab strips, the scroll band, panel headings
    (`PanelText.Heading(rule:)`), the search box, key caps and the quick bar's plates use them. `Border` hairlines are
    already rounded by layout rounding (on by default) and need nothing.
  - **Every panel heading is 44 px** (`PanelText.PanelHeadingHeight`, the docked composer's `Border` too), whatever the
    cell height, so the side column's rules line up. Only the character in front wears the sidebar's selected plate;
    its window in front is the accent mark. The field sits `NativeLayout.FieldSide` (20) in from the grid as far as the
    prompt's padding columns allow (`FieldRect`, edges rounded to device pixels).
  - `NativeTokenTests.NoViewWritesALiteralMarginPaddingOrSpacing` fails on a number in a `new Thickness(…)` or a
    `Spacing =` outside the tokens (allow-list: the tokens, `TerminalView`, the footer, the toasts, with reasons);
    `TheSpacingScaleAndTheChromeSizesAreWholeDevicePixels…` pins the multiples of 4. Not done: the quick bar is still one
    cell row (the mockup's is a 56 px strip of 34 px buttons), and panel internals' font sizes are not on the scale.

- **Wave 23 B (Light window, settings window).** The native header's plane is `WorkspacePalette.NativeHeaderPlane`: the
  panels' plane ×1.1 on a dark theme (wave 28; it was the status band), the backdrop on a light one (Light's status band is a lavender that sat beside the neutral
  rail and footer as a third grey); `HeaderMuted(theme, plane)` holds the quiet ink on it. Native only — the cell header
  keeps its band. `LightCanon`'s `Edge`/`Rule` are `#c4c8d2`/`#dcdfe6`, the dark set's ~1.4:1 step mirrored, so a field on
  Light's side column has an edge. The welcome's search and form fields are `ModalParts.Sunk` (Fluent's default text
  background is `Raised`, the cards' own plane). Settings: a section with no match shows no count (not a greyed `0`);
  page monospace is `NativeTokens.Code` (12); the received-paths panel scrolls past `MeterPathsMaxHeight`; list-editor
  combos stretch like the text boxes; a disabled button keeps the button plane with a `Rule` edge.
- **Wave 28 roleplay audit (window only; terminal frames unchanged).** The window measured against `Main.png` at 1440×900
  (the `roleplay-scrolled` view: Roleplay, a drafted post, scrolled back with more arriving). The window's UI text is the
  mockups' 13 px: `NativeChromeView.FontSize` and `PanelText.Size` are `Body` (they were 14), the brand `Title`, panel
  labels, buttons, the footer and the scrolled-back band `NativeTokens.Caption` (12); the vitals gauges, quick bar and
  collapsed bars keep 14 (`Title`), measured last wave. The sidebar is 244 + 8 (the mockups' 252), its rows span the gutter
  with 10 px insets, 30 px rows, and a hairline in its last pixel is its edge. On a dark theme the sidebar is the panels'
  plane (`WorkspacePalette.NativeRailPlane` = `Surface`) and the header, footer and command-line strip are that ×1.1
  (`NativeHeaderPlane`; `NativeFooter.Plane`, inks re-held to `TextFloor` there); the strip's top edge is the panes' rule.
  The header's search box is 320 px with its chord as plain text after the label, the pill 26 px, the Layouts button bare
  at rest. Tabs start 12 px in, at 13 px. The composer's game text is the cells' size (`TerminalView.CellTextSize`, not a
  share of the row) at the row's pitch. A row's last background run reaches the canvas's right edge (`CellRenderer`), so a
  window that is not a whole number of cells wide shows no strip of the theme background. Left as decided or not ours: the
  side column's share (a layout property both hosts read), the focused pane's lifted plane and the history plane (the focus
  cue), 20 px rows and two-column gutters (cells), the accent bar on the focused tab, `main`, `world`, `Ctrl+Enter`,
  *Command palette*, the pane's leftover pixels under the command line.
- **Wave 29 combat and first-run audit (window only; terminal frames unchanged).** Measured against `Desktop-Combat` and
  `Desktop-FirstRun` at 1440×900 (`ux-wave29/combat-firstrun-audit/`; the combat mockup rendered without its open menu).
  **Under `HostChrome.Strips` a strip panel is not recessed** (`SurfaceToneIn`): the vitals card, quick bar and collapsed
  bar are the panels' plane like the map, and a strip draws a hairline on each edge another pane meets
  (`PanelOverlay.RuleAbove`/`RuleBelow`, from the whole pane rectangles in `PublishPanels`; `VitalsGauges`/`QuickBarButtons`
  `.Seams`). The terminal keeps the recessed step, having no hairline. The vitals card's names are `Caption` and its numbers
  the mono face at that size; the quick bar's labels and the collapsed bar's title are `Body` (wave 28's "keep 14" was not
  a measurement). The welcome's layout cards centre their words, and its check boxes are 24 px rows (Fluent fixes 32).
  Left as they are: the combat mockup has no sidebar or tab strip (the window keeps both, as `Main.png` draws them), panel
  headings (the two mockups disagree: one 44 px heading with its context beside the title is decided), the look buttons,
  room names and legend, movement in gold and low in `WorkspacePalette.Low`, the map's shades as mixes of the pane's plane
  and ink, the collapsed bar running over the field's strip (`BelowGrid`), output starting at the top (cells), the footer's
  bright name (the row's model), and the welcome's chips, *Package* tag, `world` noun, third *suggested* state and Fluent's
  20 px check box.
- **Wave 30 map shades and Chat bar (window only; terminal frames unchanged).** `ux-wave30/window-map-and-bars/`. The native
  map's shades lean toward the tokens' focus edge (`MapCanvas.Lean`, `DesktopLayer.MapLean`: `NativeTokens.For(theme).Focus`,
  `NativeTokens.LeanFor(plane)` in a floating window): a room's fill steps the pane's plane toward the edge itself
  (`RoomShade × FillLean`), a rule toward the pane's ink leaned `LeanShare` (0.7) to it (`LeanedRuleShade`), so Dark lands on
  `Desktop-Combat`'s `#1d2333`/`#3a4257` and Light/Solarized/tints stay steps of their own plane; with no lean the old neutral
  steps. This replaces wave 29's "shades as mixes of plane and ink". The collapsed bar draws only its bottom
  `CollapsedBarView.BarHeight` (38, the mockup's) as the bar — rule, words, hover, hand cursor, tooltip and the click — and
  the rest of what it covers is the column's plane; `BelowGrid` now also takes the view's leftover pixels under the grid
  (under a row), so a panel at the foot of a beside-the-field column meets the footer. Cells and NAWS do not move. Panel
  headings were checked against `Main.png` and already match (context beside the title), so nothing changed there.
- **Wave 31 fine pixels (window only; terminal frames unchanged).** `ux-wave31/window-fine-pixels/`, against `Desktop-Combat`
  and `Main.png` at 1440×900. **The window's text is lightly hinted** (`NativeTokens.ApplyTextRendering`, set on `MainWindow`,
  `SettingsWindow`, `FloatingPanelWindow` and, through a class handler in `App`, every `PopupRoot`): Avalonia's default hinting
  drew Inter's capitals 11 rows tall at 13 px (the mockup's are 9–10) and 1.5 px above a line box's middle, so every native
  line read a size heavier and every panel heading's words sat high. The metrics are balanced (Inter's capitals centre in its
  line box), so no offset is added anywhere. The cells draw their own glyphs and do not change. **Map exits are
  `NativeTokens.MapExit` (2) wide** from `NamesFromStep` up, thinner zoomed out, never under a device pixel (`ExitWidth`,
  `NativeTokens.LineWidth`), and a level or upright exit is moved ≤ half a device pixel onto the pixel grid (`AlignExit`,
  `NativeTokens.LineCentre`), so it is two crisp pixels as the mockup's; `PenAllowance` is 1.5 for that move. The docked
  composer's mode chip is the mockup's outline (`OutlinedChip`: 11 px, `RadiusControl`, the panel's rule) and its Command box
  has 8 px padding (34 px tall). Left as they are: the header is 44 px with its rule, the mockup's 45 (chrome on the 4 px
  grid); the quick bar's three-row strip (60 px, the mockup's 55) and the scrolled-back band's two rows (40, the mockup's 37)
  are cells; the pane's leftover pixels under the field (wave 28); the divider row between the composer and who-here
  (`HostChrome.Strips` keeps it); the Here heading is every panel's 44 px (the mockup's is 41 without a chip).
- **Every native surface spells a key in words** (`NativeKeys.Words`, Avalonia: `KeyGlyphs.Words` plus the named keys
  `⏎` Enter, `⇥`/`↹` Tab, `⇤` Shift+Tab, `⌫` Backspace, `⌦` Delete, `⎋` Esc, `⇞`/`⇟` PgUp/PgDn; arrows stay arrows):
  `Ctrl+P`, `Alt+M`, `Ctrl+B b`, never `⌃P`/`⌥M`/`⏎`. The client writes keys in glyphs because the cells draw them
  well; whatever it hands a native view — menu keys, a toast's chip and text, palette details and chips, the
  composer's key row, modal footers and sentences, settings help, tooltips — goes through `Words` on the way to the
  screen. `NativeKeySpellingTests` reads every native surface at run time and scans the Avalonia sources for a glyph
  literal outside `NativeKeys`. **The cells keep their glyphs**, the window's cell status row included: parity
  compares cells, so that row says `⌥9` beside a toast saying `Alt+9`.
- **Every focusable native control is named, ringed and reached by Tab** (`NativeTokens.Focus.cs`: `FocusRing`,
  `FocusRingStyle`, `NamedParts`; `NativeFocusAuditTests`). Decisions not to relitigate:
  - **One ring, from the tokens**: `ApplyFocusRing(scope)` (called wherever `Apply` is: palette, modals, settings window,
    composer, map inspector) gives every control in the scope `FocusAdorner` = `FocusRing`: `Focus` held to
    `FocusRingFloor` 3:1 (WCAG non-text) on every plane (`FocusRingInk`), 2 px, with a card hairline inside so it reads on
    the accent too, rounded as the control. Avalonia shows it only for keyboard focus. **It is drawn inside the control's
    edge**: the adorner layer clips an adorner to what is visible of its control, so a ring outside was never seen.
  - **Overlays cycle** (`KeyboardNavigationMode.Cycle` on `ModalOverlay`, `PaletteOverlay`, `ComposerOverlay`): Tab
    never leaves for the cells behind. A list or tab strip is entered once and walked with arrows.
  - **A part takes its control's name** (`NamedParts`, a `TemplateApplied` class handler: a number box's text field and
    spinner, `Increase …`/`Decrease …`, an editable combo's text): the keyboard lands on the part. List rows are named
    from the model (section title, item title, package name).
  - **Enter and Space on a focused button are the button's** (`ModalParts.FocusedButtonTakes`, first in every modal's
    tunnel key handler); a surface's own Enter (go, run, connect) applies everywhere else. Browse worlds' sort button is
    no Tab stop, because Tab is its key. The quit prompt's ←→/Tab move the focus with the ring.
  - **A modal re-takes the keyboard once laid out** (`ModalPresenter`, posted at `Loaded`): the welcome's first field
    refused the focus before layout, so its keys went to the command line underneath.
  - The views that never take the keyboard (header, sidebar, tab strips, toasts, panels) are still named for a screen
    reader (`Tabs: Corvid (in front), Chat`). `NativeFocusAuditTests` opens ⌃P, F1, the docked composer, ⌃F, ⌃R, ⌥M,
    help, welcome, browse, the dictionary offer, quit and F7/F2/F5/F10 in Dark and Light and fails on a focusable control
    with no name (a type name counts as none) or no ring, a Tab stop real Tab presses never reach, Tab leaving the
    surface, or no ring drawn. Not tried with a real screen reader.
- **Settings screens have no `IPasteTarget` and cannot easily have one.** They are markup rebuilt
  wholesale every key, with the edited field a buffer in `SettingsSession`. `SettingsOverlay`
  listens at `IConsoleDriver.Paste` instead. That can't double-fire *only* because no control on
  those windows accepts paste — add a focusable `IPasteTarget` there and both paths will.
- **The framework's own `ExitKey` defaults to Ctrl+Q** and calls `RequestExit` with nothing in
  between. Ours won only because application shortcuts are tried first. It is set to `null`.
- **The framework claims `Alt+1`–`Alt+9` too** — `InputCoordinator.HandleAltInput` selects among
  top-level windows by index. It is the third framework default found outranking us, and the one with
  the least warning: it is reached from `ProcessInput`'s fall-through for *any* unhandled Alt chord and,
  unlike the move and resize handlers on the two lines above it, is **not** gated on
  `IsMovable`/`IsResizable` — so `Movable(false)`, which switched off the ⌃X-swallowing move handler,
  did nothing here. `⌥1`–`⌥9` are ours (`JumpToWindow`, go to the numbered **window**) and are claimed as
  **application shortcuts**, which `InputCoordinator` tries before it offers a key to any window at all;
  `PreviewKeyPressed` would also have won (`WindowEventDispatcher.ProcessInput` raises it first and
  returns immediately when handled), one step later. **All nine are claimed, in range or not**: an
  out-of-range ⌥7 reports and stops rather than falling through to a window selector that would do
  something else. `⌥0` is deliberately left free — the framework ignores it too, so it stays bindable.
  Since 2.11 the framework's selector is also switched off (`AltDigitSelectsWindow: false`), so the
  ordering is no longer the only thing between ⌥N and it.
- **Ctrl+digit is not a chord this terminal has, and that is why the numbered jump is Alt.** Read off a
  pty with `kitten @ send-key` at a raw-mode reader, the same way `Alt+Shift+arrow` was established:
  every `Alt+digit` is `ESC` + the digit (one Alt chord out of `ProcessEscape`), while Ctrl+digit is
  `1`→`0x31`, `2`→NUL, `3`→**`0x1B` (Escape)**, `4`–`7`→`0x1C`–`0x1F`, `8`→**`0x7F` (Backspace)**,
  `9`→`0x39`, `0`→`0x30`. So three of them are keys the client cannot afford to bind over and three are
  indistinguishable from typing — binding any breaks the plain key, exactly as with Ctrl+H/I/J/M.
  Recorded per digit in `MacroKeys.DigitBytes`, which is what F4 prints.
- **Where a chord could be Ctrl or Alt, it is Alt — and "safer" is measured, not preferred.** Alt+key is
  `ESC` + the key and arrives intact; Ctrl+key collapses onto a byte the terminal may already spend
  (`⌃H` Backspace, `⌃I` Tab, `⌃M`/`⌃J` Enter, **`⌃Tab` a bare Tab**), and Ctrl+digit has no usable
  encoding at all. Every chord in `MacroKeys.AppShortcuts` has been driven at a raw-mode reader with
  `kitten @ send-key`; the bytes are in `DigitBytes`/`ControlBytes` and F4 reads them.
  - **The connection pair is `⌥D` / `⌥R`.** Disconnect was `⌃D` on one justification ("the terminal's
    hang-up chord") and reconnect `⌥R` on a different one ("one modifier over from `⌃R`") — each fine
    alone, and together making a reader learn two modifiers for one concept. `⌃D` is **released**, not
    kept as an alias: a second key for one action is either a secret or a duplicate row on every surface
    that lists chords, and letting it go hands a clean Ctrl chord back for macros. Nothing takes it —
    `HandleMoveInput` is gated on `IsMovable` (false here) and acts only on the arrows and `X`.
  - **`⌃Tab` is gone and was never real.** It was claimed as a second spelling of "next window"; a
    terminal writes `0x09` for it, which *is* Tab, so the parser reports `ConsoleKey.Tab` with no
    Control bit and the claim could never have matched — while `Claimed` is consulted first, so F4 told
    users a chord was taken that cannot arrive. `⌃N` is the chord; the byte is in `ControlBytes`.
  - **Deliberately left on Ctrl**, because the convention is worth more than the pattern: `⌃R`
    (readline's reverse history search), `⌃P` (command surface), `⌃Q` (quit — and safe here because
    `TerminalRawMode` clears `IXON`, so it is not XON), `⌃B` (tmux's prefix), `⌃O` (pane cycle),
    `⌃N`/`⌃W`/`⌃F` (find), and the command line's `⌃A` (select all)/`⌃E`/`⌃K`/`⌃U`. A sweep that moved everything
    would be as wrong as one that moved nothing.
  - **Freeze is `⌥F`, and `⌃F` is find** — the search surface, above. Freeze was on `⌃F` and left it for
    exactly the reason the keys above stay where they are: `⌃F` means *find* to everyone who has used a
    computer, and that convention outweighs freeze's claim on the chord. Freeze kept its letter and changed its modifier —
    the smallest move that frees it; `⌥F` is `ESC f`, measured. Nothing is left behind on `⌃F` as an
    alias (the `⌃D` rule). The label a **frozen** reader is looking at (`FreezeBarRenderer`) moves with
    the chord: a bar naming a key that no longer thaws the pane would be the worst possible place to
    leave a stale chord.
  - **History recall has its own chord: `⌥↑`/`⌥↓`.** The bare arrows still recall where the caret has
    nowhere further to go, and that is unchanged — but it is a rule that stops being usable the moment
    the bar grows to a second row, which was the report. `⌃↑`/`⌃↓`, the alternative offered, was never
    available: the terminal writes `ESC [ 1;5 A` and this client already spends it on pane selection
    and on the ladder onto the second command line. `ESC [ 1;3 A` is Alt, is free, and is what
    `TryRecallKey` now matches on — **exactly**, so `⌥⇧↑` (the pane resize) still reaches its own
    handler. A macro bound to `Alt+Up` wins over recall, because `DispatchMacro` runs first: the same
    relationship `Ctrl+←/→` has with pane selection.
  - **`⌃N` walks the focused pane's tab strip, and it stays `⌃N` because the familiar spellings do not
    exist here.** Asked for "an easy key-combination to tab through the tabs of the active pane", the
    obvious candidates were measured at a raw reader with `kitten @ send-key` before anything was built:
    `⌃Tab` is `09`, byte-identical to a bare Tab (already in `MacroKeys.ControlBytes`); `⌃⇧Tab` is
    `CSI Z`, byte-identical to plain `⇧Tab`; and **`⌥Tab` is `ESC` + `09`**, which is `ESC` + a *control*
    byte and so arrives as **two** key events rather than an Alt chord (`AnsiInputParser.ProcessEscape`).
    A `TryAltEnter`-style reassembly could pair them, but Tab is already spent as
    `TerminalFocusWatcher`'s disguised focus-in — and `send-key` writes into the pty, so it says nothing
    about the *compositor*, which takes `⌥Tab` unconditionally on Windows, GNOME and KDE. `⌃PgUp`/`⌃PgDn`
    is the one familiar pair that does arrive (`CSI 5;5~` / `CSI 6;5~`, decoded by `DispatchTilde`, and
    free because `TryScrollKey` matches PageUp/PageDown only at `ctrl: false`) — kept in reserve rather
    than spent, since the reported problem was that `⌃N` could not be *found*, not that it was wrong.
  - **So the fix was discoverability, and the chord had to earn it by answering.** `⌃N` was named on F4
    and nowhere else. It is now a ⌃P entry (`layout:next-tab`, listed unconditionally like the
    directional pane entries, because this surface is where a reader learns a pane holds tabs at all) and
    a status-row segment (`⌃N tab`, shown exactly while the focused pane has a second tab, the same
    contextual rule its neighbours follow). Listing a key obliges it to answer: `NextWindow` **returned
    in silence** on a single-tab pane, which is indistinguishable from a dead key, and now refuses out
    loud beside `PrefixPanel.NoCycleRefusal`'s wording. Every surface says **tab**, not "window" — F4 and
    `--help` said window while everything else said tab, and `⌥N` already owns the window noun.
  - **`FocusHints` separates reading order from drop order.** Three independent conditions is eight
    cases, so the ladder is generated; but the row reads `pane · size · line` while *size* is the first
    thing surrendered, so a generator that dropped from the end of the reading order would silently
    reorder a row nobody asked to reorder. The tab segment is given up second, and that judgement is
    written down: a pane's tabs are drawn as a strip you can see, so the hint names a shortcut to
    something already visible, while nothing on screen says how to reach another pane or the second bar.
  - **Known and not fixed here**: `⌃N` and `⌃O` have no reverse (the character cycle does — `⌥J`/`⌥K`),
    and `⌃W` and `⌃B x` are two chords for one action. Both are shape complaints rather than defects,
    and both are behaviour changes rather than modifier moves.
- **There are two numberings and one cycle, over three different sets, spelt differently everywhere.**
  **Windows** are `⌥N` in `Workspace.WindowsFor(active)` order; **panes** are `pane N` in `Layout.Panes`
  order; **characters** have no number at all and are reached by the `⌥J`/`⌥K` cycle. Both numberings are
  *creation* order, both take the number from the **index** rather than the sequence, and neither is ever
  written in the other's vocabulary. That separation is the whole safety property: the digits are the
  same ten characters, so if a surface could print a bare number that might be either, a user reading it
  cannot know which key to press.
  - **⌥1–⌥9 go to a window of the *active character*, numbered from 1 within that character**
    (`JumpToWindow`). Windows rather than panes because a capture sharing a pane with its character's own
    window had no number of its own and was reachable only while it happened to be that pane's active tab
    — "switch not just characters, but captures, etc." **Scoped rather than global**, because global
    failed on a real client the first day: three characters sharing pane 1 as tabs, and the sidebar
    giving all three of them `⌥1`. Nine digits also do not stretch over everybody's windows.
    An **unowned** window (the web view) is in *every* character's list, so it wears a different digit
    under each — which is exactly the set `BuildRailWindows` draws, so the sidebar and the chord are one
    list read twice. `WorkspaceWindow.Sequence` is a per-workspace counter assigned at creation,
    persisted in `WorkspaceWindowState`, never reused; a window restored without one is seeded from the
    saved order.
  - **⌥J / ⌥K cycle characters**, forward and back. Letters and not a third digit row because there is
    no third digit-bearing modifier this terminal delivers: kitty writes `⌥⇧1` as `CSI 49;4u` and `⌃⇧N`
    as `CSI 110;6u`, kitty-keyboard-protocol sequences the parser does not decode and silently drops
    (measured, not assumed). It walks **only the characters already open**, because
    `SwitchToCharacter` *creates* a session and a window for one that is not, and a cycle key that did
    that per press would dial through a configuration by accident.
    **`Workspace.Windows` is a dictionary's values and is not the numbering** — its order is unspecified
    after a removal, so opening a window into a closed one's slot renumbers everything after it
    (`WindowNumberingTests.AWindowOpenedIntoAClosedOnesSlotStillTakesTheLastNumber` is the pin, and it
    took a four-window fixture to expose: with fewer, both orders agree).
    Only **placed** windows are numbered — one no pane holds is drawn `closed` and a digit for it would
    name nowhere to go — and never a layout panel (`WindowKind.Panel`), which is furniture and has no rail row.
  - **⌃1–⌃9 and ⌃0 go to the first ten open characters' main windows, and only in a host that reports Ctrl+digit whole**
  (`SharpMUTermApp.CharacterJumps.cs`, `MacroKeys.CharacterJumpNumber`, `CommandIds.CharacterJumpDigits`;
  `HostKeys.ReportsChordsWhole`, so the window). Asked for by players. Same order as the cycle
  (`CommandCatalog.CharacterCycle`, open characters only, so a digit never dials). **Not in `MacroKeys.AppShortcuts`**:
  that list is every host's, and a terminal writes these as a bare digit or another key's byte (`DigitBytes`), so
  `Verdict` reports them taken only where they arrive; registered by `RegisterCharacterJumps`. Where they exist the
  sidebar's character rows, the character menu and ⌃P's *Switch to* entries carry `⌃N` instead of ⌥J/⌥K
  (`CommandContext.CharacterJumps`). **⌃0 is the tenth character, so the window's zoom reset is ⌃Numpad 0**, the
  right-click menu and ⌃P (`WindowHost.Zoom`). The terminal has no digit chord for characters: ⌥J/⌥K and ⌃P.
- **⌃B 1–⌃B 9 go to a pane.** It was ⌥N until windows took that; it is on the prefix because that is
    where the rest of the pane keymap lives, and it is kept rather than dropped because the pane
    numbering does not go away with the chord — move mode badges each pane with it, the move and drag
    prompts say `pane 2`, the ⌃P entry says `Go to pane 2`, and ⌃O counts in it. It also refuses on a
    single-pane workspace *including ⌃B 1*, because the which-key panel dims that row.
  - **`Layout.Panes` is creation order; `LayoutNode.Panes()` is tree order, and they are different
    things.** Tree order (left-to-right, then top-to-bottom) is geometry and is what `LayoutSolver`,
    `PaneResize` and the renderer walk. It used to be the numbering too, and a number that is a function
    of *where a pane is* moves when a pane is inserted before it: dropping a window on the left edge of
    pane 2 made that pane into pane 3, so the digit that meant it stopped meaning it while the user was
    doing something else. `PaneNode.Sequence` is the same mechanism as the window one, seeded from tree
    order for a config written before the field.
  - **The number is the *index*, never the `Sequence` itself,** in both numberings. Sequences have holes
    after a close; the numbering may not, or a digit is a silent no-op with the things still on the
    screen. `PaneNumberingTests`, `WindowNumberingTests`,
    `WindowJumpTests.ClosingAWindowCompactsTheNumberingOnTheChordAndInTheSidebar`.
  - **⌃O cycles panes in the pane order.** It read tree order once, which agreed with the numbering back
    when the numbering *was* tree order. Its partner is ⌃B N, not ⌥N — the window movers (⌥N, ⌃N) are a
    separate ladder — and three presses of ⌃O from pane 1 must land where ⌃B 4 does.
- **The rail is the only place you read either chord, and every row carries the one that reaches it.**
  Window rows carry their own `⌥N`; the two character rows either side of you in the cycle carry `⌥J`
  and `⌥K`, and every other character row carries nothing, because nothing else is one keystroke away.
  A character row used to carry the chord of its own *window* — which, once the numbering was scoped,
  printed `⌥1` against every character on the screen. **The sidebar prints `⌥…` and never `pane N`**: it
  is about windows and characters, and a pane noun there would be a second reading of the same column.
  - **The chord leads the row; the badges trail it.** The reported complaint was the gap — five blank
    cells (the reserved pen and unread fields) between a window's name and its chord. Those fields
    cannot be removed (a cell that costs only when it has something to say resizes the sidebar on a
    keystroke or a line of output), so the chord moved to the front instead, against the name it names.
    The row's measured width is unchanged by the move: the demo rail is 22 columns before and after.
  - **The chord field is reserved per *row kind*.** Reserved, so the width does not move as unread
    arrives, as a draft is typed, or as the `⌥J`/`⌥K` pair travels between rows. Per kind, because with
    fewer than two characters open no character row can hold a cycle chord, and reserving across both
    spent three cells on every character row of the commonest client there is. `RailChordColumnTests` is
    the pin, on the sidebar's column count *and* the pane rectangles.
- **The ordinal movers carry a zoom; the directional ones cannot.** A zoomed workspace realises
  exactly one pane, so ⌃O, ⌃B N or ⌥N moving the selection and leaving `ZoomedPaneId` behind puts the
  selection, the session the bar talks to and the caret on a pane that is **not on the screen** — the
  "attention on one pane, keystrokes to another" defect again. `WorkspaceLayout.CarryZoomToFocused`
  re-points an existing zoom (it never starts or ends one) and both movers call it. ⌃←/→/↑/↓ do not and
  must not: with one pane realised there is no neighbour to ask for, which is why they refuse out loud.
- **`MarkupControl` does not scroll and does not bottom-anchor.** `PaintDOM` paints rows from index 0
  until the box runs out, with no offset of its own — so a control holding 100 lines in a 10-row box
  renders lines 1–10 for ever and everything appended lands off-screen. Scrolling lives in
  `ScrollablePanelControl`, and every output region in this app is now wrapped in one
  (`SharpMUTermApp.ScrollViewFor`). Two things about it:
  - **`AutoScroll` is not "on AddControl"**, whatever the property doc says: it re-pins to the bottom on
    *any* repaint while enabled, detaches when the user scrolls up and re-attaches at the bottom
    (`ScrollablePanelControl.Rendering.cs:125-133`, `.Scrolling.cs:145-152`). That is terminal
    behaviour; don't reimplement it. But it moves the offset **during paint**, after the children were
    arranged, so the frame that discovers new content is one frame stale — a headless snapshot or test
    must render a settling frame (`SettleScroll` / `RenderWholeFrame`).
  - **`ScrollToTop`/`ScrollToBottom` do not touch `AutoScroll`.** Only `ScrollVerticalBy` treats itself
    as a user gesture. A jump-to-top that leaves auto-scroll armed is undone by the next repaint.
  - **A disposed `ScrollablePanelControl` clears its children**, and `RebuildPaneArea` disposes the whole
    old tree. The kept viewports therefore refill themselves; markup controls survive disposal (they
    override nothing), which is why the same one is re-parented for the life of the app.
- **Only `MarkupControl.AppendLine` and `FeedRange` hand pane content to a control** — the seam a
  windowed feed replaces. Since 2.6 an append parses only text the control has not seen at that width
  (`6a3562b0`, a second cache level keyed on each line's text), but a content change still rebuilds the
  flat row list, so never "refresh" a pane by re-`SetContent`-ing the full buffer on a scroll or a frame.
  `BindSession`'s scrollback replay used to be a third route, painting straight onto the control; the
  buffer and the control then disagreed and the next thing to re-feed that pane dropped those lines.
- **What a pane holds is `AppConfiguration.PaneLines` (2,000), not `ScrollbackLines`, and the control is
  trimmed with the buffer.** Each line a control holds adds ~40 µs to the frame after every new line, and
  the control used to be appended to for ever while only the buffer was trimmed (to the 10,000-line
  session cap), so a client got slower with every line it received — 0.4 s a line at 10,000 held, 1.2 s
  at 30,000. `AppendWindowLine` now trims once the buffer is a quarter past the cap and re-feeds the pane
  (`RepaintPane`), so the re-feed is paid once per 500 lines. A viewport in its scrollback is moved up by
  the measured height of what went (`RowsToKeepReadingPosition`), because its offset counts rows from
  the top; a frozen window's trim comes off the pinned half. Older lines stay in the session's ring and
  spill, the restore log and any transcript; the pane does not reach them.
- **A buffered line is a `PaneLine` — markup plus, held apart from it, when the line arrived** — and the
  timestamp gutter is glued on in `Compose`, on the way to a control. That is what makes *show
  timestamps* a render-time decision: it repaints history in every window, including spawn windows,
  whose history is markup in this buffer and nothing else (there are no `StyledLine`s left to
  re-render). Baked into the markup at append time it reached only lines yet to arrive, which is
  indistinguishable from a dead command on a quiet connection — the reported bug. **Whatever else a
  setting does, do not decide it at append time if it describes lines that have already arrived.**
  The re-feed it costs (`RepaintPanes`) is the expensive whole-buffer path, and it is affordable only
  because it is bounded by one deliberate keystroke; do not reach for it per line or per frame.
- **A ⌃P view toggle must not persist through `SaveConfiguration`.** That is the settings screens'
  funnel and it also runs `ReloadAutomation`, which re-periodises every running timer and so resets
  every other timer's phase. The write-only half is `PersistConfiguration`.
- **The rail's width is derived from its widest row, so the rail must be re-measured whenever its rows
  change — not only when the pane area is rebuilt.** `RefreshRail` recomputes it and resizes the sidebar's
  own grid column (`ApplyRailWidth`); the width was once computed only in `BuildWorkspaceRow`, so the
  startup retitle poured longer rows into a column sized for shorter ones and the framework **wrapped**
  them. A wrapped rail row is what got reported as "the sidebar looks broken". Rows are also **elided**
  to `RailMaxWidth - RailMargin` before they are measured (`RailRenderer.Render`'s `maxWidth`), because the
  width is *clamped*: without that, any label past the clamp — a web page's title, most easily — wraps no
  matter how carefully the column is sized. The width feeds per-pane NAWS through the pane rectangles, and
  that report rides the frame (`PostBufferPaint → ReportPaneSizes`), so nothing needs to announce it here.
- **Nothing volatile on a rail row may cost a cell only when it has something to say.** The width is the
  widest row's, so a badge that appears out of nothing widens the sidebar, narrows every pane and
  re-announces a new terminal size to every connected server. The unsent-draft ✎ did exactly that on the
  *first keystroke of every line* (the reported "sidebar grows by one character"), and the unread count
  does it unbidden from the wire — twice, once appearing and again at 9 → 10. Both now render into
  reserved fields that are blank when empty (`RailRenderer.UnsentFieldWidth` / `UnreadFieldWidth`, the
  count capped at `99+` so the field is finite). The sidebar is a few columns wider than it used to be at
  rest and it no longer moves. What is *left* variable, deliberately: the labels (they change when the
  thing they name does, and elision caps them), the hosting-pane column (only in a split, and appearing
  when the layout changes, which is already a relayout), and the set of rows itself (a spawn window opening
  is structural). `RailRendererTests.Render_An*DoesNotChangeARowsWidth` and
  `FocusIndicationTests.TypingDoesNotMoveAnyPaneRectangle` are the pins — the latter is the typing
  counterpart of `MovingFocusDoesNotMoveAnyPaneRectangle`, and it has to read the rail's *widest* row,
  because in the demo scene the Chat row's unread badge coincidentally masked the pen's two cells.
- **A tab title is *markup*, and that is what makes the new-activity tint free.** `TabControl.Rendering`
  parses each label with `MarkupParser.Parse`, and every width it is measured by — the header paint, the
  strip's desired width, and the click hit test that picks the tab and its `×` — is
  `MarkupParser.StripLength`. So a `[#rrggbb]` tag on a tab costs **no cells** and moves no hit test.
  `TabTitles` claimed the opposite for as long as it existed, and the claim had two costs: the unread
  count went out untinted, and a window title was never escaped — a window called `[Chat]`, or a web view
  titled from the page it loaded, had that eaten as a tag by the parser *and* by the hit test. Titles are
  `MarkupText.Escape`d now. The tint and the selection **bold** cover the name and the count only; the `▌`
  stays outside them, because focus, selection and activity are independent facts and a marker that
  changed colour on an incoming line would be reporting the wrong one. **The cues are different channels
  on purpose** — focus in *background luminance*, activity in a *foreground* no plane is painted in,
  selection in *weight* and in a within-strip step. A selected tab can be unread, so the two are one tag
  (`[bold #rrggbb]`) rather than two nested ones.
- **A tab chip says which tab you are viewing, relative to its own strip — and pane focus is not a term in
  it.** The selected chip is painted `PaneSurfaceTone` exactly, the plane its own page is painted on, and
  its siblings are `WorkspacePalette.Recessed` one step below it (`BackdropScale`, the backdrop's own
  step). Focus arrives already folded into that plane — tinted for the character, lifted for focus — so
  one ratio inside every strip reads whether or not the pane holds the keyboard, and hue is untouched.
  Deriving the selected chip *from* focus is what made this unreadable: `PaintTabChips` computed an
  unfocused pane's selected chip and its siblings from the same expression, background **and** ink, so
  every chip in a background pane was byte-identical to the pane's surface and the `▌` was no help
  because `TabTitles` only emits it on the focused pane. `TabSelectionTests`, and the `tabs` view is the
  frame — no other view has two tabs in an unfocused pane, which is why nothing caught it.
  **Not fixed here**: the `│` between chips and the `─` filling the rest of the strip are hardcoded
  `Color.Grey` in `TabControl.Rendering.cs`, unthemeable in all three header styles. That is an upstream
  change.
- **An idle chip wears its *own* character's colour, and that has to be said in the title** (`TabChip`,
  `SharpMUTermApp.ChipFor`). `TabControl`'s four chip properties belong to the **control**, so every
  unselected chip in a strip is one colour — and a pane can host several characters' windows as tabs while
  painting one rectangle, so that one colour is necessarily the *front* window's. The other characters'
  tabs were therefore drawn in a hue that named the wrong person, which is the one thing the tint exists
  to prevent. The per-tab channel is the title, because a tag there costs no cells (the entry above), so
  the chip goes out as `[{ink} on {plane}]` around the same span the bold and the activity tint already
  cover. Three things hold it together. It runs the **same pipeline as the plane behind it** —
  `SurfaceToneIn` (tint, then the focus lift if the pane holds focus) then `Recessed` — so a strip whose
  tabs share an owner is byte-identical to what it was before this existed and only the mixed pane
  changes; `PaneSurfaceTone` is now one line of that same function, rather than a second arithmetic that
  would drift. The **selected** tab is never chipped: it is the strip's own colour, which is already its
  page's plane. And unread stays a **foreground** over the chip, so "whose" and "something new" remain the
  two channels they are everywhere else. The framework pads each title with one space either side
  (`" {Title} "`, outside our markup), so the colour hugs the text and the pad keeps the strip's tone.
  `PaneTintTests.ABackgroundTabWearsItsOwnCharactersColour` is the pin and the `tint-tabs` view is the
  frame — the old code was internally consistent and the screen was still wrong, so only a painted cell
  answers this.
- **A tab strip shrinks its labels to fit its pane, because a strip that overflows hides tabs**
  (`TabStripFit`; `SharpMUTermApp.RetitlePane`/`SyncTabStripWidths`; the `tabs-many` view).
  Through 2.5.x `TabControl` drew its tabs left to right from index 0 and wrote each clipped to the
  header rectangle — there was **no first-visible-tab offset anywhere in the control** — so a strip
  narrower than its tabs simply stopped drawing. 2.7 (`7be20b38`) scrolls the row so the active tab is
  always shown and marks a hidden edge with `‹`/`›`; the rest of this entry predates that and still
  holds, because a scrolled strip still hides every tab off its ends. The tabs past the edge are gone, **the selected one included**, and with them the
  `×`, the separator and the framework's own `← →` hint, which is drawn only when there is slack left to
  draw it in *and* the strip has keyboard focus (which it never has here: focus is pinned to the armed
  command line). Measured: five captures in a split pane drew two tabs and half of a third.
  - **The owner prefix goes first, and goes for the whole strip.** A pane full of one character's
    captures repeats `Corvid · ` on every tab; it is the cheapest thing there is to lose and the most
    there is of it, and what it said is still said twice over — by the chip the tab is painted on, and by
    the `⌁` a window belonging to another character wears. Dropping it alone is often the whole fix.
  - **Then names share by water-filling, not in proportion.** A cap is lowered until the strip fits and
    every name longer than it is cut to it, so a strip holding `Chat` beside `O-Gatecrashers` takes the
    cells from the long one and leaves the short one whole.
  - **The selected tab is spared, with a floor of its own (`MinimumSelectedName`) when it cannot be.** It
    is the tab the strip exists to name. A strip whose every label including that one is three letters
    and an ellipsis has stopped answering the question it is for.
  - **Only the name shrinks.** The badge, the pen, the `⌁` and the focus `▌` are facts about the window,
    each one or two cells against a name that is routinely twenty.
  - **Past the floors the tabs really do overflow, and that is left alone.** Eight tabs cannot be drawn
    in forty cells however they are labelled; the answer is the floors and the framework clips the
    remainder — since 2.7 scrolled so the selected tab stays on screen, with `‹`/`›` at a hidden edge.
  - **A tab's fixed cost is measured off a rendered title, never re-derived.** `VisibleLength(title)`
    less the name, plus the framework's own cells (the space either side, the `×`, the `│`). A second
    arithmetic for the decorations would drift from `TabTitles.For` and overflow the pane while every
    pure test still passed — which is why `TabStripElisionTests` asserts the sum against a real
    `PaneOutputRects` width and not against its own model.
  - **The width is synced on `PostBufferPaint` and there is no loop in it.** `TabControl.CalculateSize`
    returns the *constraint's* width, never its content's, so a title cannot widen or narrow the pane it
    is drawn in — the dependency runs one way. Re-titling is gated on the width having actually moved,
    and goes through `RetitlePane` rather than `RefreshTabTitles` so it does not drag `RefreshRail` with
    it: the rail resizes the sidebar's column, which changes the pane widths, which is the very thing
    that triggered the sync.
  - **A width of zero means "not arranged yet", not "no room".** Eliding against it would cut every title
    on the first frame and undo it on the second.
- **One unread count, one spelling: `UnreadBadge`.** The sidebar and the tab strip are two views of
  `WorkspaceWindow.Unread`, and they had two formatters — the rail capped at `99+`, the tab printed the
  raw integer, so a busy channel read `99+` in one place and `(4127)` in the other. Cap, field width and
  tint colour (the app accent, previously a `#00f5b7` literal in `RailRenderer`) now live in one type.
  **The tab strip deliberately does *not* get the rail's reserved-width treatment**, and the asymmetry is
  real rather than an oversight: a rail row's width sizes the sidebar's grid column and the pane area is
  what is left over, so there a badge that appears narrows every pane; a tab strip is a `TabControl`
  arranged `Fill`+`Stretch` inside the pane it already fills, and the framework pads the header row out to
  the pane's own edge, so a longer label only shifts the tabs beside it. Reserving three cells per tab
  would cost width on every strip for ever to prevent a reflow this layout cannot produce. The cap is kept
  for the *other* two reasons: the two surfaces must agree, and an unbounded count must not push a narrow
  pane's later tabs off the end. `TabActivityIndicatorTests.ActivityMovesNoPaneRectangle` is the pin.
- **The status row's scrollback distance was the same bug one field over, and it was live.** That segment
  counts lines below the viewport — a number that grows *unbidden from the wire* while a reader sits in
  their scrollback — and it was written out raw. Its own comment already warned that a wordier phrasing
  had once wrapped the row and that "a status line that grows a row takes one off the workspace"; the
  number was never guarded. At 80 columns the 99 → 100 step took the row from 80 cells to 81, it wrapped,
  every pane lost a row, and per-pane NAWS re-announced the new size to every connected server. It is now
  in a reserved field capped by `UnreadBadge`, the same as the rail's. **The lesson generalises: any cell
  on the chrome whose width is a function of something arriving from the wire needs a reserved field, and
  "it is only one digit" is exactly the size of every instance of this bug so far.**
- **A rail window row is `what` then `how you get there`, and neither column may wear the other's word.**
  A character's own session window reads `main` (`RailWindowLabel`); its title names the *connection*,
  which the row's own ancestors — its character, under its world — have already said. The second column
  is the `⌥N` that goes to that window and exists only once there are two windows (one window, one place
  to be). It used to be the hosting *pane*, from when ⌥N named panes — and before that it called the
  first pane `main` too, and `▪ main   main` is two meanings in one line.
- **Focus is indicated by recolouring what is already drawn — never by spending a cell.** Per-pane NAWS
  is derived from the pane rectangle (`PaneOutputRects`), so a border, gutter or marker column that only
  the focused pane has would re-announce a different terminal size to every connected server on every
  focus change and reflow the game's own output. The cues are the pane's own plane
  (`WorkspacePalette.Focus`), the tab chips it carries that plane into, and a
  `▌` in the tab *title* — all zero-cost. `FocusIndicationTests.MovingFocusDoesNotMoveAnyPaneRectangle`
  is the test that stops this being "improved" into a border. Colours live in `WorkspacePalette`, whose
  constants are all derived from a `ScreenPalette` pair so the workspace and the settings screens share
  one idea of what focus looks like; the focus step is `CursorBg ÷ EditBg`. The **command line** is the
  fourth cue and the one that follows you between panes: it wears the armed band when ⏎ sends from it,
  and — when the character behind the focused window has chosen a colour — that character's hue as well
  (see the tint entry below).
- **A plane says two things, and they are kept on separate channels: identity is *hue*, focus is
  *luminance*.** A character may be given a colour (`CharacterDefinition.Tint` → `PaneTint`, Core;
  `WorkspacePalette.Tint`, Tui; F5's `tint` row), that colour becomes the pane's base plane, and the same
  focus multiplication is applied on top of it — `PaneSurfaceTone` is two lines and the composition is
  the whole design. Load-bearing, in order. **All ten tints sit at exactly one luminance**: the plane is
  re-lit to the target before the anchor is mixed into it (`AtLuma`), and luma is linear in the channels,
  so both ends of the blend share that luma and so does every point between them — by construction, on
  any theme, for any `TintStrength`. No character's pane is brighter than another's, and the focus step —
  a *multiplication* — therefore lands the same **ratio** above each. **That one luminance is `TintDepth`
  below the untinted surface, not level with it**, and the change is deliberate: the first cut held the
  tinted plane at the surface's own luma to preserve every contrast ratio the theme was designed around,
  and MU\* servers are written for **black** terminals, so the plane their bright ANSI is read on wants
  to be darker than the client's chrome rather than level with it. **The depth is bounded and the bound
  is arithmetic**: a client may hold tinted and untinted characters at once, so a depth reaching
  `1 ÷ FocusScale` would leave a *focused* tinted pane no brighter than an *unfocused* untinted one —
  the focus cue reporting the wrong fact. `TintDepth` is the geometric mean of that floor and no
  darkening at all, so the untinted surface sits midway in ratio (√FocusScale ≈ 1.26 either way);
  `EveryFocusedPaneOutshinesEveryUnfocusedOneAcrossTheWholePalette` is the pin, and it is why "make them
  darker still" is a change that has to move `FocusScale` too. **The anchors are saturated for the same
  reason**: chroma is bounded by luminance, so at the darker target a muted anchor has nothing left —
  the first set's two closest colours were ΔE 8.2 apart and its nearest was ΔE 7.7 from the untinted
  plane; the original six were ΔE 14.4 and ΔE 12.1. The four added later (`Indigo`, `Azure`, `Jade`,
  `Rose`) fill the widest gaps the six left and were chosen against `TwoCharactersPanesDifferInHue`'s own
  chroma distance on the darkened surface: nearest pair Teal/Jade at 7.8, against that test's floor of 6.
  The yellow-greens were tried and rejected — an olive measured 5.9 from `Ochre`, a lime 6.5 from `Moss` — and
  `TintStrength` went from 0.75 to 0.85 with the darkening, for the same chroma-is-bounded reason.
  **The ten anchors were then re-picked for colour-blind readers** (`ColourVision`, Core: Machado 2009
  dichromat matrices on linear sRGB, CIEDE2000; `TintColourVisionTests`). Searched within 40° of each
  name's hue for the set whose closest pair — the ten *and* the untinted plane, all three themes — is
  furthest apart under protanopia, deuteranopia and tritanopia, on condition that typical vision's closest
  pair got no closer and the Light planes stayed pastel. Worst pair went from 0.28 (deutan, Moss/Ember on
  Dark) to 1.99 (deutan, Moss/Ochre on Solarized Dark); typical vision 3.71 → 3.96. The floors are 1.9
  (dichromat) and 3.5 (typical). **That is "side by side they differ", not "alone it is recognised"**,
  and it cannot be more: ten planes at one luminance near L* 7, seen on one hue axis, top out around 2.2
  even with the names ignored. So the name is the second cue, where it costs no cell: a tinted character's
  rail row and tab tooltips say `pane colour: moss` (`TintLine`), and F5's `tint` row already names it.
  **Names are stored, so they were kept**; `Ochre` is now a red ochre (hue 18°) and `Ember` a red, and the
  enum's doc says so. Do not add a migration for a hue change — the name is the setting.
  **It says nothing on a monochrome terminal, deliberately** — the
  cue that must survive a lost hue is focus, and the rail and the tab title still name the character in
  words — and it is a **truecolor** cue, which is unacceptable for focus and is why
  `FocusSurvivesA256ColourTerminal` exists and has no tint counterpart. And **it costs no cells**, for the
  same NAWS reason the focus cue does not: `PaneTintTests.TintingACharacterMovesNoPaneRectangle` is that
  pin (rectangles *and* `LaidOutRows`, since the command line is a sticky band and one that grew a row
  would take that row off every pane), and it commits through `SaveConfiguration`, which is also what
  makes an F5 edit reach the panes *now* rather than at the user's next focus move. A pane wears the
  colour of the window **in front of it** — a pane can host several characters' windows as tabs and
  paints one rectangle — resolved through the workspace's ownership record and never through `_active`,
  because a background pane wearing the focused character's colour would say the opposite of what it
  means. The palette is a **closed set of ten names** and not a hex: a free colour cannot be validated
  against a theme the user may change tomorrow, and a name survives that change where a hex picked
  against a dark theme becomes a hole. `PaneTint.None` is the default and **no migration marks anybody**
  — the same reasoning as `ConnectAtStartup`, and the reason the schema version did not move for it.
  - **A dark theme's surface is scaled to 0.7 of the theme's own mix** (`WorkspacePalette.Surface`,
    `DarkSurfaceDepth`) — the report was that the base was too light for a focus step that *lifts* it.
    Every other plane is derived from the surface, so the focused plane, the tints, the backdrop and the
    reading/chrome planes all moved with it; Dark's focused pane is now `#26262b` where the unfocused one
    used to be `#222226`. A light theme is left alone: darkening it makes a grey theme, and its focus step
    clamps at white either way. The cost is the pane-over-backdrop step, a ratio, which is fewer L* points
    a range lower (Dark 4.0 → 2.8); `EveryThemeGetsARaisedSurfaceOverARecessedBackdrop` now measures L*.
  - **The built-in Dark theme is the mockups' navy, and its values were solved for, not picked** (`ThemeLibrary.Dark`,
    wave 21C). Background `#222835`, StatusBackground `#13161e`, Border `#495573`, Prompt `#3f61a3`, so the derived planes
    land on the mockup: pane `#151921`, focused `#212835`, backdrop `#10131a` (the ground), header `#13161e`, armed band
    `#233049` (Prompt is whatever lean lands it there), idle band a step below, rule `#2c3446`. Three constraints bound the
    choice and each is a test: the armed−idle luma step > 28 (`TheNewStepIsMoreThanTwice…`, which is why the header is so
    dark), pane-over-backdrop > 2.5 L* (why the pane is not the mockup's darker `#12161f`), and the colour-vision floors
    (why it is not bluer: a bluer untinted plane meets Azure under protanopia, a greyer one meets Rose under deuteranopia).
    **Dark's tints are laid over the old grey's hue** (`WorkspacePalette.TintGround`, `#18181b`): the anchors were
    searched against it, and a navy residual pulled Moss/Ochre and Teal/Jade under the floor; every other theme, and the
    command line's hue-only tint, still uses its own plane. The settings screens and `NativeTokens` were already navy, so
    their hue shift treats the Dark background as the reference (`ScreenTheme.ShiftedBackground`) and nothing moved there.
    The window's field edge is its fill ×1.6 on a dark fill (`TerminalView.FieldEdge`: `#3a4f73` on `#233049`); the dark
    canon's `Rule` is the mockup's `#2c3447`, which the pane hairlines read. A selected sidebar row is one row
    (`SidebarModel.Plated`: the character while its own `main` is in front, else that window; `RailWindow.Own`), on a teal
    plate. A strip whose tabs share one owner drops the owner prefix (`TabStripModel.OneOwner`, both hosts; a lone tab keeps it).
  - **A light theme's backdrop takes a shallower step** (`LightBackdropScale` 0.95, `Backdrop` only — `Recessed`, the
    chips' step, is unchanged): the dark ratio off a near-white surface put the rail and status row at mid-grey
    `#b7b7b9` (L* 75), which read as disabled. Light's backdrop is `#e6e6e9` now, about 4 L* under the panes.
  - **The status row and ⌃P's selected row are small text, held to 4.5:1** (`FrameContrastTests.TheStatusRowAndThe…`).
    A notice's inks are held on the backdrop (`NoticeMarkup`, `WorkspacePalette.NoticeMuted`), and every bare `[dim]`
    on the row is swapped for that held grey as it is painted (`StatusInk`); ⌃P's band is `Ink on Accent`, both roles,
    so a light theme re-inks the pair. The native chrome's secondary ink (`NativeChromeView.SecondaryInk`) is opaque and
    held to `NativeTokens.TextFloor`. `FrameContrastTests` also walks 80×24 (F2/F4/search draw one column there, through
    `ScreenChrome.Panel` like every other column), and `ScreenThemeTests` checks 80-column Light settings frames.
  - **F7 ▸ `background transparency (%)` (0, off, by default) is a level only kitty can honour**
    (`TextSettings.BackgroundTransparency`; `KittyTransparentColours`, `SyncTransparentColours`). A
    translucent terminal draws translucent only cells on its *default* background (`SGR 49`), at the
    opacity in *its* config, and every explicit colour opaque — so an application cannot put a level on
    its own planes except by naming them. Kitty (0.36+) takes up to **seven** named colours with an
    opacity each through its color-control escape, `OSC 21 ; transparent_background_colorN=#rrggbb@a`.
    So on kitty (`TerminalCapabilities.SupportsTransparentColours`: `TERM` or `KITTY_WINDOW_ID`, **not**
    Ghostty) every plane stays painted and the most-used seven are named, in rank order: pane bodies
    (focused first), backdrop, idle band, armed band, header, recessed chips. The set rides
    `PostBufferPaint` and is written only when it or the level changes; unused slots and, after `Run`
    returns, all seven are *reset* (key with no `=`), which restores the user's own `kitty.conf`. Kitty
    only creates a translucent framebuffer with `background_opacity` < 1 or `dynamic_background_opacity
    yes`; without that this does nothing, and nothing here can tell. Matching is by exact colour, so a
    world's own background that equals a named plane goes translucent with it.
    Any other terminal gets the fallback (`HandsPlanesToTheTerminal`): `Color.Transparent` on an untinted
    pane body and the backdrop, plus a transparent framework desktop because a non-opaque cell is
    composited against it; the number cannot be honoured there. The framework's
    `TerminalTransparencyMode` is deliberately **not** set: `PreserveTerminalTransparency` also stops
    writing a foreground for every blank cell, which splits words across SGR runs and broke a dozen
    frame-text tests. `--transparency <0-100>` renders a snapshot with it on; a snapshot is never kitty,
    so it shows the fallback.
    **The window draws the level itself** (`ClientHost.Translucency` → `IWindowTranslucency`, null in the terminal and
    headless; Avalonia `WindowTranslucency`): the client keeps every plane painted and says the level once per change, the
    window asks for `WindowTransparencyLevel.Transparent` and draws every background at `255·(100−p)/100` with Src blending
    (cells, dividers, field, header, sidebar, panels, tab strips), clearing the cells under a native view so its plane is
    drawn once. Text, rules and pictures stay opaque; text is greyscale-antialiased while translucent (subpixel halos).
    With no compositor (`ActualTransparencyLevel` None) it stays opaque. `--transparency` in the window renders it.
    Floating panel windows, modals and toasts stay opaque. Untried on Windows.
  - **The command line wears it too, and takes the hue without the depth** (`PaintInputBands`,
    `WorkspacePalette.IdleBand(theme, tint)` / `ArmedBand(theme, tint)`). On a pane, luminance carries
    focus as a ratio that a step applied equally to all six leaves intact; on the input row luminance is
    *already* spoken for — it is the whole armed-versus-idle cue — so a colour that moved it would put a
    second fact on a channel that carries one. Hue-only means the armed bar stays exactly the step above
    the idle one that it always was, in every colour and on every theme, and that `IdleInk` (measured
    against the untinted band, and shared with the tab chips) keeps the contrast it was picked with.
    The armed band is derived **from the tinted idle band** rather than tinted itself, so the lean toward
    `Theme.Prompt` survives on top of the character's hue and the pair still differ in brightness *and*
    colour. The one theme where the step narrows is **Light**, where the lift clamps against white before
    the prompt lean is applied — it predates tints, its untinted band is already the narrowest of the
    three, and `ATintedCommandLineIsStillObviouslyArmedOrIdle` holds it to `Visible` there and to
    `Obvious` everywhere else.
  - **Whose colour the bar wears is `SendTarget`'s answer, falling back to the focused window's recorded
    owner** (`InputTint`) — never `_active`, which is the misdelivery bug in every shape it has had. The
    fallback is the second arm `WindowSession` already walks and the same record `PaneTintOf` reads, so
    the bar and the pane above it are *one* answer rather than two that agree most of the time.
    **The colour says whose, never whether**: a focused window whose owner has no session this run wears
    that owner's colour while the prompt reads `no connection ›` and ⏎ refuses out loud — identity and
    reachability are two facts, and the row already states the second twice. A window nobody owns (the
    web view) leaves both bands exactly as they were.
- **The Ctrl+arrows move pane *selection*, not keyboard focus — but selection carries the session.** The
  pin (`FocusChanged → PinFocusToArmedBar`) is untouched: typing always lands in the armed command line
  wherever you have navigated to. That is a fact about which *control* gets a keystroke, and it says
  nothing about **which character the bar talks to**; the first cut of these keys reasoned "it never moves
  focus, so no third piece of state is needed" and left the command line pointed at the world you had
  navigated away from. Keep the two separate and keep both.
  `TryFocusKey` sits in `HandleWindowKey` **after** `DispatchMacro` (so `MacroKeys.Verdict` reporting a
  macro on `Ctrl+Left` as live stays true) and **before** `TryScrollKey`/`TryRecallKey` and the command
  line. Word movement moved from `Ctrl+←/→` to `Alt+←/→` to make room. Vertically the panes and the bars
  are one ladder: ⌃↓ off the last pane arms the second command line, ⌃↑ leaves it (the second bar is per
  *window*, so the ladder is taken from a pane whose window has one).
- **A handler that does not handle a chord must *decline* it, not claim it — ordering is the second line
  of defence, never the first.** Three separate defects have been the same sentence: `TryRecallKey`
  looked at the key and never the modifiers and swallowed `Shift+↑`; the framework's move-mode handler
  took every unclaimed `Ctrl+` chord until `Movable(false)`; and `InputBarControl.ProcessKey` reached an
  **unguarded** arrow switch below its `alt`/`ctrl` blocks, so every modified arrow was a plain caret
  move — claimed with `return true`, because `Move(Buffer.MoveLeft())` is true whenever there is a
  character to the left of the caret. That last one had a signature worth remembering: it worked on an
  empty command line and died on the first thing you typed, and `TryMoveRow` returning false on a
  one-row bar hid the vertical half of it entirely. Both now match on **exact** modifiers
  (`key.Modifiers == 0` for the bare navigation keys, `== ConsoleModifiers.Alt` for word movement).
- **The pane-resize chord is `Alt+Shift+arrow`, and it is `Alt` because of the *terminal*, not the
  parser.** It was `Ctrl+Shift+arrow`, chosen on the strength of a test proving `AnsiInputParser` decodes
  `CSI 1;6 <final>` — a true claim, and a smaller one than it was read as. `kitty_mod` is `ctrl+shift`
  and kitty binds all four arrows by default: `ctrl+shift+left`/`right` are `previous_tab`/`next_tab`,
  whose handlers return `None`, which kitty's `dispatch_action` treats as *consumed* — those bytes are
  never written to the pty and no app-side ordering can reach them. `ctrl+shift+up`/`down` are
  `scroll_line_up`/`_down`, which return `True` (pass through) while the alternate screen is up, which
  is the whole reason the vertical half appeared to work and the horizontal half looked broken. Nothing
  in kitty's default map claims `alt+shift+arrow`; its encoder writes `CSI 1;4 <final>` for it (observed
  with `kitten @ send-key`), the parser reads Alt+Shift out of that, and it is distinct from Shift alone
  (scrollback), Alt alone (word movement) and Ctrl alone (pane selection). **A decode test is not an
  arrival test** — check the emulator's keymap before spending a chord, and record the answer in
  `MacroKeys.Verdict`.
- **A resize arrow names what happens to the focused pane, never which way the divider travels**:
  ⌥⇧↑ taller, ⌥⇧↓ shorter, ⌥⇧→ wider, ⌥⇧← narrower, from either end of the split. The vertical pair was
  once read off the divider, so the bottom pane's ↑ made it shorter — and the test only exercised the
  top pane, where the two rules agree. `PaneResize.StepCells` is **1**, the same on both axes.
- **`SharpMUTermApp.Activate` is the one activation path, and activating a window activates its session.**
  Every gesture that brings a window forward goes through it: a tab click (`OnTabChanged`), a rail or ⌃P
  entry, a character switch, an MXP `PROMPT`, the web view, and both movers of pane selection (`FocusPane`
  for ⌃arrows and the ⌃P `Focus pane …` entries, `CyclePane` for ⌃O and ⌃B o). They were five paths and
  they disagreed — the pane movers and the tab click reloaded the drafts but left `_active` behind, so
  typing after navigating went to the world you had left. It does four things: resolve and adopt the
  session (`AdoptSessionOf`), select the pane's tab, `ChangeWindow()` (drafts, second bar, history
  cursors), and `SyncToFocusedPane()` (indicator, scrollback segment, NAWS). Re-entrancy through the
  framework's own `TabChanged` is guarded by `_activating`.
- **Whose window is this? One resolver, `WindowSession`: the session printing into it, else the owner the
  workspace records, else refuse.** There is no third arm falling back on `_active` — that fallback is the
  bug, in every shape it has had (a link clicked in a background pane sending to the focused character; a
  pane selection moving without the bar following; **⏎ itself**, see below). Bounded through `Snippet`
  where a message names a window, because a window title can be a *world's* text (the web view is titled
  from the page it loaded). **Ownership is recorded on every path that binds or adopts a window**
  (`BindSession` and `OpenSessionWindow`), because the main window is built before any session exists and
  the rail and this resolver both read ownership.
- **⏎, a macro key and the prompt all resolve through the *focused window*, not `_active`
  (`SendTarget`).** `AdoptSessionOf` deliberately leaves `_active` on the previous world when the window
  you navigated to has no session of its own, and `OnCommandEntered` used to send to `_active` — each
  half defensible, and together a misdelivery: with a connected Ann in one pane and a session-less window
  in the other (a *resumed* workspace, which is every pane at startup), ⌃→ moved the focus, the indicator
  and the tab marker, and the next line went to Ann, whose pane was not the focused one. **Navigation
  always succeeds** — asking to go somewhere arrives, and the pane takes the focus and the caret like any
  other. It is *sending* that needs a target: with none, ⏎ refuses out loud at the moment of sending
  (`NothingToSendTo`, which names the pane's owner and what opens it) and the prompt reads
  `no connection ›` (`PromptLabel`) rather than naming a world it cannot reach. A client with nothing open
  anywhere keeps the resting prompt it always had — there is no other world for a keystroke to reach, and
  that is the arm the snapshot demo renders through.
- **The scrollback keys are routed from `PreviewKeyPressed`** (`TryScrollKey`), and the wheel from the
  driver (`ScrollPaneUnderPointer`), for the same reason everything else in this window is: focus is
  pinned to the armed bar, so `ScrollablePanelControl.ProcessKey` — which returns false unless it has
  focus — would never see a key.
- **Control chords collapse onto their ASCII bytes, so some are unbindable.** `AnsiInputParser`
  decodes no CSI-u and enables no `modifyOtherKeys`: `Ctrl+H` arrives as `Backspace` with
  `control: false` (byte 0x08), and I/M/J are Tab/Enter/Enter — the app cannot even tell the modifier
  was held, so binding those breaks the plain key instead. **`Ctrl+⏎` and `Shift+⏎` are the same
  problem and cannot be bound at all**: CR (0x0D) and LF (0x0A) both become a bare `ConsoleKey.Enter`
  with no modifier bits. They stay in `InputBarControl`'s key table because the Windows
  `Console.ReadKey` path does report them, but **no surface may advertise them** — that is
  test-enforced (`AdvertisedKeyHonestyTests`). `MacroKeys.Verdict` is the readable form of all this.
- **ESC + a control byte arrives as two keys, and that is a chord you can reassemble.** Only
  `ESC` + a *printable* byte becomes a single Alt chord; `ESC` + a control byte is emitted as
  **two** key events (`AnsiInputParser.ProcessEscape`) — which is why `Alt+Backspace` is not
  available. **`Alt+⏎` is, though**, and it is the newline chord: `SharpMUTermApp.TryAltEnter` pairs
  an Escape with an Enter arriving inside the framework's own `UnixStdinReader.EscTimeoutMs` (50 ms)
  and hands the bar a synthetic Alt+Enter. It is safe because Escape in the command line is a genuine
  no-op and every other meaning of Escape is handled earlier in `HandleWindowKey`; and it is reliable
  because both halves land in *one* read, one parse and one dispatch batch (a terminal writes `ESC CR`
  in a single write), so the observed gap is microseconds, not milliseconds. ⌃L was a second
  spelling and is **gone** at the maintainer's request: the bar declines it, so it is free for a macro. **Getting `Ctrl+⏎`/`Shift+⏎` properly needs the Kitty keyboard protocol, and that cannot
  be done consumer-side** — see below.
- **The input stack cannot be extended from here.** Enabling the Kitty keyboard protocol is trivial
  (`IConsoleDriver.WriteClipboardOsc52` is a de-facto public raw-escape emitter, and `Start`/`Stop`
  already pair `CSI ?2004h`/`l` for bracketed paste). *Decoding* it is the wall: `AnsiInputParser`,
  `UnixStdinReader`, `InputEvent` and `TerminalRawMode` are all `internal`; `NetConsoleDriver` has
  **zero** virtual members, a private `WriteOutput`, field-like events a subclass cannot raise, and it
  constructs its parser and reader as *locals* inside `Start()`. So enabling reporting without a
  matching decoder makes the affected keys **vanish silently** (`DispatchCsi`'s `default:` emits
  `UnknownSequenceEvent`, which `UnixStdinReader` drops). Owning input means a from-scratch
  `IConsoleDriver` (~900–1400 lines re-authoring internal termios + parser logic). The cheap unblock is
  upstream: make `AnsiInputParser`/`InputEvent` public and add an `UnknownSequenceHandler` hook, or add
  an input-reader factory to `NetConsoleDriverOptions`. ~15 lines there; do not try it from here.
- **A global shortcut runs before any window**, so a chord in `MacroKeys.AppShortcuts` can never reach
  a control's own key table. That is why the command line has no ⌃W (`CloseActiveWindow` claims it).

## Other dependency notes

- **TelnetNegotiationCore** — the pinned version is `Directory.Packages.props` and is deliberately
  not restated in prose, which is how the *Repository state* section came to claim 2.7.0 while the
  pin said 2.8.1. The notes below say which release changed what, never what we are on. (Repo owner
  is its author — extend it by PR rather than working around it.)
  Fluent builder API; negotiates MCCP/MSDP/MXP itself; ships the keepalive interpreter
  (`WithKeepAlive(TimeSpan?, …)`, default 30s, clamped to 1s–24h). A prompt's text is the
  interpreter's own `LastPromptBytes`, read inside the prompt callback; the reflective
  `CallbackOnByteAsync` copy of every byte that used to stand in for it is gone (see the MCP entry).
  It handles the option handshake
  (TELOPT, GA, TTYPE/MTTS, EOR, NAWS, CHARSET, MSSP, GMCP) — **Pueblo and all ANSI/MXP/Pueblo
  payload _parsing_ stay our layer.**
  - **2.8.1 changes that affected us:** `TelnetInterpreter.SendNAWS(short, short)` was removed —
    NAWS now reports the full RFC 1073 unsigned-16 range via
    `NAWSProtocol.SendWindowSizeAsync(int, int)` on the plugin. `TerminalTypeProtocol` gained a
    public `WithTerminalTypes(string[])` method — the private-field reflection hack (`_terminalTypes`)
    in `ApplyTerminalTypes` was replaced with it. Plaintext MSSP-REQUEST is now an opt-in plugin
    (`MSSPPlaintextProtocol`) rather than a hidden library fallback. `fix(line)`: the library now
    submits genuinely blank lines instead of silently dropping them.
  - **Releases published since, and what taking them buys:** **2.9.0** adds `IsNegotiated` beside
    `IsEnabled`, which never meant what its name suggests — `InitializeAsync` sets it true the moment
    a plugin is registered, before a byte has crossed the wire, so anything reading it as "did the
    peer agree" was reading a constant. **2.9.1** gives `IAC GA` and a bare `IAC` mid-negotiation
    permitted transitions from `StartNegotiation`; before it each one hit `OnUnhandledTriggerAsync`,
    logging Critical and recovering through `Trigger.Error`, which on some interleavings ate the
    sequence behind it. **2.10.0** carries the raw bytes of each MSSP value beside the decoded
    string. **2.11.0** is the prompt-marker fix below. **2.12.0** is the one that actually motivated
    a further jump: it ships **`PacketPatchProtocol`**, included in `AddDefaultMUDProtocols`
    automatically (an appended, defaulted `packetPatchHoldTime` parameter this codebase doesn't set)
    and infers a prompt boundary from 500ms of silence for servers that mark none at all.
    `IProtocolContext` is unchanged in 2.12.0: the prompt-boundary members
    (`TakePartialLineAsPrompt`, `HasPartialLine`, `HasSeenMarkedPrompt`) are public on
    `TelnetInterpreter`, reachable through the interface's existing `Interpreter` property, so there
    is no public break to migrate for.
  - **`cd06e8b` (the prompt render) and `04e0e26` (this 2.12.0 bump) must not be separated.** Reverting
    the render alone while 2.12.0 stays pinned sends every packet-patch-inferred prompt fragment to
    `CurrentPrompt`, which nothing renders — the text is simply gone, silently. Before 2.12.0 that same
    fragment was merely glued to the head of the next line, which reads as a cosmetic wrap issue rather
    than lost text. Revert both together or neither.
  - **The 2.x → 4.x jump compiled with no source change here.** 4.0.0 replaced the interpreter with a
    generated state machine (4 KiB batches, returning at MCCP boundaries); 3.0.0 dropped OneOf; 4.1.1
    made a second plugin for one protocol throw (EOR, SGA and PacketPatch are three plugins, each
    registered once — keep it that way). The reflective reach into `CurrentEncoding`'s internal
    setter and `NAWSProtocol`'s subclassability are unchanged. The only
    build change was `Microsoft.Extensions.Logging.Abstractions`, which 4.x needs at a newer patch.
    What the jump *makes available* and is not yet used: a GMCP `Core` client session
    (`UseGmcpClientSession`, `TelnetNegotiationCore.Gmcp`), typed GMCP packages, MSDP over GMCP,
    `PuebloProtocol`, and MCP 2.1 (`MudClientProtocol`, now used — see below).
  - **The read loop is the library's** (4.12+: `TelnetInterpreterBuilder.StartAsync(ITelnetTransport)` →
    `TelnetConnection`). `TelnetSession` hands it `ITransport.ForTelnet(bufferSize)`: a `TransportBridge` over
    `TcpTransport` (socket, TLS and the test fakes stay ours), or the library's own `TelnetTransport.WebSocket`
    for `WebSocketTransport`. Seeding the encoding and wiring CHARSET is `OnStarting` (before the first read);
    `ReceiveBatchEnded` and the encoding report run after each read through `OnInputProcessed` (4.13.3+: it awaits a signal; before that it polled with `Task.Delay(1)`, ~15 ms a read on Windows); the MSDP `DO` spotting is `WrapOutput`.
    The bridge writes with `CancellationToken.None`, because the library passes its start token, which a
    disconnect cancels before the socket closes. Disposing the connection disposes the interpreter, never the
    transport. A read that faults after this side began stopping is a close, not a failure (`WatchReadLoopAsync`).
  - **WebSocket worlds** (`WorldDefinition.WebSocketPath`, null = telnet; `WebSocketTransport`, `WebSocketAddress`,
    Core; F5 ▸ `websocket path`; `/connect ws://…|wss://…`; Browse lists mu*index's `websocket` endpoints, `wss` where
    TLS was measured, at the endpoint's optional `path`, else `/`). Dialled through `TelnetWebSocketClient`
    (offers `telnet.mudstandards.org`, `telnet`, then `gmcp.mudstandards.org`, `terminal.mudstandards.org`) and run by
    `TelnetTransport.WebSocketClient`: telnet inside unchanged, or on gmcp/terminal TNC's bridge (text in BINARY, GMCP
    in TEXT, opened as if the server sent `WILL GMCP`, every telnet byte we write dropped). Evennia offers no telnet and
    lands on gmcp, so no NAWS, TTYPE, CHARSET, echo, MSSP or MXP there. A path is
    refused, not tidied (`IsPath`: starts with `/`, ASCII address characters, 256 at most); an address with user
    information or a fragment is refused. A `telnet://` link never matches a WebSocket world.
  - **Never pin a version that is not on nuget.org, and never work around it with a local feed.** A
    pin that only resolves from a local `nuget.config` builds here and fails `NU1101` everywhere else;
    if a locally-built nupkg of that version is already in `~/.nuget/packages/`, the real package
    publishing later fails `NU1403` (content mismatch) until that cache directory is deleted. Delete
    the stale cache; do not commit a `nuget.config` pointing at `/tmp`.
- **A prompt ends with `IAC EOR` or `IAC GA`, and until 2.11.0 this client could only see the first
  of them.** `TelnetSession.OnPromptAsync` is the only thing that emits an unterminated line, so a server whose prompt boundary the library
  does not report leaves that prompt in the buffer for ever. Both halves were wrong in the library
  and were fixed upstream rather than worked around here (PR #90):
  - **GA is the boundary a default NVT uses**, and most MU\* servers are one. RFC 854 makes it
    mandatory in the server-to-user direction — a process that "cannot proceed without input from the
    other end" must send GA — so a server that negotiates neither EOR nor SUPPRESS-GO-AHEAD ends every
    prompt with `IAC GA` and nothing else. The library accepted the byte and discarded it. Measured on
    `tdome.nukefire.org:4000`: the character-creation prompt arrived, sat in `_pending`, and the
    session read as a server that had stopped answering.
  - **RFC 858 is the only thing that takes GA's meaning away** — once SUPPRESS-GO-AHEAD is in effect
    a GA is a NOP. EOR does not: RFC 885 is a different marker and says nothing about Go-Ahead.
  - **An `IAC EOR` that arrives while the option was never negotiated is a NOP too** (RFC 885), and
    was not: the library gated that prompt on `IsEnabled`, which is the always-true flag above.
  - Nothing on our side changes for any of it. `AddDefaultMUDProtocols(onPrompt: OnPromptAsync)`
    already wires one callback to both plugins, so the signal arrives on the version bump.
  - **What is still ours**: a server that sends no boundary marker at all — no GA, no EOR, no newline
    — is now `PacketPatchProtocol`'s, which infers a boundary from silence.
- **The escape, MXP and Pueblo parsers are MarkupString's now (2026-11-07).** `Text/MarkupLineParser` wraps one
  `MarkupString.Decoding.Decoder` per session (`WithVt`, a literal-tab plugin, `WithMxp(MxpOptions { ShowRefusedTags,
  Supports })`, `WithPueblo`) and folds each decoded line into `StyledLine`/`StyledSpan`; `Switch(format)` turns
  the protocols on and off. `AnsiParser`, `MxpParser`, `PuebloParser`, `ILineParser`, `SgrCodes`, `MxpTagCategory`
  and `MxpLineMode` are gone. The notes below about them record why the behaviour is what it is; the behaviour
  now lives in MarkupString, and the old parser test suites still run against the adapter. A gap found there is
  fixed in MarkupString, not worked around here. Server links outside `UrlPolicy.Safe` (such as a forged
  `mux:send:`) are read as text by the decoder, before the click-time http(s) gate.
- **MXP's line-security model is the parser's real job, and the allow-list is chosen deliberately over
  a deny-list** (`MxpLineMode`, `MxpTagCategory`, `MxpParser` — the eight `ESC[#z` line tags: OPEN,
  SECURE, LOCKED, TEMP SECURE, and LOCK OPEN/SECURE/LOCKED plus RESET). The spec draws its own line in
  one sentence — "Only the tags described in this section are OPEN tags. All other MXP tags are SECURE
  tags" — so `MxpTagCategory.IsOpen` enumerates the *few* tags a player-controlled open line may use
  and refuses everything else, including a tag the spec adds tomorrow: unknown is secure by omission,
  which is the safe direction for a deny-list to fail in and the wrong one for an allow-list, which is
  why it has to stay an allow-list rather than being "simplified" into its opposite. A refused tag is
  not swallowed — it is echoed as **literal text, byte-for-byte from the raw tag body** the parser was
  accumulating when it was refused — so a `<SEND>` a player typed into a `say` comes back as exactly
  the bytes they typed, rather than vanishing (which would teach an attacker that nothing survives a
  round trip) or being reinterpreted (which would teach them what does). Two exploits surfaced and were
  closed during review, both the shape "a refusal that doesn't fully refuse": TEMP SECURE (`ESC[4z`)
  staying armed across intervening text instead of being spent on the very next tag only, and a refused
  *closing* tag leaving its frame open on the stack, so a deferred `<SEND>` kept absorbing the player's
  own following text into its own command. Get either wrong again and the failure is silent — nothing
  throws, the line just renders as something other than what arrived.
  - **`Flush()` is the line boundary this parser actually sees, not `'\n'`** (`MxpParser.EndLine`), and
    that is the non-obvious fact behind the worst bug this file has had. The telnet layer strips the
    terminator before the parser is fed, so `WorldSession.OnOutputReceived` calls `Feed(e.Text)` — with
    no newline anywhere in it — and then `Flush()`. Everything the end of a line does therefore has to
    hang off `Flush()`: the mode reverting to the default, the spec's auto-close, finalising an open
    interaction, abandoning an unterminated escape. It lived in `CompleteLine()` (the `'\n'` arm of
    `ProcessText`) instead, so on a real connection **it never ran** — one `ESC[1z` from the server and
    the session stayed SECURE for the rest of the connection, which is a player's `<SEND>` becoming a
    clickable command. Every cross-line test in `MxpLineModeTests` had put `"\n"` inside a single
    `Feed` call, an input shape the product never produces, and so agreed with the code while the
    client disagreed; the pins are now written `Feed` + `Flush` (`FeedLines`), and a new test must be
    too. `Flush()` was *already* the boundary for the tag stack (`CloseInteractionsAtBoundary`), so
    this is one call being a boundary for everything rather than for half of it. Deliberately **not**
    an `EndLine()` on `ILineParser`: a consumer that forgets to call one silently reproduces exactly
    this bug, where a consumer that does not flush gets no output at all.
  - **The spec auto-closes unclosed *open* tags, and that is the bound on how far a player's markup
    reaches** (`Frame.OpenedInOpenMode`, `CloseOpenModeTags`). Two rules, both verbatim: "when the mode
    is changed from OPEN mode to any other mode, any unclosed OPEN tags (tags that were used while in
    open mode) are automatically closed", and "when in OPEN mode, any unclosed OPEN tags are
    automatically closed when a newline is received from the MUD". Neither was implemented, and the
    comment where the second belonged said the opposite — that formatting tags survive a boundary
    because "MXP tags may span lines". The spec inverts that: "secure tags are **never** automatically
    closed", open ones always are. Which is why it is a flag on the *frame* (was the line in OPEN mode
    when this element opened?) rather than a property of the tag name. Without it a player typing
    `<COLOR FORE=black BACK=black>` into a public channel paints every later line of the session black
    on black and the tag stack grows without bound — and it is why the spec is willing to call `COLOR`
    an open tag at all.
  - **The threat model is not "a player emits `ESC[1z`".** They cannot; only the server writes line
    tags, and anyone who could emit `ESC[1z` has already bypassed the whole model (that residual is
    recorded and accepted). What a player needs is for **the server to have emitted one earlier and
    never cleared it** — which servers routinely do, because they rely on the newline revert the spec
    promises rather than closing with `ESC[0z`. So every rule that *ends* a stretch of elevated trust
    is load-bearing in a way the rules that begin one are not: the revert at the boundary, TEMP SECURE
    being spent by the very next tag, the auto-close, and a reconnect starting clean. Three of the four
    have already shipped broken.
  - **Parser state is per connection.** `WorldSession.ConnectAsync` rebuilds the parser from
    `World.ContentFormat` rather than calling `ILineParser.Reset()`, because the negotiated MXP upgrade
    is parser state too: MXP has to be negotiated again on the new socket to take the session off ANSI.
    Left alone, a server's `ESC[6z` made the *next* connection start in secure default, and the black-on-black
    above survived the reconnect that is the obvious way a user tries to get rid of it.
  - **`AnsiParser`, `MxpParser` and `PuebloParser` hold near-duplicate escape state machines, deliberately
    unconsolidated — so a fix to one has to be applied to the others, with its own test in each suite.**
    (Same states, same CSI ranges, same OSC/DCS/ST handling; `MxpParser`'s differs only by the `z`
    line-tag arm and by disarming TEMP SECURE on the way out.) This was weighed and kept: extracting a
    shared scanner is a structural refactor, and it was not going into a fix wave that already carried
    a Critical. The duplication has already cost once — the OSC gap `MxpParser` shipped with was
    `AnsiParser`'s behaviour never copied across — and again with the newline-aborts-an-unterminated-string
    fix, which is three lines in each. Whoever consolidates them should delete this paragraph.
- **ANSI is decoded inside `MxpParser` itself, through the newly-shared `SgrCodes.Apply`, because
  nothing chains it with `AnsiParser`.** `WorldSession.CreateParser` hands a session **one** parser,
  never a chain of two — it may be swapped for another when MXP negotiates (the entry two below), but at
  any moment exactly one parser sees the stream — so an `MxpParser` that understood only MXP markup
  would have to either swallow a server's ESC sequences or print them as literal text — and it used to
  do the latter: a capture against a real MXP server lost every colour, because the class's own doc
  comment claimed ANSI was "handled upstream" when there is no upstream to hand it to.
  `SgrCodes.Apply(TextStyle, string)` is the SGR table `AnsiParser` already had, extracted so both
  parsers decode from the same place instead of two that can quietly drift apart; `MxpParser` now
  decodes CSI, OSC, DCS and the two-byte intermediate escape forms at parity with `AnsiParser`, and
  treats anything else in that space as either a `z`-suffixed line tag or discards it.
- **Which parser a session uses is decided by what the connection negotiates, not by
  `WorldDefinition.ContentFormat`** (`TelnetSession.MxpEnabled`, `WorldSession.OnMxpEnabled`). The
  session used to answer a server's `IAC WILL MXP` with `DO` and then keep parsing the stream with
  whatever `ContentFormat` said — `Ansi`, by default, since nothing sets it — so a live capture against
  a real MXP server showed its `<SEND>` tags rendering as literal text under a parser that had never
  heard of them; `onMXPEnabled` was a callback that did nothing but return a completed task, discarding
  the fact that MXP had negotiated at all. `TelnetSession` now raises `MxpEnabled` once the option
  negotiates, and `WorldSession` swaps in a fresh `MxpParser` on it — but **only** when the session
  started from `ContentFormat.Ansi`, which is the default and therefore means "nobody chose" rather
  than "somebody chose ANSI": a world explicitly configured for Pueblo is a user's decision about what
  that server speaks, and a stray negotiation must never overrule it. The old parser is flushed first,
  so whatever partial line it still held is delivered under the rules it arrived under rather than
  silently dropped; style does not carry across the swap, because MXP's own RESET is how a server
  re-establishes it and inventing a carry-over would make the first line after negotiation depend on
  parser internals nobody else needs to know. **What this does not cover**: `TelnetSession._pending`
  can still batch pre- and post-negotiation bytes into one `OutputReceived` chunk, so text sent before
  MXP was advertised can be re-read as MXP by whichever parser is current when that chunk is finally
  parsed. Bounded by the line-security model above, not fixed by it — the replayed text lands on an
  OPEN line, where a secure tag is refused and echoed literally, so the worst case is a stripped
  formatting tag rather than an injected command. **That bound depends on the boundary revert**: it was
  written while the mode never reverted in production, where "lands on an OPEN line" was not true of a
  session a server had ever secured. Closing the buffering hole itself needs its own change at the
  telnet layer and is out of this scope.
- **`PuebloParser` decodes ANSI itself, through `SgrCodes`**, for `MxpParser`'s reason: a session gets one
  parser and nothing chains another in front of it. Until it did, a Pueblo world's colour arrived as a
  literal `<ESC>[0;33m`. Its escape machine is the third copy (see the paragraph on the duplicates above).
- **Pueblo is negotiated the way MXP is** (`PuebloProtocol`, TelnetNegotiationCore; `TelnetSession`'s
  `OnPuebloOffered`/`OnPuebloEnabled`; `WorldSession.UpgradeParser`). Pueblo has no telnet option: the server
  prints `This world is Pueblo 1.10 Enhanced.`, the client answers with the text line `PUEBLOCLIENT 2.50`,
  and the server's `</xch_mudtext><img xch_mode=purehtml…>` switches the connection. Three rules:
  - **The answer goes only to a server that said hello, and only from `auto` or `pueblo`**
    (`TelnetSessionOptions.AnnouncePueblo`). It is a line at a login prompt, where a server without Pueblo
    reads it as a name — the unsolicited-negotiation rule, in text.
  - **MXP wins over Pueblo, and nothing switches back.** The hello is not answered once the server has
    *agreed* MXP (`MXPProtocol.IsMXPActive`, its `WILL`), not only once MXP mode has started: SharpMUSH sends
    `WILL MXP`, then the hello in its banner, then starts MXP, and answering the hello in that gap put the
    connection in Pueblo, where its MXP pictures never came. As a fallback the parser may move from an
    automatic Pueblo parser to MXP, never the other way.
  - **The library consumes both lines**, and a prompt is read from `LastPromptBytes`, so neither can be
    flushed as text by a boundary that follows it.
- **`<VERSION>`/`<SUPPORT>` are answered, and the `SUPPORTS` list is held to the same rule as the MTTS
  bit vector: an honest claim, not an aspirational one.** The spec requires both replies to go out as a
  secure-tagged line (`ESC[1z` prefix, `MxpParser.SecureLinePrefix`) specifically so a server can tell
  a client's own answer apart from anything a player typed; a server running the same line-security
  model this client implements would refuse an unsecured reply outright, so that prefix is not
  decoration — it is what makes the reply legible to the peer this client is trying hardest to be
  correct for. What `SUPPORTS` lists (`SupportedTags`) names only tags `HandleOpener` actually has a
  case for: `+high` was left off even though `H`/`HIGH` sits on `MxpTagCategory`'s open allow-list,
  because being allow-listed only means the tag is *let through* — `HandleOpener`'s default arm still
  drops it on the floor, unhandled. Claiming `+high` would tell a server to send markup this client
  silently discards, exactly the failure mode the MTTS bit vector is already held to; add a tag to this
  list only once the handler for it exists, never once the tag is merely accepted.
- **MOO editing is MCP 2.1, and the library does the protocol** (`MudClientProtocol`, registered for every
  world in `TelnetSession`; `MooEditing`, Core; `SharpMUTermApp.MooEdit.cs`, Tui; the `moo-edit` view). The
  server opens MCP (`#$#mcp version`), so registering it sends nothing to a server that never offers it, and
  the library checks the authentication key, so a `#$#` line a player types is dropped and never opens an
  edit. Three packages: `dns-org-mud-moo-simpleedit` (edit and save), `dns-com-vmoo-client` (name, version
  and screen size, sent once the package list is agreed and again on each NAWS change) and
  `dns-com-awns-status` (the `»` cell on the status row, reserved and elided like the room cell).
  Decisions not to relitigate:
  - **An edit opens in the composer only when its character's window is in front and nothing else is
    open**; otherwise it is held and F1 in that window opens it. A modal on wire input must not land over
    another window, or over a surface somebody is typing into.
  - **Edits are held apart from post drafts** (`_mooEdits`, one per character, the newest winning), so an
    edit arriving never replaces a half-written post. Esc keeps the edit; a save lets it go only once the
    MOO has it, and a failed save keeps it.
  - **An edit is saved as its lines** (`MooEditing.LinesOf`): no `%r` join, no escaping, nothing trimmed but
    the caret's last newline. ⌥L does nothing in edit mode and the footer does not offer it.
  - **A prompt is `LastPromptBytes`, not a copy of every byte.** The library takes MCP lines out of the
    stream after their bytes have passed any per-byte hook, and nothing marks where a consumed line
    ended, so a GA straight after an MCP message printed the message as the prompt. Reading the
    interpreter's own partial line removed the reflective `CallbackOnByteAsync` hook along with the bug.
  - **Not done: the legacy LambdaMOO local edit** (`#$# edit name: … upload: …`). The library drops every
    line-initial `#$#` that is not a well-formed MCP message, in a session or outside one, so that header
    never reaches this client. Supporting it needs the library to hand such a line back outside a session.
  - **vmoo-client info goes out on `OnMcpNegotiationComplete`**, which a 1.0 peer (no `mcp-negotiate-end`)
    never raises; such a MOO gets no client info. Editing does not depend on it.
- **Screen readers get an announcer, never the compositor** (`IAnnouncer`, Core; `ClientHost.Announcer`;
  `SharpMUTermApp.Announce.cs`). The app announces each line at `OnLine`/`OnSpawnLine` as plain `StyledLine.Text`,
  every `Notice`, and the window `Activate` brings forward. A window can be kept quiet from ⌃P (`a11y:toggle-window`,
  in memory, offered only when the host has an announcer). The terminal host has none, because a cursor-addressed
  screen reads as noise. **`--plain`** (`PlainHost`, in `Hosting/`) is the terminal's answer: the same app on a
  `HeadlessConsoleDriver` with the loop running (`RunsInline = false`). `PlainAnnouncer` writes to stdout, and
  `PumpInput` reads the real stdin a line at a time into `SimulateKeyPress` plus ⏎, then sends ⌃Q, Y at EOF. The
  framework is handed `TextReader.Null`, and the pump is started from the loop (`RunLive`'s `ready`), because a
  key raised before `Run()` has no listener and is lost. The window (`WindowAnnouncer`) uses two hidden live
  regions: output is polite and notices are assertive, posted to Avalonia's thread. This was built against the
  API and has not been tried with NVDA or Orca. Not done: no speech engine of our own.
  - **The window's output view has an automation peer** (`TerminalViewAutomationPeer`): a read-only `Document` named
    `SharpMUTerm output: <window>`, whose Value pattern holds the front window's newest 50 lines, oldest first. Fed by
    `IAnnouncer.Reading` (a default-implemented member, so `--plain` ignores it), said on `Activate` and on every line
    landing in the front window, quiet or not — read from `PaneLine.Plain`, so chrome rows are left out and it is the
    text ⌃F searches. A change raises the Value property's change. Avalonia 12 has no text pattern (`ITextProvider`),
    so this is a value, not a caret-navigable text range. Pinned through Avalonia's headless peers
    (`OutputAutomationTests`); **not tried with NVDA, Narrator, VoiceOver or Orca.**
- **`telnet://` and `telnets://` links connect, and do nothing else** (`TelnetLink`, `ConnectEndpoint`, Core;
  `SharpMUTermApp.OpenLink`; `LinkHandoff`, `ClientOptions.NarrowToLink`, Tui). A link is server text. Decisions not to
  relitigate:
  - **One reader with `/connect`** (`ConnectEndpoint.Parse`): a link reaches no host `/connect host port` would refuse.
    Default ports are telnet's 23 and telnets' 992, not `/connect`'s 4000. Refused, not tidied: user information
    (it would be a login the link chose), any path/query/fragment past a lone `/`, any control character, space,
    non-ASCII, `%` or `\`, a port not 1–65535 in plain digits, an unbracketed IPv6 address, over 512 characters.
  - **Matched on the endpoint, never a name.** A world already configured for the same host, port and TLS is dialled;
    otherwise one is added with **no character**, so nothing logs in. An existing world logs in as its own
    configuration says — that is the player's world, not the link's choice.
  - **`--open-link <link>` drops every other argument** before anything reads them. Windows builds the handler's
    command line by pasting the link into quotes, and a link holding a quote could add `--render-png` and write a file.
  - **A second launch hands its link to the first** over a Unix domain socket (`$XDG_RUNTIME_DIR/sharpmuterm/links.sock`,
    else beside `config.json`; `0600`), one line, acknowledged with `ok`, and exits. The receiver re-reads it through
    `OpenLink(string)`. Nobody listening, or a stale socket: the launch runs its own client and listens. Only the live
    entry point listens (`RunLive`); the window's `Program` and the terminal's hand off before building anything.
    Verified between two `--plain` clients and two windows under Xvfb on Linux; Windows' AF_UNIX path is untried.
  - **Registration is the package's, never the program's** — the `.desktop` file's `MimeType=`. Windows registers
    nothing since Velopack replaced the Inno Setup installer and its unchecked task. See `docs/PACKAGING.md`.
- **Passwords go to the OS credential store, with `secrets.json` behind it** (`ICredentialStore`, `CredentialVault`,
  Core; `CredentialStores` in `Hosting/`). The `passwordRef` GUID is unchanged and is the key in both places.
  - **One vault per run, from the live entry points only** (`Program.LiveVault`, `ClientLaunch`): a snapshot, a test
    and the demo window never make one, so no test reads or writes a real keychain — `CredentialVaultTests` uses a fake.
    `ConfigurationStore.Load/Save` without a vault are `secrets.json` alone, exactly as before.
  - **The vault remembers what the store holds**, so a save that changed nothing spawns no `secret-tool` (saves happen
    on every committed edit). A store that does not answer (`CredentialLookup.Unavailable`: no Secret Service over ssh)
    **keeps the reference through a save** — otherwise the first save of such a run would forget every password.
  - Migration is at load: a `secrets.json` entry the store accepts is moved and the file rewritten without it; one it
    refuses stays. A changed password the store refuses goes to the file under a **new** reference, because the store,
    read first, would otherwise win with the old one.
  - Windows: `CredWriteW/CredReadW/CredDeleteW`, generic credentials `SharpMUTerm/<guid>` (built, never run). Linux:
    `secret-tool` with `application=sharpmuterm ref=<guid>`, password on stdin (exercised against gnome-keyring on a
    private D-Bus). macOS: `security`, the write through `security -i` on stdin so the password is not on a command
    line (built, never run). Each call is bounded at 30 s so an unanswered unlock prompt does not hold the start.
- **The title says who is in front** (`WindowTitle`, Client; `SharpMUTermApp.Title.cs`; `ClientHost.Title`).
  `Character@World — SharpMUTerm`, worked out from the header's own `HeaderModel` whenever the header is built, so the
  two cannot disagree (a command-line world that is not in the configuration names no world in either). Nothing is
  written before `Run` (`StartTitle`). The terminal (`TerminalTitle`) pushes the title stack (`CSI 22;2t`), writes
  OSC 2 through the `?1004` raw write, and pops it after the loop; the window sets `Window.Title`. Control
  characters are stripped twice (names, then the sequence). Not a surface in `SurfaceCatalog`: nothing draws it in
  cells and it hands nothing back.
- **Attention while the player is elsewhere is a host member** (`ClientHost.Attention` → `IAttention`, `Hosting/`;
  Core `AttentionMatcher`, `AttentionThrottle`; `SharpMUTermApp.Attention.cs`). A trigger's `alert` flag, or on a world
  with F5 ▸ `alert on` a line naming the character (whole word, not the line's first) or paging/telling/whispering
  them (`WorldSession.AttentionRequested`, raised after the line is shown, never for a prompt or a gagged line). The
  client asks only with F7 ▸ `alert when away` on, the host not in front, and one per 10 s. The window
  (`WindowAttention`, `DesktopAlert`, which decides through an `IDesktopNative` seam tests fake) knows its focus.
  Windows: `FlashWindowEx`, plus a toast only where the install hook registered the AUMID `SharpMUTerm.Window`
  (`HKCU\Software\Classes\AppUserModelId\…`, `VelopackHooks`; the shortcuts carry it too; the process adopts it in `Program`),
  shown by `powershell.exe -EncodedCommand` reaching WinRT (`net10.0` has no WinRT), the text base64 inside a fixed
  script; built, never run on Windows. macOS: `/usr/bin/osascript`, argv; never run. Linux: `notify-send`, and on an
  `XID` handle the urgency hint (`X11Urgency`: `WM_HINTS` UrgencyHint and `_NET_WM_STATE_DEMANDS_ATTENTION` via a
  root client message, own Xlib connection, 64-bit only), taken back on `Activated`. Seen under Xvfb + openbox (a
  page from a fake server sets both, activation clears both); Avalonia has no Wayland back end, so Wayland is
  XWayland's mapping of the hint, untried. **Page alerts are on for a new world, name alerts off**
  (`WorldDefinition.AlertOnPage = true`, `AlertOnName` false and still covering pages; F5 ▸ `alert on`: off / pages /
  name & pages): a page is addressed to the player, a name comes up in every scene. A saved world lacking the field
  gets `false` at load (`ConfigurationMigrator.AdoptPageAlerts`, every load, no schema step), so nobody's existing
  world changes. A terminal cannot tell focus-out, so `TerminalAttention.Focused` is null:
  kitty gets OSC 99 with `o=unfocused` (kitty filters), WezTerm/Ghostty/foot OSC 777, anything else BEL, and those last
  two only after 30 s with no input (`AwayAfter`). Text is stripped of control characters and base64'd for OSC 99.
  While a host that knows its focus is behind, the title leads with the count of lines that arrived (`(3) …`,
  `WindowTitle.WithUnread`). Null in tests, snapshots and the parity harness.
- **A dropped connection is dialled again only where F5 ▸ `reconnect` says so** (`AutoReconnect`, Core, one per
  session; `SharpMUTermApp.Reconnect.cs`). `WorldSession.LastClose` says who closed: `Player` (Disconnect, quit,
  dispose) never reconnects; `Failed` (an error) does; `Server` (orderly close) does **unless a command was sent in
  the 10 s before** (`LogoutWindow`) — that is a `QUIT`, and dialling back would log the player in again. Waits 5, 15,
  30, 60, 60 s, then gives up; a connection that lasted 60 s (`StableAfter`) starts the count over. A dial is
  `ConnectAsync`, so auto-login applies exactly as by hand. Each try prints a line and a notice (action: Stop); the
  status row reads `reconnecting in 12 s · ⌥R now` (two-digit field) once the notice has gone, ticked by a one-shot
  timer re-armed each second. ⌥R dials at once, ⌥D and ⌃P ▸ *Stop reconnecting* (offered only while one waits) cancel.
  The `reconnect` view fakes it with the same writers (`ReconnectLine`, `ReconnectState`).
- **Command stacking is per world and off by default** (`WorldDefinition.CommandSeparator`, F5 ▸ `command stacking`:
  off, `;`, `|`, `;;`; `TypedCommands`, Core; `WorldSession.SendTypedAsync`). Off because `;` is a MUSH's own
  character. Only a line typed on the command line (and the send group) is split: the composer, a grab, a script's
  `world.send`, a macro and a raw send never are. `\` before the separator keeps it; pieces are trimmed and empties
  dropped; `#N cmd` repeats (1–100) within a piece; a line past 100 commands, or a repeat out of range, sends nothing
  and says why. Each piece goes through the alias engine; the typed line is echoed once.
- **Discord presence is a host member and a per-world opt-in** (`ClientHost.Presence`, a lazy
  `Func<IPresence?>?`; `GamePresence`/`DiscordIpc`, Core; F5 ▸ `discord`, off by default). The world asks for
  `External.Discord 1`. `WorldSession.GamePresence` folds `Info` (application id: digits only) and `Status`
  (fields trimmed to Discord's 128). The app shows the `SendTarget()` session's presence while it is connected
  and opted in, and clears it on a window change, a state change or a world that has not opted in. The host is
  opened only when there is something to show, so a client whose worlds never opt in never touches the socket.
  `DiscordIpc.Show` never blocks: a worker sends only the newest value, reads and discards each reply (bounded
  in size and time), and on a failed connect does not retry until the next update. The application id is the
  game's; this client registers none. The snapshot and every test host have `Presence = null`.
- **The trigger builder makes a plain-language rule from selected output** (`TriggerMatchType`,
  `TriggerPatterns`, `TriggerSuggestion`, `TriggerPreview`, Core; `SharpMUTermApp.TriggerBuilder.cs`; ⌃P
  `term:trigger-from-selection`; the `trigger-builder` view). Decisions not to relitigate:
  - **Every match kind compiles to one regex** (`TriggerPatterns.ToRegex`), so the engine, captures and the
    timeout are unchanged. `Regex` is the enum's first member and so the default: a rule with no `matchType`
    means what it always meant, and the schema version did not move. A `*` wildcard is a capture (lazy, the
    last one greedy) and matches anywhere in the line, like *contains*; `\*` is a literal asterisk.
  - **The suggestion guesses three things and nothing else**: numbers, the inside of double quotes, and the
    GMCP player names `CompletionIndex.Names()` holds, as whole words. A line with nothing variable, or only
    variable, becomes *contains the text*, never a pattern of bare `*`.
  - **The rule is made at once, then F2 opens on it with the pattern field open** (`SettingsSession.OpenField`).
    It has no actions, so it changes nothing until given one. It goes in the selection window's character's
    first listed set, else the first set, else a new `My triggers` set listed on that character. Package
    sets are never written to.
  - **The live test is `OutputSearch`'s corpus and safeguards**: every window a pane holds (focused window
    last, so its lines count as newest), the newest 2,000, a 100 ms match timeout, and an invalid pattern as a
    muted state. Unlike ⌃F a zero-width match counts, because the engine fires on one. It always draws four
    rows so typing never moves the rows below.
  - **The match kind is field 10, appended**, though it is drawn on the `match pattern` heading row: that
    keeps every ordinal and costs no row in a pane that already fills a 24-row screen. Switching *to* a
    regex rewrites the pattern as the regex it meant, so the rule keeps matching what it matched
    (`BuiltInSettings.SetMatchType`, the one both surfaces call).
  - **In the window the rule opens in the native F2** (`TryOpenNativeSettings(Section("triggers"), trigger)`), selected,
    with its live test; elsewhere the cell F2 opens with the pattern being typed.
- **The send group is session keys in memory** (`SendGroup`, Core; `SharpMUTermApp.SendGroup.cs`; ⌃P `group:`
  ids). It is never saved, because a saved group would be a standing order to send one line to several worlds.
  It is offered once two characters are open. Members are marked on the rail by swapping the dot for ◆/◇ in
  the same cell, so joining moves no column (the NAWS rule). `group:send` sends the armed bar's text through
  each member's `SendUserInputAsync`, so aliases and echo apply per character, once each. A disconnected member
  gets nothing and is named in the notice. A closed session leaves the group. `world.sendTo(name, cmd)` resolves
  through `SendGroup.Find`: an exact `World.Character` key, else a unique character name. It refuses an
  ambiguous or disconnected name and sends raw, like `world.send`. ⌃P ▸ *Send to group* is ⌥S (`BuiltInCommands.SendGroupKey`,
  in `MacroKeys.AppShortcuts`); `g` on a row while ⌥C holds the sidebar toggles that row's character and keeps the keys
  there (`ToggleGroupAtRailCursor`).
- **⌃P ▸ *Recent alerts* lists every character's pages and alerts this run** (`SharpMUTermApp.RecentAlerts.cs`; kept from
  `AttentionRequested` whether or not the host was asked, 20, newest first, in memory, never saved). The entry opens the
  palette on `alert ` (`AlertQuery`), the only time the `alert:go:<id>` family lists anything (`CommandContext.Alerts`), and
  an entry goes through `CommandIds.Character`, the id a ⌃P *Switch to …* runs. An id no longer kept refuses. The
  `menu-alerts` view.
- **NEW-ENVIRON is answered as MNES** (`TelnetSessionOptions.MnesIdentity`; the library's `NewEnvironProtocol`).
  The variables are `CLIENT_NAME`, `CLIENT_VERSION`, `TERMINAL_TYPE` and `MTTS`, read from the same TTYPE list,
  so the two channels cannot disagree (`MTTS 2845`, which now includes MNES 512). It answers a server's `DO` and
  initiates nothing. There is no `IPADDRESS` and no `USER`. There is no `CHARSET` either: the answer is fixed at
  connect, CHARSET can settle later, and the library has no `INFO` send to correct it.
- **GMCP `Char.Login` is opt-in per world** (`WorldDefinition.GmcpLogin`, F5 ▸ `gmcp login`; `GmcpLogin`, Core).
  On, the world asks for `Char.Login 1`, and a character whose `LoginPlan` is `WithPassword` holds its connect
  line back. `Char.Login.Default` offering `password-credentials` gets `Char.Login.Credentials`; any other
  answer gets the connect line; silence gets it after `GmcpLoginWait` (5 s). The wait ends once, under a lock,
  so a late offer cannot log in twice. The on-connect commands go after whichever login was sent. The password
  goes only to `SendGmcpAsync`; `Char.Login.Result` is printed, bounded to one line. Not done: a server that
  never negotiates GMCP still costs the five seconds, because `TelnetSession` raises nothing on a refusal.
- **The script console is one per character, and a line runs on the UI thread** (`ScriptHost.EvaluateConsole`,
  Scripting; `ScriptConsoleModel`/`ScriptConsoleLog`/`ScriptConsoleSession`, Client; `ScriptConsoleSurface`,
  `SharpMUTermApp.ScriptConsole.cs`, Tui; `ScriptConsoleView`, Avalonia; ⌃P `world:script-console`; the `script-console`
  view). A line is tried as `return <line>` first, then as a statement, in a coroutine under the host's `_gate` with an
  instruction budget (2,000,000) and a time budget (500 ms), so a loop typed there cannot hang the screen; a Lua function
  called *inside* a library call cannot be preempted. Files load under their own chunk name, so an error says
  `main.lua:(3,…)`. Lines and history are in memory for the run (`SessionScripts.Printed`, `ReportScript`), never saved.
  The prompt exists only with a scripts root whose folder exists and a window with a character; otherwise the model's
  `Unavailable` says which. Every gesture ends in `RunConsoleLine`/`DeleteStoreKey`/`ReloadConsoleScripts` (surface
  `script-console`, parity-probed). The demo scene has its own sandbox (`_demoScripts`), so the snapshot's prompt runs.
  - **An error row naming `file.lua:(N,…)` is a link to that line** (`ScriptConsoleModel.ErrorAt`, `ScriptErrors.At`): in
    cells `[link=mux:script-error:N]`, N an index into the lines drawn, answered by the console's own `ListOverlay` link
    handler (`Open(link:)`), never the panes'; in the window an underlined row (`ScriptConsoleSession.OpenError`). Both end
    in `OpenConsoleError`: the file is matched against `ScriptFileRefs()`, the console closes, and `OpenScriptAt` (⌃P's
    `Script …` path) opens it with the caret and `ErrorLine` on N; Esc returns to the console. The demo's error is one
    constant, `DemoScriptError`, in the console and the `script-edit` header.
  - **The cell console is sized to what it holds when it opens** (`ScriptConsoleSurface.RowsFor`, at least `MinBodyRows`
    of log), so its log is not drawn under blank padding; then the size is fixed and the log scrolls, newest above the prompt.
- **GMCP channels go to a window per channel through `SpawnLine`** (`ChannelCapture`, Core;
  `WorldDefinition.CaptureChannels`, F5 ▸ `channels`: off/copy/move, off by default). `Comm.Channel.Text`'s `channel`
  names the window (letters, digits, space, `-`, `_`, 24 at most); its `text` is parsed through `AnsiParser`. `move`
  gags the main-window echo by exact text, only when it arrives within 3 s of the GMCP (32 pending at most). An echo
  that arrives *before* its GMCP is caught when both are in one socket read: in `move` a line no pending GMCP expects
  is held (`WorldSession.EchoHold`, ≤250 ms, under `_ingestGate`) until the read ends (`ITelnetSession.ReceiveBatchEnded`,
  raised after each `InterpretByteArrayAsync`), a channel message, a prompt, a parser swap or a disconnect, then
  released in order, so nothing is reordered. A GMCP in a *later* read than its echo still leaves the copy in main.
- **Highlighted names are an ingest-time restyle** (`NameHighlights`, Core; `WorldDefinition.HighlightNames`, F5 ▸
  `names`, `TextRule.NameHighlights`). `Name=colour` from `HighlightColours`, gold by default, 64 names; one whole-word,
  case-insensitive regex with a 50 ms timeout, applied before emoji and links and to captured channel lines. Only the
  foreground is set, so the formatter's floor still applies. Like `join wraps`, it changes the next line, never history.
- **A scene log is the focused window's lines into a file of its own** (`SceneLog`/`ScenePoses`, Core;
  `SharpMUTermApp.SceneLog.cs`; ⌃P `term:scene-on`/`term:scene-off`; F7 ▸ Scene log: HTML or plain, poses or every line).
  Under `<logRoot>/scenes/`, `scene-<window title>-<stamp>`, never overwriting, through `HtmlLogSink`/`PlainTextLogSink`. Fed at
  `OnLine`/`OnSpawnLine`, the restore log's seam, so chrome is never recorded. A pose is a line that starts with a
  present name or has the say-shape; present is the room roster plus the character, named in the header. **No log root,
  no scene log**: refused out loud, the `logRoot` gate.
- **Lua's `store.*` is one JSON file per character** (`ScriptStore`, Scripting; `script-data/<session key>.json`
  beside `config.json`, `0600`). The `scriptStoreRoot:` constructor parameter is null by default, the
  `save:`/`logRoot:` family, but the host's store never is: with no folder it is memory-only by construction, the
  `MsspCache` rule, so a test that runs scripts writes nothing. The store belongs to `SessionScripts`, not to a
  `ScriptHost`, so it outlives a reload. Bounds are enforced at `set` (1,024 keys, 128-character keys, 256 KB),
  and a refused `set` changes nothing and raises a Lua error. Every change is written at once through a
  temporary file and a rename. A file that does not parse is moved to `.bad` and not overwritten. A session key
  that is not a safe file name gets a hash suffix, so `A/B` and `A_B` never share a file.
- **⇥ completes the last word on the command line** (`CompletionIndex`, Core, one per `WorldSession`;
  `InputBarControl.Complete`; `SharpMUTermApp.Completion.cs`). Names from GMCP (`Room.Players`,
  `Room.AddPlayer`, `Comm.Channel.Players`, `Comm.Channel.Text`'s talker) first, then words of output the
  session *showed* (a gagged line's words were never read), newest first, capped at 4,096 words and 512
  names. Repeated ⇥ cycles and ends on what was typed; any edit ends the cycle, because the cycle is keyed
  on the exact text it left. **Only at the end of the buffer**: the bar exposes no caret offset to replace a
  mid-line word through, and that is where a MUD line is typed. **Ahead of the sibling-bar cycle, and only
  when there is a candidate**, so ⇥ with nothing to complete still moves to the second bar. A focus-in Tab
  never reaches the bar: `TerminalFocusWatcher` claims it as a global shortcut first. Not on F4, because ⇥
  is not taken outright.
- **A MUSH's edit grab goes on the command line and is never sent** (`WorldDefinition.GrabPrefix`, F5 ▸
  `edit grab`, null by default; `WorldSession.TryGrab`; `SharpMUTermApp.Grab.cs`). Another player can page a
  line that starts with the prefix, so the player always sees the text and presses ⏎. Matched exactly and at
  the start, before the triggers, so a rule can neither see nor send it. It lands on the bar of the window it
  came from — at once when that window is in front, otherwise when it is next brought forward
  (`_pendingGrabs`), never on another character's bar. A line being typed goes into history first. It is
  always the command line and never the composer: a grab is one line, and the bar scrolls past its cap.
- **What a server defines over MXP is held per connection and bounded** (`MxpParser.Definitions.cs`).
  `<!ELEMENT>`, `<!ENTITY>`, `<VAR>`, `<GAUGE>`/`<STAT>`, `<SOUND>`/`<MUSIC>`, `<FRAME>` and `<DEST>` are all
  secure tags, so a player can neither define nor send one. Decisions not to relitigate:
  - **An element is expanded through the same trust as the tag that opened it.** An `OPEN` element a player
    uses on an open line runs its definition's tags as an open line would, so a definition carrying `<SEND>`
    gives the player formatting and never a command. The built-in tags and entities cannot be redefined.
  - **Every expansion is capped** (256 elements, 512 entities, 1 KB a definition, depth 4, 64 per line, 8
    frames). A definition that names itself stops at the depth cap rather than at the stack's end.
  - **A tag ends at a `>` outside a quoted value**, because a definition carries markup in one. A quote opens
    only after `=` or a space, so the apostrophe in `<don't>` holds nothing open, and **a tag still being read
    is abandoned as text at the line boundary** (`EndLine`, i.e. `Flush`), not only at a `'\n'` the product
    never feeds.
  - **A line that was only markup is swallowed** (`LineSwallowed`), and `WorldSession` skips the blank line it
    would otherwise print. A genuinely blank line still prints.
  - **`<DEST>` lines skip the trigger engine**: they reach the window by `SpawnLine`, already shown, as a
    capture rule's would. `<FRAME>` raises `FrameDeclared` and nothing listens yet; a window opens when text
    is first sent to it.
  - **Entities are game data** (`GameDataStore`, under `MXP.`), so the game data view and a gauge's meter read them where
    they read GMCP. `PRIVATE` entities are kept from both.
  - **A restored line keeps only a menu's first command**: `StyledLineCodec` does not carry `SendChoice`s.
- **MSSP is read by the library, not by us — since 2.6.5, and that is the standing example of the
  rule above.** 2.6.0's reader destroyed the protocol's own array notation inside the library:
  `PORT "80" "23" "4201"` arrived as the integer `80234201`, `REFERRAL` (array-only) arrived null,
  booleans failed to bind from `1`/`0`, `CHARSET` and every invented name were dropped,
  `CRAWL_DELAY`/`MINIMUM_AGE` bound to nothing, and a variable with no value wedged MSSP for the rest
  of the connection. We carried a byte-level `MsspSubnegotiationParser` for exactly as long as that was
  true; the fix went upstream (PR #56) and the parser is **deleted**. Do not re-add one.
  `MSSPConfig.Variables` is now an ordered name → value-**list** map, `MsspData.From` projects it, and
  `MsspData` is a projection with **no parsing in it** — what it adds is ours: ports validated as
  ports, and `-1` read as the specification's "data not available" rather than as minus one. Two
  further upstream defects — MSSP fields decoded as **ASCII** rather than the negotiated charset, and
  an escaped `IAC IAC` inside a value **losing the literal byte** — were fixed in **2.7.0**, and
  `MsspParsingTests` now pins the fixed behaviour by name rather than the bugs. MSSP still has no
  payload size cap upstream — `SubnegotiationBuffer` guards GMCP, MSDP and CHARSET's TTABLE, but not
  this — so a hostile server can make a session buffer as much as it likes.
- **MSSP is waited for, never asked for, and the client surfaces what arrives** (`MsspCache`; the F5 ▸ `i`
  INFO screen). The MSSP specification writes one handshake and only one: the server "should send
  IAC WILL MSSP", the client answers `IAC DO MSSP` or `IAC DONT MSSP`. It says nothing about a client
  opening with `DO` — crawlers do that on RFC 854's authority, not MSSP's — and this client used to, which
  cost it the auto-login on any server whose telnet parser leaks an unknown option into its command
  buffer (see the entry above; the mechanism is gone). The library's opening negotiation is
  `IAC WILL NAWS` and nothing else, so MSSP is reached only when the server volunteers it, and the servers
  that never do are exactly what the INFO screen's *dialled, publishes none* state is for. **Do not
  re-add the ask** — not as an option, not per world: the cost lands on the login, silently, on the users
  least able to diagnose it.
- **Text encoding is CHARSET's answer, not a setting** (`SessionEncoding`, `TelnetSession.CurrentEncoding`).
  A world's `encoding` is `auto` by default — state the app's `CharsetOrder`, decode with whatever RFC
  2066 settles on — and naming one is an *override*: still offered at the head of the order so a
  cooperative server agrees, but used regardless of what it says. Four things about this library will
  bite you, and all four already have:
  - **`TelnetInterpreter.CurrentEncoding` defaults to `Encoding.UTF8`** (`TelnetStandardInterpreter.cs:46`),
    and that default is not something to rely on unseeded: it is handed to
    `CallbackOnSubmitAsync` for every line and used for GMCP, MSDP and everything
    we send, before this session's own encoding decision (an override, or the head of `CharsetOrder`)
    has had any say. `TelnetSession` seeds that property (reflectively, `internal set`, the same way
    `CharsetProtocol` itself writes it) with the head of the stated order — otherwise a world pinned to
    a non-UTF-8 override, or a server that never negotiates CHARSET at all, would decode against
    whichever encoding the library happens to default to rather than what this session decided.
    **MSSP fields were decoded as `Encoding.ASCII` through 2.6.x** (fixed in 2.7.0, pinned by
    `MsspParsingTests`); treat non-ASCII in an MSSP field from an older library as unrecoverable.
    Two consequences worth knowing from the pre-fix era: the plaintext `MSSP-REQUEST` fallback went
    through a different code path (also fixed in 2.7.0), and 2.6.0 additionally `ToUpper()`ed variable
    names with the *current culture*, a Turkish-I hazard (also gone).
  - **The encodings we state must be the platform provider's own instances** (`Encoding.UTF8`, *not*
    `new UTF8Encoding(false)`). `CharsetProtocol` ranks a server's offer by `IndexOf` over our list
    against encodings from `Encoding.GetEncodings()`, and `UTF8Encoding.Equals` compares the BOM flag —
    so a BOM-less instance matched nothing, scored −1, and sorted *below* every charset that did match.
    A `GetBytes` never emits a preamble, so the BOM that instance was avoiding was never at risk.
  - **The interpreter's `CurrentEncoding` is updated *after* the read batch returns**, so polling it is a
    batch late; `CharsetProtocol.OnCharsetChange`'s own argument is the prompt, authoritative signal.
    But that callback is **only raised when the server offers a list and we choose** — the direction
    where we offer and the server accepts updates the interpreter silently. Both arms are needed.
    (An `OnCharsetChange` on the accepted path is a good upstream PR.)
  - The seed is a `Clone()` for a reason: it doubles as the "nothing has negotiated" marker by reference,
    and seeding a provider instance would make a successful negotiation of that same charset look like
    the seed.
- **MoonSharp** — package id `MoonSharp`, pure-managed, no native deps.
- **Serilog** behind `Microsoft.Extensions.Logging` (`ClientDiagnostics`) feeds a capped in-memory
  `ClientMessageLog` (⌃P ▸ *Show client messages*) and a rolling file kept **separate from session
  transcripts**. Never add a console sink — it would paint over the TUI.

## Architecture rule (non-negotiable)

`SharpMUTerm.Core` stays **UI-agnostic and fully unit-testable**. All transport, telnet, parsing
(ANSI/MXP/Pueblo), GMCP/MSDP routing, scrollback, and trigger/alias/macro engines live there.
SharpConsoleUI is referenced **only** from `SharpMUTerm.Tui`.

Planned solution layout:

| Project | Responsibility |
|---|---|
| `SharpMUTerm.Core` | Transport, telnet, ANSI/MXP/Pueblo parsers, GMCP/MSDP routing, scrollback, engines, logging (no UI deps) |
| `SharpMUTerm.Graphics` | Kitty/Sixel encoders, capability probe, half-block fallback, `InlineImagePolicy` (no UI deps) |
| `SharpMUTerm.Client` | The shared client shell: the contribution registry and (later) view-models both hosts read. References Core only — no SharpConsoleUI, no Avalonia |
| `SharpMUTerm.Scripting` | MoonSharp host + scripting API |
| `SharpMUTerm.Tui` | SharpConsoleUI application |
| `*.Tests` (Core, Client, Graphics, Scripting, Web, Tui, Avalonia) | TUnit |

## Milestone M1 — first task (delivered)

Kept for context; **M1 is done** (see *Repository state* above). As originally scoped:

1. Create `SharpMUTerm.slnx` with the projects above targeting `net10.0`, plus the TUnit test projects.
2. Add NuGet references (see *Other dependency notes*).
3. Runnable stub: connect over TCP (+ optional TLS via `SslStream`, IPv6-capable), pipe received
   bytes through a first-pass `AnsiParser` (SGR: 16 / 256 / 24-bit color), render colored output
   in a SharpConsoleUI window with an input line + history.
4. Unit-test `AnsiParser` and the telnet-session wrapper in `SharpMUTerm.Core.Tests`.

## Verification

- Primary signal: `dotnet build SharpMUTerm.slnx` plus all seven suites (see *Building and testing*).
  Keep coverage in `SharpMUTerm.Core.Tests` — ANSI/SGR parser, telnet round-trips, engines.
- **The TUI is verifiable headlessly** via the snapshot pipeline above; a claim about layout or
  chrome should be backed by a rendered frame you actually looked at, not by reading the markup.
- **Kitty graphics cannot be rendered here.** Treat that layer as build-verified and
  capability-probed, never visually confirmed, and make sure it degrades cleanly when no protocol is
  available — this environment is exactly that case. `SHARPMUTERM_GRAPHICS=halfblock` makes the
  `web` view draw a real decoded picture as half-block cells, which is the closest available look.

## Working conventions

- Branch from `main`; open a **PR**. Do **not** commit directly to `main`.
- **Every PR that changes what ships adds a line under `## [Unreleased]` in `CHANGELOG.md`**, written for a
  user, not a reviewer. The **Changelog** workflow fails a PR touching `src/`, `packaging/` or
  `Directory.*.props` without one (`skip-changelog` label for changes nobody could notice). The version is the git
  tag (MinVer) and is written nowhere in the repository; a tag is released only with a dated changelog
  section for it. See `docs/RELEASING.md`.
- Follow `.editorconfig`: file-scoped namespaces, 4-space C#, LF line endings.
- Keep commits focused with clear messages.
