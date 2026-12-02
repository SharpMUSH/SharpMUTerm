using SharpMUTerm.Client.Contributions;
using SharpMUTerm.Client.Settings;
using SharpMUTerm.Core.Automation;
using SharpMUTerm.Core.Commands;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Protocols;
using SharpMUTerm.Core.Session;
using SharpMUTerm.Core.Text;

namespace SharpMUTerm.Tui;

/// <summary>
/// The settings screens' declared half: the sections the client registers (<see cref="BuiltInSettings"/>), the
/// projections F7 and F8 are drawn from, and the settings search's way back into the screens. The screens'
/// keyboard and chrome are <see cref="SettingsOverlay"/>'s and <see cref="SettingsSession"/>'s as before.
/// </summary>
internal sealed partial class SharpMUTermApp
{
    private void RegisterBuiltInSettings()
    {
        BuiltInSettings.Register(_contributions.SettingsSections);

        // How the window opens, only where there is a window that can cover the screen: a terminal's settings never list
        // a choice that does nothing there.
        if (CanSetWindowMode)
        {
            _contributions.SettingsSections.Add(BuiltInSettings.Window);
        }
    }

    /// <summary>A declared section's title — what its screen's header, its ⌃P entry and the search all call it.</summary>
    private string SectionTitle(string id) =>
        Section(id).Title;

    /// <summary>A declared section, from the registry; the built-in declaration if something removed it.</summary>
    private SettingsSectionContribution Section(string id) =>
        _contributions.SettingsSections.Find(id) ?? BuiltInSettings.All.First(s => s.Id == id);

    /// <summary>
    /// F7 as it stands: the declared section over the live configuration, the meter table reading the focused
    /// window's game data, and <paramref name="cursor"/> deciding whether the received-data box is shown.
    /// </summary>
    private OptionsScreenRenderer.OptionsScreen TextProjection(int cursor) =>
        OptionsScreenRenderer.TextAnsiScreen(_config, includeSound: true, SettingsGameData(), cursor, Section("text"));

    /// <summary>F8 as it stands.</summary>
    private OptionsScreenRenderer.OptionsScreen InputProjection() =>
        OptionsScreenRenderer.InputScreen(_config, Section("input"));

    /// <summary>
    /// The game data the meter editor reads: the focused window's session's — never <c>_active</c>'s, for the
    /// misdelivery reason everything else here resolves through the focused window — or the demo scene's.
    /// </summary>
    private GameDataStore SettingsGameData() => SendTarget()?.GameData ?? StatusData();

    /// <summary>What the settings search reads, and how its ⏎ lands.</summary>
    private SettingsSearchHost SettingsSearchHost() =>
        new(() => _contributions.SettingsSections.Ordered, () => _config, GoToSetting);

    /// <summary>
    /// The search's ⏎: opens the match's screen in the same window and, for a declared field, puts the cursor
    /// on the row drawing it. Packages (F10) is not a settings screen and is opened its own way.
    /// </summary>
    private bool GoToSetting(SettingsMatch match)
    {
        if (string.Equals(match.Section.Id, "packages", StringComparison.Ordinal) && !NativePackages)
        {
            _settings.CloseAll();
            ShowPackages();
            return true;
        }

        // A declared section is the host's own settings window where the host has one.
        if (TryOpenNativeSettings(match.Section))
        {
            return true;
        }

        if (!Enum.TryParse<ConsoleKey>(match.Section.Key, out var key)
            || SettingsScreens().FirstOrDefault(s => s.Key == key) is not { Open: not null } screen)
        {
            return false;
        }

        var binding = screen.Open();
        if (match.Field is { } field && FieldRow(match.Section.Id, field.Id) is { } row and >= 0)
        {
            binding.Session.Selection.Seed(0, row);
        }

        _settings.Show(key, binding);
        return true;
    }

    /// <summary>Where a declared field's row is on its screen, or null for a section not drawn from declarations.</summary>
    private int? FieldRow(string section, string field) => section switch
    {
        "text" => OptionsScreenRenderer.IndexOf(TextProjection(-1), field),
        "input" => OptionsScreenRenderer.IndexOf(InputProjection(), field),
        _ => null,
    };

    /// <summary>
    /// Opens the settings screen on <paramref name="key"/>: the host's own settings window when the host has one and
    /// the screen's section declares its fields, otherwise the cell screen, toggled as it always was. Every way in —
    /// the F-key, ⌃P's SETTINGS entries — comes through here, so a window host's F7 never shows the cell overlay.
    /// </summary>
    private void OpenSettingsScreen(ConsoleKey key, Func<ScreenBinding> open)
    {
        if (!TryOpenNativeSettings(SectionForKey(key)))
        {
            _settings.Toggle(key, open);
        }
    }

    /// <summary>The declared section a settings screen's F-key opens, or null.</summary>
    private SettingsSectionContribution? SectionForKey(ConsoleKey key)
    {
        var name = key.ToString();
        return _contributions.SettingsSections.Ordered.FirstOrDefault(s => string.Equals(s.Key, name, StringComparison.Ordinal));
    }

