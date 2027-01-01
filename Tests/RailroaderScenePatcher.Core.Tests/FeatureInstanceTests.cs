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

static class FeatureInstanceTests
{
    internal static readonly ModFeature Yard = new ModFeature("yard"),
        Depot = new ModFeature("depot"),
        Extra = new ModFeature("extra");
    static readonly ModFeature[] None = Array.Empty<ModFeature>(),
        ForYard =  { Yard },
        ForDepot =  { Depot },
        ForExtra =  { Extra },
        YardAndDepot =  { Yard, Depot },
        DepotAndYard =  { Depot, Yard },
        DepotAndExtra =  { Depot, Extra },
        AllOn =  { Yard, Depot, Extra };
    internal const string YardItem = "{\"setting\":\"yard\"}",
        DepotItem = "{\"setting\":\"depot\"}";
    const string ExtraItem = "{\"setting\":\"extra\"}",
        Key = "mod-object-alarka-jct-station",
        Disabled = ",\"active\":false";
    static readonly double[] Upright = { 0, 0, 0, 1 };
    const double Game = 1733,
        Base = 5000,
        AtYard = 6000,
        AtDepot = 7000;

    public static void Run()
    {
        foreach (var modObject in new[] { false, true })
            AnObjectStandsOnceAtThePlaceOfEachModFeature(modObject);
        AVariantWithoutAPlaceKeepsTheObjectWhereItIs();
        AnObjectThatCannotBeDuplicatedStandsAtTheLastPlace();
        foreach (var reenters in new[] { false, true })
            AnotherLoadLeavesNoInstanceOfTheEarlierSettings(reenters);
        PartsGoWithTheInstanceOfTheirModFeature();
        AnInstanceOfAPartFollowsTheGroupThatMoved();
        EachInstanceFollowsItsOwnMilestoneLink();
        AnInstanceShowsAndHidesWithTheProgressOfTheGame();
        Console.WriteLine("PASS: feature instances");
    }

    static string Target(string path, string structure) =>
        "{\"scene\":\""
        + ModObjectTests.SceneName
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + ModObjectTests.Component
        + "\",\"structure\":\""
        + structure
        + "\"}";

    static string Item(string key, string target, string features, double? x, string extra = "", string needs = "") =>
        "\""
        + key
        + "\":{\"target\":"
        + target
        + (features == "" ? "" : ",\"modFeatures\":[" + features + "]")
        + (x is { } at ? ",\"placement\":" + FixedPlacement(new[] { at, 9, 1473 }, "[0,0,0,1]") : "")
        + extra
        + ",\"dependsOn\":["
        + needs
        + "]}";

    internal static string Building(string key, string features, double? x, string extra = "") =>
        Item(key, Target(ModObjectTests.Station, SceneObjects.Structure), features, x, extra);

    static string Duplicate(string key, string features, double? x, string extra = "") =>
        Item(
            key == "a" ? Key : Key + "-" + key,
            Target(ModObjectTests.Made, SceneObjects.Structure),
            features,
            x,
            ",\"source\":" + Target(ModObjectTests.Station, SceneObjects.Structure) + extra
        );

    internal static string Mask(string key, string features, double? x, string extra = "") =>
        Item(key, Target(ModObjectTests.Part, ChildObjects.Structure), features, x, extra);

    static ModObjectTests.Loaded World(IInspectionScene? inspection = null)
    {
        var world = new ModObjectTests.Loaded(inspection);
        world.Builder.HoldsParts = true;
        return world;
    }

    static ScenePatchFileResult Play(ModObjectTests.Loaded world, string file, params ModFeature[] on)
    {
        var result = RuntimeRuns.InPlay(world.Engine, file, on);
        Assert(
            result.Error == null && result.Outcomes.Values.All(outcome => outcome.Applied),
            "Everything that applies is applied: "
                + String.Join(" ", result.Outcomes.Select(pair => pair.Key + ": " + pair.Value.Error))
        );
        return result;
    }

    static IEnumerable<FakeGroup> Groups(ModObjectTests.Loaded world) =>
        world.World.Objects.Values.SelectMany(found => found).Cast<FakeGroup>();

