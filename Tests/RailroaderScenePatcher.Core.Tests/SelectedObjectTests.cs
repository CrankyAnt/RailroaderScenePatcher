// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SelectedObjectTests
{
    static readonly ModFeature Yard = new("yard"),
        Depot = new("depot");
    static readonly ModFeature[] Default = Array.Empty<ModFeature>(),
        ForYard =  { Yard },
        ForDepot =  { Depot },
        ForYardAndDepot =  { Yard, Depot };
    static readonly TargetIdentity P = new("s", "p", "c"),
        Q = new("s", "q", "c");
    static readonly (TargetIdentity Target, InspectedTarget? Inspected)[] Both = { (P, null), (Q, null) };
    static readonly string[] Natives =  { "m", "n" },
        YardSetting =  { "yard" },
        YardTwice =  { "yard", "yard" };
    static readonly MilestoneLink Delivered = new(MilestoneMoment.Completed("M1")),
        Started = new(MilestoneMoment.Started("M1"));

    public static void Run()
    {
        OneEditGivesAllObjectsAModFeatureOrMilestoneLink();
        ARefusalForOneObjectKeepsEveryModFeatureLinkAndChoice();
        AnEditChangesEachObjectForTheChosenModFeature();
        WhatNotAllObjectsHaveIsMixed();
        OneEditChangesSeveralMapEditorObjects();
        ARefusalForOneMapEditorObjectKeepsTheOthers();
        Console.WriteLine("PASS: several selected objects");
    }

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static string Text(PatchEditingSession session) => NotNull(session.ScenePatchFileText);

    static void IsOneStep(
        PatchEditingSession session,
        NativeMapEditor history,
        string name,
        Func<Outcome> edit,
        Func<bool> holds
    )
    {
        var (before, steps) = (Text(session), history.UndoGroups.Count);
        Done(edit(), name);
        var after = Text(session);
        Assert(holds() && history.UndoGroups.Count == steps + 1, name + " changes every object in one Undo step");
        history.Undo();
        Assert(Text(session) == before, name + ", after Undo");
        history.Redo();
        Assert(Text(session) == after && holds(), name + ", after Redo");
    }

    static SelectedModFeatures Shown(PatchEditingSession session) =>
        new(Both.Select(entry => session.ModFeaturesOf(entry.Target)).ToArray());

    static void OneEditGivesAllObjectsAModFeatureOrMilestoneLink()
    {
        var w = new EditSessionWorld();
        var session = w.Session;
        void Step(string name, Func<Outcome> edit, Func<TargetIdentity, bool> holds) =>
            IsOneStep(session, w.MapEditor, name, edit, () => Both.All(entry => holds(entry.Target)));
        bool Goes(TargetIdentity target, params ModFeature[] features) =>
            session.ModFeaturesOf(target).All.SequenceEqual(features);

        Step(
            "Setting a link without mod features",
            () => session.SetMilestoneLink(Both, Delivered),
            target => MilestoneLink.Same(session.MilestoneLinkOf(target), Delivered)
        );
        Step("Adding", () => session.AddModFeature(Both, Yard), target => Goes(target, Yard));
        Done(session.AddModFeature(Q, Depot), "One object gets another mod feature");
        Step(
            "Adding what one object already has",
            () => session.AddModFeature(Both, Depot),
            target => Goes(target, Yard, Depot)
        );
        Step("Removing", () => session.RemoveModFeatures(Both, ForYard), target => Goes(target, Depot));
        Done(session.RemoveModFeatures(P, ForDepot), "One object loses its mod feature");
        Step(
            "Removing what only one object has",
            () => session.RemoveModFeatures(Both, ForDepot),
            target => Goes(target)
        );
        Done(session.SetMilestoneLink(P, null), "One object loses its link");
        Step(
            "Clearing a link that only one object has",
            () => session.SetMilestoneLink(Both, null),
            target => session.MilestoneLinkOf(target) == null
        );
        Done(session.AddModFeature(Q, Yard), "One object gets a mod feature without changes");
        Step(
            "Removing from an unchanged object",
            () => session.RemoveModFeatures(Both, ForYard),
            target => Goes(target)
        );
        Assert(!NotNull(JObject.Parse(Text(session))["modifications"]).Any(), "Nothing stays behind in the file");
    }

    static void ARefusalForOneObjectKeepsEveryModFeatureLinkAndChoice()
    {
        var edits = new (string Name, Func<PatchEditingSession, Outcome> Run)[]
        {
            ("adding a mod feature that one already has", session => session.AddModFeature(Both, Depot)),
            ("removing a mod feature", session => session.RemoveModFeatures(Both, ForYard)),
            ("setting a link", session => session.SetMilestoneLink(Both, Delivered)),
            ("disabling", session => session.SetActivity(Both, false)),
        };
        foreach (var (name, run) in edits)
        {
            var w = new EditSessionWorld();
            Done(w.Session.AddModFeature(Both, Yard), "Fixture mod feature");
            Done(w.Session.AddModFeature(P, Depot), "Fixture second mod feature");
            Done(w.Session.ChooseModFeatures(P, ForYard), "Fixture choice");
            var (text, steps) = (Text(w.Session), w.MapEditor.UndoGroups.Count);
            var other = w.Scene.Objects["q"];
            w.Scene.Objects.Remove("q");
            var refused = run(w.Session);
            w.Scene.Objects["q"] = other;
            Assert(!refused.Applied && refused.Target?.Path == "q", "The refusal names the object: " + name);
            Assert(
                Text(w.Session) == text
                    && w.MapEditor.UndoGroups.Count == steps
                    && w.Box.Active
                    && w.Session.ModFeaturesOf(P).Chosen.SequenceEqual(ForYard),
                "Nothing changes: " + name
            );
        }
    }

    static void AnEditChangesEachObjectForTheChosenModFeature()
    {
        var w = new EditSessionWorld();
        Done(w.Session.AddModFeature(Both, Yard), "First mod feature");
        Done(w.Session.AddModFeature(Both, Depot), "Second mod feature");
        Done(w.Session.ChooseModFeatures(Both, ForYard), "Choose the yard");
        IsOneStep(
            w.Session,
            w.MapEditor,
            "Disabling for the yard",
            () => w.Session.SetActivity(Both, false),
            () =>
                ((JObject)NotNull(JObject.Parse(Text(w.Session))["modifications"]))
                    .PropertyValues()
                    .Where(item => (bool?)item["active"] == false)
                    .Select(item => (string?)item.SelectToken("modFeatures[0].setting"))
                    .SequenceEqual(YardTwice)
        );
        Done(w.Session.ChooseModFeatures(Both, ForDepot), "Choose the depot");
        Assert(w.Box.Active && w.Other.Active, "The objects stay on for the depot");
    }

    static void WhatNotAllObjectsHaveIsMixed()
    {
        var w = new EditSessionWorld();
        Done(w.Session.AddModFeature(Both, Yard), "Both go with the yard");
        Done(w.Session.AddModFeature(Q, Depot), "One goes with the depot");
        var shown = Shown(w.Session);
        Assert(
            shown.All.SequenceEqual(ForYardAndDepot)
                && shown.TiedTo(ForYard) == 2
                && shown.TiedTo(ForDepot) == 1
                && shown.Chosen == null,
            "Every mod feature of an object is listed, and different choices have no common one"
        );
        Done(w.Session.ChooseModFeatures(P, Default), "One object is shown without mod features");
        Done(w.Session.ChooseModFeatures(Q, ForYard), "The other is shown for the yard");
        Assert(Shown(w.Session).Chosen == null, "An object that could show the common choice and doesn't is mixed");
        Done(w.Session.RemoveModFeatures(Both, ForDepot), "Remove what only one has");
        Assert(w.Session.ModFeaturesOf(P).Chosen.Count == 0, "An object without it keeps its choice");
        Done(w.Session.AddModFeature(Q, Depot), "One goes with the depot again");
        foreach (
            var (chosen, notTied) in new (ModFeature[], int?)[] { (ForYard, null), (ForDepot, 0), (Default, null) }
        )
        {
            Done(w.Session.ChooseModFeatures(Both, chosen), "Choose");
            Assert(
                Shown(w.Session) is { Chosen: { } common } now
                    && common.SequenceEqual(chosen)
                    && now.FirstNotTied == notTied,
                "The choice counts for all objects, and the first without it is known"
            );
        }
    }

    static (FakeTrackScene Scene, LayeredMap Map) InMapEditor(string? edited = null)
    {
        var (scene, _) = UnderlyingModTests.BoxScene();
        scene.Unlocks["M1"] = Array.Empty<string>();
        foreach (var name in Natives)
            scene.Natives[name] = new Box();
        return (scene, new LayeredMap(scene, null, edited));
    }

    static ObjectModFeatures[] TiedNatives(MilestoneEditing milestones)
    {
        var objects = milestones.Groups().SelectMany(group => group.Objects).ToArray();
        return Natives
            .Select(name =>
                objects.FirstOrDefault(item => item.Native == name)?.LinkModFeatures ?? ObjectModFeatures.None
            )
            .ToArray();
    }

    static void OneEditChangesSeveralMapEditorObjects()
    {
        var (_, map) = InMapEditor();
        var milestones = map.Session.Milestones;
        void Step(string name, Func<Outcome> edit, Func<string, JToken?, bool> holds) =>
            IsOneStep(map.Session, map.MapEditor, name, edit, () =>
            {
                var entries = JObject.Parse(Text(map.Session))["nativeObjects"];
                return Natives.All(native => holds(native, entries?[native]));
            });
        static string? Linked(JToken? entry) => (string?)entry?.SelectToken("milestoneLink.appears.moment");
        static string?[] Tied(JToken? entry) =>
            entry?.SelectTokens("variants[*].modFeatures[*].setting").Select(setting => (string?)setting).ToArray()
            ?? Array.Empty<string?>();

        Step(
            "Setting a link without mod features",
            () => milestones.SetNativeLinks(Natives, Delivered),
            (_, entry) => Linked(entry) == "completed"
        );
        Step(
            "Adding",
            () => milestones.AddModFeature(Natives, Yard),
            (_, entry) => Tied(entry).SequenceEqual(YardSetting)
        );
        Done(milestones.AddModFeature("n", Depot), "One object gets another mod feature");
        Assert(
            new SelectedModFeatures(TiedNatives(milestones)) is { Chosen: null } mixed && mixed.TiedTo(ForDepot) == 1,
            "It is mixed"
        );
        Done(milestones.ChooseModFeatures(Natives, ForYard), "Choose the yard");
        Step(
            "Setting a link for the yard",
            () => milestones.SetNativeLinks(Natives, Started),
            (_, entry) =>
                (string?)
                    entry?.SelectToken("variants[?(@.modFeatures[0].setting == 'yard')].milestoneLink.appears.moment")
                == "started"
        );
        Step(
            "Removing what only one object has",
            () => milestones.RemoveModFeatures(Natives, ForDepot),
            (_, entry) => Tied(entry).SequenceEqual(YardSetting)
        );
        Done(milestones.RemoveModFeatures("n", ForYard), "One object loses its mod feature");
        Done(milestones.ClearNativeLink("n"), "One object loses its link");
        Step(
            "Clearing a link that only one object has",
            () => milestones.SetNativeLinks(Natives, null),
            (_, entry) => entry?.SelectTokens("$..milestoneLink").Any() != true
        );
    }

    static void ARefusalForOneMapEditorObjectKeepsTheOthers()
    {
        var edits = new (string Name, Func<MilestoneEditing, Outcome> Run)[]
        {
            ("adding a mod feature that one already has", milestones => milestones.AddModFeature(Natives, Yard)),
            ("setting a link", milestones => milestones.SetNativeLinks(Natives, Delivered)),
        };
        foreach (var (name, run) in edits)
        {
            var file = JObject.Parse(Doc());
            file["nativeObjects"] = new JObject { ["n"] = new JObject { ["milestoneLink"] = "unreadable" } };
            var (_, map) = InMapEditor(file.ToString());
            var milestones = map.Session.Milestones;
            Done(milestones.AddModFeature("m", Yard), "Fixture mod feature");
            Done(milestones.ChooseModFeatures("m", Default), "Fixture choice");
            var (text, steps) = (Text(map.Session), map.MapEditor.UndoGroups.Count);
            Assert(!run(milestones).Applied, "The unreadable entry refuses: " + name);
            Assert(
                Text(map.Session) == text
                    && map.MapEditor.UndoGroups.Count == steps
                    && TiedNatives(milestones)[0].Chosen.Count == 0,
                "Nothing changes: " + name
            );
        }
    }
}
