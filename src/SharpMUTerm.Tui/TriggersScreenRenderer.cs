using SharpMUTerm.Client.Settings;
using SharpMUTerm.Core.Theming;
using SharpMUTerm.Core.Automation;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Text;
using static SharpMUTerm.Tui.MarkupText;
using static SharpMUTerm.Tui.ScreenPalette;

namespace SharpMUTerm.Tui;

/// <summary>
/// Produces the markup sub-blocks for the F2 Triggers &amp; spawn routing screen — the header band,
/// the rule list (flattened across every <see cref="TriggerSet"/>, each row carrying its enabled
/// state, name/pattern, owning set, action flags, and route), the editor for the selected trigger
/// (pattern, route-to list, highlight swatches and attributes, the three action templates, and
/// the toggles), and the footer action bar.
/// <see cref="TriggersScreenView"/> composes these into real panels (grids) for the live/snapshot
/// view; <see cref="Render"/> merges the same blocks into a single line list for the unit tests.
/// Pure so every block is testable.
/// </summary>
internal static class TriggersScreenRenderer
{
    /// <summary>
    /// Visible width of the left column when the screen can afford it. The view lays its column out at
    /// exactly the width it passes back in, so the two must agree -- a cursor bar padded narrower than
    /// its column leaves a gap before the rule. Shared rather than duplicated so they cannot drift apart.
    /// </summary>
    internal const int ColumnWidth = 56;

    /// <summary>
    /// The fewest cells the rule list is still worth drawing in — a rule row is a tick, a name, a regex
    /// and a route, and below this the route falls off every row at once.
    /// </summary>
    internal const int MinColumnWidth = 40;

    /// <summary>
    /// The fewest cells the editor pane can be read in: the width of the attribute legend's widest row,
    /// which is the one line on this screen whose content is fixed and cannot be shortened. Under it the
    /// vocabulary the <c>attrs</c> field accepts is drawn with its last word cut off, which is worse
    /// than the list column being narrow — the list's own rows are names the reader chose and can
    /// recognise from a prefix.
    /// </summary>
    internal const int MinEditorWidth = 48;

    /// <summary>
    /// What the route list calls a rule that <b>delivers nowhere of its own</b> — a null
    /// <c>SpawnTarget</c>. The line goes wherever the other matched rules send it, and to this session's
    /// own window if none of them sends it anywhere.
    /// <para>
    /// It is the default for a new rule, and it is what a highlight rule wants: recolour the match and
    /// leave the line where it was. This choice used to be spelt <c>main</c>, which read as a
    /// destination and was not one — so "highlight it and leave it where it was" looked like something
    /// this screen could not express, and a rule that gagged while routed to <c>main</c> deleted the
    /// line instead of keeping it there.
    /// </para>
    /// </summary>
    internal const string NoRoute = "(none)";

    /// <summary>
    /// The session's own main window, as a real destination — <see cref="TriggerActions.MainWindow"/>.
    /// Distinct from <see cref="NoRoute"/> in exactly the way a place is distinct from no place: a gag
    /// leaves this delivery standing and cancels the other.
    /// </summary>
    internal const string MainWindow = TriggerActions.MainWindow;

    /// <summary>
    /// The rule row's field ordinals, in the order ⇥ steps through them. The name leads, as it does on
    /// every list screen: it is what the row is *called*, so ⏎ on a rule — and on a rule that was just
    /// created — opens the one value that tells it apart from its neighbours. They are named constants
    /// rather than literals because the renderer, the model and the tests all address the same
    /// ordinals, and a screen that grew a field would otherwise silently draw the caret on the wrong row.
    /// </summary>
    internal const int NameField = 0;

    internal const int PatternField = 1;

    internal const int RouteField = 2;

    internal const int ForegroundField = 3;

    internal const int BackgroundField = 4;

    internal const int AttributesField = 5;

    internal const int RewriteField = 6;

    internal const int ResponseField = 7;

    internal const int ScriptField = 8;

    /// <summary>
    /// Which <see cref="TriggerSet"/> the rule lives in — appended last, like every field added to these
    /// rows since, so the ordinals above keep addressing what they always did. It is what makes a rule
    /// created in the wrong set fixable: see <see cref="ScreenLists.Owner{T}"/>.
    /// </summary>
    internal const int SetField = 9;

    /// <summary>
    /// How the pattern is read — <see cref="Trigger.MatchType"/>, offered in plain words. Appended for the
    /// reason <see cref="SetField"/> was, though the editor draws it <em>above</em> the pattern: a player
    /// should meet "contains the text" before they meet a regex.
    /// </summary>
    internal const int MatchTypeField = 10;

    /// <summary>
    /// The sound file the rule plays (<see cref="TriggerActions.Sound"/>), appended for the reason <see cref="SetField"/>
    /// was; the editor draws it with the actions, under the script.
    /// </summary>
    internal const int SoundField = 11;

    /// <summary>The words the match field offers, in the order <see cref="TriggerPatterns.Offered"/> gives.</summary>
    internal static IReadOnlyList<string> MatchTypeNames => BuiltInSettings.MatchTypeNames;

    /// <summary>F2's declared list (<see cref="BuiltInSettings.Triggers"/>), whose item fields this screen's rows are built from.</summary>
    internal static SettingsCollection Declared => BuiltInSettings.Triggers.Collection!;

    /// <summary>
    /// The rule row's fields by declared id, in ⇥ order — so position <see cref="NameField"/> holds <c>name</c>,
    /// <see cref="MatchTypeField"/> holds <c>match</c>, and every ordinal addresses what it always did. The declaration's
    /// own order is the window's grouping; this is the cell screen's.
    /// </summary>
    internal static IReadOnlyList<string> RowFieldOrder { get; } =
        ["name", "pattern", "route", "fg", "bg", "attributes", "rewrite", "respond", "script", "set", "match", "sound"];

    /// <summary>The editor pane's check boxes by declared id, in the order the pane draws them.</summary>
    internal static IReadOnlyList<string> EditorFieldOrder { get; } = ["gag", "stop", "case", "alert"];

