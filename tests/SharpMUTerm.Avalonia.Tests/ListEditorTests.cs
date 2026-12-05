using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SharpMUTerm.Client.Contributions;
using SharpMUTerm.Client.Settings;
using SharpMUTerm.Core.Automation;
using SharpMUTerm.Core.Configuration;
using SharpMUTerm.Core.Media;
using SharpMUTerm.Core.Packages;

namespace SharpMUTerm.Avalonia.Tests;

/// <summary>
/// The settings window's list sections (F2, F3, F4, F6): a master-detail editor whose detail is one control per
/// declared item field, whose buttons add, duplicate, delete and reorder through the form's one commit, which
/// refuses a package's set and offers to copy it, and whose F2 page runs the live test over recent output.
/// </summary>
[NotInParallel]
public class ListEditorTests
{
    private sealed class Harness
    {
        public Harness()
        {
            Config.TriggerSets.Clear();
            Config.TriggerSets.Add(Own);
            Config.Packages = [new InstalledPackage(new PackageManifest { Id = "pack", Name = "Pack", Version = "1.0.0" }, [Package])];
        }

        public AppConfiguration Config { get; } = new();

        public TriggerSet Own { get; } = new()
        {
            Name = "public",
            Triggers =
            {
                new Trigger { Name = "xp", Pattern = "You gain * experience", MatchType = TriggerMatchType.Wildcard },
                new Trigger { Name = "tell", Pattern = "tells you" },
            },
        };

        public TriggerSet Package { get; } = new() { Name = "combat", Triggers = { new Trigger { Name = "theirs", Pattern = "x" } } };

        public int Commits { get; set; }

        public List<string> Played { get; } = new();

        public SettingsForm Form(string initial, object? item = null)
        {
            SettingsForm? form = null;
            var context = new SettingsContext(
                ["Chat"],
                ["You gain 40 experience points.", "A guard nods.", "You gain 7 experience points."],
                _ => null,
                ["F10", "F11", "F12"]);
            form = new SettingsForm(
                BuiltInSettings.All,
                Config,
                change =>
                {
                    change();
                    Commits++;
                    form!.NotifyChanged();
                },
                _ => { },
                initial,
                isDark: true,
                context: context,
                item: item)
            {
                PlaySound = Played.Add,
            };
            return form;
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Test]
    public async Task EachListPageDrawsOneControlPerDeclaredItemField()
    {
        foreach (var section in new[] { BuiltInSettings.Triggers, BuiltInSettings.Aliases, BuiltInSettings.Timers })
        {
            var harness = new Harness();
            harness.Own.Aliases.Add(new Alias { Name = "a", Pattern = "^a$", Substitution = "look" });
            harness.Own.Timers.Add(new TimerDefinition { Name = "t", Command = "look" });
            var (shown, controls) = await Run(harness, section.Id, window =>
                (window.ShownFields.ToArray(), window.FieldControls.Keys.ToArray()));

            var declared = section.Collection!.Fields.Select(f => f.Id).ToArray();
            await Assert.That(shown).IsEquivalentTo(declared);
            await Assert.That(controls.Except([section.Collection.EnabledField])).IsEquivalentTo(declared.Except([section.Collection.EnabledField]));
        }
    }

