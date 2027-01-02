// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ModFeatureClashTests
{
    static readonly ModFeature Yard = new ModFeature("yard"),
        Depot = new ModFeature("depot"),
        Small = new ModFeature("station", "small"),
        Large = new ModFeature("station", "large");
    static readonly ModFeature[] None = Array.Empty<ModFeature>(),
        ForYard =  { Yard },
        ForDepot =  { Depot },
        YardAndDepot =  { Yard, Depot },
        DepotAndYard =  { Depot, Yard };
    const string YardItem = "{\"setting\":\"yard\"}",
        DepotItem = "{\"setting\":\"depot\"}",
        BothItem = "{\"all\":[" + YardItem + "," + DepotItem + "]}",
        TrackItem = "{\"track\":\"S1\"}",
        Disabled = ",\"active\":false",
        Enabled = ",\"active\":true",
        StarterPath = "Setups/Starter Equipment Setup/starter-ewh-int2";

    public static void Run()
    {
        TheSettingsDecideWhatCanBeOnTogether();
        TheLastModFeatureDecidesForAStarterPlacement();
        TheLastModFeatureDecidesForAnObjectThatCannotBeDuplicated();
        TheLastModFeatureDecidesForTheValuesAtOnePlace();
        ModFeaturesThatDisagreeAreAProblem();
        TheSettingsDecideWhetherThereIsAProblem();
        TheProblemStaysWhateverIsShownAndGoesWithItsCause();
        PartsOfAnObjectWithSeveralPlacesDoNotDisagree();
        Console.WriteLine("PASS: mod feature clashes");
    }

    static string Setting(string key, string rules = "") =>
        "{\"key\":\"" + key + "\",\"label\":\"" + key + "\",\"type\":\"bool\"" + rules + "}";

    static string Station(string rules = "") =>
        "{\"key\":\"station\",\"type\":\"choice\",\"options\":[\"small\",\"large\"]" + rules + "}";

    static ModFeatureCatalogue Catalogue(params string[] settings) =>
        ModFeatureCatalogue.Read("{\"settings\":[" + String.Join(",", settings) + "]}", "author/pack");

    static readonly ModFeatureCatalogue Independent = Catalogue(Setting("yard"), Setting("depot"));

    static void TheSettingsDecideWhatCanBeOnTogether()
    {
        const string NeedsYard = ",\"dependsOn\":\"yard\"",
            NotWithYard = ",\"conflictsWith\":\"yard\"",
            NeedsLarge = ",\"dependsOn\":{\"setting\":\"station\",\"equals\":\"large\"}";
        var cases = new (string Name, ModFeatureCatalogue Catalogue, ModFeature A, ModFeature B, bool Expected)[]
        {
            ("independent settings", Independent, Yard, Depot, true),
            ("one depends on the other", Catalogue(Setting("yard"), Setting("depot", NeedsYard)), Yard, Depot, true),
            ("a conflict", Catalogue(Setting("yard"), Setting("depot", NotWithYard)), Yard, Depot, false),
            (
                "a conflict, asked the other way",
                Catalogue(Setting("yard"), Setting("depot", NotWithYard)),
                Depot,
                Yard,
                false
            ),
            (
                "a conflict that names the mod itself",
                Catalogue(
                    Setting("yard"),
                    Setting("depot", ",\"conflictsWith\":{\"mod\":\"Author/Pack\",\"setting\":\"yard\"}")
                ),
                Yard,
                Depot,
                false
            ),
            (
                "what depends on an option, where the condition names the mod itself",
                Catalogue(
                    Station(),
                    Setting(
                        "yard",
                        ",\"dependsOn\":{\"mod\":\"author/pack\",\"setting\":\"station\",\"equals\":\"large\"}"
                    )
                ),
                Small,
                Yard,
                false
            ),
            (
                "one depends on what conflicts with the other",
                Catalogue(Setting("yard"), Setting("depot", ",\"dependsOn\":\"shed\""), Setting("shed", NotWithYard)),
                Yard,
                Depot,
                false
            ),
            ("two options of one choice", Catalogue(Station()), Small, Large, false),
            ("an option and a setting", Catalogue(Station(), Setting("yard")), Small, Yard, true),
            ("a setting and the option it needs", Catalogue(Station(), Setting("yard", NeedsLarge)), Large, Yard, true),
            ("a setting and another option", Catalogue(Station(), Setting("yard", NeedsLarge)), Small, Yard, false),
            (
                "a setting that needs another mod",
                Catalogue(Setting("yard", ",\"dependsOn\":{\"mod\":\"a/b\"}"), Setting("depot")),
                Yard,
                Depot,
                true
            ),
            (
                "settings that need opposite things of another mod",
                Catalogue(
                    Setting("yard", ",\"dependsOn\":{\"mod\":\"a/b\"}"),
                    Setting("depot", ",\"conflictsWith\":{\"mod\":\"a/b\"}")
                ),
                Yard,
                Depot,
                false
            ),
            ("a mod feature that no longer exists", Catalogue(Setting("yard")), Yard, Depot, false),
        };
        foreach (var (name, catalogue, a, b, expected) in cases)
            Assert(catalogue.CanBeOnTogether(new[] { a, b }) == expected, name);
    }

    static string Starter(string key, string features, double distance, string extra = "") =>
        "\""
        + key
        + "\":{\"target\":{\"scene\":\"level4\",\"path\":\""
        + StarterPath
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"modFeatures\":["
        + features
        + "],\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":"
        + StarterTrackLocationTests.At("S2", "a", distance)
        + "}"
        + extra
        + ",\"dependsOn\":[]}";

    static (string[] Lines, ScenePatchFileResult Result) Play(PatchEngine engine, string file, ModFeature[] on)
    {
        ScenePatchFileResult? result = null;
        var log = RecordingLog.Capture(false, () => result = RuntimeRuns.InPlay(engine, file, on));
        return (log.PlayerLines.ToArray(), NotNull(result));
    }

    static void TheLastModFeatureDecidesForAStarterPlacement()
    {
        var different = Doc(Starter("a", YardItem, 92), Starter("b", DepotItem, 95));
        var equal = Doc(Starter("a", YardItem, 92), Starter("b", DepotItem, 92));
        var shared = Doc(Starter("a", YardItem + "," + DepotItem, 92));
        var moved = ",\"placement\":" + FixedPlacement(new[] { 12460.0, 560, 4700 }, "[0,0,0,1]");
        var disabled = Doc(Starter("a", YardItem, 92, moved), Starter("b", DepotItem, 95, Disabled));
        var combined = Doc(Starter("a", YardItem, 92), Starter("b", DepotItem, 95), Starter("c", BothItem, 97));
        var beside = Doc(
            Starter("a", "{\"setting\":\"shed\"}", 92),
            Starter("b", DepotItem, 95),
            Starter("c", BothItem, 97)
        );
        ModFeature shed = new ModFeature("shed");
        var cases = new (string Name, string File, ModFeature[] On, double Expected, bool Logged)[]
        {
            ("a combination, all on", combined, YardAndDepot, 97, false),
            ("a combination, one on", combined, ForDepot, 95, false),
            ("a combination before a later mod feature", beside, new[] { Yard, Depot, shed }, 92, true),
            ("a combination after an earlier mod feature", beside, new[] { Yard, shed, Depot }, 97, true),
            ("none on", different, None, 90, false),
            ("the yard", different, ForYard, 92, false),
            ("the depot", different, ForDepot, 95, false),
            ("the depot last", different, YardAndDepot, 95, true),
            ("the yard last", different, DepotAndYard, 92, true),
            ("the last one disables it", disabled, YardAndDepot, 95, true),
            ("the first one disables it", disabled, DepotAndYard, 92, true),
            ("equal variants", equal, YardAndDepot, 92, false),
            ("a shared variant", shared, YardAndDepot, 92, false),
        };
        foreach (var (name, file, on, expected, logged) in cases)
        {
            var (_, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
            var (lines, result) = Play(new PatchEngine(scene), file, on);
            Assert(
                result.Outcomes.Values.All(outcome => outcome.Applied),
                name + ": everything is applied: " + String.Join(" ", result.Outcomes.Values.Select(o => o.Error))
            );
            Assert(
                hopper.Distance == expected && hopper.Active == (file != disabled || on[1].Equals(Yard)),
                "Starter placement, " + name + ": " + hopper.Distance
            );
            Assert(
                lines.Length == (logged ? 1 : 0),
                "Starter placement, " + name + ", log: " + String.Join(" | ", lines)
            );
        }
    }

    static string Building(string key, string features, double? x, string extra = "") =>
        FeatureInstanceTests.Building(key, features, x, extra);

    static ModObjectTests.Loaded World(bool holdsMarker)
    {
        var world = new ModObjectTests.Loaded(
            holdsMarker ? new FeatureInstanceTests.Holding(FamilyId.TrackMarker) : null
        );
        world.Builder.HoldsParts = true;
        return world;
    }

    static void TheLastModFeatureDecidesForAnObjectThatCannotBeDuplicated()
    {
        var moved = Doc(Building("a", YardItem, 6000), Building("b", DepotItem, 7000));
        var atDepot = Doc(
            Building("a", YardItem, null),
            Building("b", DepotItem, 7000),
            FeatureInstanceTests.Mask("part-yard", YardItem, null, Disabled),
            FeatureInstanceTests.Mask("part-depot", DepotItem, null, Enabled)
        );
        var disabled = Doc(Building("a", YardItem, 6000), Building("b", DepotItem, null, Disabled));
        var equal = Doc(Building("a", YardItem, 6000), Building("b", DepotItem, 6000));
        var cases = new (string Name, string File, ModFeature[] On, double? Expected, bool Logged)[]
        {
            ("the yard", moved, ForYard, 6000, false),
            ("the depot last", moved, YardAndDepot, 7000, true),
            ("the yard last", moved, DepotAndYard, 6000, true),
            ("the depot last, the yard has no place", atDepot, YardAndDepot, 7000, true),
            ("the yard last, without a place", atDepot, DepotAndYard, 1733, true),
            ("the last one disables it", disabled, YardAndDepot, null, true),
            ("the first one disables it", disabled, DepotAndYard, 6000, true),
            ("equal variants", equal, YardAndDepot, 6000, false),
        };
        foreach (var (name, file, on, expected, logged) in cases)
        {
            using var world = World(holdsMarker: true);
            var (lines, result) = Play(world.Engine, file, on);
            Assert(
                result.Outcomes.Values.All(outcome => outcome.Applied),
                name + ": everything is applied: " + String.Join(" ", result.Outcomes.Values.Select(o => o.Error))
            );
            Assert(
                world.Building.Active == (expected != null)
                    && (expected is not { } x || Near(world.At(world.Building), new[] { x, 9, 1473 })),
                "An object that can't be duplicated, " + name
            );
            Assert(
                file != atDepot || world.Building.Parts[0].Active == (expected == 7000),
                "A part of an object that can't be duplicated, " + name
            );
            Assert(
                world.Builder.Builds == 0 && lines.Length == (logged ? 1 : 0),
                "An object that can't be duplicated, " + name + ", log: " + String.Join(" | ", lines)
            );
        }
        using var free = World(holdsMarker: false);
        Assert(
            Play(free.Engine, moved, YardAndDepot).Lines.Length == 0 && free.Builder.Builds == 1,
            "An object that stands at both places gives no line"
        );
    }

    static string Link(string milestone) =>
        ",\"relationships\":{\"milestoneLink\":{\"appears\":{\"milestone\":\""
        + milestone
        + "\",\"moment\":\"completed\"}}}";

    static void TheLastModFeatureDecidesForTheValuesAtOnePlace()
    {
        var file = Doc(Building("a", YardItem, 6000, Link("M1")), Building("b", DepotItem, 6000, Link("M2")));
        foreach (var (on, shows) in new[] { (YardAndDepot, false), (DepotAndYard, true) })
        {
            using var world = World(holdsMarker: false);
            var milestones = new FakeTrackScene();
            milestones.Unlocks["M1"] = milestones.Unlocks["M2"] = Array.Empty<string>();
            milestones.Progressions["M1"] = (MilestoneProgress.Completed, Array.Empty<string>());
            world.Scene.Milestones = milestones;
            world.Scene.Tracks = milestones;
            var visibility = new FeatureInstanceTests.Visibility();
            var runtime = new PatchRuntime(world.Engine, new TestDiagnostics(), "1.3.0", "game");
            runtime.HideUntilLinked(visibility);
            runtime.ApplyLoaded(
                new[]
                {
                    RuntimeRuns
                        .Mod(new PatchSource("author/pack", null, "1.0"), file)
                        .Following(() => ModFeaturesOn.Of(on)),
                },
                null
            );
            Assert(
                world.Builder.Builds == 0
                    && Near(world.At(world.Building), new[] { 6000.0, 9, 1473 })
                    && visibility.Hidden.Contains(world.Building) != shows,
                "The object stands there once, with the milestone link of the last mod feature"
            );
        }
    }

    static InspectionProblem[] Problems(PatchEditingSession session, TargetIdentity target) =>
        session
            .Problems(ListedProblemTests.Seen(target, true))
            .Where(problem => problem.Kind == InspectionProblemKind.ModFeatures)
            .ToArray();

    static PatchEditingSession Session(PatchEngine engine, string file, ModFeatureCatalogue catalogue)
    {
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(
            engine,
            editor,
            new Store { Patch = file },
            LoadedMod.PatcherId,
            "author/pack"
        );
        editor.Session = session;
        session.UseModFeatures(catalogue);
        return session;
    }

    static readonly TargetIdentity Station1 = ModObjectTests.Id(ModObjectTests.Station),
        StarterMarker = new TargetIdentity("level4", StarterPath, "Track.TrackMarker", StarterPlacementScene.Structure);

    static void ModFeaturesThatDisagreeAreAProblem()
    {
        var cases = new (string Name, string A, string B, bool WhenDuplicable, bool WhenInOnePlace)[]
        {
            ("different places", Building("a", YardItem, 6000), Building("b", DepotItem, 7000), false, true),
            ("equal variants", Building("a", YardItem, 6000), Building("b", DepotItem, 6000), false, false),
            (
                "one place, different links",
                Building("a", YardItem, 6000, Link("M1")),
                Building("b", DepotItem, 6000, Link("M2")),
                true,
                true
            ),
            (
                "the place of the game, different states",
                Building("a", YardItem, null, Disabled),
                Building("b", DepotItem, null, Enabled),
                true,
                true
            ),
            ("one disables it", Building("a", YardItem, 6000), Building("b", DepotItem, null, Disabled), false, true),
            ("only the base mod beside it", Building("a", "", 6000), Building("b", DepotItem, 7000), false, false),
        };
        foreach (var (name, a, b, whenDuplicable, whenInOnePlace) in cases)
        foreach (var holdsMarker in new[] { false, true })
        {
            using var world = World(holdsMarker);
            var session = Session(world.Engine, Doc(a, b), Independent);
            var found = Problems(session, Station1);
            Assert(
                found.Length == ((holdsMarker ? whenInOnePlace : whenDuplicable) ? 1 : 0),
                name + (holdsMarker ? ", in one place only: " : ": ") + String.Join(" | ", found)
            );
            Assert(
                found.All(problem => session.ProblemStamp().Contains(problem.Text)),
                name + ": the window is drawn again for it"
            );
        }
    }

    static void TheSettingsDecideWhetherThereIsAProblem()
    {
        var file = Doc(Starter("a", YardItem, 92), Starter("b", DepotItem, 95));
        var replacing = Doc(
            Starter("a", YardItem, 92),
            Starter("b", "{\"setting\":\"shed\"}", 95),
            Starter("c", BothItem, 95)
        );
        const string SmallItem = "{\"setting\":\"station\",\"equals\":\"small\"}",
            LargeItem = "{\"setting\":\"station\",\"equals\":\"large\"}";
        var cases = new (string Name, string File, ModFeatureCatalogue Catalogue, bool Expected)[]
        {
            ("independent settings", file, Independent, true),
            (
                "settings that conflict",
                file,
                Catalogue(Setting("yard"), Setting("depot", ",\"conflictsWith\":\"yard\"")),
                false
            ),
            (
                "two options of one choice",
                Doc(Starter("a", SmallItem, 92), Starter("b", LargeItem, 95)),
                Catalogue(Station()),
                false
            ),
            ("settings that can't be read", file, ModFeatureCatalogue.Unreadable, false),
            (
                "a combination that holds both",
                Doc(Starter("a", YardItem, 92), Starter("b", DepotItem, 95), Starter("c", BothItem, 97)),
                Independent,
                false
            ),
            (
                "a combination and a mod feature beside it",
                Doc(Starter("a", BothItem, 92), Starter("b", "{\"setting\":\"shed\"}", 95)),
                Catalogue(Setting("yard"), Setting("depot"), Setting("shed")),
                true
            ),
            (
                "a combination that always replaces one of the two",
                replacing,
                Catalogue(Setting("yard", ",\"dependsOn\":\"depot\""), Setting("depot"), Setting("shed")),
                false
            ),
            (
                "a combination that only sometimes replaces it",
                replacing,
                Catalogue(Setting("yard"), Setting("depot"), Setting("shed")),
                true
            ),
            ("track and a setting", Doc(Starter("a", YardItem, 92), Starter("b", TrackItem, 95)), Independent, true),
        };
        foreach (var (name, json, catalogue, expected) in cases)
        {
            var (_, _, _, _, scene) = StarterTrackLocationTests.Setup();
            var found = Problems(Session(new PatchEngine(scene), json, catalogue), StarterMarker);
            Assert(found.Length == (expected ? 1 : 0), "Starter placement, " + name + ": " + String.Join(" | ", found));
        }
    }

    static void TheProblemStaysWhateverIsShownAndGoesWithItsCause()
    {
        var w = new EditSessionWorld();
        w.Session.UseModFeatures(Independent);
        var target = new TargetIdentity("s", "p", "c");
        void Done(Outcome outcome) => Assert(outcome.Applied, "The edit applies: " + outcome.Error);
        int Count() => Problems(w.Session, target).Length;
        Done(w.Session.AddModFeature(target, Yard));
        Done(w.Session.AddModFeature(target, Depot));
        Assert(Count() == 0, "A shared variant is no problem");
        Done(w.Session.Edit(target, new Placement(new[] { 113.0, 0, 0 }, new[] { 0.0, 0, 0, 1 }), null));
        foreach (var chosen in new[] { ForYard, ForDepot, None })
        {
            Done(w.Session.ChooseModFeatures(target, chosen));
            Assert(Count() == 1, "Different variants are, whatever the window shows");
        }
        Done(w.Session.RemoveModFeatures(target, ForYard));
        Assert(Count() == 0, "Without one of them it is solved");
        w.MapEditor.Undo();
        Assert(Count() == 1, "Undo brings it back");
    }

    static void PartsOfAnObjectWithSeveralPlacesDoNotDisagree()
    {
        string Part(string key, string features, string state) => FeatureInstanceTests.Mask(key, features, null, state);
        var parts = new[] { Part("c", YardItem, Disabled), Part("d", DepotItem, Enabled) };
        var apart = new[] { Building("a", YardItem, 6000), Building("b", DepotItem, 7000) };
        var cases = new (string Name, string File, bool HoldsMarker, bool Expected)[]
        {
            ("the object has a place for each", Doc(apart.Concat(parts).ToArray()), false, false),
            ("the object can be in one place only", Doc(apart.Concat(parts).ToArray()), true, true),
            ("the object is as the game has it", Doc(parts), false, true),
        };
        foreach (var (name, file, holdsMarker, expected) in cases)
        {
            using var world = World(holdsMarker);
            var found = Problems(Session(world.Engine, file, Independent), ModObjectTests.PartId(ModObjectTests.Part));
            Assert(found.Length == (expected ? 1 : 0), "A part, " + name + ": " + String.Join(" | ", found));
        }
    }
}
