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

    static SceneObservation Seen(TargetIdentity target, bool enabled, params InspectionProblem[] found) =>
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
        EveryRepairClearsALostAnchor();
        AModificationThatIsNotAppliedIsListed();
        AReplacedPlacementIsNotListed();
        FaultsOfAGroupAndItsChildAreBothListed();
        ACrossingPadThatCannotBeRebuiltIsListed();
        ACrossingPadOffTheTrackIsListedOnce();
        ABindingOffTheTrackIsAProblemOfItsReader();
        AStarterCutIsListedWhenTheEditWouldBeRefused();
        ASetupThatCannotBeCheckedHidesNoOtherSetup();
        ADetectionSpanOffTheTrackIsListed();
        ACheckThatCannotBeDoneListsNothing();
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

    static void AFollowerIsListedWhileItsAnchorIsOffTheTrack()
    {
        foreach (var (name, anchor, lose, giveBack) in Anchors)
        foreach (var underlying in new[] { false, true })
        {
            var when = (underlying ? "Underlying, " : "Edited, ") + name;
            const InspectionProblemKind reason = InspectionProblemKind.FollowAnchor;
            var supplier = underlying ? LayeredMap.Underlying : null;
            var refused = underlying ? reason : InspectionProblemKind.Modification;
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
            Assert(map.MapEditor.Save() == null, when + " saves");
            box.X = 1;
            map.Repeat();
            Lists(map, Box, refused, when + ", after a reload", supplier);
            Assert(map.Session.HasTrackUpdates && box.X == 1, when + " isn't placed after the reload: " + box.X);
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
        foreach (var underlying in new[] { false, true })
        foreach (var reload in new[] { false, true })
        {
            if (name == "Stop" ? underlying && reload : name == "a fixed placement" && !underlying)
                continue;
            var when = name + (underlying ? ", underlying" : ", edited") + (reload ? ", after a reload" : "");
            var (scene, _) = Scene();
            var map = Following(scene, TrackNodeAnchor("N1"), underlying);
            scene.Poses.Remove("node:N1");
            if (reload)
                map.Repeat();
            map.Session.ReconcileFollowingAndPads();
            Lists(
                map,
                Box,
                reload && !underlying ? InspectionProblemKind.Modification : InspectionProblemKind.FollowAnchor,
                when + ", lost",
                underlying ? LayeredMap.Underlying : null
            );
            var outcome = repair(map);
            Assert(outcome.Applied, when + ": " + outcome.Error);
            map.Session.ReconcileFollowingAndPads();
            Lists(map, Box, null, when);
        }
        var (own, _) = Scene();
        var followed = new LayeredMap(own, null, Doc());
        Assert(followed.Session.Follow(Box, FollowAnchor.Endpoint("N1")).Applied, "Follow");
        own.Poses.Remove("node:N1");
        followed.Session.ReconcileFollowingAndPads();
        Lists(followed, Box, InspectionProblemKind.FollowAnchor, "A new follower");
        followed.MapEditor.Undo();
        Lists(followed, Box, null, "Undo of the follow");
    }

    static void AModificationThatIsNotAppliedIsListed()
    {
        static string Bind(string segment) =>
            "\"relationships\":{\"trackMarker\":{\"segment\":\"" + segment + "\",\"end\":\"a\",\"distance\":20}}";
        var (_, _, scene) = UnderlyingModTests.MarkerWorld();
        var map = new LayeredMap(scene, null, Item(Marker, Bind("Sgone")));
        Lists(map, Marker, InspectionProblemKind.Modification, "A refused modification of the edited mod");
        Lists(map, new TargetIdentity("s", "twin", Marker.Component), null, "Another object");
        Assert(map.Session.Bind(Marker, MarkerBinding.At(new TrackLocation("S9sc", "a", 5))).Applied, "Bind");
        Lists(map, Marker, null, "After a new binding");
        map.Repeat();
        Lists(map, Marker, InspectionProblemKind.Modification, "After a reload without saving");
        Assert(map.Session.Remove(Marker).Applied, "Remove modification");
        Lists(map, Marker, null, "After Remove modification");

        (_, _, scene) = UnderlyingModTests.MarkerWorld();
        map = new LayeredMap(scene, Item(Marker, Bind("Sgone")), Doc());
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
                (
                    "track too short, set by a file",
                    BindingNeed.Required,
                    true,
                    "S1",
                    101,
                    lengths,
                    true,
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
                (
                    "before the start",
                    BindingNeed.Required,
                    true,
                    "S1",
                    -1,
                    lengths,
                    true,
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
            var problem = BindingRules.MarkerProblem(need, enabled, at, known, setByFile);
            Assert(problem?.Kind == listed, name + ": " + problem?.Text);
            Assert(
                BindingRules.Unknown(need, enabled, "Marker", segment, known == null ? null : true, "no graph") != null
                    == (known == null),
                name + " is a note only when the check can't be done"
            );
        }
    }

    static void ADetectionSpanOffTheTrackIsListed()
    {
        foreach (
            var (upper, setByFile, listed) in new[]
            {
                (100.0, false, false),
                (100.0005, true, false),
                (100.0005, false, true),
                (100.002, true, true),
                (150.0, false, true),
            }
        )
        {
            var track = new FakeDetectionTrack().Segment("S1", 100).Segment("S2", 200);
            TrackLocation On(string segment, double distance) => new TrackLocation(segment, "a", distance);
            var spans = new[]
            {
                new DetectionSpan("PA", On("S2", 50), On("S1", upper)) { SetByFile = setByFile },
                new DetectionSpan("PI", On("S2", 50), On("S2", 70)),
                new DetectionSpan("PB", On("S2", 70), On("S2", 90)),
            };
            var findings = CircuitSpanChecks.Findings(
                0,
                CircuitKey.Native("PI"),
                spans,
                new HashSet<string>(track.Segments.Keys, StringComparer.Ordinal),
                track,
                null,
                lastDetecting: false
            );
            Assert(
                findings.Problems.Count == (listed ? 1 : 0),
                "A span that ends at " + upper + (setByFile ? ", set by a file" : "") + ": " + findings.Problems.Count
            );
        }
    }

    static void ACheckThatCannotBeDoneListsNothing()
    {
        var (scene, _) = Scene();
        var map = Following(scene, TrackNodeAnchor("N1"), false);
        scene.PoseAt = _ => throw new InvalidOperationException("The track graph is unavailable");
        Lists(map, Box, null, "Without a track graph");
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