    /// <summary>
    /// How many sample rows the live test always draws, matching or not, so the rows under it do not jump
    /// as a pattern being typed gains and loses matches.
    /// </summary>
    internal const int TestSampleRows = TriggerPreview.DefaultSamples;

    /// <summary>
    /// How wide the <c>fg</c> / <c>bg</c> / <c>attrs</c> and <c>rewrite</c> / <c>respond</c> /
    /// <c>script</c> labels are padded, so the field wells in each section start in the same column.
    /// </summary>
    private const int HighlightLabelWidth = 5;

    private const int ActionLabelWidth = 7;

    /// <summary>How many attributes a legend row lists before wrapping to the next.</summary>
    private const int AttributesPerRow = 4;

    /// <summary>
    /// What an unconfigured action reads as. An empty well would say nothing at all, and the whole
    /// point of these three being null-when-blank is that "this rule does not rewrite" is a state worth
    /// naming — not the same thing as "this rule rewrites to the empty string".
    /// </summary>
    private const string OffLabel = "(off)";

    /// <summary>The vocabulary the attributes field accepts, in the enum's own declaration order.</summary>
    private static readonly IReadOnlyList<string> AttributeNames = ScreenField.FlagNames<TextAttributes>();

    /// <summary>The labels the rule list's buttons carry, in the order they are drawn.</summary>
    internal const string AddTriggerLabel = "+ trigger";

    internal const string DuplicateTriggerLabel = "⧉ duplicate";

    /// <summary>
    /// What a brand-new rule is called and matches. The pattern is a placeholder rather than blank
    /// because <see cref="ScreenField.Pattern"/> refuses an empty regex, so a blank one could not be
    /// committed — and a rule created with no actions at all does nothing to the stream whatever it
    /// matches, which is why a new trigger is left enabled while a new timer is not (a timer fires
    /// without being provoked; a trigger with nothing to do does not).
    /// </summary>
    private const string NewTriggerName = BuiltInSettings.NewTriggerName;

    private const string NewTriggerPattern = BuiltInSettings.NewTriggerPattern;

    /// <summary>The window a rule routes to, as the route field reads and writes it.</summary>
    private static string Route(Trigger trigger) => trigger.Actions.SpawnTarget ?? NoRoute;

    /// <summary>
    /// The destinations offered as ↑↓ suggestions on the route field: the main output, every window a
    /// rule or the workspace can name (<c>SharpMUTermApp.RouteTargets</c>), and — always — the one this
    /// rule already points at, so a rule routed somewhere the current workspace has no window for still
    /// shows its own value.
    /// <para>
    /// These are suggestions, not the permitted set. Typing a name that isn't here is how a new spawn
    /// window comes into existence: a name nothing answers to is created as a capture pane
    /// (<c>Workspace.RouteLine</c>), so a closed list could only ever re-use a destination that already
    /// exists.
    /// </para>
    /// </summary>
    internal static IReadOnlyList<string> Routes(Trigger trigger, IReadOnlyList<string>? routeTargets)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        // Both of the two that are always offered, in the order a reader meets them: the commonest
        // answer first, then the one that is a place.
        var routes = new List<string> { NoRoute, MainWindow };
        foreach (var target in (routeTargets ?? Array.Empty<string>()).Append(Route(trigger)))
        {
            if (!string.IsNullOrEmpty(target) && !routes.Contains(target, StringComparer.Ordinal))
            {
                routes.Add(target);
            }
        }