    [Test]
    public async Task TheButtonsAddDuplicateMoveAndDeleteThroughTheCommit()
    {
        var harness = new Harness();
        var own = harness.Own;
        var xp = own.Triggers[0];
        var (afterAdd, afterDuplicate, afterMove, afterDelete) = await Run(harness, "triggers", window =>
        {
            var editor = window.ListEditor!;
            editor.Choose(xp);

            Click(editor.AddButton);
            Dispatcher.UIThread.RunJobs();
            var added = own.Triggers.Count;

            editor.Choose(xp);
            Click(editor.DuplicateButton);
            Dispatcher.UIThread.RunJobs();
            var duplicated = own.Triggers.Select(t => t.Name).ToArray();

            editor.Choose(xp);
            Click(editor.DownButton);
            Dispatcher.UIThread.RunJobs();
            var moved = own.Triggers.IndexOf(xp);

            Click(editor.DeleteButton);
            Dispatcher.UIThread.RunJobs();
            return (added, duplicated, moved, own.Triggers.Contains(xp));
        });

        await Assert.That(afterAdd).IsEqualTo(3);
        await Assert.That(afterDuplicate.Take(2)).IsEquivalentTo(new[] { "xp", "xp copy" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(afterMove).IsEqualTo(1);
        await Assert.That(afterDelete).IsFalse();
        await Assert.That(harness.Commits).IsEqualTo(4);
    }

    [Test]
    public async Task APackagesRuleIsReadOnlyAndItsSetCanBeCopiedToEdit()
    {
        var harness = new Harness();
        var theirs = harness.Package.Triggers[0];
        var (enabledControls, rowEnabled, copies) = await Run(harness, "triggers", window =>
        {
            var editor = window.ListEditor!;
            editor.Choose(theirs);
            var controls = editor.FieldControls.Values.Count(c => c.IsEnabled);
            var row = editor.Rows.Single(r => ReferenceEquals(r.Item, theirs)).Enabled.IsEnabled;
            Click(editor.DeleteButton);
            Dispatcher.UIThread.RunJobs();
            var buttons = editor.CopyButtons.Count;
            Click(editor.CopyButtons.Single());
            Dispatcher.UIThread.RunJobs();
            return (controls, row, buttons);
        });

        await Assert.That(enabledControls).IsEqualTo(0);
        await Assert.That(rowEnabled).IsFalse();
        await Assert.That(copies).IsEqualTo(1);
        await Assert.That(harness.Package.Triggers.Single()).IsSameReferenceAs(theirs).Because("nothing deleted it");
        await Assert.That(harness.Config.TriggerSets.Count).IsEqualTo(2);
        await Assert.That(harness.Config.TriggerSets[1].Triggers.Single().Name).IsEqualTo("theirs");
        await Assert.That(harness.Commits).IsEqualTo(1);
    }

    /// <summary>
    /// Each set is a heading over its items that says how many it holds, in the words the cell screens' set band
    /// says (<see cref="SetHeading.Count"/>), an empty set included; nothing is listed under an empty set besides.
    /// </summary>
    [Test]
    public async Task EachSetIsAHeadingThatCountsItsItemsInTheCellsWords()
    {
        var harness = new Harness();
        harness.Config.TriggerSets.Add(new TriggerSet { Name = "Combat" });
        var headings = await Run(harness, "triggers", window => window.ListEditor!.SetHeadings.ToArray());

        await Assert.That(headings).IsEquivalentTo(
            new[] { "public, 2 triggers", "Combat, no triggers", "combat · Pack, 1 trigger" },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(SetHeading.Count(2, "trigger", "triggers")).IsEqualTo("2 triggers");
    }

    [Test]
    public async Task TheLiveTestListsTheMatchingLinesWithTheMatchMarked()
    {
        var harness = new Harness();
        var (lines, marked) = await Run(harness, "triggers", window =>
        {
            var editor = window.ListEditor!;
            editor.Choose(harness.Own.Triggers[0]);
            var blocks = editor.PreviewLines;
            var bold = blocks.Skip(1)
                .Select(b => b.Inlines?.OfType<Run>().FirstOrDefault(r => r.FontWeight == global::Avalonia.Media.FontWeight.Bold)?.Text)
                .ToArray();
            return (blocks.Select(b => b.Text ?? string.Concat(b.Inlines!.OfType<Run>().Select(r => r.Text))).ToArray(), bold);
        });

        await Assert.That(lines[0]).Contains("matches 2 of the last 3");
        await Assert.That(lines.Skip(1).Count()).IsEqualTo(2);
        await Assert.That(marked).All().Satisfy(m => m!.StartsWith("You gain", StringComparison.Ordinal), m => m.IsTrue());
    }

    [Test]
    public async Task PlayAfterARefusedSoundPlaysNothing_ThenPlaysTheSoundTheRuleKept()
    {
        var harness = new Harness();
        var file = Path.Combine(Path.GetTempPath(), $"sharpmuterm-play-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(file, [0x52, 0x49, 0x46, 0x46]);
        harness.Own.Triggers[0].Actions.Sound = file;
        try
        {
            var (afterRefusal, afterRetry, kept) = await Run(harness, "triggers", window =>
            {
                window.ListEditor!.Choose(harness.Own.Triggers[0]);
                Dispatcher.UIThread.RunJobs();
                var controls = window.GetVisualDescendants().OfType<Control>().ToArray();
                var box = controls.OfType<ComboBox>().Single(b => global::Avalonia.Automation.AutomationProperties.GetName(b) == "sound");
                var play = controls.OfType<Button>().Single(b => global::Avalonia.Automation.AutomationProperties.GetName(b) == "Play the sound");

                box.Text = Path.Combine(Path.GetTempPath(), $"sharpmuterm-gone-{Guid.NewGuid():N}.wav");
                Click(play);
                var refused = harness.Played.ToArray();
                Click(play);
                return (refused, harness.Played.ToArray(), harness.Own.Triggers[0].Actions.Sound);
            });

            await Assert.That(afterRefusal).IsEmpty();
            await Assert.That(kept).IsEqualTo(file);
            await Assert.That(afterRetry).IsEquivalentTo(new[] { file });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task TheSoundFieldListsTheBuiltInSoundsAndAPickIsKeptAndPlayed()
    {
        var harness = new Harness();
        var (listed, kept, played) = await Run(harness, "triggers", window =>
        {
            window.ListEditor!.Choose(harness.Own.Triggers[0]);
            Dispatcher.UIThread.RunJobs();
            var controls = window.GetVisualDescendants().OfType<Control>().ToArray();
            var box = controls.OfType<ComboBox>().Single(b => global::Avalonia.Automation.AutomationProperties.GetName(b) == "sound");
            var play = controls.OfType<Button>().Single(b => global::Avalonia.Automation.AutomationProperties.GetName(b) == "Play the sound");

            box.SelectedItem = "glass_002";
            Dispatcher.UIThread.RunJobs();
            Click(play);
            return (box.ItemsSource!.Cast<string>().ToArray(), harness.Own.Triggers[0].Actions.Sound, harness.Played.ToArray());
        });

        await Assert.That(listed).IsEquivalentTo(BuiltInSounds.Names);
        await Assert.That(kept).IsEqualTo("glass_002");
        await Assert.That(played).IsEquivalentTo(new[] { "glass_002" });
    }

    [Test]
    public async Task AFormOpenedOnARuleSelectsIt()
    {
        var harness = new Harness();
        var tell = harness.Own.Triggers[1];
        var (selected, row) = await Run(harness, "triggers", window =>
            (window.ListEditor!.SelectedItem, (window.ListEditor.List.SelectedItem as ListBoxItem)?.Tag), tell);

        await Assert.That(selected).IsSameReferenceAs(tell);
        await Assert.That(row).IsSameReferenceAs(tell);
    }

    [Test]
    public async Task AListKeepsItsSelectionAcrossASectionSwitchAndAReopen()
    {
        var harness = new Harness();
        harness.Config.TriggerSets[0].Aliases.Add(new Alias { Name = "n", Pattern = "n" });
        var kept = new Dictionary<string, object>(StringComparer.Ordinal);
        var tell = harness.Own.Triggers[1];
        var (afterSwitch, afterReopen) = await TerminalViewTests.Session.Dispatch(() =>
        {
            static void Pick(SettingsWindow window, string id)
            {
                window.SectionList.SelectedItem = window.SectionList.Items.OfType<ListBoxItem>().First(i => Equals(i.Tag, id));
                Dispatcher.UIThread.RunJobs();
            }

            var form = new SettingsForm(BuiltInSettings.All, harness.Config, c => c(), _ => { }, "triggers", isDark: true) { Selections = kept };
            var window = new SettingsWindow(form);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.ListEditor!.Choose(tell);
            Pick(window, "aliases");
            Pick(window, "triggers");
            var switched = window.ListEditor!.SelectedItem;
            window.Close();

            // A new window, on a new form, as F2 opens one: the run's memory brings it back to the same rule.
            var again = new SettingsWindow(new SettingsForm(BuiltInSettings.All, harness.Config, c => c(), _ => { }, "triggers", isDark: true) { Selections = kept });
            again.Show();
            Dispatcher.UIThread.RunJobs();
            var reopened = again.ListEditor!.SelectedItem;
            again.Close();
            return (switched, reopened);
        }, CancellationToken.None);

        await Assert.That(afterSwitch).IsSameReferenceAs(tell);
        await Assert.That(afterReopen).IsSameReferenceAs(tell);
    }

    [Test]
    public async Task TheSearchFindsAnItemFieldAndShowsOnlyIt()
    {
        var harness = new Harness();
        var shown = await Run(harness, "text", window =>
        {
            window.SearchBox.Text = "gag line";
            Dispatcher.UIThread.RunJobs();
            return (window.ShownSection, window.ShownFields.ToArray());
        });

        await Assert.That(shown.ShownSection).IsEqualTo("triggers");
        await Assert.That(shown.Item2).Contains("gag");
        await Assert.That(shown.Item2).DoesNotContain("pattern");
    }

    [Test]
    public async Task PlusSetMakesASetUsedByTheCharacterInFrontAndOpensItsPage()
    {
        var harness = new Harness();
        var corvid = new CharacterDefinition { Name = "Corvid" };
        harness.Config.Worlds = [new WorldDefinition { Name = "Aetherfall", Host = "a.example", Characters = { corvid } }];
        var (shown, sets) = await RunWith(harness, "triggers", corvid, window =>
        {
            var editor = window.ListEditor!;
            Click(editor.NewSetButton);
            Dispatcher.UIThread.RunJobs();
            return (editor.ShownSet?.Name, harness.Config.TriggerSets.Select(s => s.Name).ToArray());
        });

        await Assert.That(shown).IsEqualTo(TriggerSetEditing.NewSetName);
        await Assert.That(sets).Contains(TriggerSetEditing.NewSetName);
        await Assert.That(corvid.TriggerSets).IsEquivalentTo(new[] { TriggerSetEditing.NewSetName });
    }

    [Test]
    public async Task TheSetPageRenamesTicksUsersAndDeletes()
    {
        var harness = new Harness();
        var corvid = new CharacterDefinition { Name = "Corvid", TriggerSets = ["public"] };
        var wren = new CharacterDefinition { Name = "Wren" };
        harness.Config.Worlds = [new WorldDefinition { Name = "Aetherfall", Host = "a.example", Characters = { corvid, wren } }];
        var (users, renamed, after) = await RunWith(harness, "triggers", corvid, window =>
        {
            var editor = window.ListEditor!;
            editor.ChooseSet(harness.Own);
            Dispatcher.UIThread.RunJobs();
            var users = editor.SetUserBoxes.Select(u => (u.User.Character.Name, u.Box.IsChecked == true)).ToArray();

            editor.SetNameBox!.Text = "Channels";
            editor.SetNameBox.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Enter, Source = editor.SetNameBox });
            Dispatcher.UIThread.RunJobs();
            var renamed = (harness.Own.Name, corvid.TriggerSets.ToArray());

            editor.SetUserBoxes.Single(u => u.User.Character == wren).Box.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Click(editor.SetDeleteButton!);
            Dispatcher.UIThread.RunJobs();
            Click(editor.SetDeleteButton!);
            Dispatcher.UIThread.RunJobs();
            return (users, renamed, (harness.Config.TriggerSets.Count, wren.TriggerSets.Count, corvid.TriggerSets.Count));
        });

        await Assert.That(users).IsEquivalentTo(new[] { ("Corvid", true), ("Wren", false) });
        await Assert.That(renamed.Name).IsEqualTo("Channels");
        await Assert.That(renamed.Item2).IsEquivalentTo(new[] { "Channels" });
        await Assert.That(after).IsEqualTo((0, 0, 0));
    }

    [Test]
    public async Task ARuleInASetNobodyUsesSaysSo()
    {
        var harness = new Harness();
        harness.Config.Worlds = [new WorldDefinition { Name = "Aetherfall", Host = "a.example", Characters = { new CharacterDefinition { Name = "Corvid" } } }];
        var text = await Run(harness, "triggers", window =>
        {
            window.ListEditor!.Choose(harness.Own.Triggers[0]);
            Dispatcher.UIThread.RunJobs();
            return string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        });

        await Assert.That(text).Contains("No character uses public");
    }

    private static Task<T> RunWith<T>(Harness harness, string initial, CharacterDefinition character, Func<SettingsWindow, T> body) =>
        TerminalViewTests.Session.Dispatch(() =>
        {
            SettingsForm? form = null;
            form = new SettingsForm(
                BuiltInSettings.All,
                harness.Config,
                change =>
                {
                    change();
                    form!.NotifyChanged();
                },
                _ => { },
                initial,
                isDark: true,
                character: character);
            var window = new SettingsWindow(form);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                return body(window);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private static Task<T> Run<T>(Harness harness, string initial, Func<SettingsWindow, T> body, object? item = null) =>
        TerminalViewTests.Session.Dispatch(() =>
        {
            var window = new SettingsWindow(harness.Form(initial, item));
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                return body(window);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