    static double X(ModObjectTests.Loaded world, FakeGroup group) => Math.Round(world.At(group)[0], 3);

    static string At(params double[] places) => String.Join(" ", places.OrderBy(x => x));

    static string Places(ModObjectTests.Loaded world) =>
        At(Groups(world).Where(group => group.Active).Select(group => X(world, group)).ToArray());

    static void AnObjectStandsOnceAtThePlaceOfEachModFeature(bool modObject)
    {
        Func<string, string, double?, string, string> item = modObject ? Duplicate : Building;
        var separate = Doc(item("a", YardItem, AtYard, ""), item("b", DepotItem, AtDepot, ""));
        var withBase = Doc(item("a", "", Base, ""), item("b", YardItem, AtYard, ""), item("c", DepotItem, AtDepot, ""));
        var shared = Doc(item("a", YardItem + "," + DepotItem, AtYard, ""), item("b", ExtraItem, AtDepot, ""));
        var samePlace = Doc(item("a", YardItem, AtYard, ""), item("b", DepotItem, AtYard, ",\"active\":true"));
        var disabling = Doc(
            item("a", YardItem, AtYard, ""),
            item("b", DepotItem, AtDepot, Disabled),
            item("c", ExtraItem, Base, "")
        );
        var cases = new (string Name, string File, ModFeature[] On, double[] Expected)[]
        {
            ("own places, none on", separate, None, modObject ? Array.Empty<double>() : new[] { Game }),
            ("own places, one on", separate, ForYard, new[] { AtYard }),
            ("own places, the other on", separate, ForDepot, new[] { AtDepot }),
            ("own places, both on", separate, YardAndDepot, new[] { AtYard, AtDepot }),
            ("own places, both on in the other order", separate, DepotAndYard, new[] { AtYard, AtDepot }),
            ("a base variant, none on", withBase, None, new[] { Base }),
            ("a base variant, both on", withBase, YardAndDepot, new[] { AtYard, AtDepot }),
            ("a shared variant, both on", shared, YardAndDepot, new[] { AtYard }),
            ("a shared variant and another, all on", shared, AllOn, new[] { AtYard, AtDepot }),
            ("equal places, both on", samePlace, YardAndDepot, new[] { AtYard }),
            ("one disables, both on", disabling, YardAndDepot, new[] { AtYard }),
            ("one disables, only that one on", disabling, ForDepot, Array.Empty<double>()),
            ("one disables, all on", disabling, AllOn, new[] { Base, AtYard }),
        };
        foreach (var (name, file, on, expected) in cases)
        {
            using var world = World();
            Play(world, file, on);
            var places = At(modObject ? expected.Append(Game).ToArray() : expected);
            Assert(
                expected.Length == 0 || Groups(world).All(group => group.Active),
                name + ": a variant that disables the object adds no instance"
            );
            Assert(
                Places(world) == places,
                (modObject ? "Mod object, " : "Existing target, ") + name + ": " + Places(world)
            );
        }
    }

    static void AVariantWithoutAPlaceKeepsTheObjectWhereItIs()
    {
        var file = Doc(Building("a", YardItem, null), Building("b", DepotItem, AtDepot));
        foreach (var on in new[] { YardAndDepot, DepotAndYard })
        {
            using var world = World();
            Play(world, file, on);
            Assert(
                Places(world) == At(Game, AtDepot) && X(world, world.Building) == Game,
                "A mod feature without a place of its own keeps the object where the game has it: " + Places(world)
            );
        }
    }

    internal sealed class Holding(params FamilyId[] below) : FakeInspectionScene
    {
        public override IEnumerable<string> MapIds => new[] { "map" };

        public override IEnumerable<SceneObservation> Discover() => Array.Empty<SceneObservation>();

        public override IReadOnlyList<FamilyId> FamiliesBelow(object handle) => below;
    }