        return routes;
    }

    /// <summary>
    /// The script callbacks offered as ↑↓ suggestions on a rule's <c>script</c> field: every callback
    /// named anywhere in the configuration — by a trigger, an alias, a timer or a macro — plus the one
    /// this rule already names, so a rule pointing at a function nothing else calls still shows its own
    /// value.
    /// <para>
    /// They are suggestions, not the permitted set, and they deliberately do <em>not</em> come from the
    /// scripting host. A <see cref="SharpMUTerm.Scripting.ScriptHost"/> cannot enumerate anything
    /// useful here: the callbacks it holds are keyed by ids it generates itself
    /// (<c>trigger#1</c>), created by <c>trigger.add(pattern, function ... end)</c> whose function is
    /// anonymous, and written into <em>runtime</em> triggers rather than into the configuration this
    /// screen edits. What a user can actually type is a name their own Lua defines, so the honest
    /// suggestion list is the vocabulary their configuration already uses.
    /// </para>
    /// </summary>
    internal static IReadOnlyList<string> Callbacks(Trigger trigger, IReadOnlyList<string>? known)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        var callbacks = new List<string>();
        foreach (var callback in (known ?? Array.Empty<string>()).Append(trigger.Actions.ScriptCallback))
        {
            if (!string.IsNullOrWhiteSpace(callback) && !callbacks.Contains(callback, StringComparer.Ordinal))
            {
                callbacks.Add(callback);
            }
        }

        return callbacks;
    }

    /// <summary>
    /// Every script callback the configuration names, swept once per projection rather than once per
    /// rule — the model is rebuilt on every keystroke, and this is the only part of a row that has to
    /// look at every other set to build itself.
    /// </summary>
    private static List<string> NamedCallbacks(IReadOnlyList<TriggerSet> sets)
    {
        var named = new List<string>();
        foreach (var set in sets)
        {
            var all = set.Triggers.Select(t => t.Actions.ScriptCallback)
                .Concat(set.Aliases.Select(a => a.ScriptCallback))
                .Concat(set.Timers.Select(t => t.ScriptCallback))
                .Concat(set.Macros.Select(m => m.ScriptCallback));

            foreach (var callback in all)
            {
                if (!string.IsNullOrWhiteSpace(callback) && !named.Contains(callback, StringComparer.Ordinal))
                {
                    named.Add(callback);
                }
            }
        }

        return named;
    }

    /// <summary>
    /// Merges every sub-block into one line list (header, rule list | editor, footer). Used by the
    /// unit tests and as a width-agnostic fallback; the live view composes the same blocks into
    /// panels instead.
    /// </summary>
    public static List<string> Render(
        IReadOnlyList<TriggerSet> sets,
        int selectedTrigger,
        IReadOnlyList<string> routeTargets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(routeTargets);

        var left = RulesColumn(sets, selectedTrigger);
        var right = EditorColumn(sets, selectedTrigger, routeTargets);

        var lines = new List<string> { HeaderLine(0, Model(sets, selectedTrigger, routeTargets)), string.Empty };

        var rowCount = Math.Max(left.Count, right.Count);
        for (var i = 0; i < rowCount; i++)
        {
            var leftLine = i < left.Count ? left[i] : string.Empty;
            var rightLine = i < right.Count ? right[i] : string.Empty;
            lines.Add($"{PadVisible(leftLine, ColumnWidth)} │ {rightLine}");
        }

        lines.Add(string.Empty);
        lines.Add(FooterLine(sets, selectedTrigger, 0));

        return lines;
    }

    /// <summary>
    /// The screen title on the left, the keyboard hints right-aligned to <paramref name="width"/>. The
    /// hints are derived from <paramref name="model"/> and <paramref name="focus"/> rather than
    /// written here, so the header cannot advertise an edit the screen doesn't offer.
    /// </summary>
    internal static string HeaderLine(int width, ScreenModel? model = null, ScreenFocus? focus = null, bool sets = false)
    {
        var title = $"[bold {Value}]Triggers & spawn routing[/]";
        var hints = ScreenChrome.Hints(
            ScreenChrome.ListHints, "F2", model?.HasEditableRow ?? false, focus, model?.HasRemovableRow ?? false,
            room: ScreenChrome.HeaderRoom(" " + title, width), sets: sets);
        return SpreadTitle(" " + title, hints, width);
    }

    /// <summary>
    /// The screen's navigable panes: the rule list (Space enables/disables a trigger, ⏎ edits its name
    /// and then ⇥ steps through its pattern, route, two highlight colours, attributes, and its rewrite,
    /// response and script templates) and the selected rule's checkbox rows, in the order
    /// <see cref="EditorColumn"/> draws them.
    /// <para>
    /// Everything the editor pane *displays* about the selected rule belongs to that rule's own list
    /// row rather than to the editor pane. That is the same reason the pattern does: a rule's route
    /// and its highlight are one setting each, so making them navigable rows of their own would put
    /// N cursor stops (one per route, one per swatch) in front of one value, and renumber the rows the
    /// cursor already navigates by. As fields they cycle with ↑↓ — which is exactly what a radio group
    /// and a palette are — while the editor keeps drawing them where they are read.
    /// </para>
    /// </summary>
    /// <param name="routeTargets">
    /// The spawn windows a rule may route to, beyond <c>main</c> and its own current target. Optional
    /// so a caller that only wants the navigable shape (the header hints, the tests) need not know the
    /// workspace's windows.
    /// </param>
    internal static ScreenModel Model(
        IReadOnlyList<TriggerSet> sets,
        int selectedTrigger,
        IReadOnlyList<string>? routeTargets = null)
    {
        ArgumentNullException.ThrowIfNull(sets);

        var flattened = Flatten(sets);
        var config = DeclaredFields.Over(sets);
        var context = SettingsContext.Empty with { Windows = routeTargets ?? Array.Empty<string>() };
        var rules = ScreenModel.Rows(flattened, entry =>
            {
                var target = new SettingTarget(config, Item: entry.Trigger);
                return ScreenRow.Of(
                    DeclaredFields.Toggle(Declared.Field(Declared.EnabledField), target),
                    RowFieldOrder.Select(id => DeclaredFields.Item(
                        Declared.Field(id),
                        target,
                        context,
                        () => ScreenLists.Owner(sets, s => s.Triggers, entry.Trigger))).ToArray())
                    with { Move = ScreenLists.Mover(sets, s => s.Triggers, entry.Trigger) };
            })
            .Concat(Buttons(sets, selectedTrigger))
            .ToArray();

        if (selectedTrigger < 0 || selectedTrigger >= flattened.Count)
        {
            return new ScreenModel(rules, Array.Empty<ScreenRow>());
        }

        var trigger = flattened[selectedTrigger].Trigger;
        // Appended rather than inserted: these are the pane's cursor stops, and putting the new one
        // above the two that were here would renumber rows the screen (and its tests) already address.
        var selected = new SettingTarget(config, Item: trigger);
        var editor = EditorFieldOrder
            .Select(id => ScreenRow.Of(DeclaredFields.Toggle(Declared.Field(id), selected)))
            .ToArray();

        return new ScreenModel(rules, editor);
    }

    /// <summary>
    /// Changes how a rule's pattern is read. Moving <em>to</em> a regex rewrites the pattern as the regex
    /// it already meant, so the rule goes on matching exactly what it matched and the player sees the raw
    /// form of what they built; moving away leaves the text as typed, because there is no plain-language
    /// reading of an arbitrary regex to convert it to.
    /// </summary>
    internal static void SetMatchType(Trigger trigger, TriggerMatchType type) => BuiltInSettings.SetMatchType(trigger, type);

    /// <summary>
    /// The rule list's buttons. A rule is added to the set that owns the selection rather than to some
    /// fixed one, because the list is flattened across every set and a rule appearing in a set the user
    /// wasn't looking at would be a change they never asked for; with nothing selected it goes to the
    /// first set, and with no sets at all there is nowhere to put one, so the button isn't drawn.
    /// <para>
    /// <c>duplicate</c> earns its place here more than anywhere else on these screens: a rule is a
    /// regex, a route, two colours and three flags, and the way people actually build a rule set is to
    /// get one right and then copy it per channel. It deep-copies through
    /// <see cref="Trigger.Clone"/> — an aliased copy would share its actions with the original, so
    /// gagging one would gag both — and the copy is renamed so it can be told from its source in the
    /// list it lands in.
    /// </para>
    /// </summary>
    private static List<ScreenRow> Buttons(IReadOnlyList<TriggerSet> sets, int selected)
    {
        var rows = new List<ScreenRow>();
        if (ScreenLists.Target(sets, s => s.Triggers, selected) is not { } target)
        {
            return rows;
        }

        rows.Add(ScreenRow.Of(ScreenButton.Add(
            AddTriggerLabel,
            target.Items,
            () => new Trigger { Name = NewTriggerName, Pattern = NewTriggerPattern },
            target.Offset)));

        if (ScreenLists.Locate(sets, s => s.Triggers, selected) is not { } slot)
        {
            return rows;
        }

        var source = slot.Items[slot.Index];
        rows.Add(ScreenRow.Of(ScreenButton.Add(
            DuplicateTriggerLabel,
            slot.Items,
            () =>
            {
                var copy = source.Clone();
                copy.Name = ScreenLists.Unique(sets.SelectMany(s => s.Triggers).Select(t => t.Name), source.Name);
                return copy;
            },
            slot.Offset,
            source.Name)));
        rows.Add(ScreenRow.Of(ScreenButton.Remove(
            slot.Items, slot.Index, slot.Offset, source.Name, () => $"trigger {source.Name}")));

        return rows;
    }

    /// <summary>The action bar: which rule is selected on the left, cancel/save on the right.</summary>
    internal static string FooterLine(
        IReadOnlyList<TriggerSet> sets, int selectedTrigger, int width, ScreenFocus? focus = null)
    {
        var flattened = Flatten(sets);
        var context = string.Empty;
        if (flattened.Count > 0 && selectedTrigger >= 0 && selectedTrigger < flattened.Count)
        {
            context = ScreenChrome.Context(
                ScreenChrome.Position("trigger", selectedTrigger, flattened.Count),
                "set " + Escape(flattened[selectedTrigger].SetName));
        }

        var actions = ScreenChrome.Actions(focus: focus);
        return SpreadLR(" " + context, actions, width);
    }

    /// <summary>The rule list — every trigger of every set, each over a set/flags sub-row.</summary>
    /// <param name="width">
    /// How wide the column actually runs, which the cursor bars are padded to. It is a parameter rather
    /// than <see cref="ColumnWidth"/> because the view now gives the column back cells on a narrow
    /// screen (see <see cref="ScreenChrome.SplitWidth"/>), and a bar padded to a width the column no
    /// longer has would run under the hairline.
    /// </param>
    /// <param name="worlds">The worlds whose characters use the sets, so each heading says who; null says nothing.</param>
    internal static List<string> RulesColumn(
        IReadOnlyList<TriggerSet> sets, int selectedTrigger, ScreenFocus? focus = null, int width = ColumnWidth,
        IReadOnlyList<WorldDefinition>? worlds = null)
    {
        ArgumentNullException.ThrowIfNull(sets);

        var cursor = focus ?? ScreenFocus.None;
        var flattened = Flatten(sets);
        var left = new List<string> { $"[dim]{ListHeading}[/]" };

        if (flattened.Count == 0)
        {
            left.Add("[dim]no triggers[/]");
        }

        // Walked per set rather than down the flattened list: each set is a heading over its rules, so a rule need not
        // repeat its set and an empty set still says so. The row indices are the flattened ones either way: the heading
        // is markup, not a cursor stop.
        var row = 0;
        foreach (var set in sets)
        {
            left.Add(ScreenChrome.SetHeading(set.Name, set.Triggers.Count, "trigger", "triggers", width, ScreenChrome.UsageOf(worlds, set.Name)));
            foreach (var trigger in set.Triggers)
            {
                left.Add(ScreenChrome.Cursor(
                    RuleRow(row, selectedTrigger, trigger, width), cursor.IsOn(0, row), width));
                left.Add(RuleSub(trigger.Actions));
                row++;
            }
        }

        left.Add(string.Empty);
        left.AddRange(ScreenChrome.Buttons(
            Buttons(sets, selectedTrigger), cursor, 0, flattened.Count, width, movable: true));
        if (worlds is not null)
        {
            left.Add(ScreenChrome.SetsKeyRow());
        }

        left.Add(string.Empty);
        left.AddRange(FlagLegend(Selected(flattened, selectedTrigger), width));
        return left;
    }

    /// <summary>The rule the cursor has anchored, or null when the list is empty or nothing is picked.</summary>
    private static Trigger? Selected(IReadOnlyList<(Trigger Trigger, string SetName)> flattened, int selected) =>
        selected >= 0 && selected < flattened.Count ? flattened[selected].Trigger : null;

    /// <summary>
    /// Every mark a rule's two rows are written in, and what it means. The action letters were the one
    /// vocabulary on these screens written down nowhere at all: a rule reading <c>H ✎ ⇥ ƒ</c>
    /// is four facts in four cells, and the cells are unguessable — <c>H</c> could as easily be "hidden"
    /// as "highlight", and <c>⇥</c> as easily "indent" as "routed". The tick is in the list too, because
    /// <c>on</c> as a column header is not much better a gloss than the tick it heads.
    /// <para>
    /// The order is the order the marks appear on a row: the tick on the rule, the set on its heading,
    /// then the flags in the order <see cref="Flags"/> emits them.
    /// </para>
    /// </summary>
    private static readonly (string Glyph, string Meaning)[] RuleMarks =
    {
        ("✓", "enabled"),
        ("▪", "set"),
        ("H", "highlight"),
        ("G", "gag"),
        ("✎", "rewrite"),
        ("R", "respond"),
        (Glyphs.Capture, "routed"),
        ("ƒ", "script"),
        ("♪", "sound"),
    };

    /// <summary>
    /// The rule list's key, drawn in the slack under its buttons. The marks the <em>selected</em> rule
    /// carries are lit and the rest muted, so the block is simultaneously a key to the column and a
    /// reading of the row the cursor is on — the same trick the editor pane's attribute legend plays on
    /// the open buffer. The tick and the set marker are always lit, because every drawn row has a set
    /// and the tick tracks the rule's own enabled state.
    /// </summary>
    private static IEnumerable<string> FlagLegend(Trigger? trigger, int width)
    {
        var flags = trigger is null ? string.Empty : Flags(trigger.Actions);
        var cells = RuleMarks.Select(mark => ScreenChrome.LegendEntry(
            mark.Glyph,
            mark.Meaning,
            mark.Glyph switch
            {
                "✓" => trigger?.Enabled ?? false,
                "▪" => trigger is not null,
                _ => flags.Contains(mark.Glyph, StringComparison.Ordinal),
            }));

        return ScreenChrome.Legend(LegendLabel, cells, width);
    }

    /// <summary>What the rule list's key is called.</summary>
    private const string LegendLabel = "key";

    /// <summary>The rule list's column header. Its marks are glossed by <see cref="FlagLegend"/>.</summary>
    private const string ListHeading = "on  name / pattern → window";

    /// <summary>
    /// The editor for the selected rule — pattern, route-to list, highlight swatches and attributes,
    /// the rewrite/respond/script templates, and the toggles. Empty when nothing is selected.
    /// </summary>
    /// <param name="width">How wide the pane runs, which its cursor bars and dropdowns are sized to.</param>
    /// <param name="height">
    /// How many rows the pane has, or 0 when the caller has none. This pane runs to two dozen rows and
    /// the last three of them are cursor stops, so on a short screen it has to give something up rather
    /// than let the checkboxes fall off the bottom — see <see cref="ScreenChrome.Compact"/>.
    /// </param>
    internal static List<string> EditorColumn(
        IReadOnlyList<TriggerSet> sets,
        int selectedTrigger,
        IReadOnlyList<string> routeTargets,
        ScreenFocus? focus = null,
        int width = ColumnWidth,
        int height = 0,
        Theme? theme = null,
        IReadOnlyList<string>? recent = null)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(routeTargets);

        var cursor = focus ?? ScreenFocus.None;
        var flattened = Flatten(sets);
        return selectedTrigger >= 0 && selectedTrigger < flattened.Count
            ? BuildEditor(
                flattened[selectedTrigger].Trigger,
                flattened[selectedTrigger].SetName,
                routeTargets,
                cursor,
                selectedTrigger,
                width,
                height,
                theme is null ? null : WorkspacePalette.ReadingPlane(theme),
                recent)
            : new List<string>();
    }

    /// <summary>Flattens every set's triggers into one list, each paired with its owning set's name.</summary>
    private static List<(Trigger Trigger, string SetName)> Flatten(IReadOnlyList<TriggerSet> sets)
    {
        var flattened = new List<(Trigger Trigger, string SetName)>();
        foreach (var set in sets)
        {
            foreach (var trigger in set.Triggers)
            {
                flattened.Add((trigger, set.Name));
            }
        }

        return flattened;
    }

    private static string RuleRow(int index, int selectedTrigger, Trigger trigger, int width = 0)
    {
        var marker = index == selectedTrigger ? "[bold]▸[/]" : " ";
        var box = trigger.Enabled ? $"[{Accent}]✓[/]" : "[dim]·[/]";
        // Through Route, not a second reading of the same field. This row had its own `?? "main"`, so
        // after the route field learned that a null target is *no destination* rather than the main
        // window, the list would have gone on calling it `main` — the two surfaces disagreeing about one
        // rule, which is the shape of the confusion the rename exists to remove.
        var target = Route(trigger);

        // The pattern gives way first when the row is wider than its column: a row that wrapped put its
        // route at the start of the next row, where it read as part of the rule under it. A rule made from
        // a selection is the usual cause — its name and pattern are both a line of output long.
        var pattern = trigger.Pattern;
        if (width > 0)
        {
            var room = width - 1 - (4 + trigger.Name.Length + 1 + 3 + target.Length);
            pattern = Fit(pattern, Math.Max(1, room));
        }

        return $"{marker} {box} [bold]{Escape(trigger.Name)}[/] [dim]{Escape(pattern)}[/] [dim]→ {Escape(target)}[/]";
    }

    private static string RuleSub(TriggerActions actions) =>
        $"    [dim]{Flags(actions)}[/]";

    private static string Flags(TriggerActions actions)
    {
        var flags = new List<string>();

        // Attributes count as highlighting because that is literally what they are: TriggerEngine
        // restyles the matched region when a colour *or* an attribute is set, through one code path.
        if (actions.HighlightForeground is not null
            || actions.HighlightBackground is not null
            || actions.AddAttributes != TextAttributes.None)
        {
            flags.Add("H");
        }

        if (actions.Gag)
        {
            flags.Add("G");
        }

        if (!string.IsNullOrEmpty(actions.Rewrite))
        {
            flags.Add("✎");
        }

        if (!string.IsNullOrEmpty(actions.SendResponse))
        {
            flags.Add("R");
        }

        if (actions.SpawnTarget is not null)
        {
            flags.Add(Glyphs.Capture);
        }

        if (!string.IsNullOrEmpty(actions.ScriptCallback))
        {
            flags.Add("ƒ");
        }

        if (!string.IsNullOrEmpty(actions.Sound))
        {
            flags.Add("♪");
        }

        return flags.Count == 0 ? "—" : string.Join(" ", flags);
    }

    private static List<string> BuildEditor(
        Trigger trigger,
        string setName,
        IReadOnlyList<string> routeTargets,
        ScreenFocus cursor,
        int index,
        int width = ColumnWidth,
        int height = 0,
        Rgb? plane = null,
        IReadOnlyList<string>? recent = null)
    {
        var name = cursor.EditOn(0, index, NameField);
        var set = cursor.EditOn(0, index, SetField);
        var pattern = cursor.EditOn(0, index, PatternField);
        var route = cursor.EditOn(0, index, RouteField);
        var foreground = cursor.EditOn(0, index, ForegroundField);
        var background = cursor.EditOn(0, index, BackgroundField);
        var attributes = cursor.EditOn(0, index, AttributesField);
        var rewrite = cursor.EditOn(0, index, RewriteField);
        var response = cursor.EditOn(0, index, ResponseField);
        var script = cursor.EditOn(0, index, ScriptField);
        var match = cursor.EditOn(0, index, MatchTypeField);
        var sound = cursor.EditOn(0, index, SoundField);

        // What the live test and the regex line read: the buffers while they are open, so both follow the
        // keystroke rather than the last commit.
        var matchType = match is { } typing && TriggerPatterns.Parse(typing.Text) is { } typed
            ? typed
            : trigger.MatchType;
        var patternText = pattern?.Text ?? trigger.Pattern;

        // While the route field is open the radios follow the *buffer*, not config, so ↑↓ visibly move
        // the dot before anything is committed — the buffer is what ⏎ would write.
        var currentRoute = route?.Text ?? Route(trigger);

        // The name leads the editor because it leads the row's fields: ⏎ on a rule opens it here, which
        // is also where a rule created by [+ trigger] lands ready to be called something.
        var lines = new List<string>
        {
            "[dim]name[/]",
            $"  {ScreenChrome.Field(Escape(trigger.Name), name)}",
            string.Empty,

            // Which set owns the rule, drawn immediately under the name because the two together are
            // what identify it: the list is flattened across every set, so "the rule called page" is
            // only half an answer. Committing it *moves* the rule (ScreenLists.Owner) and takes the
            // cursor with it, which is the only way a rule created in the wrong set can be put right.
            "[dim]set[/]",
            $"  {ScreenChrome.Field($"[{Value}]{Escape(setName)}[/]", set)}",
            string.Empty,

            // How the pattern is read, in plain words, on the heading row itself and so before the pattern
            // — a player who has never written a regex meets the three kinds they can use first. It costs
            // no row: this pane already runs to the height of a 24-row terminal. The raw regex is still
            // drawn, under a plain pattern, so nothing that was visible before is hidden now.
            $"[dim]match pattern[/]  {ScreenChrome.Field($"[{Value}]{Escape(TriggerPatterns.Describe(trigger.MatchType))}[/]", match)}",
            $"  {ScreenChrome.Field(Escape(trigger.Pattern), pattern)}",
        };

        if (matchType != TriggerMatchType.Regex)
        {
            lines.Add(RegexRow(matchType, patternText, width));
        }

        if (recent is not null)
        {
            lines.AddRange(TestRows(recent, matchType, patternText, trigger.CaseSensitive, width));
        }

        lines.AddRange(new[]
        {
            string.Empty,
            // The caption is here as well as over the actions section because the route expands captures
            // too: "Channel $1" against ^<(.+?)> is one rule feeding a pane per channel, and a reader who
            // has only seen the caption below would have no reason to try it here.
            Heading("route to", route, ScreenChrome.ReadOnly("· $1..$9 insert captures")),

            // The window is a name you type, not one of a fixed set — the spawn windows that exist
            // are defined by what routes to them, so a closed list could only ever re-use one. It is
            // therefore drawn as an editable value like every other row in this pane rather than as a
            // radio group: the group cost five rows, was the only control here shaped differently
            // from its neighbours, and could not show a name being typed for the first time without a
            // row invented for the purpose. The windows already in use are listed beneath it while the
            // field is open (ScreenChrome.Choices, applied to this whole column at the end) — which is
            // what a radio group was really offering, without pretending the set is closed.
            $"  {ScreenChrome.Field(Escape(currentRoute), route)}",
        });

        var fg = trigger.Actions.HighlightForeground;
        var bg = trigger.Actions.HighlightBackground;
        var attrs = trigger.Actions.AddAttributes;

        // What the swatch rows add up to is a caption on the section that owns them, not a fourth
        // checkbox under it. It was drawn as one, which made it look like a fourth thing to press: the
        // cursor cannot land on it, Space does nothing to it, and it sat *below* the two rows it is
        // derived from, so it read as a cause rather than the effect it is. The caption says the same
        // thing, above the rows that decide it, in a shape nothing offers to press.
        //
        // Attributes belong to this section rather than one of their own because TriggerEngine restyles
        // a matched region through a single path for colours and attributes alike — and while the
        // caption only knew about colours it flatly lied about a bold-only rule.
        lines.Add(string.Empty);
        lines.Add(Heading("highlight", foreground ?? background ?? attributes, HighlightCaption(fg, bg, attrs)));
        lines.Add(HighlightRow("fg", fg, foreground, plane));
        lines.Add(HighlightRow("bg", bg, background, plane));
        lines.Add(AttributeRow(attrs, attributes));
        lines.AddRange(AttributeLegend(attributes?.Text ?? ScreenField.FormatFlags(attrs)));

        // The three action templates. They are one section because they are the three things a rule can
        // *do* to a line beyond recolouring it, and they are not exclusive — a rule may gag a line,
        // answer it and call a script off the same match.
        lines.Add(string.Empty);
        lines.Add(Heading("actions", null, ScreenChrome.ReadOnly("· $1..$9 insert captures")));
        lines.Add(ActionRow("rewrite", trigger.Actions.Rewrite, rewrite));
        lines.Add(ActionRow("respond", trigger.Actions.SendResponse, response));
        lines.Add(ActionRow("script", trigger.Actions.ScriptCallback, script));
        lines.Add(ActionRow("sound", trigger.Actions.Sound, sound));
        lines.Add(string.Empty);

        // The four rows below are real booleans on the trigger, and are the editor pane's navigable
        // rows in this order.
        lines.Add(ScreenChrome.Cursor(Checkbox("gag line", trigger.Actions.Gag), cursor.IsOn(1, 0), width));
        lines.Add(ScreenChrome.Cursor(
            Checkbox("stop processing", trigger.StopProcessing), cursor.IsOn(1, 1), width));
        lines.Add(ScreenChrome.Cursor(
            Checkbox("case sensitive", trigger.CaseSensitive), cursor.IsOn(1, 2), width));
        lines.Add(ScreenChrome.Cursor(
            Checkbox("alert me when away", trigger.Actions.Alert), cursor.IsOn(1, 3), width));

        // A pane too short for every row even without its blanks (24 rows, with the sound row) draws the set on its
        // heading's row, as the match kind is: one row given back, and only where it is needed, so a taller pane is as it was.
        if (height > 0 && lines.Count(l => l.Length > 0) > height && lines.IndexOf("[dim]set[/]") is var heading and >= 0)
        {
            lines[heading] = $"[dim]set[/]  {lines[heading + 1].TrimStart()}";
            lines.RemoveAt(heading + 1);
        }

        // Compacted before the dropdown is laid over it, not after: the overlay replaces rows by index,
        // so dropping a blank underneath it afterwards would slide the list off the field it belongs to.
        ScreenChrome.Compact(lines, height);

        // Four of this pane's nine fields know values worth listing — the route, both highlight colours
        // and the script callback — and all four get the same drawn list, over the rows beside them.
        return ScreenChrome.Choices(lines, cursor.Edit, width);
    }

    /// <summary>
    /// The regex a plain-language pattern compiles to, drawn under it: it is what the engine will run, and
    /// a player outgrowing the plain kinds learns the syntax from the rules they already wrote.
    /// </summary>
    private static string RegexRow(TriggerMatchType type, string pattern, int width)
    {
        const string Label = "  regex ";
        var regex = TriggerPatterns.ToRegex(type, pattern);
        return $"[dim]{Label}[/]{ScreenChrome.ReadOnly(Fit(regex, width - Label.Length - 2))}";
    }

    /// <summary>
    /// The live test: how many of the recent lines the pattern matches, and the newest few of them with the
    /// match marked. It is always <see cref="TestSampleRows"/> + 1 rows, whatever the pattern does, so typing
    /// never moves the rows below it — and a pattern that does not parse yet is a state written in the
    /// muted ink, not a warning: a regex is unparseable most of the time it is being typed.
    /// </summary>
    internal static List<string> TestRows(
        IReadOnlyList<string> recent, TriggerMatchType type, string pattern, bool caseSensitive, int width)
    {
        ArgumentNullException.ThrowIfNull(recent);

        var result = TriggerPreview.Run(recent, type, pattern, caseSensitive);
        var room = Math.Max(8, width - 8);
        string caption;
        if (result.Problem is { } problem)
        {
            caption = "· not a pattern yet: " + problem;
        }
        else if (result.Tested == 0)
        {
            caption = "· no output held yet to try it on";
        }
        else
        {
            var held = result.Tested.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            var count = result.Matched.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            caption = result.Matched == 0
                ? $"· none of the last {held} lines match"
                : $"· {count} of the last {held} lines match";
        }

        var rows = new List<string> { $"[dim]test[/]  {ScreenChrome.ReadOnly(Fit(caption, room))}" };
        foreach (var sample in result.Samples)
        {
            rows.Add("  " + Sample(sample.Text, sample.MatchStart, sample.MatchLength, Math.Max(8, width - 4)));
        }

        while (rows.Count < TestSampleRows + 1)
        {
            // A space, not empty: ScreenChrome.Compact drops empty rows, and these are reserved.
            rows.Add(" ");
        }

        return rows;
    }

    /// <summary>
    /// One matching line, cut to <paramref name="width"/> around its match so the match is always on
    /// screen, with the matched run in the accent — the search surface's way of saying why a row is listed.
    /// </summary>
    internal static string Sample(string text, int start, int length, int width)
    {
        const string Ellipsis = "…";
        var from = 0;
        if (text.Length > width)
        {
            // Lead in with a few cells of context before the match, and never leave slack at the end.
            from = Math.Clamp(start - 6, 0, Math.Max(0, text.Length - width + Ellipsis.Length));
        }

        var head = from > 0 ? Ellipsis : string.Empty;
        var room = width - head.Length;
        var take = Math.Min(text.Length - from, room);
        var tail = string.Empty;
        if (from + take < text.Length)
        {
            take = Math.Max(0, room - Ellipsis.Length);
            tail = Ellipsis;
        }

        var shown = text.Substring(from, take);
        var hitStart = Math.Clamp(start - from, 0, shown.Length);
        var hitEnd = Math.Clamp(start + length - from, hitStart, shown.Length);
        return $"[dim]{head}[/]{Escape(shown[..hitStart])}[bold {Accent}]{Escape(shown[hitStart..hitEnd])}[/]"
            + $"{Escape(shown[hitEnd..])}[dim]{tail}[/]";
    }

    /// <summary>Text cut to <paramref name="width"/> cells with an ellipsis.</summary>
    private static string Fit(string text, int width) =>
        width <= 1 || text.Length <= width ? text : string.Concat(text.AsSpan(0, width - 1), "…");

    /// <summary>A checkbox row in the editor pane, checked in the accent and unchecked dim.</summary>
    private static string Checkbox(string label, bool value) =>
        value ? $"[{Accent}][[x]][/] {Escape(label)}" : $"[dim][[ ]] {Escape(label)}[/]";

    /// <summary>
    /// A section label, carrying the open field's rejection message when there is one — and otherwise
    /// an optional caption summarising what the rows beneath it come to. A radio group and a pair of
    /// swatches have nowhere sensible to put an error inline, so it hangs off the heading the group
    /// belongs to; an error displaces the caption, because a refused value is the more urgent of the
    /// two and they occupy the same cells.
    /// </summary>
    private static string Heading(string label, ScreenFieldEdit? edit, string? caption = null)
    {
        if (edit?.Error is { } error)
        {
            return $"[dim]{label}[/]  [{Warn}]▲ {Escape(error)}[/]";
        }

        return caption is null ? $"[dim]{label}[/]" : $"[dim]{label}[/]  {caption}";
    }

    /// <summary>
    /// What the section's rows amount to, read out beside its heading: whether a matching line gets
    /// restyled at all. Muted rather than accented, because it reports the state of the rows below it
    /// and cannot itself be changed — the same treatment every other readout on these screens gets (see
    /// <see cref="ScreenChrome.ReadOnly"/>).
    /// <para>
    /// Attributes are read here as well as the colours, because the engine restyles on either. Left to
    /// the colours alone, a rule that only bolds its match would have been captioned "left alone" while
    /// visibly bolding every line it matched.
    /// </para>
    /// </summary>
    private static string HighlightCaption(
        TerminalColor? foreground, TerminalColor? background, TextAttributes attributes)
    {
        if (foreground is not null || background is not null)
        {
            return ScreenChrome.ReadOnly("· matching lines are recoloured");
        }

        return attributes != TextAttributes.None
            ? ScreenChrome.ReadOnly("· matching text is restyled")
            : "[dim]· matching lines are left alone[/]";
    }

    /// <summary>
    /// A highlight swatch and the colour it is set to, drawn as a field so an open picker shows its
    /// buffer and caret here. An unset colour gets a hollow swatch rather than none at all, so the row
    /// is visibly a place a colour goes.
    /// </summary>
    /// <remarks>
    /// <paramref name="plane"/> is the pane plane this colour will actually be painted on, when the
    /// caller knows the theme. The swatch is drawn in the colour <em>as the pane will show it</em> —
    /// through the same legibility floor <c>MarkupFormatter</c> applies — because a picker that shows
    /// one colour while the output shows another is a picker that lies, and this screen has exactly one
    /// job. Null keeps the raw colour, which is what a unit test with no theme wants.
    /// </remarks>
    private static string HighlightRow(
        string label, TerminalColor? colour, ScreenFieldEdit? edit, Rgb? plane)
    {
        var swatch = colour is { } set ? $"[{Painted(set, plane)}]████[/]" : $"[{Rule}]░░░░[/]";
        var name = ScreenColours.Format(colour);
        var display = colour is null ? $"[dim]{name}[/]" : $"[{Value}]{Escape(name)}[/]";
        return $"  {swatch} {PadVisible(label, HighlightLabelWidth)} {ScreenChrome.Field(display, edit)}";
    }

    /// <summary>
    /// A highlight colour's markup hex as the output pane will paint it: the colour resolved, then held
    /// to <see cref="Contrast.Floor"/> against <paramref name="plane"/>.
    /// </summary>
    private static string Painted(TerminalColor colour, Rgb? plane)
    {
        var hex = ScreenColours.Hex(colour, Accent);
        if (plane is not { } surface || !hex.StartsWith('#'))
        {
            return hex;
        }

        var rgb = new Rgb(
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16));
        return Contrast.Legible(rgb, surface).ToHex();
    }

    /// <summary>
    /// The attributes value, drawn in the same <c>swatch label value</c> shape as the two colours it
    /// sits under — one field well, because it is one setting, however many booleans it packs. Its
    /// swatch is filled or hollow on the same rule as theirs: something is added to the match, or
    /// nothing is.
    /// </summary>
    private static string AttributeRow(TextAttributes attributes, ScreenFieldEdit? edit)
    {
        var swatch = attributes == TextAttributes.None ? $"[{Rule}]░░░░[/]" : $"[{Accent}]▚▚▚▚[/]";
        var spec = ScreenField.FormatFlags(attributes);
        var display = attributes == TextAttributes.None
            ? $"[dim]{Escape(spec)}[/]"
            : $"[{Value}]{Escape(spec)}[/]";
        return $"  {swatch} {PadVisible("attrs", HighlightLabelWidth)} {ScreenChrome.Field(display, edit)}";
    }

    /// <summary>
    /// The whole attribute vocabulary, wrapped over as many rows as it takes, each name lit when it is
    /// in <paramref name="spec"/> and muted when it isn't.
    /// <para>
    /// This is the "row of checkboxes" the setting really is, and it is drawn rather than navigated
    /// deliberately. Eight <see cref="ScreenToggle"/> rows would be eight cursor stops for a setting
    /// most rules never touch, burying the three flags below them; and a <see cref="ScreenRow"/> holds
    /// at most one checkbox, so a *horizontal* row of them could never be one navigable row anyway. As
    /// a legend it does the one job the field cannot: it says what the legal words are, so nobody has
    /// to type into <c>attrs</c> blind.
    /// </para>
    /// <para>
    /// It follows the <em>buffer</em> while the field is open, exactly as the route radios do — a
    /// legend that only moved on ⏎ would look inert for precisely as long as it was being used.
    /// </para>
    /// </summary>
    private static IEnumerable<string> AttributeLegend(string spec)
    {
        // Column widths, not one width for all: "strikethrough" is thirteen cells and padding every
        // name to it would push the legend past the editor column at the widths this screen is used at.
        var widths = new int[AttributesPerRow];
        for (var i = 0; i < AttributeNames.Count; i++)
        {
            widths[i % AttributesPerRow] = Math.Max(widths[i % AttributesPerRow], AttributeNames[i].Length);
        }

        for (var start = 0; start < AttributeNames.Count; start += AttributesPerRow)
        {
            var cells = new List<string>(AttributesPerRow);
            for (var i = start; i < Math.Min(start + AttributesPerRow, AttributeNames.Count); i++)
            {
                var name = AttributeNames[i];
                var padded = name.PadRight(widths[i % AttributesPerRow]);
                cells.Add(ScreenField.FlagIsListed(spec, name)
                    ? $"[{Accent}]✓{padded}[/]"
                    : $"[dim]·{padded}[/]");
            }

            yield return "       " + string.Join(" ", cells).TrimEnd();
        }
    }

    /// <summary>
    /// One of the three action templates: its label, then its value in a field well — or a muted
    /// <c>(off)</c> in that same well when nothing is set. The well stays either way, because the row is
    /// still a place a value goes; what changes is that the screen says, in words, that this rule does
    /// not rewrite / does not answer / calls nothing, which is a different state from a template that
    /// happens to be empty (see <see cref="ScreenField.Template"/>, which stores blank as null).
    /// </summary>
    private static string ActionRow(string label, string? value, ScreenFieldEdit? edit)
    {
        var display = string.IsNullOrEmpty(value)
            ? $"[dim]{OffLabel}[/]"
            : $"[{Value}]{Escape(value)}[/]";
        return $"  {PadVisible(label, ActionLabelWidth)} {ScreenChrome.Field(display, edit)}";
    }
}
