// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class UnderlyingModTests
{
    static readonly double[] Upright = { 0, 0, 0, 1 };
    static readonly string[] WholeSegment =  { "S-bryson" },
        UnderlyingHalf =  { "S-bryson-a" },
        OwnHalf =  { "S-bryson-b" };

    internal sealed class Setting
    {
        internal required string Name;
        internal required SceneTargetHandler Scene;
        internal required TargetIdentity Target;
        internal required string Value;
        internal required Func<string> Read;
        internal required string Unpatched,
            Underlying,
            Own;
        internal required Func<PatchEditingSession, Outcome> SetOwn,
            SetUnderlying,
            SetOther;
        internal Func<PatchEditingSession, Outcome>? SetUnpatched,
            Clear;
        internal Action? LoseTrack;
        internal bool Unique;

        internal string Entry(string id) =>
            "\"" + id + "\":{\"target\":" + LayeredMap.TargetJson(Target) + "," + Value + ",\"dependsOn\":[]}";
    }

    internal static string Text(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    static string Place(double x) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":[" + Text(x) + ",0,0],\"rotation\":[0,0,0,1]}";

    static Placement At(double x) => new Placement(new[] { x, 0, 0 }, Upright);

    internal static IEnumerable<Func<Setting>> Settings()
    {
        yield return FixedPlacement;
        yield return FollowingPlacementSetting;
        yield return PartPlacement;
        yield return Activity;
        yield return MarkerTrack;
        yield return MarkerIdSetting;
        yield return PadTrack;
        yield return PadLength;
        yield return Circuit;
        yield return DetachedCircuit;
        yield return Segments;
        yield return StarterTrack;
        yield return StarterWreck;
        yield return Bell;
    }

    static readonly TargetIdentity BoxTarget = new TargetIdentity("s", "p", "c");

    internal static (FakeTrackScene Scene, Box Box) BoxScene()
    {
        var scene = new FakeTrackScene { Origin = 0 };
        var box = new Box { X = 1, Rotation = (double[])Upright.Clone() };
        scene.Objects["p"] = new List<object> { box };
        scene.Objects["q"] = new List<object> { new Box { Rotation = (double[])Upright.Clone() } };
        scene.Poses["node:N1"] = new TrackPose(new[] { 20.0, 0, 0 }, Upright);
        return (scene, box);
    }

    static Setting FixedPlacement()
    {
        var (scene, box) = BoxScene();
        return new Setting
        {
            Name = "fixed placement",
            Scene = scene,
            Target = BoxTarget,
            Value = Place(10),
            Read = () => Text(box.X),
            Unpatched = "1",
            Underlying = "10",
            Own = "30",
            SetOwn = s => s.Edit(BoxTarget, At(30), null),
            SetUnderlying = s => s.Edit(BoxTarget, At(10), null),
            SetUnpatched = s => s.Edit(BoxTarget, At(1), null),
            SetOther = s => s.Edit(BoxTarget, null, false),
        };
    }

    static readonly TargetIdentity PartTarget = ModObjectTests.PartId(ModObjectTests.Part);

    static double PartX(ModObjectTests.Loaded world) =>
        NotNull(world.World.ObservePart(world.Building.Parts[0]).Part.Placement).Position[0];

    static Placement PartAt(double x) => new Placement(new[] { x, 9, 1478 }, Upright);

    static string PlaceInMap(double x, double z) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":[" + Text(x) + ",9," + Text(z) + "],\"rotation\":[0,0,0,1]}";

    static Setting PartPlacement()
    {
        var world = new ModObjectTests.Loaded();
        return new Setting
        {
            Name = "placement of a group's part",
            Scene = world.Scene,
            Target = PartTarget,
            Value = PlaceInMap(1738, 1478),
            Read = () => Text(PartX(world)),
            Unpatched = "1733",
            Underlying = "1738",
            Own = "1743",
            SetOwn = s => s.Edit(PartTarget, PartAt(1743), null),
            SetUnderlying = s => s.Edit(PartTarget, PartAt(1738), null),
            SetUnpatched = s => s.Edit(PartTarget, PartAt(1733), null),
            SetOther = s => s.Edit(PartTarget, null, false),
        };
    }

    static void APartKeepsItsPlaceInAGroupThatTheUnderlyingModMoves()
    {
        using var world = new ModObjectTests.Loaded();
        string Item(string id, TargetIdentity target, string value) =>
            "\"" + id + "\":{\"target\":" + LayeredMap.TargetJson(target) + "," + value + ",\"dependsOn\":[]}";
        var station = ModObjectTests.Id(ModObjectTests.Station);
        var map = new LayeredMap(
            world.Scene,
            Doc(Item("group", station, PlaceInMap(1833, 1473)), Item("part", PartTarget, PlaceInMap(1738, 1478)))
        );
        Assert(Math.Abs(PartX(world) - 1838) < 0.001, "The part moves with its group: " + PartX(world));
        Succeeds(map.Session.Edit(PartTarget, PartAt(1843), null), "The part moves");
        Assert(Math.Abs(PartX(world) - 1843) < 0.001, "The part is at the edited place: " + PartX(world));
        Succeeds(map.Session.Edit(station, new Placement(new[] { 1933.0, 9, 1473 }, Upright), null), "The group moves");
        Assert(Math.Abs(PartX(world) - 1943) < 0.001, "The edited part moves with the group: " + PartX(world));
        Succeeds(map.Session.Remove(PartTarget), "Removing the part's edit");
        Assert(Math.Abs(PartX(world) - 1938) < 0.001, "The underlying offset is back: " + PartX(world));
        Succeeds(map.Session.Remove(station), "Removing the group's edit");
        Assert(
            Math.Abs(PartX(world) - 1838) < 0.001 && map.Entries.Count == 0,
            "The part is back at the underlying place: " + PartX(world)
        );
    }

    static string Spans(IReadOnlyList<SpanRange>? ranges) =>
        String.Join(
            "; ",
            NotNull(ranges)
                .SelectMany(range => new[] { range.From, range.To })
                .Select(at => at.Segment + " " + at.End + " " + Text(at.Distance))
        );

    static void ADetachedCircuitOpensWithTheSpansThatClearCircuitGivesBack()
    {
        foreach (var underlying in new[] { true, false })
        {
            var setting = Circuit();
            using var disposable = setting.Scene as IDisposable;
            var map = new LayeredMap(setting.Scene, underlying ? Doc(setting.Entry("shared")) : null);
            CircuitCoverage Shown() => NotNull(map.Session.Coverage(setting.Target)[Pipr]);
            Succeeds(map.Session.Cover(setting.Target, "Pipr", CircuitCoverage.Detached), "Detach");
            var opened = NotNull(map.Session.WithSpansToRestore(setting.Target, Pipr, Shown()));
            Assert(opened.Kind == CircuitKind.Detached, "The circuit is detached");
            Succeeds(map.Session.Cover(setting.Target, "Pipr", null), "Clear circuit");
            Assert(
                Spans(opened.SpanRanges) == Spans(Shown().CurrentRanges),
                "Clear circuit gives back " + Spans(Shown().CurrentRanges) + ", not " + Spans(opened.SpanRanges)
            );
        }
    }

    static void ACircuitOfTheUnderlyingModLeavesTheBellAsItWas()
    {
        foreach (var underlying in new[] { false, true })
        {
            var bell = Bell();
            using var disposable = bell.Scene as IDisposable;
            var circuit =
                "\"circuit\":{\"target\":"
                + LayeredMap.TargetJson(bell.Target)
                + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{"
                + CoverageKit.Tracks("Pipr")
                + "}}},\"dependsOn\":[]}";
            var map = new LayeredMap(bell.Scene, underlying ? Doc(circuit) : null);
            Succeeds(NotNull(bell.SetUnpatched)(map.Session), "The default bell");
            Assert(
                (string?)map.Entry(bell.Target)?["relationships"]?["crossingBell"] == CrossingBellChoice.Default,
                "The chosen bell is stored, circuit in the underlying mod: " + underlying
            );
        }
    }

    static void TheLastUnderlyingModWins()
    {
        string Item(string id, string value) =>
            "\"" + id + "\":{\"target\":" + LayeredMap.TargetJson(BoxTarget) + "," + value + ",\"dependsOn\":[]}";
        string Follow(double offset) =>
            FollowingPlacementJson(TrackNodeAnchor("N1"), "[" + Text(offset) + ",0,0]", "[0,0,0,1]");
        foreach (
            var (second, active, x, moved, follows) in new[]
            {
                ("\"active\":true", true, 25, 45, LayeredMap.Underlying),
                (Follow(7), false, 27, 47, LayeredMap.Overriding),
                (Follow(7) + ",\"active\":true", true, 27, 47, LayeredMap.Overriding),
                (Place(10), false, 10, 10, null),
            }
        )
        {
            var (scene, box) = BoxScene();
            var map = new LayeredMap(
                scene,
                Doc(Item("same", Follow(5) + ",\"active\":false")),
                overriding: Doc(Item("same", second))
            );
            void Reads(double at, bool on, string when) =>
                Assert(
                    box.X == at && box.Active == on,
                    second + " over a following, inactive object, " + when + ": " + box.X + " " + box.Active
                );
            Reads(x, active, "at the load");
            Succeeds(map.Session.Edit(BoxTarget, At(60), !active), "The edited mod's values");
            Reads(60, !active, "after the edit");
            Succeeds(map.Session.Remove(BoxTarget), "Remove modification");
            Reads(x, active, "after the removal");
            scene.Poses["node:N1"] = new TrackPose(new[] { 40.0, 0, 0 }, Upright);
            var update = map.Session.ReconcileFollowingAndPads().SingleOrDefault().Value;
            Assert(
                update?.Supplier?.Identifier == follows && update?.Applied != false,
                second + ": the update belongs to the mod that places the object: " + update?.Error
            );
            Reads(moved, active, "after a track edit");
            Succeeds(map.Session.Recheck(BoxTarget), "Recheck");
            Reads(moved, active, "after Recheck");
        }
    }

    static Setting FollowingPlacementSetting()
    {
        var (scene, box) = BoxScene();
        return new Setting
        {
            Name = "following placement",
            Scene = scene,
            Target = BoxTarget,
            Value = FollowingPlacementJson(TrackNodeAnchor("N1"), "[5,0,0]", "[0,0,0,1]"),
            Read = () => Text(box.X),
            Unpatched = "1",
            Underlying = "25",
            Own = "30",
            SetOwn = s => s.Edit(BoxTarget, At(30), null),
            SetUnderlying = s => s.Edit(BoxTarget, At(25), null),
            SetUnpatched = s => s.Edit(BoxTarget, At(1), null),
            SetOther = s => s.Edit(BoxTarget, null, false),
            LoseTrack = () => scene.Poses.Remove("node:N1"),
        };
    }

    static Setting Activity()
    {
        var (scene, box) = BoxScene();
        return new Setting
        {
            Name = "activity",
            Scene = scene,
            Target = BoxTarget,
            Value = "\"active\":false",
            Read = () => box.Active ? "on" : "off",
            Unpatched = "on",
            Underlying = "off",
            Own = "on",
            SetOwn = s => s.Edit(BoxTarget, null, true),
            SetUnderlying = s => s.Edit(BoxTarget, null, false),
            SetUnpatched = s => s.Edit(BoxTarget, null, true),
            SetOther = s => s.Edit(BoxTarget, At(30), null),
            Clear = s => s.ClearActivity(BoxTarget),
        };
    }

    static readonly TargetIdentity MarkerTarget = new TargetIdentity(
        "s",
        "marker",
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );

    internal static (FakeMarkerWorld World, FakeMarker Marker, SceneCapabilities Scene) MarkerWorld()
    {
        var world = new FakeMarkerWorld { Origin = 0 };
        var marker = new FakeMarker
        {
            Id = "Mraw",
            Segment = "Sjdl",
            Distance = 10,
        };
        var twin = new FakeMarker
        {
            Id = "Mtwin",
            Segment = "S9sc",
            Distance = 20,
        };
        world.Objects["marker"] = new List<object> { marker };
        world.Objects["twin"] = new List<object> { twin };
        foreach (var m in new[] { marker, twin })
        {
            world.Load(m);
            m.CachedGroup = world.Groups[NotNull(m.Segment)];
        }
        var scene = new SceneCapabilities(() => world.MapIds);
        scene.Add(new TrackMarkerScene(world, Capability.Unchecked));
        return (world, marker, scene);
    }

    static MarkerBinding Track(string segment, double distance) =>
        MarkerBinding.At(new TrackLocation(segment, "a", distance));

    static string TrackJson(string segment, double distance) =>
        "{\"segment\":\"" + segment + "\",\"end\":\"a\",\"distance\":" + Text(distance) + "}";

    static Setting MarkerTrack()
    {
        var (world, marker, scene) = MarkerWorld();
        return new Setting
        {
            Name = "track binding",
            Scene = scene,
            Target = MarkerTarget,
            Value = "\"relationships\":{\"trackMarker\":" + TrackJson("S9sc", 40) + "}",
            Read = () => marker.Segment + " " + Text(marker.Distance),
            Unpatched = "Sjdl 10",
            Underlying = "S9sc 40",
            Own = "Nnew 50",
            SetOwn = s => s.Bind(MarkerTarget, Track("Nnew", 50)),
            SetUnderlying = s => s.Bind(MarkerTarget, Track("S9sc", 40)),
            SetUnpatched = s => s.Bind(MarkerTarget, Track("Sjdl", 10)),
            SetOther = s => s.Edit(MarkerTarget, null, false),
            Clear = s => s.Bind(MarkerTarget, null),
            LoseTrack = () => world.Segments.Remove("S9sc"),
        };
    }

    static Setting MarkerIdSetting()
    {
        var (_, marker, scene) = MarkerWorld();
        return new Setting
        {
            Name = "marker ID",
            Scene = scene,
            Target = MarkerTarget,
            Value = "\"markerId\":\"Mbase\"",
            Read = () => marker.Id,
            Unpatched = "Mraw",
            Underlying = "Mbase",
            Own = "Mown",
            SetOwn = s => s.SetMarkerId(MarkerTarget, "Mown", null),
            SetUnderlying = s => s.SetMarkerId(MarkerTarget, "Mbase", null),
            SetUnpatched = s => s.SetMarkerId(MarkerTarget, "Mraw", null),
            SetOther = s => s.Edit(MarkerTarget, null, false),
            Clear = s => s.SetMarkerId(MarkerTarget, null, null),
            Unique = true,
        };
    }

    static readonly TargetIdentity PadTarget = new TargetIdentity(
        "s",
        "pad",
        "Track.TrackMarker",
        CrossingPadScene.Structure
    );

    internal static (FakePadWorld World, FakeMarker Pad, CrossingPadScene Scene) PadWorld()
    {
        var world = new FakePadWorld { Origin = 0 };
        var pad = new FakeMarker
        {
            Id = "Mpad",
            Segment = "S9sc",
            Distance = 100,
        };
        world.Objects["pad"] = new List<object> { pad };
        world.Load(pad);
        world.Relative(pad);
        world.Generated(pad);
        return (world, pad, new CrossingPadScene(world, Capability.Unchecked));
    }

    static Setting PadTrack()
    {
        var (world, pad, scene) = PadWorld();
        world.Segments["Sj7c"] = new List<double> { 400 };
        return new Setting
        {
            Name = "pad track binding",
            Scene = scene,
            Target = PadTarget,
            Value = "\"relationships\":{\"trackMarker\":" + TrackJson("Sj7c", 40) + "}",
            Read = () => pad.Segment + " " + Text(pad.Distance),
            Unpatched = "S9sc 100",
            Underlying = "Sj7c 40",
            Own = "Nnew 50",
            SetOwn = s => s.Bind(PadTarget, Track("Nnew", 50)),
            SetUnderlying = s => s.Bind(PadTarget, Track("Sj7c", 40)),
            SetUnpatched = s => s.Bind(PadTarget, Track("S9sc", 100)),
            SetOther = s => s.Edit(PadTarget, null, false),
            Clear = s => s.Bind(PadTarget, null),
            LoseTrack = () => world.Segments.Remove("Sj7c"),
        };
    }

    static Setting PadLength()
    {
        var (world, pad, scene) = PadWorld();
        return new Setting
        {
            Name = "pad length",
            Scene = scene,
            Target = PadTarget,
            Value = "\"padLength\":12",
            Read = () => Text(world.PadLength(pad)),
            Unpatched = "20",
            Underlying = "12",
            Own = "15",
            SetOwn = s => s.SetPadLength(PadTarget, 15),
            SetUnderlying = s => s.SetPadLength(PadTarget, 12),
            SetUnpatched = s => s.SetPadLength(PadTarget, 20),
            SetOther = s => s.Bind(PadTarget, Track("S9sc", 110)),
            Clear = s => s.SetPadLength(PadTarget, null),
        };
    }

    static string Detection(CoverageKit.Fixture f) =>
        f
            .Crossing.Circuits.Where(c => c.Addition == null)
            .SelectMany(c => c.Spans)
            .Select(span => span.Range.From.Segment)
            .FirstOrDefault(segment => segment != "Sother") switch
        {
            "Sold" => "old",
            "Snew" => "new",
            "Sspur" => "spur",
            var other => other ?? "none",
        };

    static readonly CircuitKey Pipr = CircuitKey.Native("Pipr");

    static Setting Circuit()
    {
        var f = new CoverageKit.Fixture();
        return new Setting
        {
            Name = "circuit",
            Scene = f.Scene,
            Target = CoverageKit.Crossing,
            Value = "\"relationships\":{\"crossingCoverage\":{\"circuits\":{" + CoverageKit.Tracks("Pipr") + "}}}",
            Read = () => Detection(f),
            Unpatched = "old",
            Underlying = "new",
            Own = "spur",
            SetOwn = s => s.Cover(CoverageKit.Crossing, "Pipr", CoverageKit.Selected("Sspur")),
            SetUnderlying = s => s.Cover(CoverageKit.Crossing, "Pipr", CoverageKit.Selected()),
            SetUnpatched = s => s.Cover(CoverageKit.Crossing, "Pipr", CoverageKit.Selected("Sold")),
            SetOther = s => s.AddDetection(CoverageKit.Crossing, "extra", CoverageKit.Extra("Sspur")),
            Clear = s => s.Cover(CoverageKit.Crossing, "Pipr", null),
            LoseTrack = () => f.World.Segments.Remove("Snew"),
        };
    }

    static Setting DetachedCircuit()
    {
        var f = new CoverageKit.Fixture();
        return new Setting
        {
            Name = "detached circuit",
            Scene = f.Scene,
            Target = CoverageKit.Crossing,
            Value = "\"relationships\":{\"crossingCoverage\":{\"circuits\":{" + CoverageKit.Detached("Pipr") + "}}}",
            Read = () => Detection(f),
            Unpatched = "old",
            Underlying = "none",
            Own = "spur",
            SetOwn = s => s.Cover(CoverageKit.Crossing, "Pipr", CoverageKit.Selected("Sspur")),
            SetUnderlying = s => s.Cover(CoverageKit.Crossing, "Pipr", CircuitCoverage.Detached),
            SetUnpatched = s => s.Cover(CoverageKit.Crossing, "Pipr", CoverageKit.Selected("Sold")),
            SetOther = s => s.AddDetection(CoverageKit.Crossing, "extra", CoverageKit.Extra()),
            Clear = s => s.Cover(CoverageKit.Crossing, "Pipr", null),
        };
    }

    static readonly TargetIdentity BridgeTarget = new TargetIdentity(
        "BushnellWhittier-MapManager",
        "World/Large Scenery/Bryson/Bridge 1",
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );

    static Setting Segments()
    {
        var f = ConstructionSegmentTests.Split();
        f.World.Graph["S-bryson"] = 1;
        return new Setting
        {
            Name = "construction segments",
            Scene = f.Scene,
            Target = BridgeTarget,
            Value = "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-bryson-a\"]}}",
            Read = () => String.Join(",", f.World.SegmentsOf[f.Bridge1]),
            Unpatched = "S-bryson",
            Underlying = "S-bryson-a",
            Own = "S-bryson-b",
            SetOwn = s => s.SetConstructionSegments(BridgeTarget, OwnHalf, null),
            SetUnderlying = s => s.SetConstructionSegments(BridgeTarget, UnderlyingHalf, null),
            SetUnpatched = s => s.SetConstructionSegments(BridgeTarget, WholeSegment, null),
            SetOther = s => s.Edit(BridgeTarget, new Placement(new[] { 2395.0, 532, 4315 }, Upright), null),
            Clear = s => s.SetConstructionSegments(BridgeTarget, null, null),
            LoseTrack = () => f.World.Graph.Remove("S-bryson-a"),
        };
    }

    static readonly TargetIdentity HopperTarget = new TargetIdentity(
        "level4",
        "Setups/Starter Equipment Setup/starter-ewh-int2",
        "Track.TrackMarker",
        StarterPlacementScene.Structure
    );

    static Setting StarterTrack()
    {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        return new Setting
        {
            Name = "starter track location",
            Scene = scene,
            Target = HopperTarget,
            Value = "\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":" + TrackJson("S1", 80) + "}",
            Read = () => hopper.Segment + " " + Text(hopper.Distance),
            Unpatched = "S2 90",
            Underlying = "S1 80",
            Own = "S2 80",
            SetOwn = s => s.PlaceStarter(HopperTarget, new TrackLocation("S2", "a", 80)),
            SetUnderlying = s => s.PlaceStarter(HopperTarget, new TrackLocation("S1", "a", 80)),
            SetUnpatched = s => s.PlaceStarter(HopperTarget, new TrackLocation("S2", "a", 90)),
            SetOther = s => s.SetStarterWreck(HopperTarget, true),
            Clear = s => s.ClearStarterTrack(HopperTarget),
            LoseTrack = () => world.Segments.Remove("S1"),
        };
    }

    static Setting StarterWreck()
    {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        return new Setting
        {
            Name = "starter wreck",
            Scene = scene,
            Target = HopperTarget,
            Value = "\"starterPlacement\":{\"setup\":\"ewh-steam\",\"wreck\":true}",
            Read = () => world.Placements.Single(p => ReferenceEquals(p.Marker, hopper)).Wreck ? "wreck" : "upright",
            Unpatched = "upright",
            Underlying = "wreck",
            Own = "upright",
            SetOwn = s => s.SetStarterWreck(HopperTarget, false),
            SetUnderlying = s => s.SetStarterWreck(HopperTarget, true),
            SetUnpatched = s => s.SetStarterWreck(HopperTarget, false),
            SetOther = s => s.PlaceStarter(HopperTarget, new TrackLocation("S1", "a", 90)),
        };
    }

    static Setting Bell()
    {
        const string custom = "example/dutch-bell";
        var f = new CoverageKit.Fixture();
        var bells = new CrossingBellChoiceTests.FakeBellWorld();
        bells.Selected[f.Crossing] = CrossingBellChoice.Default;
        bells.Selected[f.Other] = CrossingBellChoice.Default;
        f.Scene.Dispose();
        f.Scene = new CrossingCoverageScene(f.World, Capability.Unchecked, bellChoice: bells);
        return new Setting
        {
            Name = "crossing bell",
            Scene = f.Scene,
            Target = CoverageKit.Crossing,
            Value = "\"relationships\":{\"crossingBell\":\"" + custom + "\"}",
            Read = () => bells.Selected[f.Crossing] ?? "null",
            Unpatched = CrossingBellChoice.Default,
            Underlying = custom,
            Own = CrossingBellChoice.None,
            SetOwn = s => s.SetCrossingBell(CoverageKit.Crossing, CrossingBellChoice.None),
            SetUnderlying = s => s.SetCrossingBell(CoverageKit.Crossing, custom),
            SetUnpatched = s => s.SetCrossingBell(CoverageKit.Crossing, CrossingBellChoice.Default),
            SetOther = s => s.Cover(CoverageKit.Crossing, "P6id", CircuitCoverage.Detached),
        };
    }

    public static void Run()
    {
        OperationsKeepTheUnderlyingValue();
        SettingsStayEditableWithoutTheUnderlyingTrack();
        APartKeepsItsPlaceInAGroupThatTheUnderlyingModMoves();
        ADetachedCircuitOpensWithTheSpansThatClearCircuitGivesBack();
        ACircuitOfTheUnderlyingModLeavesTheBellAsItWas();
        TheLastUnderlyingModWins();
        Console.WriteLine("PASS: underlying mods in the native map editor");
    }

    static void Succeeds(Outcome outcome, string step) => Assert(outcome.Applied, step + " applies: " + outcome.Error);

    static void SettingsStayEditableWithoutTheUnderlyingTrack()
    {
        foreach (var make in Settings())
        {
            var setting = make();
            using var disposable = setting.Scene as IDisposable;
            if (setting.LoseTrack is not { } lose)
                continue;
            var map = new LayeredMap(setting.Scene, Doc(setting.Entry("shared")));
            void Reads(string expected, string when) =>
                Assert(
                    setting.Read() == expected,
                    setting.Name + " without its track, " + when + " reads " + setting.Read() + ", not " + expected
                );
            void Do(Func<PatchEditingSession, Outcome> act, string step) =>
                Succeeds(act(map.Session), setting.Name + " without its track, " + step);
            lose();
            _ = map.Session.ReconcileFollowingAndPads();
            Reads(setting.Underlying, "the map");
            Do(setting.SetOther, "another setting");
            Reads(setting.Underlying, "another setting");
            map.MapEditor.Undo();
            Reads(setting.Underlying, "Undo");
            Do(setting.SetOwn, "the own value");
            Reads(setting.Own, "the own value");
            map.MapEditor.Undo();
            Reads(setting.Underlying, "Undo of the own value");
            map.MapEditor.Redo();
            Reads(setting.Own, "Redo of the own value");
            Do(s => s.Recheck(setting.Target), "Recheck");
            Do(setting.Clear ?? (s => s.Remove(setting.Target)), "Clear");
            Reads(setting.Underlying, "Clear");
            Do(s => s.Recheck(setting.Target), "Recheck of the underlying value");
            Assert(
                map.Session.IncompleteOperation == null && map.Entries.Count == 0,
                setting.Name + " without its track: every step completes: " + map.Session.IncompleteOperation
            );
        }
    }

    static void OperationsKeepTheUnderlyingValue()
    {
        foreach (var make in Settings())
        foreach (var file in new[] { null, Doc() })
        {
            var name = make().Name + (file == null ? " without an edited file" : " with an edited file") + ": ";
            void Case(string operation, string? edited, Action<Setting, LayeredMap> run)
            {
                var setting = make();
                using var disposable = setting.Scene as IDisposable;
                Assert(setting.Read() == setting.Unpatched, name + "starts unpatched, not " + setting.Read());
                var map = new LayeredMap(setting.Scene, Doc(setting.Entry("shared")), edited);
                try
                {
                    run(setting, map);
                }
                catch (TestFailureException e)
                {
                    throw new TestFailureException(name + operation + ": " + e.Message);
                }
            }

            void Reads(Setting setting, string expected, string when) =>
                Assert(setting.Read() == expected, when + " reads " + setting.Read() + ", not " + expected);

            Case("load", file, (setting, map) =>
            {
                Reads(setting, setting.Underlying, "The map");
                Assert(!map.Session.IsChanged(setting.Target) && map.Entries.Count == 0, "Nothing counts as changed");
            });
            Case("another setting", file, (setting, map) =>
            {
                Succeeds(setting.SetOther(map.Session), "The other setting");
                Reads(setting, setting.Underlying, "After the edit");
                Assert(map.Session.IsChanged(setting.Target), "The object counts as changed");
                map.MapEditor.Undo();
                Reads(setting, setting.Underlying, "After Undo");
                map.MapEditor.Redo();
                Reads(setting, setting.Underlying, "After Redo");
                Assert(map.MapEditor.Save() == null, "Save succeeds");
                map.MapEditor.Undo();
                Reads(setting, setting.Underlying, "After Undo of the saved edit");
                map.MapEditor.Redo();
                Succeeds(map.Session.Recheck(setting.Target), "Recheck");
                Reads(setting, setting.Underlying, "After Recheck");
                Succeeds(map.Session.Remove(setting.Target), "Remove modification");
                Reads(setting, setting.Underlying, "After Remove modification");
                Assert(map.Entries.Count == 0, "The edited file is empty again");
            });
            Case("own value", file, (setting, map) =>
            {
                Succeeds(setting.SetOwn(map.Session), "The own value");
                Reads(setting, setting.Own, "After the edit");
                map.MapEditor.Undo();
                Reads(setting, setting.Underlying, "After Undo");
                map.MapEditor.Redo();
                Reads(setting, setting.Own, "After Redo");
                Succeeds(map.Session.Remove(setting.Target), "Remove modification");
                Reads(setting, setting.Underlying, "After Remove modification");
                map.MapEditor.Undo();
                Reads(setting, setting.Own, "After Undo of the removal");
                if (setting.Clear is { } clear)
                {
                    Succeeds(clear(map.Session), "Clear");
                    Reads(setting, setting.Underlying, "After Clear");
                    Assert(map.Entries.Count == 0, "Clear leaves nothing in the edited file");
                }
            });
            Case("a repeated load pass", file, (setting, map) =>
            {
                Succeeds(setting.SetOwn(map.Session), "The own value");
                Assert(map.MapEditor.Save() == null, "Save succeeds");
                map.Repeat();
                Reads(setting, setting.Own, "After the load pass");
                Succeeds(map.Session.Remove(setting.Target), "Remove modification");
                Reads(setting, setting.Underlying, "After Remove modification");
            });
            Case("Use file version and Import", file, (setting, map) =>
            {
                Succeeds(setting.SetOther(map.Session), "The other setting");
                Assert(map.MapEditor.Save() == null, "Save succeeds");
                var otherOnly = map.Store.Patch;
                Succeeds(setting.SetOwn(map.Session), "The own value");
                Assert(map.MapEditor.Save() == null, "Save succeeds");
                map.Store.Patch = otherOnly;
                map.Session.CheckFileVersion();
                Succeeds(map.Session.UseFileVersion(map.Session.ObservedVersion), "Use file version");
                Reads(setting, setting.Underlying, "After Use file version");
                var importing = make();
                using var disposable = importing.Scene as IDisposable;
                var imported = new LayeredMap(importing.Scene, Doc(importing.Entry("shared")), file);
                imported.Store.Patch = otherOnly;
                imported.Session.CheckFileVersion();
                Succeeds(imported.Session.OpenImport(), "The import");
                Succeeds(imported.Session.ApplyImport(), "Import");
                Assert(imported.Session.IsChanged(importing.Target), "The import brings the other setting");
                Reads(importing, importing.Underlying, "After Import");
            });
            Case("the unpatched value", file, (setting, map) =>
            {
                Succeeds(NotNull(setting.SetUnpatched)(map.Session), "The unpatched value");
                Reads(setting, setting.Unpatched, "After the edit");
                Assert(map.Entry(setting.Target) != null, "The value is stored");
                Assert(map.MapEditor.Save() == null, "Save succeeds");
                var reloaded = make();
                using var disposable = reloaded.Scene as IDisposable;
                _ = new LayeredMap(reloaded.Scene, Doc(setting.Entry("shared")), map.Store.Patch);
                Reads(reloaded, setting.Unpatched, "After a reload");
            });
            Case("the underlying value", file, (setting, map) =>
            {
                Succeeds(setting.SetUnderlying(map.Session), "The same value");
                Assert(map.Entries.Count == 0, "A value equal to the underlying value isn't stored");
                Succeeds(setting.SetOwn(map.Session), "The own value");
                Succeeds(setting.SetUnderlying(map.Session), "Back to the underlying value");
                Reads(setting, setting.Underlying, "After the edit");
                Assert(map.Entries.Count == 0, "Returning to the underlying value removes the stored value");
            });
        }
        foreach (var make in Settings())
        {
            var setting = make();
            if (setting.Unique)
                continue;
            using var disposable = setting.Scene as IDisposable;
            var map = new LayeredMap(setting.Scene, Doc(setting.Entry("shared")), Doc(setting.Entry("shared")));
            Assert(
                map.Session.IsChanged(setting.Target) && map.Session.NotApplied(setting.Target) == null,
                setting.Name + ": the same value in the edited file counts as changed"
            );
            Succeeds(setting.SetOther(map.Session), setting.Name + ": another setting");
            var stored = NotNull(map.Entry(setting.Target));
            foreach (var member in JObject.Parse("{" + setting.Value + "}").Properties())
                Assert(stored[member.Name] != null, setting.Name + ": the same value stays in the edited file");
            Succeeds(map.Session.Remove(setting.Target), setting.Name + ": Remove modification");
            Assert(setting.Read() == setting.Underlying, setting.Name + ": removal keeps the underlying value");
        }
    }
}