    static void AnObjectThatCannotBeDuplicatedStandsAtTheLastPlace()
    {
        var file = Doc(
            Building("a", YardItem, null),
            Building("b", DepotItem, AtDepot),
            Mask("part-yard", YardItem, null, Disabled),
            Mask("part-depot", DepotItem, null, ",\"active\":true")
        );
        foreach (var on in new[] { YardAndDepot, DepotAndYard })
        {
            using var world = World(new Holding(FamilyId.TrackMarker));
            Play(world, file, on);
            var depotLast = on == YardAndDepot;
            Assert(
                Places(world) == At(depotLast ? AtDepot : Game)
                    && world.Building.Parts[0].Active == depotLast
                    && world.Builder.Builds == 0,
                "The last mod feature in the list counts, for its parts too: " + Places(world)
            );
        }
    }

    static void AnotherLoadLeavesNoInstanceOfTheEarlierSettings(bool reenters)
    {
        var file = Doc(
            Building("a", YardItem, AtYard),
            Building("b", DepotItem, AtDepot),
            Building("c", ExtraItem, Base)
        );
        using var world = World();
        Play(world, file, AllOn);
        Assert(Places(world) == At(Base, AtYard, AtDepot), "Three places with all on");
        foreach (
            var (on, places) in new[]
            {
                (DepotAndExtra, At(Base, AtDepot)),
                (ForExtra, At(Base)),
                (AllOn, At(Base, AtYard, AtDepot)),
            }
        )
        {
            if (reenters)
                world.Engine.Reenter();
            Play(world, file, on);
            Assert(Places(world) == places, "Only what the new settings ask for stands: " + Places(world));
        }
    }

    static void PartsGoWithTheInstanceOfTheirModFeature()
    {
        var file = Doc(
            Building("a", YardItem, AtYard),
            Building("b", DepotItem, AtDepot),
            Mask("moved", "", Game + 2),
            Item("off", Target(ModObjectTests.Station + "/Ramp", ChildObjects.Structure), YardItem, null, Disabled),
            Item("dark", Target(ModObjectTests.Station + "/Lamp", ChildObjects.Structure), DepotItem, null, Disabled)
        );
        using var world = World();
        world.World.PartsAt[ModObjectTests.Station + "/Ramp"] = new List<object> { world.Building.Parts[1] };
        world.World.PartsAt[ModObjectTests.Station + "/Lamp"] = new List<object> { world.Building.Parts[2] };
        Play(world, file, YardAndDepot);
        Assert(Places(world) == At(AtYard, AtDepot), "The group stands at both places");
        foreach (var group in Groups(world))
        {
            var (x, yard) = (X(world, group), X(world, group) == AtYard);
            Assert(
                Near(
                    NotNull(world.World.ObservePart(group.Parts[0]).Part.Placement).Position,
                    new[] { x + 2, 9, 1473 }
                ),
                "A part that this mod moved stands in the same way in each group"
            );
            Assert(
                group.Parts[1].Active == !yard && group.Parts[2].Active == yard,
                "A part follows the mod feature of the group that it is in"
            );
        }
    }

    static void AnInstanceOfAPartFollowsTheGroupThatMoved()
    {
        var file = Doc(Building("a", "", AtYard), Mask("b", YardItem, Game + 20), Mask("c", DepotItem, Game + 30));
        using var world = World();
        Play(world, file, YardAndDepot);
        var copy = Groups(world).Single(group => group != world.Building);
        Assert(
            X(world, copy) == AtYard + 20
                && Near(
                    NotNull(world.World.ObservePart(world.Building.Parts[0]).Part.Placement).Position,
                    new[] { AtYard + 30, 9, 1473 }
                ),
            "Both places of the part are seen from where its group stands: " + Places(world)
        );
    }

