// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class MissingModFeatureTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly ModFeature Old = new ModFeature("old"),
        Yard = new ModFeature("yard"),
        Depot = new ModFeature("depot"),
        Small = new ModFeature("station", "small"),
        Medium = new ModFeature("station", "medium"),
        Track = ModFeature.OfTrack("S1"),
        OldAndDepot = ModFeature.Combining(new[] { Old, Depot });

    internal static readonly ModFeatureCatalogue Settings = ModFeatureCatalogue.Read(
        """
        {"settings":[
          {"key":"yard","label":"Extended yard","type":"bool"},
          {"key":"depot","label":"Depot","type":"bool"},
          {"key":"shed","label":"Shed","type":"bool","conflictsWith":"depot"},
          {"key":"station","label":"Station","type":"choice","options":["small","large"]}
        ]}
        """,
        "author/pack"
    );

    public static void Run()
    {
        AnObjectNamesWhatNoLongerExists();
        ARepairIsOneStepAndSolvesTheProblem();
        ARepairThatWouldMixVariantsIsRefused();
        UntilItIsRepairedItStaysInTheFile();
        Console.WriteLine("PASS: mod features that no longer exist");
    }

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static Placement At(double x) => new Placement(new[] { x, 0.0, 0 }, new[] { 0.0, 0, 0, 1 });

    static EditSessionWorld Holding(ModFeatureCatalogue catalogue, params ModFeature[] features)
    {
        var w = new EditSessionWorld();
        var x = 112;
        foreach (var feature in features)
        {
            Done(w.Session.AddModFeature(P, feature), "Add " + feature);
            Done(w.Session.Edit(P, At(x++), null), "Move for " + feature);
        }
        w.Session.UseModFeatures(catalogue);
        return w;
    }

    static string[] Missing(EditSessionWorld w) =>
        w
            .Session.Problems(ListedProblemTests.Seen(P, true))
            .Where(problem => problem.Kind == InspectionProblemKind.MissingModFeature)
            .Select(problem => problem.Text)
            .ToArray();

    static void AnObjectNamesWhatNoLongerExists()
    {
        var cases = new (string Name, ModFeature[] Features, ModFeatureCatalogue Catalogue, string[] Expected)[]
        {
            ("settings that exist", new[] { Yard, Small }, Settings, Array.Empty<string>()),
            ("a setting", new[] { Yard, Old }, Settings, new[] { "old" }),
            ("an option", new[] { Medium }, Settings, new[] { "station: medium" }),
            ("in a combination", new[] { Yard, OldAndDepot }, Settings, new[] { "old" }),
            ("alone and in a combination", new[] { Old, OldAndDepot }, Settings, new[] { "old" }),
            ("two", new[] { Old, Medium }, Settings, new[] { "old", "station: medium" }),
            ("track", new[] { Track }, Settings, Array.Empty<string>()),
            ("a mod without settings", new[] { Yard, Track }, ModFeatureCatalogue.Empty, new[] { "yard" }),
            ("settings that can't be read", new[] { Old }, ModFeatureCatalogue.Unreadable, Array.Empty<string>()),
        };
        foreach (var (name, features, catalogue, expected) in cases)
        {
            var w = Holding(catalogue, features);
            foreach (var chosen in new[] { Array.Empty<ModFeature>(), new[] { features[0] } })
            {
                Done(w.Session.ChooseModFeatures(P, chosen), "Choose");
                var found = Missing(w);
                Assert(
                    found.Length == expected.Length
                        && found.Zip(expected, (text, key) => text.Contains(" " + key)).All(named => named),
                    name + ": " + String.Join(" | ", found)
                );
                Assert(
                    found.All(w.Session.ProblemStamp().Contains),
                    name + ": the window is drawn again for the problem"
                );
            }
        }
    }

    static double PlayedAt(PatchEditingSession session, params ModFeature[] on)
    {
        var scene = new Scene { Origin = 0 };
        var box = new Box { Position = new[] { 7.0, 0, 0 } };
        scene.Objects["p"] = new List<object> { box };
        RuntimeRuns.InPlay(new PatchEngine(scene), session.ScenePatchFileText, on);
        return box.X;
    }

    static void ARepairIsOneStepAndSolvesTheProblem()
    {
        ModFeature[] none = Array.Empty<ModFeature>(),
            depot =  { Depot },
            both =  { Yard, Depot },
            alone =  { Old },
            twice =  { Old, OldAndDepot },
            beside =  { Depot, Old };
        var cases = new (
            string Name,
            ModFeature[] Features,
            ModFeature[] Shown,
            ModFeature? By,
            ModFeature[] Expected,
            (ModFeature[] On, double X)[] Played
        )[]
        {
            ("another in its place", alone, alone, Yard, new[] { Yard }, new[] { (none, 7.0), (new[] { Yard }, 112) }),
            (
                "another in its place, also in a combination",
                twice,
                twice.Skip(1).ToArray(),
                Yard,
                new[] { Yard, ModFeature.Combining(both) },
                new[] { (new[] { Yard }, 112.0), (depot, 7), (both, 113) }
            ),
            ("removed beside another", beside, alone, null, depot, new[] { (none, 7.0), (depot, 112) }),
            ("removed as the last one", alone, alone, null, none, new[] { (none, 112.0) }),
            ("removed from two, the first shown", twice, alone, null, none, new[] { (none, 112.0) }),
            ("removed from two, the last shown", twice, twice.Skip(1).ToArray(), null, none, new[] { (none, 113.0) }),
            ("removed from two, neither shown", twice, none, null, none, new[] { (none, 112.0) }),
        };
        foreach (var (name, features, shown, by, expected, played) in cases)
        {
            var w = Holding(Settings, features);
            Done(w.Session.ChooseModFeatures(P, shown), "Choose");
            var (before, steps, x) = (w.Session.ScenePatchFileText, w.MapEditor.UndoGroups.Count, w.Box.X);
            Done(w.Session.RepairModFeature(P, Old, by), name);
            var after = w.Session.ScenePatchFileText;
            void Repaired(string when)
            {
                Assert(Missing(w).Length == 0, name + ", " + when + ": no problem");
                Assert(
                    w.Session.ModFeaturesOf(P).All.ToHashSet().SetEquals(expected),
                    name + ", " + when + ": " + String.Join(", ", w.Session.ModFeaturesOf(P).All)
                );
                foreach (var (on, at) in played)
                    Assert(
                        PlayedAt(w.Session, on) == at,
                        name + ", " + when + ", in play with " + String.Join(", ", on.Select(feature => feature))
                    );
            }

            Repaired("repaired");
            Assert(by == null || w.Box.X == x, name + ": the same variant stays in view");
            Assert(w.MapEditor.UndoGroups.Count == steps + 1, name + ": one Undo step");
            w.MapEditor.Undo();
            Assert(
                w.Session.ScenePatchFileText == before && w.Box.X == x && Missing(w).Length == 1,
                name + ": Undo brings all of it back"
            );
            w.MapEditor.Redo();
            Assert(w.Session.ScenePatchFileText == after, name + ": Redo");
            Repaired("after Redo");
        }
    }

    static void ARepairThatWouldMixVariantsIsRefused()
    {
        foreach (
            var (name, features, by) in new[]
            {
                ("one with a variant of its own", new[] { Old, Yard }, Yard),
                ("the other one of its combination", new[] { OldAndDepot }, Depot),
            }
        )
        {
            var w = Holding(Settings, features);
            var (before, steps) = (w.Session.ScenePatchFileText, w.MapEditor.UndoGroups.Count);
            Assert(!w.Session.RepairModFeature(P, Old, by).Applied, name + ": refused");
            Assert(
                w.Session.ScenePatchFileText == before && w.MapEditor.UndoGroups.Count == steps,
                name + ": nothing changes"
            );
        }
        var shared = Holding(Settings, Old);
        Done(shared.Session.AddModFeature(P, Yard), "Share the variant");
        Done(shared.Session.RepairModFeature(P, Old, Yard), "One that shares the variant");
        Assert(
            shared.Session.ModFeaturesOf(P).All.SequenceEqual(new[] { Yard }) && PlayedAt(shared.Session, Yard) == 112,
            "One that shares the variant keeps it"
        );
    }

    static void UntilItIsRepairedItStaysInTheFile()
    {
        var w = Holding(Settings, Yard, Old, OldAndDepot);
        var before = w.Session.ScenePatchFileText;
        Assert(w.MapEditor.Save() == null, "Save succeeds");
        Assert(w.Store.Patch == before && w.Session.ScenePatchFileText == before, "Save keeps it in the file");
        var again = new EditSessionWorld(w.Store.Patch, w.Store.Info);
        again.Session.UseModFeatures(Settings);
        Assert(Missing(again).Length == 1, "The problem is there after reading too");
        Done(again.Session.ChooseModFeatures(P, new[] { Yard }), "Choose another");
        Done(again.Session.Edit(P, At(120), null), "Edit another");
        Assert(again.MapEditor.Save() == null, "Save succeeds");
        foreach (var (feature, x) in new[] { (Old, 113.0), (OldAndDepot, 114) })
            Assert(PlayedAt(again.Session, feature) == x, "Its variant stays too: " + feature);
    }
}