    /// <summary>
    /// Shows <paramref name="section"/> in the host's settings window, closing any cell screen first; false when the
    /// host has none (the terminal, the snapshot, the tests) or the section declares no fields, which keep their
    /// cell screens.
    /// </summary>
    /// <param name="section">The section to open on.</param>
    /// <param name="item">For a list section, the item to open on (the trigger builder's new rule), or null.</param>
    private bool TryOpenNativeSettings(SettingsSectionContribution? section, object? item = null)
    {
        if (Host.NativeSettings is not { } native || section is null || !SettingsForm.IsDeclared(section))
        {
            return false;
        }

        _settings.CloseAll();
        native.Show(NativeSettingsForm(section.Id, item));
        return true;
    }

    /// <summary>
    /// What the list sections need that the configuration does not hold, read here on the client's thread: the windows a
    /// route can name, the panes' recent output for F2's live test, and this host's own answer to which chords a key
    /// binding can be given (<see cref="MacroKeys.Verdict"/> over <see cref="ClientHost.Keys"/>), so the window's F4 says
    /// what is true of the window and the terminal's what is true of the terminal.
    /// </summary>
    private SettingsContext ListContext() => new(
        RouteTargets(),
        TriggerTestLines(),
        key => MacroKeys.Verdict(Host.Keys, key) is { Fires: false } verdict ? verdict.Reason : null,
        MacroKeys.Bindable(Host.Keys));

    /// <summary>
    /// The declared settings as a form a host draws natively, opening on <paramref name="initial"/>. Every change it
    /// makes goes through a <see cref="ScreenEdits"/> over <see cref="SaveConfiguration"/> — the cell screens' own
    /// funnel — on this thread, so it is saved and reaches the bars and live sessions exactly as an F7 edit does. The
    /// meter table reads the game data of the window focused when the form opened (<see cref="SettingsGameData"/>),
    /// captured here because the store is thread-safe and the focus is not.
    /// </summary>
    /// <summary>
    /// Each native list section's last selected item, by section id, for the run — never saved (which rule was being
    /// looked at is not configuration). Touched only on the window's thread, through the form.
    /// </summary>
    private readonly Dictionary<string, object> _listSelections = new(StringComparer.Ordinal);

    /// <summary>The form the window was last handed, told when a picture's copy re-points a setting it shows.</summary>
    private SettingsForm? _lastSettingsForm;

    internal SettingsForm NativeSettingsForm(string initial, object? item = null)
    {
        var data = SettingsGameData();

        // One funnel per section: the window's edits are recorded under the section shown when each was made — the
        // history that section's cell screen records into — so ⌃Z undoes the same edit in either host.
        var sectionEdits = new Dictionary<string, ScreenEdits>(StringComparer.Ordinal);
        SettingsForm? form = null;
        ScreenEdits EditsFor(string section)
        {
            if (!sectionEdits.TryGetValue(section, out var found))
            {
                // F10's switches re-sync the packages as they save, undone or redone as when made.
                found = new ScreenEdits(section == PackageSectionId ? SavePackageChange : SaveConfiguration);
                found.Track(_settingsHistory, section);
                sectionEdits[section] = found;
            }

            return found;
        }

        void Commit(Action change, string? what)
        {
            var section = form?.Showing ?? initial;
            OnUiThread(() =>
            {
                EditsFor(section).Apply(change, what);
                if (form is not null)
                {
                    form.HistoryNote = null;
                    form.NotifyChanged();
                }
            });
        }

        var (world, character) = FocusedSubject();

        // The theme cards are built here, on the client's thread, and re-built only when a theme is added — the themes
        // do not change while the window is open except by being picked, which changes which one is in use, not how
        // each looks.
        var cards = ThemePreviews.Cards(_config);
        IReadOnlyList<ThemeCard> themes() => cards;
        form = new SettingsForm(
            _contributions.SettingsSections.Ordered,
            _config,
            change => Commit(change, null),
            id => OnUiThread(() => OpenSectionScreen(id)),
            initial,
            ThemeIsDark(),
            () => OptionsScreenRenderer.ReceivedPaths(data).Select(r => new ReceivedValue(r.Path, r.Value)).ToList(),
            meter => OptionsScreenRenderer.NowText(meter, data),
            themes,
            () => ThemePreviews.IsDark(_theme),
            world,
            character,
            ListContext(),
            item)
        {
            Packages = PackageManager,
            Selections = _listSelections,
            PictureCropped = (source, crop) => OnUiThread(() => ChooseAvatarCrop(source, crop)),
            PlaySound = CanPlaySound ? source => OnUiThread(() => PreviewTriggerSound(source)) : null,
            Theme = () => _theme.Clone(),
            BesideOutput = item is Trigger,
            WorldNotes = WorldNotesNow(),
            ConnectedKeys = () => _connectedKeys,
            Connect = key => OnUiThread(() =>
            {
                // Connecting (or going to) a character brings its window forward: the settings window gets out of the way.
                Host.NativeSettings?.Close();
                DispatchCommand(CommandIds.CharacterPrefix + key);

                // The button says Connect for a character that is not connected, so it dials as well: switching alone
                // is navigation (SwitchToCharacter). Dialled through the reconnect path, with this session named rather
                // than read off the window in front.
                if (_sessions.Find(key) is { State: not (ConnectionState.Connected or ConnectionState.Connecting) } session)
                {
                    CancelReconnect(session);
                    LastCommand = ReconnectAsync(session);
                }
            }),
            ServerInfo = ServerInfoNow(),
            OpenLogFolder = _logRoot is null ? null : key => OnUiThread(() => OpenLogFolderOf(key)),
            RunCommand = id => OnUiThread(() =>
            {
                // Browse worlds and the import are surfaces of their own: the settings window gets out of their way.
                Host.NativeSettings?.Close();
                DispatchCommand(id);
            }),
            CommitAs = Commit,
            UndoRedo = (section, redo) => OnUiThread(() =>
            {
                var step = EditsFor(section);
                var result = redo ? step.Redo() : step.Undo();
                if (form is not null)
                {
                    form.HistoryNote = result.Note;
                }

                form?.NotifyChanged();
            }),
        };
        _lastSettingsForm = form;
        return form;
    }

