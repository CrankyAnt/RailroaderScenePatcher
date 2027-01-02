// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class FeatureCombinationTests
{
    static readonly ModFeature Yard = FeatureInstanceTests.Yard,
        Depot = FeatureInstanceTests.Depot,
        Extra = FeatureInstanceTests.Extra,
        Track = ModFeature.OfTrack("S1"),
        Both = ModFeature.Combining(new[] { Yard, Depot }),
        YardAndTrack = ModFeature.Combining(new[] { Yard, Track });
    const string YardItem = FeatureInstanceTests.YardItem,
        DepotItem = FeatureInstanceTests.DepotItem,
        ExtraItem = "{\"setting\":\"extra\"}",
        TrackItem = "{\"track\":\"S1\"}",
        Disabled = ",\"active\":false";
    const double Game = 1733;
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");

    public static void Run()
    {
        ACombinationAppliesInPlaceOfWhatItContains();
        PartsGoWithTheInstanceOfTheirCombination();
        ACombinationIsEditedLikeAnyOther();
        EverythingIsTheSameAfterSaveAndReading();
        TheListHoldsWhatTheMapCompositionUses();
        Console.WriteLine("PASS: feature combinations");
    }

    static string All(params string[] items) => "{\"all\":[" + String.Join(",", items) + "]}";

    static string Building(string key, string features, double x, string extra = "") =>
        FeatureInstanceTests.Building(key, features, x, extra);

    static ModObjectTests.Loaded World()
    {
        var world = new ModObjectTests.Loaded();
        world.Builder.HoldsParts = true;
        return world;
    }

    static FakeGroup[] Played(ModObjectTests.Loaded world, string file, ModFeature[] on, bool trackOnMap)
    {
        var result = NotNull(
            new PatchRuntime(world.Engine, new TestDiagnostics(), ModFeature.RequiredVersion, "game")
                .ApplyLoaded(
                    new[]
                    {
                        RuntimeRuns
                            .Mod(new PatchSource("author/pack", null, "1.0"), file)
                            .Following(() => ModFeaturesOn.Of(on, id => trackOnMap && id == "S1")),
                    },
                    null
                )
                .Single()
                .Result
        );
        Assert(
            result.Error == null && result.Outcomes.Values.All(outcome => outcome.Applied),
            "Everything that applies is applied: "
                + String.Join(" ", result.Outcomes.Select(pair => pair.Key + ": " + pair.Value.Error))
        );
        return world.World.Objects.Values.SelectMany(found => found).Cast<FakeGroup>().ToArray();
    }

    static double X(ModObjectTests.Loaded world, FakeGroup group) => Math.Round(world.At(group)[0], 3);

    static void ACombinationAppliesInPlaceOfWhatItContains()
    {
        ModFeature[] none = Array.Empty<ModFeature>(),
            yard =  { Yard },
            yardAndDepot =  { Yard, Depot },
            yardAndExtra =  { Yard, Extra },
            all =  { Yard, Depot, Extra };
        string one = Building("a", YardItem, 6000),
            other = Building("b", DepotItem, 7000),
            both = Building("c", All(YardItem, DepotItem), 8000),
            extra = Building("d", ExtraItem, 9000);
        var combined = Doc(one, other, both, extra);
        var larger = Doc(one, other, both, extra, Building("e", All(ExtraItem, DepotItem, YardItem), 9500));
        var shared = Doc(Building("a", YardItem + "," + ExtraItem, 6000), both);
        var disabling = Doc(one, other, Building("c", All(YardItem, DepotItem), 8000, Disabled));
        var withBase = Doc(Building("a", "", 5000), both);
        var track = Doc(one, Building("b", TrackItem, 7000), Building("c", All(TrackItem, YardItem), 8000));
        var cases = new (string Name, string File, ModFeature[] On, bool TrackOnMap, double[] Expected)[]
        {
            ("none on", combined, none, false, new[] { Game }),
            ("one of its mod features on", combined, yard, false, new[] { 6000.0 }),
            ("all of its mod features on", combined, yardAndDepot, false, new[] { 8000.0 }),
            ("one of them and another", combined, yardAndExtra, false, new[] { 6000.0, 9000 }),
            ("all of them and another", combined, all, false, new[] { 8000.0, 9000 }),
            ("beside a larger one that isn't whole", larger, yardAndDepot, false, new[] { 8000.0 }),
            ("beside a larger one that is whole", larger, all, false, new[] { 9500.0 }),
            ("beside a shared variant", shared, yardAndDepot, false, new[] { 8000.0 }),
            ("beside a shared variant that another keeps", shared, all, false, new[] { 6000.0, 8000 }),
            ("one that disables the object", disabling, yardAndDepot, false, Array.Empty<double>()),
            ("the base mod beside a part of it", withBase, yard, false, new[] { 5000.0 }),
            ("the base mod beside all of it", withBase, yardAndDepot, false, new[] { 8000.0 }),
            ("without the track", track, yard, false, new[] { 6000.0 }),
            ("with the track", track, none, true, new[] { 7000.0 }),
            ("with the track and the mod feature", track, yard, true, new[] { 8000.0 }),
        };
        foreach (var (name, file, on, trackOnMap, expected) in cases)
        {
            using var world = World();
            var places = Played(world, file, on, trackOnMap)
                .Where(group => group.Active)
                .Select(group => X(world, group))
                .OrderBy(x => x)
                .ToArray();
            Assert(places.SequenceEqual(expected), name + ": " + String.Join(" ", places));
        }
    }

    static void PartsGoWithTheInstanceOfTheirCombination()
    {
        var file = Doc(
            Building("a", All(YardItem, DepotItem), 8000),
            Building("b", All(DepotItem, ExtraItem), 9000),
            FeatureInstanceTests.Mask("c", YardItem, null, Disabled)
        );
        using var world = World();
        var groups = Played(world, file, new[] { Yard, Depot, Extra }, false);
        Assert(groups.Length == 2, "The object stands for each of the two combinations");
        foreach (var group in groups)
            Assert(
                group.Parts[0].Active == (X(world, group) == 9000),
                "A part follows its mod feature only in the instance of the combination that holds it"
            );
    }

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static Placement At(double x) => new Placement(new[] { x, 0.0, 0 }, new[] { 0.0, 0, 0, 1 });

    static EditSessionWorld YardAndDepotDiffer()
    {
        var w = new EditSessionWorld();
        Done(w.Session.Edit(P, At(112), null), "Move");
        Done(w.Session.AddModFeature(P, Yard), "First mod feature");
        Done(w.Session.AddModFeature(P, Depot), "Second mod feature");
        Done(w.Session.Edit(P, At(113), null), "Move for the depot");
        return w;
    }

    static double Played(PatchEditingSession session, params ModFeature[] on)
    {
        var scene = new Scene { Origin = 0 };
        var box = new Box { Position = new[] { 7.0, 0, 0 } };
        scene.Objects["p"] = new List<object> { box };
        RuntimeRuns.InPlay(new PatchEngine(scene), session.ScenePatchFileText, on);
        return box.X;
    }

    static void ACombinationIsEditedLikeAnyOther()
    {
        var w = YardAndDepotDiffer();
        var (before, steps) = (w.Session.ScenePatchFileText, w.MapEditor.UndoGroups.Count);
        Done(w.Session.AddModFeature(P, Both), "Add a combination");
        var added = w.Session.ScenePatchFileText;
        Assert(
            w.Session.ModFeaturesOf(P).Chosen.Single().Equals(Both) && w.Box.X == 13,
            "It is chosen and starts with the variant that was shown"
        );
        Done(w.Session.Edit(P, At(114), null), "Move for the combination");
        var edited = w.Session.ScenePatchFileText;
        Assert(
            Played(w.Session, Yard) == 112
                && Played(w.Session, Depot) == 113
                && Played(w.Session, Yard, Depot) == 114
                && Played(w.Session) == 7,
            "The edit is only for the combination"
        );
        Done(w.Session.RemoveModFeatures(P, new[] { ModFeature.Combining(new[] { Depot, Yard }) }), "Remove it");
        Assert(w.Session.ScenePatchFileText == before, "Without it, the file is as it was");
        Assert(w.MapEditor.UndoGroups.Count == steps + 3, "Each action is one Undo step");
        foreach (var (text, x) in new[] { (edited, 14), (added, 13), (before, 13) })
        {
            w.MapEditor.Undo();
            Assert(w.Session.ScenePatchFileText == text && w.Box.X == x, "Undo goes back one action");
        }
    }

    static void EverythingIsTheSameAfterSaveAndReading()
    {
        var w = YardAndDepotDiffer();
        var named = new[] { Yard, Depot, Both, Track, YardAndTrack };
        foreach (var feature in named.Skip(2))
        {
            Done(w.Session.AddModFeature(P, feature), "Add " + feature);
            Done(w.Session.Edit(P, At(120 + w.MapEditor.UndoGroups.Count), null), "Move for " + feature);
        }
        Assert(w.MapEditor.Save() == null, "Save succeeds");
        Assert(w.Store.Info.Contains("crankyant/scene-patcher >=1.3.0"), "Save raises the required version");
        var saved = NotNull(w.Store.Patch);
        Assert(
            JObject
                .Parse(saved)
                .SelectTokens("modifications.*.modFeatures[0]")
                .Select(item => item.ToString(Newtonsoft.Json.Formatting.None))
                .OrderBy(item => item, StringComparer.Ordinal)
                .SequenceEqual(
                    new[]
                    {
                        All(YardItem, TrackItem),
                        All(YardItem, DepotItem),
                        YardItem,
                        DepotItem,
                        TrackItem,
                    }.OrderBy(item => item, StringComparer.Ordinal)
                ),
            "The file names them in the agreed form: " + saved
        );
        var again = new EditSessionWorld(saved, w.Store.Info);
        Assert(
            again.Session.ScenePatchFileText == saved
                && !again.Session.IsDirty(false)
                && again.Session.ModFeaturesOf(P).All.ToHashSet().SetEquals(named),
            "Reading gives the same mod features and combinations"
        );
        foreach (var feature in named)
        {
            Done(w.Session.ChooseModFeatures(P, new[] { feature }), "Choose");
            Done(again.Session.ChooseModFeatures(P, new[] { feature }), "Choose after reading");
            Assert(again.Box.X == w.Box.X, "Each has the same place: " + feature);
        }
    }

    const string Settings = """
        {"settings":[
          {"key":"yard","label":"Extended yard","type":"bool"},
          {"key":"depot","label":"Depot","type":"bool"},
          {"key":"station","label":"Station","type":"choice","options":["small","large"]},
          {"key":"shed","label":"Shed","type":"bool","conflictsWith":"depot"}
        ]}
        """;

    const string Composition = """
        {"schemaVersion":1,"base":"Data/Base.json","features":[
          {"file":"Data/Yard.json","when":[{"setting":"yard"}]},
          {"file":"Data/YardDepot.json","when":[{"setting":"depot"},{"setting":"yard"}]},
          {"file":"Data/Again.json","when":[{"setting":"yard"},{"setting":"depot","equals":true}]},
          {"file":"Data/Station.json","when":[{"setting":"yard"},{"setting":"station","oneOf":["small","large"]}]},
          {"file":"Data/Track.json","when":[{"setting":"seg:S1"}]},
          {"file":"Data/TrackDepot.json","when":[{"setting":"node:N1"},{"setting":"depot"}]},
          {"file":"Data/Without.json","when":[{"setting":"shed"},{"setting":"yard","equals":false}]},
          {"file":"Data/Conflict.json","when":[{"setting":"shed"},{"setting":"depot"}]},
          {"file":"Data/Gone.json","when":[{"setting":"yard"},{"setting":"gone"}]},
        ]}
        """;

    static void TheListHoldsWhatTheMapCompositionUses()
    {
        var catalogue = ModFeatureCatalogue.Read(Settings, "author/pack").WithComposition(Composition);
        var expected = new[]
        {
            "yard",
            "depot",
            "station: small",
            "station: large",
            "shed",
            "track N1",
            "track S1",
            "yard + depot",
            "yard + station: small",
            "yard + station: large",
            "depot + track N1",
        };
        var found = catalogue.Choices.Select(Name).ToArray();
        Assert(found.SequenceEqual(expected), "The list: " + String.Join(", ", found));

        string Name(ModFeature feature) =>
            feature.IsCombination
                ? String.Join(" + ", catalogue.InOrder(feature.Parts).Select(part => part.ToString()))
                : feature.ToString();
    }
}
