// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ListedProblemTests
{
    static readonly double[] Upright = { 0, 0, 0, 1 };
    static readonly TargetIdentity Box = new TargetIdentity("s", "p", "c"),
        Marker = new TargetIdentity("s", "marker", "Track.TrackMarker", TrackMarkerScene.Structure),
        Pad = new TargetIdentity("s", "pad", "Track.TrackMarker", CrossingPadScene.Structure);

    static string Item(TargetIdentity target, string value) =>
        Doc("\"m\":{\"target\":" + LayeredMap.TargetJson(target) + "," + value + ",\"dependsOn\":[]}");

    static string Follow(string anchor) => FollowingPlacementJson(anchor, "[0,0,0]", "[0,0,0,1]");

    internal static SceneObservation Seen(TargetIdentity target, bool enabled, params InspectionProblem[] found) =>
        new SceneObservation(
            new object(),
            target,
            FamilyId.TrackMarker,
            enabled,
            new double[3],
            Upright,
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "place",
            new SceneObservationDetails { ProblemDetails = found, Enabled = enabled }
        );

    internal static void Lists(
        LayeredMap map,
        TargetIdentity target,
        InspectionProblemKind? kind,
        string when,
        string? supplier = null
    )
    {
        foreach (var enabled in new[] { true, false })
        {
            var listed = map.Session.Problems(Seen(target, enabled));
            if (!enabled && kind == InspectionProblemKind.PadGeometry)
                kind = null;
            Assert(
                listed
                    .Select(problem => (InspectionProblemKind?)problem.Kind)
                    .SequenceEqual(kind == null ? Array.Empty<InspectionProblemKind?>() : new[] { kind })
                    && listed.All(problem => problem.Supplier?.Identifier == supplier),
                when + (enabled ? "" : ", disabled") + ": " + String.Join(" | ", listed)
            );
        }
    }

    public static void Run()
    {
        AFollowerIsListedWhileItsAnchorIsOffTheTrack();
        MilestonesThatCannotBeReadHideNoLostAnchor();
        EveryRepairClearsALostAnchor();
        ASavedFollowerKeepsItsLastPlace();
        AnObjectOfTheMapKeepsItsSettingsWithoutItsTrack();
        ACrossingOfTheMapKeepsItsSettingsWithoutItsTrack();
        UndoOfARepairGivesBackACrossingWithoutDetection();
        AModificationThatIsNotAppliedIsListed();
        AReplacedPlacementIsNotListed();
        FaultsOfAGroupAndItsChildAreBothListed();
        ACrossingPadThatCannotBeRebuiltIsListed();
        ACrossingPadOffTheTrackIsListedOnce();
        ABindingOffTheTrackIsAProblemOfItsReader();
        AStarterCutIsListedWhenTheEditWouldBeRefused();
        ASetupThatCannotBeCheckedHidesNoOtherSetup();
        Console.WriteLine("PASS: listed problems");
    }

    static readonly (string Name, string Anchor, Action<FakeTrackScene> Lose, Action<FakeTrackScene> Return)[] Anchors =
    {
        (
            "a removed track node",
            TrackNodeAnchor("N1"),
            scene => scene.Poses.Remove("node:N1"),
            scene => scene.Poses["node:N1"] = new TrackPose(new[] { 20.0, 0, 0 }, Upright)
        ),
        (
            "a removed segment",
            TrackLocationAnchor("S1", "a", 10),
            scene => scene.Lengths["S1"] = new List<double>(),
            scene => scene.Lengths["S1"] = new List<double> { 100 }
        ),
        (
            "a segment that is too short",
            TrackLocationAnchor("S1", "a", 10),
            scene => scene.Lengths["S1"] = new List<double> { 9 },
            scene => scene.Lengths["S1"] = new List<double> { 100 }
        ),
    };

    static (FakeTrackScene Scene, Box Box) Scene()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 20.0, 0, 0 }, Upright);
        scene.Poses["node:N2"] = new TrackPose(new[] { 50.0, 0, 0 }, Upright);
        scene.Lengths["S1"] = new List<double> { 100 };
        return (scene, box);
    }

    static LayeredMap Following(FakeTrackScene scene, string anchor, bool underlying) =>
        underlying
            ? new LayeredMap(scene, Item(Box, Follow(anchor)), Doc())
            : new LayeredMap(scene, null, Item(Box, Follow(anchor)));

    static void MilestonesThatCannotBeReadHideNoLostAnchor()
    {
        var (name, anchor, lose, _) = Anchors[0];
        var (scene, _) = Scene();
        var map = Following(scene, anchor, underlying: true);
        scene.MilestonesUnavailable = true;
        var stamp = map.Session.ProblemStamp();
        lose(scene);
        map.Session.ReconcileFollowingAndPads();
        Assert(map.Session.ProblemStamp() != stamp, name + " is noticed without the milestones");
    }

    static void AFollowerIsListedWhileItsAnchorIsOffTheTrack()
    {
        foreach (var (name, anchor, lose, giveBack) in Anchors)
        foreach (var underlying in new[] { false, true })
        foreach (var save in new[] { false, true })
        {
            var when = (underlying ? "Underlying, " : "Edited, ") + name + (save ? ", saved" : "");
            const InspectionProblemKind reason = InspectionProblemKind.FollowAnchor;
            var supplier = underlying ? LayeredMap.Underlying : null;
            var stored = save && !underlying;
            var refused = underlying || stored ? reason : InspectionProblemKind.Modification;
            var (scene, box) = Scene();
            var map = Following(scene, anchor, underlying);
            Lists(map, Box, null, when + ", before");
            Assert(map.Session.HasTrackUpdates && box.X == 20, when + " follows its track");
            var stamp = map.Session.ProblemStamp();
            lose(scene);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, reason, when, supplier);
            Assert(box.X == 20 && map.Session.ProblemStamp() != stamp, when + " keeps the last place: " + box.X);
            giveBack(scene);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, null, when + ", put back");

            lose(scene);
            Assert(!save || map.MapEditor.Save() == null, when + " saves");
            box.X = 1;
            map.Repeat();
            Lists(map, Box, refused, when + ", after a reload", supplier);
            Assert(
                map.Session.HasTrackUpdates && box.X == (stored ? 20 : 1),
                when + " stands after the reload only at a stored place: " + box.X
            );
            giveBack(scene);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, null, when + ", put back after the reload");
            Assert(box.X == (underlying ? 1 : 20), when + " follows again in the same session: " + box.X);
            map.Repeat();
            Lists(map, Box, null, when + ", after the next reload");
            Assert(box.X == 20, when + " follows again after the next reload: " + box.X);
        }
    }

    static void EveryRepairClearsALostAnchor()
    {
        var repairs = new (string Name, Func<LayeredMap, Outcome> Repair)[]
        {
            ("another endpoint", map => map.Session.Follow(Box, FollowAnchor.Endpoint("N2"))),
            ("Stop", map => map.Session.StopFollowing(Box)),
            ("a fixed placement", map => map.Session.Edit(Box, new Placement(new[] { 30.0, 0, 0 }, Upright), null)),
        };
        foreach (var (name, repair) in repairs)
        foreach (var reload in new[] { false, true })
        {
            if (name == "Stop" && reload)
                continue;
            var when = name + (reload ? ", after a reload" : "");
            var (scene, _) = Scene();
            var map = Following(scene, TrackNodeAnchor("N1"), true);
            scene.Poses.Remove("node:N1");
            if (reload)
                map.Repeat();
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, InspectionProblemKind.FollowAnchor, when + ", lost", LayeredMap.Underlying);
            var outcome = repair(map);
            Assert(outcome.Applied, when + ": " + outcome.Error);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, null, when);
        }
    }

    static void ASavedFollowerKeepsItsLastPlace()
    {
        var repairs = new (string Name, Func<LayeredMap, Outcome> Repair)[]
        {
            ("another endpoint", map => map.Session.Follow(Box, FollowAnchor.Endpoint("N2"))),
            ("Stop", map => map.Session.StopFollowing(Box)),
        };
        foreach (var (name, anchor, lose, giveBack) in Anchors)
        foreach (var underlying in new[] { false, true })
        foreach (var (repairName, repair) in repairs)
        foreach (var edit in new[] { "track not moved", "track moved", "track moved and lost before Save" })
        {
            var when = (underlying ? "Underlying, " : "Edited, ") + name + ", " + repairName + ", " + edit;
            var supplier = underlying ? LayeredMap.Underlying : null;
            var (making, made) = Scene();
            var maker = new LayeredMap(making, null, Doc());
            Assert(maker.Session.Edit(Box, new Placement(new[] { 7.0, 8, 9 }, Upright), null).Applied, when);
            var followed = maker.Session.Follow(
                Box,
                anchor.Contains("node")
                    ? FollowAnchor.Endpoint("N1")
                    : FollowAnchor.At(new TrackLocation("S1", "a", 10))
            );
            Assert(followed.Applied && maker.MapEditor.Save() == null, when + " is saved: " + followed.Error);
            var last = 7.0;
            if (edit != "track not moved")
            {
                last = 47;
                making.Poses[anchor.Contains("node") ? "node:N1" : "S1|a|10"] = new TrackPose(
                    new[] { 60.0, 0, 0 },
                    Upright
                );
                maker.Session.ReconcileFollowingAndPads();
                if (edit != "track moved")
                {
                    lose(making);
                    maker.Session.ReconcileFollowingAndPads();
                }
                Assert(made.X == last && maker.MapEditor.Save() == null, when + " is saved again: " + made.X);
            }

            var (scene, box) = Scene();
            lose(scene);
            var map = new LayeredMap(
                scene,
                underlying ? maker.Store.Patch : null,
                underlying ? Doc() : NotNull(maker.Store.Patch)
            );
            void Stands(string step)
            {
                map.Session.ReconcileFollowingAndPads();
                map.Session.ReconcileFollowingAndPads();
                Assert(
                    box.X == last && box.Position[1] == 8 && box.Position[2] == 9,
                    when + ", " + step + ": " + String.Join(",", box.Position)
                );
            }
            Stands("loaded");
            Lists(map, Box, InspectionProblemKind.FollowAnchor, when, supplier);
            map.Repeat();
            Stands("loaded again");
            Lists(map, Box, InspectionProblemKind.FollowAnchor, when + ", loaded again", supplier);
            if (!underlying)
            {
                var repaired = repair(map);
                Assert(repaired.Applied, when + ": " + repaired.Error);
                Stands("repaired");
                Lists(map, Box, null, when + ", repaired");
                map.MapEditor.Undo();
                Stands("Undo");
                Lists(map, Box, InspectionProblemKind.FollowAnchor, when + ", Undo");
            }
            giveBack(scene);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, null, when + ", put back");
        }
    }

    static void AnObjectOfTheMapKeepsItsSettingsWithoutItsTrack()
    {
        const string fixedPlace = "\"placement\":{\"mode\":\"fixed\",\"position\":[40,1,2],\"rotation\":[0,0,0,1]}",
            binding = "\"relationships\":{\"trackMarker\":{\"segment\":\"Slost\",\"end\":\"a\",\"distance\":90}}";
        var following = Follow(TrackLocationAnchor("Slost", "a", 90))
            .Replace(
                "\"rotation\":[0,0,0,1]}",
                "\"rotation\":[0,0,0,1],\"lastPlace\":{\"position\":[40,1,2],\"rotation\":[0,0,0,1]}}",
                StringComparison.Ordinal
            );
        foreach (var follows in new[] { false, true })
        foreach (var length in new double?[] { null, 10 })
        foreach (var repair in new[] { "the track is back", "other track", "Follow first", "Remove modification" })
        {
            var when =
                (follows ? "Following" : "Fixed")
                + (length == null ? ", track gone, " : ", track too short, ")
                + repair;
            var (world, marker, scene) = UnderlyingModTests.MarkerWorld();
            var target = Marker;
            var tracks = new FakeTrackPoses(new TrackPose(new[] { 90.0, 0, 0 }, Upright))
            {
                Lengths = world.SegmentLengths,
            };
            scene.Tracks = tracks;
            world.Segments["Slost"] = length == null ? new List<double>() : new List<double> { length.Value };
            var map = new LayeredMap(scene, null, Item(target, (follows ? following : fixedPlace) + "," + binding));
            for (var load = 0; load < 2; load++)
            {
                if (load == 1)
                    map.Repeat();
                for (var pass = 0; pass < 2; pass++)
                    map.Session.ReconcileFollowingAndPads();
                Assert(
                    world.Position(marker)[0] == 40
                        && marker.Segment == "Slost"
                        && world.Registrations(marker).Count == 0
                        && map.Session.NotApplied(target) == null,
                    when
                        + ", load "
                        + load
                        + ": "
                        + world.Position(marker)[0]
                        + ", "
                        + map.Session.NotApplied(target)?.Reason
                );
                Lists(map, target, follows ? InspectionProblemKind.FollowAnchor : null, when);
            }
            Outcome? repaired = null;
            if (repair == "the track is back")
                world.Segments["Slost"] = new List<double> { 100 };
            else if (repair == "other track")
                repaired = map.Session.Bind(target, MarkerBinding.At(new TrackLocation("Nnew", "a", 40)));
            else if (repair == "Follow first")
                repaired = map.Session.Follow(target, FollowAnchor.At(new TrackLocation("Nnew", "a", 40)));
            else
                repaired = map.Session.Remove(target);
            Assert(repaired?.Applied != false, when + ": " + repaired?.Error);
            map.Session.ReconcileFollowingAndPads();
            var registered = world.Registrations(marker).SingleOrDefault()?.Bucket;
            Assert(
                repair == "Follow first" ? registered == null
                    : repair == "Remove modification" ? registered != null && registered != "Slost"
                    : registered == (repair == "other track" ? "Nnew" : "Slost"),
                when + " leaves the marker on " + registered
            );
        }
    }

    static void ACrossingOfTheMapKeepsItsSettingsWithoutItsTrack()
    {
        foreach (var addition in new[] { false, true })
        foreach (var lost in new[] { "segment removed", "segment too short", "route broken" })
        {
            var when = (addition ? "Addition" : "Circuit") + ", " + lost;
            using var f = new CrossingSetupTests.Fixture();
            var world = f.Crossings;
            if (lost == "segment removed")
                world.Segments.Remove("Snew");
            else if (lost == "segment too short")
                world.Segments["Snew"] = new List<double> { 100 };
            else
                _ = world.Disconnected.Add("Snew");
            var target = CrossingSetupTests.ControllerId();
            var tracks = CoverageKit.Tracks(addition ? "extra" : "T1I");
            var detached = CoverageKit.Detached("T1I");
            var map = new LayeredMap(
                f.Scene,
                null,
                Item(
                    target,
                    FixedPlacement(new[] { 1110.0, 10, 25 }, Upright)
                        + ",\"relationships\":{\"crossingCoverage\":{"
                        + (
                            addition
                                ? "\"circuits\":{" + detached + "},\"additions\":{" + tracks + "}"
                                : "\"circuits\":{" + tracks + "}"
                        )
                        + "}}"
                )
            );
            for (var load = 0; load < 2; load++)
            {
                if (load == 1)
                    map.Repeat();
                Assert(
                    map.Session.NotApplied(target) == null
                        && f.Root().SequenceEqual(new[] { 1110.0, 10, 25 })
                        && !world.Detects(f.Crossing, "Snew", 300)
                        && !world.Detects(f.Crossing, "Sold", 300),
                    when + ", load " + load + ": " + map.Session.NotApplied(target)?.Reason
                );
            }
            var moved = map.Session.Edit(target, new Placement(new[] { 1120.0, 10, 25 }, Upright), null);
            Assert(moved.Applied && f.Root()[0] == 1120, when + ", move: " + moved.Error);
            world.Segments["Snew"] = new List<double> { 600 };
            _ = world.Disconnected.Remove("Snew");
            Assert(world.Detects(f.Crossing, "Snew", 300), when + ": detects again on returned track");
        }
    }

    static void UndoOfARepairGivesBackACrossingWithoutDetection()
    {
        var target = CrossingSetupTests.ControllerId();
        var repairs = new (string Name, Func<PatchEditingSession, Outcome> Repair)[]
        {
            ("Remove modification", session => session.Remove(target)),
            ("Clear circuit", session => session.Cover(target, "T1I", null)),
            ("other track", session => session.Cover(target, "T1I", CoverageKit.Selected("Sother"))),
            ("Detection addition", session => session.AddDetection(target, "extra", CoverageKit.Extra("Sother"))),
        };
        foreach (var reload in new[] { false, true })
        foreach (var lost in new[] { "segment removed", "route broken" })
        foreach (var (name, repair) in repairs)
        {
            var when = name + ", " + lost + (reload ? ", after a reload" : ", within the session");
            using var f = new CrossingSetupTests.Fixture();
            var world = f.Crossings;
            world.Segments["Snew"] = new List<double> { 600 };
            world.Segments["Sother"] = new List<double> { 600 };
            var map = new LayeredMap(
                f.Scene,
                null,
                Item(
                    target,
                    FixedPlacement(new[] { 1110.0, 10, 25 }, Upright)
                        + ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{"
                        + CoverageKit.Tracks("T1I")
                        + "}}}"
                )
            );
            if (lost == "segment removed")
                world.Segments.Remove("Snew");
            else
                _ = world.Disconnected.Add("Snew");
            if (reload)
                map.Repeat();
            string State() =>
                String.Join(",", f.Root())
                + " | "
                + String.Join("; ", map.Session.Coverage(target).Circuits.Select(c => c.Key + " " + c.Value))
                + " | lost "
                + String.Join(",", map.Session.Coverage(target).LostTrack.Select(key => key.Id))
                + " | "
                + map.Session.NotApplied(target)?.Reason
                + map.Session.IncompleteOperation
                + " | "
                + map.Entry(target);
            var before = State();
            Assert(before.StartsWith("1110,10,25", StringComparison.Ordinal), when + " stands: " + before);
            var repaired = repair(map.Session);
            Assert(repaired.Applied, when + ": " + repaired.Error);
            var after = State();
            for (var round = 0; round < 2; round++)
            {
                map.MapEditor.Undo();
                Assert(State() == before, when + ", Undo: " + State());
                map.MapEditor.Redo();
                Assert(State() == after, when + ", Redo: " + State());
            }
        }
    }

    static void AModificationThatIsNotAppliedIsListed()
    {
        const string usedId = "\"markerId\":\"Mtwin\"";
        var (_, _, scene) = UnderlyingModTests.MarkerWorld();
        var map = new LayeredMap(scene, null, Item(Marker, usedId));
        Lists(map, Marker, InspectionProblemKind.Modification, "A refused modification of the edited mod");
        Lists(map, new TargetIdentity("s", "twin", Marker.Component), null, "Another object");
        Assert(map.Session.SetMarkerId(Marker, "Mfree", null).Applied, "Set marker ID");
        Lists(map, Marker, null, "After a new marker ID");
        map.Repeat();
        Lists(map, Marker, InspectionProblemKind.Modification, "After a reload without saving");
        Assert(map.Session.Remove(Marker).Applied, "Remove modification");
        Lists(map, Marker, null, "After Remove modification");

        (_, _, scene) = UnderlyingModTests.MarkerWorld();
        map = new LayeredMap(scene, Item(Marker, usedId), Doc());
        Lists(map, Marker, null, "A refused modification of an underlying mod");
    }

    static void ACrossingPadThatCannotBeRebuiltIsListed()
    {
        foreach (var underlying in new[] { false, true })
        {
            var (world, pad, scene) = UnderlyingModTests.PadWorld();
            var file = Item(Pad, "\"padLength\":12");
            var map = underlying ? new LayeredMap(scene, file, Doc()) : new LayeredMap(scene, null, file);
            Lists(map, Pad, null, "A pad that is up to date");
            world.Shapes[NotNull(pad.Segment)] = "bent";
            for (var pass = 0; pass < 3; pass++)
            {
                world.FailGenerate = true;
                map.Session.ReconcileFollowingAndPads();
            }
            var when = underlying ? "An underlying mod's pad" : "The edited mod's pad";
            Lists(map, Pad, InspectionProblemKind.PadGeometry, when, underlying ? LayeredMap.Underlying : null);
            var binding = new InspectionProblem("binding", InspectionProblemKind.MarkerDistance);
            Assert(
                map.Session.Problems(Seen(Pad, true, binding)).SequenceEqual(new[] { binding }),
                when + " with a broken binding names that cause only"
            );
            world.FailGenerate = false;
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Pad, null, when + ", rebuilt");
        }
    }

    static void ACrossingPadOffTheTrackIsListedOnce()
    {
        const string length = "\"padLength\":12",
            binding = "\"relationships\":{\"trackMarker\":{\"segment\":\"S9sc\",\"end\":\"a\",\"distance\":90}}";
        foreach (
            var (name, underlying, edited) in new (string, string?, string?)[]
            {
                ("The edited mod's length", null, length),
                ("The edited mod's binding", null, binding),
                ("An underlying mod's binding", binding, null),
                ("An underlying binding and the edited mod's length", binding, length),
                ("Two bindings", binding, binding),
            }
        )
        foreach (var lengths in new[] { Array.Empty<double>(), new[] { 50.0 } })
        {
            var (world, pad, scene) = UnderlyingModTests.PadWorld();
            var map = new LayeredMap(
                scene,
                underlying == null ? null : Item(Pad, underlying),
                edited == null ? Doc() : Item(Pad, edited)
            );
            var before = world.Segments["S9sc"];
            var when = name + ", " + (lengths.Length == 0 ? "segment removed" : "segment too short");
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Pad, null, when + ", before");
            if (lengths.Length == 0)
                world.Segments.Remove("S9sc");
            else
                world.Segments["S9sc"] = lengths.ToList();
            for (var pass = 0; pass < 3; pass++)
                map.Session.ReconcileFollowingAndPads();
            Lists(map, Pad, InspectionProblemKind.PadGeometry, when, underlying == null ? null : LayeredMap.Underlying);
            Assert(!map.Session.CleanupUnverified(Pad), when + " leaves the pad editable");
            map.Repeat();
            map.Session.ReconcileFollowingAndPads();
            Lists(
                map,
                Pad,
                InspectionProblemKind.PadGeometry,
                when + ", after a reload",
                underlying == null ? null : LayeredMap.Underlying
            );
            world.Segments["S9sc"] = before;
            for (var pass = 0; pass < 3; pass++)
                map.Session.ReconcileFollowingAndPads();
            Lists(map, Pad, null, when + ", put back");
            Assert(world.Geometry(pad).Generated, when + ", rebuilt");
        }
    }

    static string Entry(string key, TargetIdentity target, string value, string dependsOn = "") =>
        "\""
        + key
        + "\":{\"target\":"
        + LayeredMap.TargetJson(target)
        + ","
        + value
        + ",\"dependsOn\":["
        + dependsOn
        + "]}";

    static void AReplacedPlacementIsNotListed()
    {
        var follow = Follow(TrackNodeAnchor("N1"));
        const string still = "\"placement\":{\"mode\":\"fixed\",\"position\":[30,0,0],\"rotation\":[0,0,0,1]}";
        foreach (
            var (first, second, listed) in new[]
            {
                (follow, still, false),
                (still, follow, true),
                (follow, "\"active\":false", true),
            }
        )
        {
            var (scene, _) = Scene();
            var map = new LayeredMap(scene, null, Doc(Entry("m", Box, first) + "," + Entry("n", Box, second, "\"m\"")));
            scene.Poses.Remove("node:N1");
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, listed ? InspectionProblemKind.FollowAnchor : null, first + " before " + second);
        }
    }

    static void FaultsOfAGroupAndItsChildAreBothListed()
    {
        var group = new TargetIdentity("s", "q", "c");
        var (scene, _) = Scene();
        var map = new LayeredMap(
            scene,
            null,
            Doc(Entry("m", Box, Follow(TrackNodeAnchor("N1"))) + "," + Entry("n", group, Follow(TrackNodeAnchor("N2"))))
        );
        scene.Poses.Remove("node:N1");
        scene.Poses.Remove("node:N2");
        map.Session.ReconcileFollowingAndPads();
        var listed = map.Session.Problems(Seen(Box, true), group);
        Assert(listed.Count == 2, "The child and its group: " + String.Join(" | ", listed));
        scene.Poses["node:N1"] = new TrackPose(new[] { 20.0, 0, 0 }, Upright);
        map.Session.ReconcileFollowingAndPads();
        listed = map.Session.Problems(Seen(Box, true), group);
        Assert(listed.Count == 1, "The group only: " + String.Join(" | ", listed));
    }

    static readonly string[] UnreadCars = { "example/unread" };

    static void ASetupThatCannotBeCheckedHidesNoOtherSetup()
    {
        foreach (var fits in new[] { true, false })
        {
            var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
            world.Placements.Insert(0, new StarterCarPlacement("unread", true, 0, 1, hopper, UnreadCars, false));
            if (!fits)
                (hopper.Segment, hopper.Distance) = ("Sshort", 5);
            var check = scene.CheckCut(hopper);
            Assert(
                check.Note != null && check.Problem == null == fits,
                "A second setup, fits: " + fits + ": " + check.Problem + " | " + check.Note
            );
        }
    }

    static void ABindingOffTheTrackIsAProblemOfItsReader()
    {
        var lengths = new[] { 100.0 };
        foreach (
            var (name, need, enabled, segment, distance, known, setByFile, listed) in new (
                string,
                BindingNeed,
                bool,
                string,
                double,
                double[]?,
                bool,
                InspectionProblemKind?
            )[]
            {
                ("on the track", BindingNeed.Required, true, "S1", 50, lengths, false, null),
                (
                    "removed track",
                    BindingNeed.Optional,
                    true,
                    "S1",
                    50,
                    Array.Empty<double>(),
                    false,
                    InspectionProblemKind.MarkerBinding
                ),
                (
                    "track too short",
                    BindingNeed.Optional,
                    true,
                    "S1",
                    101,
                    lengths,
                    false,
                    InspectionProblemKind.MarkerDistance
                ),
                ("half a millimeter, set by a file", BindingNeed.Required, true, "S1", 100.0005, lengths, true, null),
                (
                    "half a millimeter, not set by a file",
                    BindingNeed.Required,
                    true,
                    "S1",
                    100.0005,
                    lengths,
                    false,
                    InspectionProblemKind.MarkerDistance
                ),
                ("a disabled marker", BindingNeed.Required, false, "S1", 101, lengths, false, null),
                (
                    "a disabled starter marker",
                    BindingNeed.ReadAnyway,
                    false,
                    "S1",
                    101,
                    lengths,
                    false,
                    InspectionProblemKind.MarkerDistance
                ),
                ("no binding on a sign", BindingNeed.Optional, true, "", 0, Array.Empty<double>(), false, null),
                (
                    "no binding on a pad",
                    BindingNeed.Required,
                    true,
                    "",
                    0,
                    Array.Empty<double>(),
                    false,
                    InspectionProblemKind.MarkerBinding
                ),
                ("unknown track", BindingNeed.Required, true, "S1", 101, null, false, null),
            }
        )
        {
            var at = new TrackLocation(segment, "a", distance);
            var problem = BindingRules.MarkerProblem(
                need,
                enabled,
                new TrackReading(at, known, setByFile ? TrackMargin.File : TrackMargin.Game)
            );
            Assert(problem?.Kind == listed, name + ": " + problem?.Text);
            Assert(
                BindingRules.Unknown(need, enabled, "Marker", segment, known == null ? null : true, "no graph") != null
                    == (known == null),
                name + " is a note only when the check can't be done"
            );
        }
    }

    static void AStarterCutIsListedWhenTheEditWouldBeRefused()
    {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        var target = new TargetIdentity(
            "level4",
            world.Objects.Single(pair => pair.Value.Contains(hopper)).Key,
            "Track.TrackMarker",
            StarterPlacementScene.Structure
        );
        var listed = 0;
        var accepted = 0;
        foreach (var segment in new[] { "S1", "S2" })
        foreach (var end in new[] { "a", "b" })
            for (var distance = 0; distance <= 100; distance += 10)
            {
                var at = new TrackLocation(segment, end, distance);
                var map = new LayeredMap(scene, null, Doc());
                var before = (hopper.Segment, hopper.End, hopper.Distance);
                var edit = map.Session.PlaceStarter(target, at);
                var problem = scene.CheckCut(hopper);
                if (edit.Applied)
                {
                    accepted++;
                    Assert(
                        problem.Problem == null && problem.Note == null,
                        at + " is accepted but listed: " + problem.Problem
                    );
                    map.MapEditor.Undo();
                }
                (hopper.Segment, hopper.End, hopper.Distance) = (segment, end, distance);
                problem = scene.CheckCut(hopper);
                if (problem.Problem != null)
                {
                    listed++;
                    Assert(
                        !edit.Applied && edit.Error?.Contains(problem.Problem) == true,
                        at + " is listed but accepted"
                    );
                }
                (hopper.Segment, hopper.End, hopper.Distance) = before;
            }
        Assert(listed > 0 && accepted > 0, "Both outcomes occur: " + listed + " listed, " + accepted + " accepted");
        world.CarLengths.Remove("rr/gb-gondola3");
        var unread = scene.CheckCut(hopper);
        Assert(unread.Problem == null && unread.Note != null, "A cut that can't be checked is a note");
    }
}