    /// <summary>
    /// The connected characters' session keys, replaced whole on the client's thread whenever the rail is rebuilt (which
    /// every connect and disconnect does), so the settings window can read who is connected from its own thread.
    /// </summary>
    private volatile IReadOnlyCollection<string> _connectedKeys = Array.Empty<string>();

    /// <summary>
    /// What every world's server has said about itself (<see cref="ServerInfoModel"/>), read now on the client's thread
    /// from the MSSP cache and handed to the settings window as a lookup, so the window reads nothing live. A world not
    /// in the lookup (added since) reads as never connected.
    /// </summary>
    private Func<WorldDefinition, ServerInfoModel?> ServerInfoNow()
    {
        var now = _time.GetUtcNow();
        var known = new Dictionary<WorldDefinition, ServerInfoModel>(ReferenceEqualityComparer.Instance);
        foreach (var w in _config.Worlds)
        {
            known[w] = ServerInfoModel.For(w, _mssp.Find(w.Host, w.Port), now);
        }

        return world => known.TryGetValue(world, out var model) ? model : ServerInfoModel.For(world, null, now);
    }

    /// <summary>
    /// The notes the cell F5 draws beside a world's fields, for every world, read now on the client's thread: today the
    /// <c>join wraps</c> recommendation (<see cref="JoinWrapsAdvice"/>), the one sentence both surfaces say.
    /// </summary>
    private Dictionary<string, IReadOnlyDictionary<string, string>> WorldNotesNow()
    {
        var joinWraps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var world in _config.Worlds)
        {
            if (JoinWrapsAdvice(world) is { } advice)
            {
                joinWraps[world.Name] = advice;
            }
        }

        return new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            [Client.Settings.WorldFieldValues.JoinWrapsFieldId] = joinWraps,
        };
    }

    /// <summary>
    /// The world and character the focused window belongs to — what F5 and F9 open on — or nulls, and the form takes the
    /// first. Resolved here, on the client's thread, because the focus is not safe to read from the window's.
    /// </summary>
    private (WorldDefinition? World, CharacterDefinition? Character) FocusedSubject()
    {
        var world = _config.Worlds.ElementAtOrDefault(ActiveWorldIndex());
        var character = world?.Characters.ElementAtOrDefault(ActiveCharacterIndex());
        return (world, character);
    }

    /// <summary>
    /// The settings window's way to a section it cannot draw (one that declares no fields): close the window and open
    /// that section's own screen. A declared section is never sent to its cell screen from the window — F5 and F9 are
    /// the window's Worlds &amp; Characters page, so the cell F5 is the terminal's alone.
    /// </summary>
    private void OpenSectionScreen(string id)
    {
        Host.NativeSettings?.Close();
        if (_contributions.SettingsSections.Find(id) is { } section)
        {
            GoToSetting(new SettingsMatch(section, null, section.Title, -1, 0));
        }
    }

    /// <summary>Whether the client's theme is a dark one: its default background is darker than mid-grey.</summary>
    private bool ThemeIsDark()
    {
        var bg = _theme.Resolve(TerminalColor.Default, isBackground: true);
        return (0.2126 * bg.R) + (0.7152 * bg.G) + (0.0722 * bg.B) < 128;
    }

    /// <summary>Whether the settings search is up, for a test.</summary>
    internal bool SettingsSearchIsOpen => _settings.IsSearching;

    /// <summary>The F-key of the open settings screen, for a test.</summary>
    internal ConsoleKey? SettingsOpenKey => _settings.OpenKey;

    /// <summary>Where the open settings screen's cursor is, for a test.</summary>
    internal ScreenFocus? SettingsFocus => _settings.Focus;

    /// <summary>Where a declared field's row is on F7 or F8, for a test.</summary>
    internal int? SettingsFieldRow(string section, string field) => FieldRow(section, field);
}