    static void AnInstanceShowsAndHidesWithTheProgressOfTheGame()
    {
        var places = Doc(
            Building("a", YardItem, AtYard),
            Building("b", DepotItem, AtDepot),
            Building("c", ExtraItem, Base)
        );
        var duplicate = Doc(Duplicate("a", YardItem, AtYard), Duplicate("b", DepotItem, AtDepot));
        var hide = Doc(Building("hide", "", null, Disabled));
        foreach (var kind in new[] { GameSwitch.Progression, GameSwitch.MapFeature })
        foreach (var unlocked in new[] { false, true })
        foreach (
            var (name, file, disabled, whenUnlocked, whenLocked) in new[]
            {
                ("places of the object", places, false, At(Base, AtYard, AtDepot), ""),
                ("places of an object that another mod disables", places, true, "", ""),
                ("places of a duplicate", duplicate, false, At(Game, AtYard, AtDepot), At(AtYard, AtDepot)),
            }
        )
        {
            using var world = new ModObjectSourceTests.World((ModObjectTests.Station, Game - 1000, null));
            var building = world.At[ModObjectTests.Station];
            building.RootCulling = null;
            building.Constructed = true;
            building.Switch = kind;
            building.Active = unlocked;
            string Shown() =>
                At(
                    world
                        .Groups.Objects.Values.SelectMany(found => found)
                        .Cast<FakeGroup>()
                        .Where(group => group.Active)
                        .Select(group => Math.Round(NotNull(world.Groups.Observe(group).Root.Placement).Position[0], 3))
                        .ToArray()
                );
            void Progress(bool to)
            {
                world.Groups.Controller(building, to);
                Assert(Shown() == (to ? whenUnlocked : whenLocked), name + ", unlocked " + to + ": " + Shown());
            }
            void Load(params ModFeature[] on)
            {
                var mods = new List<LoadedMod>
                {
                    RuntimeRuns
                        .Mod(new PatchSource("author/pack", null, "1.0"), file)
                        .Following(() => ModFeaturesOn.Of(on)),
                };
                if (disabled)
                    mods.Insert(0, RuntimeRuns.Mod(new PatchSource("other/pack", null, "1.0"), hide));
                var loaded = new PatchRuntime(
                    world.Engine,
                    new TestDiagnostics(),
                    ModFeature.RequiredVersion,
                    "game"
                ).ApplyLoaded(mods, null);
                Assert(
                    loaded.All(mod => NotNull(mod.Result).Outcomes.Values.All(outcome => outcome.Applied)),
                    name + " is applied"
                );
            }
            Load(AllOn);
            Assert(Shown() == (unlocked ? whenUnlocked : whenLocked), name + ", after loading: " + Shown());
            Progress(!unlocked);
            Progress(unlocked);
            Load();
            Assert(
                disabled || !world.Groups.Diverted(building),
                "Without instances, the game switches the object itself again"
            );
        }
    }

    internal sealed class Visibility : IObjectVisibility
    {
        public readonly HashSet<object> Hidden = new HashSet<object>();

        public void Hide(object target) => Hidden.Add(target);

        public void Show(object target) => Hidden.Remove(target);

        public void Refresh() { }
    }

    static void EachInstanceFollowsItsOwnMilestoneLink()
    {
        static string Link(string moment) =>
            ",\"relationships\":{\"milestoneLink\":{\""
            + moment
            + "\":{\"milestone\":\"M1\",\"moment\":\"completed\"}}}";
        var milestones = new FakeTrackScene();
        milestones.Unlocks["M1"] = Array.Empty<string>();
        foreach (var on in new[] { YardAndDepot, DepotAndYard })
        {
            milestones.Progressions.Remove("M1");
            using var world = World();
            world.Scene.Milestones = milestones;
            world.Scene.Tracks = milestones;
            var visibility = new Visibility();
            var runtime = new PatchRuntime(world.Engine, new TestDiagnostics(), "1.3.0", "game");
            runtime.HideUntilLinked(visibility);
            runtime.ApplyLoaded(
                new[]
                {
                    RuntimeRuns
                        .Mod(
                            new PatchSource("author/pack", null, "1.0"),
                            Doc(
                                Building("a", YardItem, AtYard, Link("appears")),
                                Building("b", DepotItem, AtDepot, Link("disappears"))
                            )
                        )
                        .Following(() => ModFeaturesOn.Of(on)),
                },
                null
            );
            double Shown() => X(world, Groups(world).Single(group => !visibility.Hidden.Contains(group)));
            Assert(Shown() == AtDepot, "Before the milestone, only the one that disappears with it shows");
            milestones.Progressions["M1"] = (MilestoneProgress.Completed, Array.Empty<string>());
            runtime.UpdateLinkedObjects();
            Assert(Shown() == AtYard, "After the milestone, only the one that appears with it shows");
        }
    }
}
