// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ObjectVariantTests
{
    static readonly ModFeature Yard = new ModFeature("yard"),
        Depot = new ModFeature("depot"),
        Large = new ModFeature("station", "large");
    static readonly ModFeature[] Base = Array.Empty<ModFeature>(),
        ForYard =  { Yard },
        ForDepot =  { Depot },
        ForLarge =  { Large },
        ForYardAndDepot =  { Yard, Depot };
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Made = ModObjectTests.Id(ModObjectTests.Made),
        MadePart = ModObjectTests.PartId(ModObjectTests.Made + "/Mask");
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        First =  { 4493, 12, 5415 },
        Second =  { 4600, 12, 5500 },
        Third =  { 4700, 12, 5600 };

    public static void Run()
    {
        WhatIsChosenIsShownAndEdited();
        EveryValueBelongsToItsVariant();
        AnEditOfASharedVariantCountsForAllOfItsModFeatures();
        AnEditForOneModFeatureGivesItAVariantOfItsOwn();
        TheBaseModGetsAVariantOfItsOwn();
        AModFeatureAddedFromTheBaseModStartsWithWhatIsShown();
        RemovingAModFeatureRemovesOnlyWhatItAloneHas();
        UndoGoesBackToTheVariantThatWasEdited();
        RemoveModificationTakesAllVariants();
        AModObjectHasAPlaceForEachModFeature();
        PartsOfAModObjectApplyWithEachOfItsVariants();
        DuplicateCopiesTheShownVariantWithoutModFeatures();
        OnlyAVariantOfTheObjectCanBeChosen();
        ModificationsThatAreNotVariantsAreRefused();
        AllVariantsAreTheSameAfterSaveAndReading();
        OutsideChangesReachVariants();
        Console.WriteLine("PASS: object variants");
    }

    static Placement At(double x) => new Placement(new[] { x, 0.0, 0 }, Upright);

    static Placement At(double[] position) => new Placement(position, Upright);

    static double? Played(PatchEditingSession session, params ModFeature[] on) =>
        Played(NotNull(session.ScenePatchFileText), on);

    static double? Played(string file, params ModFeature[] on)
    {
        var scene = new Scene { Origin = 0 };
        var box = new Box { Position = new[] { 7.0, 0, 0 } };
        scene.Objects["p"] = new List<object> { box };
        var played = Play(scene, file, on);
        Assert(
            NotNull(played.Result).Outcomes.Values.All(outcome => outcome.Applied),
            "Everything that applies is applied"
        );
        return box.Active ? box.X : null;
    }

    static LoadedScenePatchFile Play(SceneTargetHandler scene, string file, params ModFeature[] on) =>
        new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "1.3.0", "game")
            .ApplyLoaded(
                new[] { LoadedMod.Read("author/pack", Store.ListedInfo, file).Following(() => ModFeaturesOn.Of(on)) },
                null
            )
            .Single();

    static (double[]? Place, bool Active) PlayedModObject(PatchEditingSession session, params ModFeature[] on)
    {
        using var world = new ModObjectTests.Loaded();
        var played = Play(world.Scene, NotNull(session.ScenePatchFileText), on);
        Assert(
            NotNull(played.Result).Outcomes.Values.All(outcome => outcome.Applied),
            "Everything that applies is applied: "
                + String.Join(" ", NotNull(played.Result).Outcomes.Values.Select(outcome => outcome.Error))
        );
        return world.ModObject is { } made ? (world.At(made), made.Active) : (null, false);
    }

    static JObject Modifications(PatchEditingSession session) =>
        (JObject)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]);

    static void Choose(PatchEditingSession session, TargetIdentity target, params ModFeature[] features)
    {
        var outcome = session.ChooseModFeatures(target, features);
        Assert(outcome.Applied, "A variant is chosen: " + outcome.Error);
        Assert(session.ModFeaturesOf(target).Chosen.SequenceEqual(features), "The session tells what is chosen");
    }

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static EditSessionWorld YardAndDepotShare()
    {
        var w = new EditSessionWorld();
        Done(w.Session.Edit(P, At(112), null), "Move");
        Done(w.Session.AddModFeature(P, Yard), "First mod feature");
        Done(w.Session.AddModFeature(P, Depot), "Second mod feature");
        return w;
    }

    static EditSessionWorld YardAndDepotDiffer()
    {
        var w = YardAndDepotShare();
        Done(w.Session.Edit(P, At(113), null), "Move for the depot");
        return w;
    }

    static void WhatIsChosenIsShownAndEdited()
    {
        var w = YardAndDepotDiffer();
        var (file, steps) = (w.Session.ScenePatchFileText, w.MapEditor.UndoGroups.Count);
        foreach (var (features, x) in new[] { (ForYard, 12), (ForDepot, 13), (Base, -93) })
        {
            Choose(w.Session, P, features);
            Assert(w.Box.X == x, "The object stands as the chosen variant has it");
            Assert(w.Session.Changes(P).Count == 0 == (features.Length == 0), "The readout is of the chosen variant");
        }
        Assert(
            w.Session.ScenePatchFileText == file && w.MapEditor.UndoGroups.Count == steps,
            "A choice changes nothing in the file and is no Undo step"
        );
        Assert(w.Session.IsChanged(P), "The object counts as changed while it is shown without changes");
        Choose(w.Session, P, Yard);
        Done(w.Session.Edit(P, At(114), null), "Move for the yard");
        Assert(
            Played(w.Session, Yard) == 114 && Played(w.Session, Depot) == 113 && Played(w.Session) == 7,
            "In play, each mod feature has its own place, and the object is as the game has it without them"
        );
    }

    static void EveryValueBelongsToItsVariant()
    {
        var link = new MilestoneLink(MilestoneMoment.Completed("m"));
        var edits = new (string Name, Func<PatchEditingSession, Outcome> Run, string Path)[]
        {
            ("place", session => session.Edit(P, At(120), null), "placement.position[0]"),
            ("disabled", session => session.Edit(P, null, false), "active"),
            ("milestone link", session => session.SetMilestoneLink(P, link), "relationships.milestoneLink"),
        };
        foreach (var (name, run, path) in edits)
        {
            var w = YardAndDepotShare();
            var before = Modifications(w.Session).Properties().Single().Value;
            Choose(w.Session, P, Yard);
            Done(run(w.Session), name);
            var variants = Modifications(w.Session).PropertyValues().ToArray();
            JToken Of(string setting) =>
                variants.Single(variant => (string?)variant.SelectToken("modFeatures[0].setting") == setting);
            Assert(variants.Length == 2, "The edit gives the yard a variant of its own: " + name);
            Assert(
                JToken.DeepEquals(Of("depot").SelectToken(path), before.SelectToken(path))
                    && !JToken.DeepEquals(Of("yard").SelectToken(path), before.SelectToken(path)),
                "Only the variant of the yard changes: " + name
            );
        }
    }

    static void AnEditOfASharedVariantCountsForAllOfItsModFeatures()
    {
        var w = YardAndDepotShare();
        Assert(
            w.Session.ModFeaturesOf(P).Variants.Single().SequenceEqual(ForYardAndDepot)
                && Modifications(w.Session).Count == 1,
            "A mod feature that is added later shares the shown variant"
        );
        Choose(w.Session, P, Yard, Depot);
        Done(w.Session.Edit(P, At(115), null), "Move for both");
        Assert(
            w.Session.ModFeaturesOf(P).Variants.Count == 1
                && Played(w.Session, Yard) == 115
                && Played(w.Session, Depot) == 115,
            "An edit of the shared entry counts for both"
        );
    }

    static void AnEditForOneModFeatureGivesItAVariantOfItsOwn()
    {
        var w = YardAndDepotShare();
        Done(w.Session.AddModFeature(P, Large), "Third mod feature");
        var shared = w.Session.ScenePatchFileText;
        var steps = w.MapEditor.UndoGroups.Count;
        Choose(w.Session, P, Depot);
        Done(w.Session.Edit(P, At(116), null), "Move for the depot");
        var split = w.Session.ScenePatchFileText;
        Assert(
            Played(w.Session, Yard) == 112 && Played(w.Session, Large) == 112 && Played(w.Session, Depot) == 116,
            "The others keep their variant"
        );
        Assert(w.MapEditor.UndoGroups.Count == steps + 1, "It is one Undo step");
        w.MapEditor.Undo();
        Assert(w.Session.ScenePatchFileText == shared && w.Box.X == 12, "Undo shares the variant again");
        w.MapEditor.Redo();
        Assert(w.Session.ScenePatchFileText == split && w.Box.X == 16, "Redo splits it again");
    }

    static void TheBaseModGetsAVariantOfItsOwn()
    {
        var w = YardAndDepotDiffer();
        Assert(!w.Session.ModFeaturesOf(P).HasBaseVariant, "The base mod starts without changes");
        Choose(w.Session, P);
        Assert(w.AtUnderlying, "The object is as it is without this mod");
        Done(w.Session.Edit(P, At(117), null), "Move for the base mod");
        Assert(w.Session.ModFeaturesOf(P).HasBaseVariant && w.Box.X == 17, "The base mod has a variant");
        Assert(
            Played(w.Session) == 117 && Played(w.Session, Yard) == 112 && Played(w.Session, Depot) == 113,
            "The base mod's variant gives way to that of a mod feature"
        );
        w.MapEditor.Undo();
        Assert(w.AtUnderlying && Played(w.Session) == 7, "Undo takes the variant of the base mod away");
        w.MapEditor.Redo();
        Done(w.Session.Edit(P, At(-93), null), "Move elsewhere for the base mod");
        Assert(Played(w.Session) == -93 && Played(w.Session, Yard) == 112, "Only the base mod changes");
    }

    static void AModFeatureAddedFromTheBaseModStartsWithWhatIsShown()
    {
        foreach (var own in new[] { false, true })
        {
            var w = YardAndDepotDiffer();
            Choose(w.Session, P);
            if (own)
                Done(w.Session.Edit(P, At(117), null), "Move for the base mod");
            Done(w.Session.AddModFeature(P, Large), "A mod feature is added while the base mod is shown");
            Assert(
                Played(w.Session, Large) == (own ? 117 : 7)
                    && Played(w.Session) == (own ? 117 : 7)
                    && Played(w.Session, Yard) == 112,
                "It starts as the base mod, and the base mod keeps its variant"
            );
            Done(w.Session.Edit(P, At(118), null), "Move for the new mod feature");
            Assert(Played(w.Session, Large) == 118 && Played(w.Session) == (own ? 117 : 7), "It has its own variant");
        }
    }

    static void RemovingAModFeatureRemovesOnlyWhatItAloneHas()
    {
        var cases = new (
            string Name,
            Action<PatchEditingSession> Prepare,
            ModFeature[] Remove,
            double?[] NoneYardDepot
        )[]
        {
            ("one with its own variant", _ => { }, ForYard, new double?[] { 7, 7, 113 }),
            (
                "one that shares",
                session =>
                {
                    Choose(session, P, Yard);
                    Done(session.AddModFeature(P, Large), "Share");
                },
                ForLarge,
                new double?[] { 7, 112, 113 }
            ),
            (
                "the last",
                session => Done(session.RemoveModFeatures(P, ForYard), "Remove the other"),
                ForDepot,
                new double?[] { 113, 113, 113 }
            ),
            (
                "the last beside a variant of the base mod",
                session =>
                {
                    Done(session.RemoveModFeatures(P, ForYard), "Remove the other");
                    Choose(session, P);
                    Done(session.Edit(P, At(117), null), "Move for the base mod");
                },
                ForDepot,
                new double?[] { 117, 117, 117 }
            ),
        };
        foreach (var (name, prepare, remove, places) in cases)
        {
            var w = YardAndDepotDiffer();
            prepare(w.Session);
            Choose(w.Session, P, remove);
            var (file, x, steps) = (w.Session.ScenePatchFileText, w.Box.X, w.MapEditor.UndoGroups.Count);
            Done(w.Session.RemoveModFeatures(P, remove), name);
            Assert(
                new[] { Played(w.Session), Played(w.Session, Yard), Played(w.Session, Depot) }.SequenceEqual(places)
                    && !w.Session.ModFeaturesOf(P).All.Contains(remove[0]),
                "What is left after removing " + name
            );
            Assert(w.MapEditor.UndoGroups.Count == steps + 1, "It is one Undo step: " + name);
            w.MapEditor.Undo();
            Assert(
                w.Session.ScenePatchFileText == file && w.Box.X == x,
                "Undo brings the variant back and shows it: " + name
            );
        }
        var both = YardAndDepotShare();
        Done(both.Session.RemoveModFeatures(P, ForYardAndDepot), "Remove a shared entry");
        Assert(Played(both.Session) == 112 && both.Box.X == 12, "After the last ones, the variant always applies");
    }

    static void UndoGoesBackToTheVariantThatWasEdited()
    {
        var w = YardAndDepotDiffer();
        Choose(w.Session, P, Yard);
        Done(w.Session.Edit(P, At(114), null), "Move for the yard");
        Choose(w.Session, P, Depot);
        w.MapEditor.Undo();
        Assert(
            w.Box.X == 12
                && w.Session.ModFeaturesOf(P).Chosen.SequenceEqual(ForYard)
                && Played(w.Session, Depot) == 113,
            "Undo shows and changes the variant that was edited"
        );
        Choose(w.Session, P);
        w.MapEditor.Redo();
        Assert(
            w.Box.X == 14 && w.Session.ModFeaturesOf(P).Chosen.SequenceEqual(ForYard) && Played(w.Session) == 7,
            "Redo does too"
        );
    }

    static void RemoveModificationTakesAllVariants()
    {
        foreach (var (name, shown) in new[] { ("a variant", ForYard), ("the base mod without changes", Base) })
        {
            var w = YardAndDepotDiffer();
            Choose(w.Session, P, shown);
            var (file, x, steps) = (w.Session.ScenePatchFileText, w.Box.X, w.MapEditor.UndoGroups.Count);
            Done(w.Session.Remove(P), "Remove modification");
            Assert(
                Modifications(w.Session).Count == 0 && w.AtUnderlying && !w.Session.IsChanged(P),
                "No variant is left: " + name
            );
            Assert(w.MapEditor.UndoGroups.Count == steps + 1, "It is one Undo step: " + name);
            w.MapEditor.Undo();
            Assert(w.Session.ScenePatchFileText == file && w.Box.X == x, "Undo brings all of them back: " + name);
            Done(
                w.Session.RemoveAll(EmptyFileChoice.Keep, w.Session.ObservedVersion),
                "Remove all modifications: " + name
            );
            Assert(Modifications(w.Session).Count == 0 && w.AtUnderlying, "It removes all variants: " + name);
            w.MapEditor.Undo();
            Assert(w.Session.ScenePatchFileText == file && w.Box.X == x, "Undo brings them back: " + name);
        }
    }

    static (ModObjectTests.Loaded World, PatchEditingSession Session, NativeMapEditor Editor) ModObject()
    {
        var world = new ModObjectTests.Loaded();
        var session = ModObjectTests.Session(world, out _, out var editor);
        Done(session.PlaceModObject(ModObjectTests.Id(ModObjectTests.Station), At(First)), "Duplicate");
        return (world, session, editor);
    }

    static void AModObjectHasAPlaceForEachModFeature()
    {
        var (world, session, editor) = ModObject();
        using var _ = world;
        Done(session.AddModFeature(Made, Yard), "First mod feature");
        Done(session.AddModFeature(Made, Depot), "Second mod feature");
        Done(session.Edit(Made, At(Second), null), "Move for the depot");
        Assert(Near(world.At(NotNull(world.ModObject)), Second), "The mod object stands at the place of the depot");
        Choose(session, Made, Yard);
        Assert(Near(world.At(NotNull(world.ModObject)), First), "And at that of the yard");
        Assert(
            PlayedModObject(session).Place == null
                && Near(NotNull(PlayedModObject(session, Yard).Place), First)
                && Near(NotNull(PlayedModObject(session, Depot).Place), Second),
            "In play it stands for each mod feature, and not without one"
        );

        Choose(session, Made);
        var unchanged = session.ScenePatchFileText;
        Assert(world.ModObject is { Active: false }, "For the base mod it isn't there, which shows as disabled");
        Assert(session.Edit(Made, null, false).Unchanged, "Disabling it there changes nothing");
        Done(session.Edit(Made, null, true), "Enable for the base mod");
        Done(session.Edit(Made, At(Third), null), "Move for the base mod");
        Assert(
            Near(NotNull(PlayedModObject(session).Place), Third)
                && PlayedModObject(session).Active
                && Near(NotNull(PlayedModObject(session, Yard).Place), First)
                && Near(NotNull(PlayedModObject(session, Depot).Place), Second),
            "The base mod has a place of its own"
        );
        var item = (JObject)NotNull(Modifications(session)["mod-object-alarka-jct-station"]);
        Assert(
            item["modFeatures"] == null,
            "The base mod's variant stands under the ID in the path, where older versions read it"
        );
        editor.Undo();
        editor.Undo();
        Assert(
            session.ScenePatchFileText == unchanged && world.ModObject is { Active: false },
            "Undo takes the variant of the base mod away"
        );

        Choose(session, Made, Yard);
        Done(session.RemoveModFeatures(Made, ForYard), "Remove the yard");
        Done(session.RemoveModFeatures(Made, ForDepot), "Remove the depot");
        Assert(
            Near(NotNull(PlayedModObject(session).Place), Second) && world.ModObject is { Active: true },
            "The last one leaves the mod object for the base mod"
        );
        editor.Undo();
        editor.Undo();
        var all = session.ScenePatchFileText;
        Done(session.Remove(Made), "Remove the mod object");
        Assert(Modifications(session).Count == 0 && world.ModObject == null, "All variants go with it");
        editor.Undo();
        Assert(
            session.ScenePatchFileText == all && Near(world.At(NotNull(world.ModObject)), First),
            "One Undo step brings all of them back"
        );
    }

    static void PartsOfAModObjectApplyWithEachOfItsVariants()
    {
        var (world, session, editor) = ModObject();
        using var _ = world;
        world.World.PartsAt[MadePart.Path] = new List<object> { NotNull(world.ModObject).Parts[0] };
        Done(session.Edit(MadePart, null, false), "Disable a part");
        Done(session.AddModFeature(Made, Yard), "First mod feature");
        Done(session.AddModFeature(Made, Depot), "Second mod feature");
        Done(session.Edit(Made, At(Second), null), "Move for the depot");
        Done(session.AddModFeature(MadePart, Yard), "The part goes with the yard only");
        Choose(session, MadePart);
        foreach (var (on, parts) in new[] { (ForYard, 2), (ForDepot, 1), (Base, 0) })
        {
            using var playing = new ModObjectTests.Loaded();
            var mod = LoadedMod
                .Read("author/pack", Store.ListedInfo, session.ScenePatchFileText)
                .Following(() => ModFeaturesOn.Of(on));
            Assert(
                ((JObject)NotNull(JObject.Parse(NotNull(mod.Json))["modifications"])).Count == parts,
                "A part applies with its own mod features, and never without the object that it belongs to"
            );
        }
        var file = session.ScenePatchFileText;
        Done(session.Remove(Made), "Remove the mod object");
        Assert(Modifications(session).Count == 0, "A part that is shown without changes goes along too");
        editor.Undo();
        Assert(session.ScenePatchFileText == file, "Undo brings the part's variant back too");
    }

    static void DuplicateCopiesTheShownVariantWithoutModFeatures()
    {
        var (world, session, _) = ModObject();
        using var __ = world;
        Done(session.AddModFeature(Made, Yard), "First mod feature");
        Done(session.AddModFeature(Made, Depot), "Second mod feature");
        Done(session.Edit(Made, At(Second), null), "Move for the depot");
        var before = Modifications(session);
        var copy = session.PlaceModObject(Made, At(Third));
        Done(copy, "Duplicate the duplicate");
        var target = NotNull(copy.Target);
        var made = Modifications(session).Properties().Single(property => before[property.Name] == null).Value;
        Assert(
            made["modFeatures"] == null
                && JToken.DeepEquals(made["source"], before.Properties().First().Value["source"])
                && !session.ModFeaturesOf(target).All.Any(),
            "The copy has the source of the original and no mod features"
        );
        Done(session.AddModFeature(target, Large), "The copy gets a mod feature");
        var after = Modifications(session);
        Assert(
            before.Properties().All(property => JToken.DeepEquals(after[property.Name], property.Value)),
            "That doesn't change the original"
        );
    }

    static void OnlyAVariantOfTheObjectCanBeChosen()
    {
        var w = YardAndDepotDiffer();
        var refused = w.Session.ChooseModFeatures(P, ForLarge);
        Assert(
            !refused.Applied && w.Session.ModFeaturesOf(P).Chosen.SequenceEqual(ForDepot),
            "A mod feature that the object doesn't go with can't be chosen"
        );
    }

    static string Item(string id, double x, string features) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
        + (features == "" ? "" : "\"modFeatures\":[" + features + "],")
        + "\"placement\":"
        + FixedPlacement(new[] { x, 0, 0 }, "[0,0,0,1]")
        + ",\"dependsOn\":[]}";

    const string YardItem = "{\"setting\":\"yard\"}",
        DepotItem = "{\"setting\":\"depot\"}";

    static void ModificationsThatAreNotVariantsAreRefused()
    {
        var cases = new (string Name, string[] Items)[]
        {
            ("two without mod features", new[] { Item("a", 101, ""), Item("b", 102, "") }),
            ("two without beside one with", new[] { Item("a", 101, ""), Item("b", 102, ""), Item("c", 103, YardItem) }),
            ("one mod feature in two", new[] { Item("a", 101, YardItem), Item("b", 102, YardItem + "," + DepotItem) }),
            (
                "one with a condition of a newer version",
                new[] { Item("a", 101, YardItem), Item("b", 102, "{\"track\":\"T1\"}") }
            ),
        };
        foreach (var (name, items) in cases)
        {
            var w = new EditSessionWorld(Doc(items));
            var file = w.Session.ScenePatchFileText;
            foreach (
                var outcome in new[]
                {
                    w.Session.Edit(P, At(120), null),
                    w.Session.Remove(P),
                    w.Session.AddModFeature(P, Large),
                    w.Session.RemoveModFeatures(P, ForYard),
                    w.Session.ChooseModFeatures(P, ForYard),
                }
            )
                Assert(
                    !outcome.Applied && outcome.Error == PatchEditingSession.SeveralModifications,
                    "The file is refused for editing: " + name + ": " + outcome.Error
                );
            Assert(w.Session.ScenePatchFileText == file, "And stays as it is: " + name);
        }
    }

    static void AllVariantsAreTheSameAfterSaveAndReading()
    {
        var w = YardAndDepotDiffer();
        Choose(w.Session, P);
        Done(w.Session.Edit(P, At(117.25), false), "Move and disable for the base mod");
        Choose(w.Session, P, Yard);
        Assert(w.Session.MinimumPatcherVersion == "1.3.0", "Variants need the version that reads them");
        Assert(w.MapEditor.Save() == null, "Save succeeds");
        Assert(w.Store.Info.Contains("crankyant/scene-patcher >=1.3.0"), "Save raises the required version");
        var saved = NotNull(w.Store.Patch);
        Assert(
            JObject.Parse(saved)["modifications"] is JObject { Count: 3 } items
                && items.PropertyValues().Count(item => item["modFeatures"] == null) == 1,
            "Each variant is a modification, and only that of the base mod names no mod feature"
        );
        var again = new EditSessionWorld(saved, w.Store.Info);
        Assert(
            again.Session.ScenePatchFileDiagnostics.Count == 0
                && again.Session.ScenePatchFileText == saved
                && !again.Session.IsDirty(false)
                && again.Session.ModFeaturesOf(P) is { HasBaseVariant: true, Chosen.Count: 0, Variants.Count: 2 },
            "Reading gives the same variants and starts with that of the base mod"
        );
        foreach (var (features, x, active) in new[] { (Base, 17.25, false), (ForYard, 12, true), (ForDepot, 13, true) })
        {
            Choose(again.Session, P, features);
            Assert(again.Box.X == x && again.Box.Active == active, "Each variant has its values");
        }
        Assert(
            !again.Session.IsDirty(false) && again.Session.ScenePatchFileText == saved,
            "A choice leaves nothing to save"
        );
    }

    static void OutsideChangesReachVariants()
    {
        foreach (var import in new[] { false, true })
        {
            var w = YardAndDepotDiffer();
            Assert(w.MapEditor.Save() == null, "Save succeeds");
            Choose(w.Session, P, Yard);
            var outside = JObject.Parse(NotNull(w.Store.Patch));
            foreach (var item in NotNull(outside["modifications"]).Values<JProperty>())
                if ((string?)NotNull(item).Value.SelectToken("modFeatures[0].setting") == "depot")
                    NotNull(NotNull(item).Value.SelectToken("placement.position[0]")).Replace(150);
            w.Store.Patch = outside.ToString();
            w.Session.CheckFileVersion();
            if (import)
            {
                Done(w.Session.OpenImport(), "Open import");
                foreach (var conflict in NotNull(w.Session.Import).Conflicts)
                    w.Session.ChooseImportVersion(conflict.Number, true);
                Done(w.Session.ApplyImport(), "Import");
            }
            else
                Done(w.Session.UseFileVersion(w.Session.ObservedVersion), "Use the file version");
            Assert(
                Played(w.Session, Yard) == 112 && Played(w.Session, Depot) == 150,
                "The change reaches the variant that isn't shown"
            );
            Choose(w.Session, P, Depot);
            Assert(w.Box.X == 50, "And the object, once it is chosen");
            var file = w.Session.ScenePatchFileText;
            w.MapEditor.Undo();
            Assert(w.Session.ScenePatchFileText == file && w.Box.X == 50, "Undo leaves what the file brought");
        }
    }
}
