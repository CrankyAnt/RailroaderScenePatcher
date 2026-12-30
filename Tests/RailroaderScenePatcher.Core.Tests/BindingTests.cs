// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class BindingTests
{
    const string SignPath = "World/Large Scenery/Ela/Signs/Station Sign (1)",
        OtherPath = "World/Large Scenery/Alarka Signs/Yard Limit";
    const string Crossing = "World/Roads Bryson/Grade Crossing - Allen/",
        WhistlePath = Crossing + "Whistle Sign W",
        PadPath = Crossing + "Crossing Pad",
        CrossingMarkerPath = Crossing + "Crossing Marker";
    static readonly TargetIdentity Sign = new TargetIdentity(
        "BushnellWhittier",
        SignPath,
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );
    static readonly TargetIdentity Other = new TargetIdentity(
        "BushnellWhittier",
        OtherPath,
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );

    static TargetIdentity InCrossing(string path) =>
        new TargetIdentity("BushnellWhittier", path, "Track.TrackMarker", TrackMarkerScene.Structure);

    static string Target(string path = SignPath) =>
        "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}";

    static string Binding(string id, string marker, string path = SignPath, string deps = "[]", string extra = "") =>
        "\""
        + id
        + "\":{"
        + Target(path)
        + ",\"relationships\":{\"trackMarker\":"
        + marker
        + "}"
        + extra
        + ",\"dependsOn\":"
        + deps
        + "}";

    static string Placed(string id, string extra = "") =>
        "\""
        + id
        + "\":{"
        + Target()
        + ",\"placement\":{\"mode\":\"fixed\",\"position\":[1025,1,2],\"rotation\":[0,1,0,0]}"
        + extra
        + ",\"dependsOn\":[]}";

    static string At(string segment, string end, double distance) =>
        "{\"segment\":\""
        + segment
        + "\",\"end\":\""
        + end
        + "\",\"distance\":"
        + distance.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "}";

    const string Detach = "{\"detach\":true}";
    static readonly string[] MapIds = { "map" };
    static readonly string[] SharedPassReads =
        {
            "A.held=FakeMarker",
            "A.count=3",
            "B.broken!irrelevant read injected",
            "B.list=System.Collections.Generic.List`1[System.Object]",
        },
        SharedPassHolders =  { "A.held", "B.list" };
    static readonly string[] OnlyAHeld =  { "A.held" },
        ReadsAfterBothOwners =  { "A.held", "B.held", "B.count" },
        OnlyBHeld =  { "B.held" };
    static readonly string[] BothSplitSegments = { "east", "west" };

    static (FakeMarkerWorld world, FakeMarker sign, FakeMarker other, TrackMarkerScene scene) Setup()
    {
        var world = new FakeMarkerWorld();
        var sign = new FakeMarker
        {
            Id = "Mi4f",
            Segment = "S9sc",
            End = "a",
            Distance = 225.6681,
        };
        var other = new FakeMarker
        {
            Id = "Mkwd",
            Segment = "Sjdl",
            End = "b",
            Distance = 38.6,
            Position = new double[] { 70, 3, 4 },
        };
        world.Objects[SignPath] = new List<object> { sign };
        world.Objects[OtherPath] = new List<object> { other };
        world.Load(sign);
        world.Load(other);
        world.Relative(sign);
        world.Relative(other);
        return (world, sign, other, new TrackMarkerScene(world, Capability.Unchecked));
    }

    static (
        FakeMarkerWorld world,
        FakeMarker sign,
        FakeMarker other,
        PatchEditingSession session,
        NativeMapEditor mapEditor,
        Store store
    ) Session(string? patch = null)
    {
        var (world, sign, other, scene) = Setup();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store);
        mapEditor.Session = session;
        return (world, sign, other, session, mapEditor, store);
    }

    static (
        FakeMarkerWorld world,
        FakeMarker sign,
        FakeMarker other,
        SceneCapabilities cap,
        PatchEngine engine,
        PatchEditingSession session,
        NativeMapEditor mapEditor
    ) CapSession()
    {
        var (world, sign, other, markers) = Setup();
        var capabilities = new SceneCapabilities(() => world.MapIds, new FakeMarkerInspection(world));
        capabilities.Add(markers);
        var mapEditor = new NativeMapEditor();
        var engine = new PatchEngine(capabilities);
        var session = new PatchEditingSession(engine, mapEditor, new Store());
        mapEditor.Session = session;
        return (world, sign, other, capabilities, engine, session, mapEditor);
    }

    static Outcome ApplyOne(SceneTargetHandler scene, string item) =>
        new PatchEngine(scene).Apply(Doc(item)).Outcomes[item.Substring(1, item.IndexOf('"', 1) - 1)];

    static Newtonsoft.Json.Linq.JObject Only(PatchEditingSession session) =>
        NotNull(
            (Newtonsoft.Json.Linq.JObject?)
                NotNull(Newtonsoft.Json.Linq.JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                    .Single()
                    .First
        );

    static string Entry(FakeMarkerWorld world, FakeMarker marker)
    {
        var entries = world.Registrations(marker);
        if (entries.Count != 1)
            return entries.Count + " entries";
        var e = entries[0];
        return e.Bucket
            + "|"
            + e.ObservedLocation.End
            + "|"
            + e.ObservedLocation.Distance.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (e.HoldsMarker ? "" : "|foreign");
    }

    public static void Run()
    {
        SetBindsLocationAndRegistration();
        OnlyASingleGenericMarkerIsEdited();
        DependentConsumersFollowTheBinding();
        DisabledMarkerKeepsBindingAndDetectsReferenceChange();
        RegistrationWithoutSegmentKeepsEndAndDistanceInReferences();
        BindingProposalResolvesNearestAndTies();
        OmissionLeavesRelationshipUntouched();
        DetachClearsLocationAndRegistration();
        ReplacementAndRepetitionKeepOneRegistration();
        UnresolvedTargetsChangeNothing();
        UnsupportedRelationshipsAreRefusedAndIsolated();
        DependentsFollowRelationshipOutcome();
        FailureAfterMutationRestoresRelationship();
        UnverifiedCleanupBlocksRetry();
        IncompleteReferenceScanRefusesBeforeMutation();
        SharedFieldPassReadsEachFieldOnce();
        ReferenceWalkPausesBetweenOwners();
        SetupPlacementsAreIndexedOncePerDiscovery();
        EditingSetReplaceDetachUndoRedo();
        AnEntryLeftOnARemovedSegmentNeedsNoReload();
        EditingRemovalRecomputesUnderlyingRelationship();
        EditingRefusalAndFailureRestore();
        RefusedFileBindingKeepsHistoryComplete();
        UndoOfAnEditWhoseEarlierBindingIsGoneStaysIncomplete();
        UndoOfAnEditThatFixedARefusedBindingStaysIncomplete();
        SaveAndReloadReproduceBindingOnce();
        GizmoGestureKeepsTheBinding();
        PhysicalSnapKeepsTheBinding();
        GenericMarkerInsideCrossingIsEditable();
        ATrackUpdateWaitsForThePrerequisite();
        Console.WriteLine(
            "PASS: track-marker relationship set, replacement, detachment, omission, refusal, restoration and scene patch editing"
        );
    }

    sealed class ShapedMarkerWorld : FakeMarkerWorld
    {
        public MarkerShape Current = new MarkerShape(1, false, false, false, true, "Generic");

        public override MarkerShape Shape(object target) => Current;
    }

    static void OnlyASingleGenericMarkerIsEdited()
    {
        var rows = new (string Case, MarkerShape Shape, bool Edited, RefusalCode Code)[]
        {
            (
                "a single generic marker",
                new MarkerShape(1, false, false, false, true, "Generic"),
                true,
                RefusalCode.None
            ),
            (
                "an object without a marker",
                new MarkerShape(0, false, false, false, false, null),
                false,
                RefusalCode.Structure
            ),
            (
                "an object with two markers",
                new MarkerShape(2, false, false, false, false, null),
                false,
                RefusalCode.Structure
            ),
            (
                "a marker with a missing script",
                new MarkerShape(1, true, false, false, true, "Generic"),
                false,
                RefusalCode.Structure
            ),
            (
                "a milepost marker",
                new MarkerShape(1, false, true, false, true, "Generic"),
                false,
                RefusalCode.OnMilepost
            ),
            (
                "a crossing pad marker",
                new MarkerShape(1, false, false, true, true, "Generic"),
                false,
                RefusalCode.OnCrossingPad
            ),
            (
                "a marker of another type",
                new MarkerShape(1, false, false, false, false, "Crossing"),
                false,
                RefusalCode.Structure
            ),
        };
        foreach (var row in rows)
        {
            var world = new ShapedMarkerWorld { Current = row.Shape };
            var sign = new FakeMarker
            {
                Id = "Mi4f",
                Segment = "S9sc",
                End = "a",
                Distance = 225.6681,
            };
            world.Objects[SignPath] = new List<object> { sign };
            world.Load(sign);
            world.Relative(sign);
            var scene = new TrackMarkerScene(world, Capability.Unchecked);
            var outcome = new PatchEngine(scene).Apply(Doc(Binding("bind", At("S9sc", "b", 3))));
            var applied = outcome.Outcomes.TryGetValue("bind", out var bind) && bind.Applied;
            bool Refuses(Action check)
            {
                try
                {
                    check();
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
            Assert(
                applied == row.Edited
                    && Refuses(() => scene.Preflight(sign)) == !row.Edited
                    && Refuses(() => scene.PreflightPlacement(sign)) == !row.Edited,
                "Shape decides editing, " + row.Case + ": " + bind?.Error
            );
            Assert(
                (bind?.RefusalCode ?? RefusalCode.None) == row.Code,
                "Shape refusal keeps its code, " + row.Case + ": " + bind?.RefusalCode
            );
        }
    }

    static void ATrackUpdateWaitsForThePrerequisite()
    {
        static string Entry(string id, string path, string placement, string prerequisite = "") =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
            + TrackMarkerScene.Structure
            + "\"},"
            + placement
            + ",\"dependsOn\":["
            + (prerequisite.Length == 0 ? "" : "\"" + prerequisite + "\"")
            + "]}";
        var off = FixedPlacement(new[] { 1030.0, 1, 2 });
        foreach (
            var (prerequisite, entry, refused, follows) in new (string, string?, bool, bool)[]
            {
                ("absent", null, false, false),
                ("untargeted", Entry("untargeted", "Nowhere", off), false, false),
                ("failed", Entry("failed", "Other", off), true, false),
                ("effective", Entry("effective", "Other", off), false, true),
            }
        )
        {
            var world = new PlacementCheckedMarkerWorld();
            world.Segments["S377"] = new List<double> { 30 };
            var sign = new FakeMarker
            {
                Id = "Msign",
                Segment = "S377",
                End = "a",
                Distance = 7,
            };
            var other = new FakeMarker
            {
                Id = "Mother",
                Segment = "S377",
                End = "a",
                Distance = 9,
                Pattern = refused ? "unsupported pattern" : null,
            };
            world.Objects["Sign"] = new List<object> { sign };
            world.Objects["Other"] = new List<object> { other };
            world.Load(sign);
            world.Load(other);
            var tracks = new FakeTrackScene();
            tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
            var capabilities = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
            capabilities.Add(new TrackMarkerScene(world, Capability.Unchecked));
            var text = Doc(
                new[] { entry, Entry("follow", "Sign", FollowingPlacementJson(TrackNodeAnchor("N1")), prerequisite) }
                    .OfType<string>()
                    .ToArray()
            );
            var engine = new PatchEngine(capabilities);
            var loaded = engine.Apply(text);
            Assert(loaded.Outcomes["follow"].Applied == follows, prerequisite + ": fixture loads");
            var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store { Patch = text });
            var at = sign.Position[0];
            for (var check = 1; check <= 3; check++)
            {
                tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0 + 10 * check, 1, 2 }, new[] { 0.0, 0, 0, 1 });
                var updates = session.ReconcileFollowingAndPads();
                Assert(
                    updates.Count == (follows ? 1 : 0) && sign.Position[0] == at + (follows ? 10 * check : 0),
                    prerequisite + ": track update " + check
                );
            }
        }
    }

    static void GenericMarkerInsideCrossingIsEditable()
    {
        var world = new PlacementCheckedMarkerWorld();
        world.Segments["S377"] = new List<double> { 30 };
        world.Groups["S377"] = "bryson";
        var whistle = new FakeMarker
        {
            Id = "M9i8",
            Segment = "S377",
            End = "a",
            Distance = 7.511661,
            Shape = FakeMarkerShape.Generic,
        };
        var pad = new FakeMarker
        {
            Id = "Mpad",
            Segment = "S377",
            End = "a",
            Distance = 9,
            Position = new double[] { 25, 1, 2 },
            Shape = FakeMarkerShape.CrossingPad,
        };
        var crossingMarker = new FakeMarker
        {
            Id = "Mcrs",
            Segment = "S377",
            End = "b",
            Distance = 4,
            Position = new double[] { 26, 1, 2 },
            Shape = FakeMarkerShape.CrossingType,
        };
        foreach (
            var (path, m) in new[] { (WhistlePath, whistle), (PadPath, pad), (CrossingMarkerPath, crossingMarker) }
        )
        {
            world.Objects[path] = new List<object> { m };
            world.Load(m);
            world.Relative(m);
        }
        var tracks = new FakeTrackScene();
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        var capabilities = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
        capabilities.Add(new TrackMarkerScene(world, Capability.Unchecked));
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(capabilities), mapEditor, new Store());
        mapEditor.Session = session;
        var sign = InCrossing(WhistlePath);

        Assert(
            session.Bind(sign, MarkerBinding.At(new TrackLocation("Nnew", "b", 4))).Applied
                && Entry(world, whistle) == "Nnew|b|4"
                && whistle.CachedGroup == "extension"
                && whistle.Position[0] == 20,
            "whistle sign binds"
        );
        Assert(
            session.Bind(sign, MarkerBinding.At(new TrackLocation("S377", "a", 7.511661))).Applied
                && Entry(world, whistle) == "S377|a|7.511661"
                && whistle.CachedGroup == "bryson",
            "whistle binding replaces"
        );
        Assert(
            session.Edit(sign, new Placement(new[] { 1045.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && whistle.Position[0] == 45
                && Entry(world, whistle) == "S377|a|7.511661",
            "whistle placement editable"
        );
        Assert(
            session.Edit(sign, null, false).Applied
                && !whistle.Active
                && world.Registrations(whistle).Count == 0
                && whistle.Segment == "S377"
                && whistle.Position[0] == 45
                && Only(session)["active"] != null
                && !(bool)NotNull(Only(session)["active"]),
            "whistle disable withdraws registration"
        );
        var enabled = session.Edit(sign, null, true);
        Assert(
            enabled.Applied
                && enabled.Reverted
                && Only(session)["active"] == null
                && whistle.Active
                && Entry(world, whistle) == "S377|a|7.511661"
                && whistle.Position[0] == 45
                && session.Edit(sign, null, true).Unchanged,
            "whistle enable reverts active"
        );
        Assert(
            session.Follow(sign, FollowAnchor.Endpoint("N1")).Applied
                && Entry(world, whistle) == "S377|a|7.511661"
                && session.ReconcileFollowingAndPads().Count == 0,
            "whistle follows track"
        );
        var at = whistle.Position[0];
        var checks = world.PlacementChecks;
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1060.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && whistle.Position[0] == at + 10
                && world.PlacementChecks > checks
                && Entry(world, whistle) == "S377|a|7.511661",
            "track move carries whistle via placement-only check"
        );
        Assert(
            session.Bind(sign, MarkerBinding.Detached).Applied
                && whistle.Segment == null
                && world.Registrations(whistle).Count == 0
                && whistle.CachedGroup == null,
            "whistle detaches"
        );
        mapEditor.Undo();
        Assert(
            Entry(world, whistle) == "S377|a|7.511661" && whistle.CachedGroup == "bryson",
            "Undo restores whistle binding"
        );

        var before = world.Mutations;
        foreach (
            var outcome in new[]
            {
                session.Bind(InCrossing(PadPath), MarkerBinding.At(new TrackLocation("Nnew", "a", 3))),
                session.Bind(InCrossing(CrossingMarkerPath), MarkerBinding.Detached),
                session.Edit(InCrossing(PadPath), new Placement(new[] { 1030.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null),
            }
        )
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused,
                "crossing pad/marker stays outside Generic pattern"
            );
        Assert(
            world.Mutations == before
                && Entry(world, pad) == "S377|a|9"
                && pad.Position[0] == 25
                && Entry(world, crossingMarker) == "S377|b|4",
            "refused crossing markers unchanged"
        );
    }

    static void SetBindsLocationAndRegistration()
    {
        var (world, sign, other, scene) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Binding("rebind-station", At("Nnew", "b", 42.5))));
        Assert(
            result.Error == null
                && result.Outcomes["rebind-station"].Applied
                && sign.Segment == "Nnew"
                && sign.End == "b"
                && sign.Distance == 42.5
                && Entry(world, sign) == "Nnew|b|42.5"
                && !world.Buckets["S9sc"].ContainsKey("Mi4f")
                && sign.Position.SequenceEqual(new double[] { 20, 1, 2 })
                && sign.Rotation.SequenceEqual(new double[] { 0, 0, 0, 1 })
                && Entry(world, other) == "Sjdl|b|38.6"
                && other.Segment == "Sjdl",
            "binding updates location and registration without moving object or touching other"
        );
    }

    static void DependentConsumersFollowTheBinding()
    {
        var (world, sign, other, scene) = Setup();
        Assert(
            ApplyOne(scene, Binding("rebind", At("Nnew", "a", 4))).Applied
                && sign.CachedGroup == "extension"
                && ApplyOne(scene, Binding("rebind", Detach)).Applied
                && sign.CachedGroup == null
                && other.CachedGroup == "alarka",
            "consumer cache follows segment and detach"
        );
        (world, sign, other, scene) = Setup();
        world.SkipDependentRefresh = true;
        var outcome = ApplyOne(scene, Binding("rebind", At("Nnew", "a", 4)));
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && sign.Segment == "S9sc"
                && sign.CachedGroup == "ela"
                && Entry(world, sign) == "S9sc|a|225.6681",
            "stale dependent cache restores"
        );
    }

    static void OmissionLeavesRelationshipUntouched()
    {
        var (world, sign, _, scene) = Setup();
        Assert(
            ApplyOne(scene, Placed("move-station")).Applied
                && sign.Position[0] == 25
                && sign.Rotation[1] == 1
                && sign.Segment == "S9sc"
                && sign.Distance == 225.6681
                && Entry(world, sign) == "S9sc|a|225.6681",
            "omitted relationship keeps binding"
        );
        (world, sign, _, scene) = Setup();
        Assert(
            ApplyOne(
                scene,
                Binding(
                    "both",
                    At("Nnew", "a", 10),
                    extra: ",\"placement\":{\"mode\":\"fixed\",\"position\":[1030,1,2],\"rotation\":[0,0,0,1]}"
                )
            ).Applied
                && sign.Position[0] == 30
                && Entry(world, sign) == "Nnew|a|10",
            "placement and binding apply together"
        );
    }

    static void DetachClearsLocationAndRegistration()
    {
        var (world, sign, other, scene) = Setup();
        var engine = new PatchEngine(scene);
        for (var i = 0; i < 2; i++)
            Assert(
                engine.Apply(Doc(Binding("detach-station", Detach))).Outcomes["detach-station"].Applied,
                "detach " + i
            );
        Assert(
            sign.Segment == null
                && world.Registrations(sign).Count == 0
                && sign.Position[0] == 20
                && sign.Active
                && Entry(world, other) == "Sjdl|b|38.6",
            "detach clears only location and registration"
        );
        foreach (
            var invalid in new[]
            {
                "{\"detach\":false}",
                "{\"detach\":true,\"segment\":\"Nnew\",\"end\":\"a\",\"distance\":1}",
                "null",
                "{}",
                "{\"detach\":\"yes\"}",
            }
        )
        {
            (world, sign, _, scene) = Setup();
            var refused = ApplyOne(scene, Binding("bad", invalid));
            Assert(
                !refused.Applied
                    && refused.Failure == FailureKind.Refused
                    && world.Mutations == 0
                    && Entry(world, sign) == "S9sc|a|225.6681",
                "invalid detach refused: " + invalid
            );
        }
    }

    static void ReplacementAndRepetitionKeepOneRegistration()
    {
        var (world, sign, other, scene) = Setup();
        var engine = new PatchEngine(scene);
        engine.Apply(Doc(Binding("rebind", At("Nnew", "a", 5))));
        Assert(
            engine.Apply(Doc(Binding("rebind", At("Nnew", "a", 5)))).Outcomes["rebind"].Applied
                && Entry(world, sign) == "Nnew|a|5",
            "repeat keeps one registration"
        );
        Assert(
            ApplyOne(scene, Binding("rebind", At("Sjdl", "a", 70))).Applied
                && Entry(world, sign) == "Sjdl|a|70"
                && !world.Buckets["Nnew"].ContainsKey("Mi4f")
                && Entry(world, other) == "Sjdl|b|38.6",
            "replacement moves bucket"
        );
        (world, sign, _, scene) = Setup();
        foreach (var b in world.Buckets.Values)
            b.Remove("Mi4f");
        sign.Segment = "Smissing";
        Assert(
            ApplyOne(scene, Binding("repair", At("Nnew", "b", 1))).Applied && Entry(world, sign) == "Nnew|b|1",
            "broken binding repaired"
        );
        (world, sign, _, scene) = Setup();
        world.SetActive(sign, false);
        world.Mutations = 0;
        Assert(
            ApplyOne(scene, Binding("inactive", At("Nnew", "a", 3))).Applied
                && sign.Segment == "Nnew"
                && world.Registrations(sign).Count == 0
                && ApplyOne(scene, Binding("inactive", At("Nnew", "a", 3), extra: ",\"active\":true")).Applied
                && Entry(world, sign) == "Nnew|a|3"
                && ApplyOne(scene, Binding("inactive", At("Nnew", "a", 3), extra: ",\"active\":false")).Applied
                && world.Registrations(sign).Count == 0,
            "inactive marker registers only while enabled"
        );
    }

    static void UnresolvedTargetsChangeNothing()
    {
        foreach (
            var (marker, lost) in new[]
            {
                (At("Smissing", "a", 1), "Smissing"),
                (At("Sdup", "a", 1), "Sdup"),
                (At("Nnew", "a", 500), "Nnew"),
                (At("Nnew", "c", 1), null),
                (At("Nnew", "a", -1), null),
                ("{\"segment\":\"\",\"end\":\"a\",\"distance\":1}", null),
            }
        )
        {
            var (world, sign, other, scene) = Setup();
            world.Segments["Sdup"] = new List<double> { 50, 50 };
            var result = new PatchEngine(scene).Apply(
                Doc(Binding("rebind", marker) + "," + Binding("keep", At("Nnew", "a", 9), OtherPath))
            );
            Assert(
                (
                    lost != null
                        ? result.Outcomes["rebind"].Applied && sign.Segment == lost && Entry(world, sign) == "0 entries"
                        : result.Outcomes["rebind"].Failure == FailureKind.Refused
                            && sign.Segment == "S9sc"
                            && sign.Distance == 225.6681
                            && Entry(world, sign) == "S9sc|a|225.6681"
                )
                    && sign.Position[0] == 20
                    && result.Outcomes["keep"].Applied
                    && Entry(world, other) == "Nnew|a|9",
                "only a malformed target is refused, and it is isolated: " + marker
            );
        }
    }

    static void UnsupportedRelationshipsAreRefusedAndIsolated()
    {
        var (world, sign, other, markers) = Setup();
        var (bridgeWorld, bridge) = (new FakeBridgeWorld(), new FakeBridge());
        bridgeWorld.Objects["World/Large Scenery/Ela/Ela Bridge"] = new List<object> { bridge };
        var capabilities = new SceneCapabilities(() => MapIds);
        capabilities.Add(new BridgeScene(bridgeWorld, Capability.Unchecked));
        capabilities.Add(markers);
        var bridgeBinding =
            "\"bind-bridge\":{\"target\":{\"scene\":\"BushnellWhittier-MapManager\",\"path\":\"World/Large Scenery/Ela/Ela Bridge\",\"component\":\"Helpers.Culling.RendererCuller\",\"structure\":\"bridge-colliders-v1\"},\"relationships\":{\"trackMarker\":"
            + At("Nnew", "a", 1)
            + "},\"dependsOn\":[]}";
        var result = new PatchEngine(capabilities).Apply(
            Doc(bridgeBinding + "," + Binding("rebind", At("Nnew", "a", 2)))
        );
        Assert(
            !result.Outcomes["bind-bridge"].Applied
                && result.Outcomes["bind-bridge"].Failure == FailureKind.Refused
                && bridgeWorld.Mutations == 0
                && result.Outcomes["rebind"].Applied
                && Entry(world, sign) == "Nnew|a|2",
            "unsupported bridge binding refused and isolated"
        );

        var plain = new Scene();
        plain.Objects["p"] = new List<object> { new Box() };
        var plainRefused = new PatchEngine(plain)
            .Apply(
                Doc(
                    "\"plain\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"relationships\":{\"trackMarker\":{\"detach\":true}},\"dependsOn\":[]}"
                )
            )
            .Outcomes["plain"];
        Assert(
            !plainRefused.Applied && plainRefused.Failure == FailureKind.Refused && plain.MutationCalls == 0,
            "scene without relationships refuses"
        );

        foreach (
            var (mutate, doc, label) in new (Action<FakeMarkerWorld, FakeMarker>, string, string)[]
            {
                ((_, m) => m.Pattern = "unsupported pattern", Doc(Binding("x", Detach)), "unsupported pattern"),
                (
                    (w, _) => w.Buckets["Sjdl"]["Mi4f"] = ("a", 1, other),
                    Doc(Binding("x", Detach)),
                    "incoherent registration"
                ),
                (
                    (_, _) => { },
                    Doc(Binding("x", "{\"segment\":\"Nnew\",\"end\":\"a\",\"distance\":1,\"offset\":2}")),
                    "unknown relationship fields"
                ),
                (
                    (_, _) => { },
                    Doc("\"x\":{" + Target() + ",\"relationships\":{\"trackSpan\":{}},\"dependsOn\":[]}"),
                    "unknown relationship kind"
                ),
            }
        )
        {
            (world, sign, other, markers) = Setup();
            mutate(world, sign);
            var outcome = new PatchEngine(markers).Apply(doc).Outcomes["x"];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0,
                label + " refused before mutation"
            );
        }
    }

    static void DependentsFollowRelationshipOutcome()
    {
        var (world, sign, other, scene) = Setup();
        var failed = new PatchEngine(scene).Apply(
            Doc(Binding("dependent", Detach, OtherPath, "[\"base\"]") + "," + Binding("base", At("Smissing", "c", 1)))
        );
        Assert(
            !failed.Outcomes["dependent"].Applied
                && failed.Outcomes["dependent"].Failure == FailureKind.DependencyFailed
                && !failed.Outcomes["base"].Applied
                && Entry(world, other) == "Sjdl|b|38.6",
            "failed relationship isolates dependents"
        );
        var ok = new PatchEngine(scene).Apply(
            Doc(Binding("dependent", Detach, OtherPath, "[\"base\"]") + "," + Binding("base", At("Nnew", "a", 1)))
        );
        Assert(
            ok.Outcomes["dependent"].Applied
                && ok.Outcomes["base"].Applied
                && world.Registrations(other).Count == 0
                && Entry(world, sign) == "Nnew|a|1",
            "dependencies run regardless of file order"
        );
    }

    static void FailureAfterMutationRestoresRelationship()
    {
        foreach (
            var inject in new Action<FakeMarkerWorld>[] { w => w.ThrowAfterLocation = true, w => w.SkipRegister = true }
        )
        {
            var (world, sign, other, scene) = Setup();
            inject(world);
            var engine = new PatchEngine(scene);
            var outcome = engine
                .Apply(Doc(Binding("rebind", At("Nnew", "a", 5)) + "," + Binding("then-keep", Detach, OtherPath)))
                .Outcomes["rebind"];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && sign.Segment == "S9sc"
                    && sign.End == "a"
                    && sign.Distance == 225.6681
                    && Entry(world, sign) == "S9sc|a|225.6681"
                    && sign.CachedGroup == "ela"
                    && world.Registrations(other).Count == 0
                    && other.CachedGroup == null
                    && other.Segment == null,
                "post-mutation failure restores relationship and preserves independent work"
            );
            var retry = engine.Apply(Doc(Binding("rebind", At("Nnew", "a", 5)))).Outcomes["rebind"];
            Assert(
                !retry.Applied && retry.Failure == FailureKind.AlreadyFailed,
                "failed operation not retried in same load"
            );
        }
    }

    static void UnverifiedCleanupBlocksRetry()
    {
        var (world, _, _, scene) = Setup();
        world.StickyRegistration = true;
        var engine = new PatchEngine(scene);
        var outcome = engine.Apply(Doc(Binding("rebind", At("Nnew", "a", 5)))).Outcomes["rebind"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, "unverified cleanup reported");
        world.StickyRegistration = false;
        var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Binding("another", Detach))).Outcomes["another"];
        Assert(
            !retry.Applied && retry.Failure == FailureKind.Blocked && world.Mutations == mutations,
            "unverified marker blocks retry"
        );

        FakeMarker sign;
        (world, sign, _, scene) = Setup();
        world.ThrowAfterLocation = true;
        world.FailRestoreLocation = true;
        sign.Segment = "Sjdl";
        sign.Distance = 1;
        foreach (var b in world.Buckets.Values)
            b.Remove("Mi4f");
        world.Load(sign);
        outcome = new PatchEngine(scene).Apply(Doc(Binding("rebind", At("Nnew", "a", 5)))).Outcomes["rebind"];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup,
            "failed location restore reported as incomplete cleanup"
        );
    }

    static ReferenceField Declared(string name, Type declared, Func<object> read) =>
        new ReferenceField(name, ReferenceScan.CanHold(declared, typeof(FakeMarker)), read);

    static FakeOwner Owner(string name, params ReferenceField[] fields)
    {
        var o = new FakeOwner { Name = name };
        o.Fields.AddRange(fields);
        return o;
    }

    static void SharedFieldPassReadsEachFieldOnce()
    {
        var marker = new FakeMarker { Id = "Mx" };
        var reads = new Dictionary<string, int>();
        Func<object> Counted(string name, Func<object> read) =>
            () =>
            {
                reads[name] = reads.TryGetValue(name, out var n) ? n + 1 : 1;
                return read();
            };
        var owners = new List<object>
        {
            Owner(
                "A",
                new ReferenceField("held", true, Counted("A.held", () => marker)),
                new ReferenceField("count", false, Counted("A.count", () => 3))
            ),
            Owner(
                "B",
                new ReferenceField(
                    "broken",
                    false,
                    Counted("B.broken", () => throw new InvalidOperationException("irrelevant read injected"))
                ),
                new ReferenceField("list", true, Counted("B.list", () => new List<object> { "x", marker }))
            ),
        };
        var seen = new List<string>();
        var shared = ReferenceScan.Of(
            owners,
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name,
            (owner, field, value, error) =>
                seen.Add(
                    ((FakeOwner)owner).Name + "." + field.Name + (error == null ? "=" + value : "!" + error.Message)
                )
        );
        Assert(
            reads.Count == 4
                && reads.Values.All(n => n == 1)
                && seen.SequenceEqual(SharedPassReads)
                && shared.Complete
                && shared
                    .HoldersOf(marker)
                    .Select(h => ((FakeOwner)h.Key).Name + "." + h.Value)
                    .SequenceEqual(SharedPassHolders),
            "shared pass reads each field once"
        );
        reads.Clear();
        var alone = ReferenceScan.Of(
            owners,
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name
        );
        Assert(
            !reads.ContainsKey("A.count")
                && !reads.ContainsKey("B.broken")
                && alone.Complete
                && alone.HoldersOf(marker).Count == 2,
            "unshared scan skips irrelevant fields"
        );
        owners.Add(
            Owner(
                "C",
                new ReferenceField("cached", true, () => throw new InvalidOperationException("relevant read injected"))
            )
        );
        seen.Clear();
        var failing = ReferenceScan.Of(
            owners,
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name,
            (_, field, _, error) => seen.Add(field.Name + (error == null ? "" : "!"))
        );
        Assert(
            !failing.Complete
                && failing.Unreadable.Single() == "C.cached: relevant read injected"
                && seen.Last() == "cached!"
                && failing.RefusalDetail(marker, (_, _) => false, o => ((FakeOwner)o).Name)?.Code
                    == RefusalCode.References,
            "relevant read failure makes scan incomplete with References refusal"
        );
        var typedA = new DirectFieldOwner
        {
            Marker = marker,
            Markers = new List<object> { marker },
        };
        var typedB = new DirectFieldOwner { Marker = null, Markers = new List<object>() };
        var directFields = new[]
        {
            ReferenceField.ForOwner("Marker", true, o => ((DirectFieldOwner)o).Marker),
            ReferenceField.ForOwner("Markers", true, o => ((DirectFieldOwner)o).Markers),
        };
        var directScan = ReferenceScan.Of(
            new object[] { typedA, typedB },
            _ => directFields,
            i => i is FakeMarker,
            _ => "Direct"
        );
        Assert(
            directScan.Complete
                && directScan.HoldersOf(marker).Count == 2
                && directScan.HoldersOf(marker).All(h => ReferenceEquals(h.Key, typedA)),
            "ForOwner reads each owner instance without per-owner closures"
        );
    }

    sealed class DirectFieldOwner
    {
        public FakeMarker? Marker;
        public required List<object> Markers;
    }

    static void ReferenceWalkPausesBetweenOwners()
    {
        var marker = new FakeMarker { Id = "Mx" };
        var later = new FakeMarker { Id = "My" };
        object held = marker;
        var a = Owner("A", new ReferenceField("held", true, () => marker));
        var b = Owner("B", new ReferenceField("held", true, () => held), new ReferenceField("count", false, () => 3));
        var c = Owner(
            "C",
            new ReferenceField("cached", true, () => throw new InvalidOperationException("relevant read injected"))
        );
        var seen = new List<string>();
        var walk = ReferenceScan.Begin(
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name,
            (owner, field, _, error) =>
                seen.Add(((FakeOwner)owner).Name + "." + field.Name + (error == null ? "" : "!"))
        );
        walk.Add(a);
        Assert(seen.SequenceEqual(OnlyAHeld), "Add reads only that owner");
        held = later;
        walk.Add(b);
        var scan = walk.Finish();
        Assert(
            seen.SequenceEqual(ReadsAfterBothOwners)
                && scan.Complete
                && scan.HoldersOf(marker).Select(h => ((FakeOwner)h.Key).Name + "." + h.Value).SequenceEqual(OnlyAHeld)
                && scan.HoldersOf(later).Select(h => ((FakeOwner)h.Key).Name + "." + h.Value).SequenceEqual(OnlyBHeld),
            "walk captures state when each owner was read"
        );
        var whole = ReferenceScan.Of(
            new object[] { a, b, c },
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name
        );
        walk = ReferenceScan.Begin(o => ((FakeOwner)o).Fields, i => i is FakeMarker, o => ((FakeOwner)o).Name);
        foreach (var owner in new[] { a, b, c })
            walk.Add(owner);
        scan = walk.Finish();
        Assert(
            !scan.Complete
                && scan.Unreadable.SequenceEqual(whole.Unreadable)
                && scan.HoldersOf(marker).Count == whole.HoldersOf(marker).Count
                && scan.HoldersOf(later).Count == whole.HoldersOf(later).Count,
            "walk matches single pass"
        );
        walk = ReferenceScan.Begin(
            o => ((FakeOwner)o).Fields,
            i => i is FakeMarker,
            o => ((FakeOwner)o).Name,
            (_, _, _, _) => throw new InvalidOperationException("observer injected")
        );
        var thrown = false;
        try
        {
            walk.Add(a);
        }
        catch (InvalidOperationException e)
        {
            thrown = e.Message == "observer injected";
        }
        Assert(thrown, "observer exception propagates");
        walk = ReferenceScan.Begin(o => ((FakeOwner)o).Fields, i => i is FakeMarker, o => ((FakeOwner)o).Name);
        walk.Finish();
        thrown = false;
        try
        {
            walk.Add(a);
        }
        catch (InvalidOperationException)
        {
            thrown = true;
        }
        Assert(thrown, "finished walk rejects new owners");
    }

    static void SetupPlacementsAreIndexedOncePerDiscovery()
    {
        var m1 = new FakeMarker { Id = "M1" };
        var m2 = new FakeMarker { Id = "M2" };
        var m3 = new FakeMarker { Id = "M3" };
        var reads = 0;
        IEnumerable<object> Placements(params object[] values)
        {
            foreach (var value in values)
            {
                reads++;
                if (value is Exception e)
                    throw e;
                yield return value;
            }
        }
        var index = HolderIndex.Lazy(() => Placements(m1, m2));
        Assert(
            reads == 0 && index.Holds(m1) && index.Holds(m2) && !index.Holds(m3) && index.Holds(m1) && reads == 2,
            "lazy index reads once when queried"
        );
        var broken = new MissingFieldException("CarPlacement", "marker");
        reads = 0;
        var partial = HolderIndex.Lazy(() => Placements(m1, broken, m2));
        Assert(partial.Holds(m1), "marker found before error is held");
        foreach (var later in new[] { m2, m3 })
        {
            var caught = false;
            try
            {
                partial.Holds(later);
            }
            catch (MissingFieldException e)
            {
                caught = ReferenceEquals(e, broken) || e.Message == broken.Message;
            }
            Assert(caught, "original read failure reaches later markers");
        }
        Assert(reads == 2, "reading stops at first failure");
        _ = HolderIndex.Lazy(() => Placements(broken));
        Assert(
            reads == 2 && !HolderIndex.Lazy(() => Placements()).Holds(m1),
            "unqueried broken setup does not read; empty setup holds nothing"
        );
    }

    static void IncompleteReferenceScanRefusesBeforeMutation()
    {
        foreach (
            var type in new[]
            {
                typeof(FakeMarker),
                typeof(object),
                typeof(IList<FakeMarker>),
                typeof(List<FakeMarker>),
                typeof(FakeMarker[]),
                typeof(IList<object>),
                typeof(System.Collections.ArrayList),
                typeof(System.Collections.IList),
                typeof(GenericOnlyList<FakeMarker>),
            }
        )
            Assert(ReferenceScan.CanHold(type, typeof(FakeMarker)), "CanHold " + type);
        foreach (
            var type in new[]
            {
                typeof(int),
                typeof(string),
                typeof(IList<int>),
                typeof(List<string>),
                typeof(double[]),
                typeof(FakeOwner),
                typeof(IList<FakeOwner>),
            }
        )
            Assert(!ReferenceScan.CanHold(type, typeof(FakeMarker)), "!CanHold " + type);
        Assert(
            !((object)new GenericOnlyList<object>() is System.Collections.IList)
                && !((object)new GenericOnlyList<FakeMarker>() is System.Collections.IList),
            "generic-only test containers"
        );

        var (cleanWorld, cleanSign, _, cleanScene) = Setup();
        cleanWorld.Owners.Add(
            new FakeOwner
            {
                Name = "Counter",
                Fields =
                {
                    Declared("counts", typeof(IList<int>), () => throw new InvalidOperationException("irrelevant")),
                },
            }
        );
        Assert(
            new PatchEngine(cleanScene).Apply(Doc(Binding("rebind", At("Nnew", "a", 4)))).Outcomes["rebind"].Applied
                && Entry(cleanWorld, cleanSign) == "Nnew|a|4",
            "unreadable irrelevant field does not refuse"
        );

        var cases = new (string name, Action<FakeMarkerWorld, FakeMarker> inject, bool incomplete)[]
        {
            (
                "unreadable relevant field",
                (w, _) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields =
                            {
                                new ReferenceField("cached", true, () =>
                                    throw new InvalidOperationException("field read injected")
                                ),
                            },
                        }
                    ),
                true
            ),
            (
                "unenumerable list",
                (w, _) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields = { new ReferenceField("markers", true, () => new BrokenList()) },
                        }
                    ),
                true
            ),
            (
                "unavailable fields",
                (w, _) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            FieldsFailure = new InjectedFailureException("fields unavailable"),
                        }
                    ),
                true
            ),
            (
                "foreign holder",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner { Name = "Consumer", Fields = { new ReferenceField("marker", true, () => m) } }
                    ),
                false
            ),
            (
                "holder in a list",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields = { new ReferenceField("markers", true, () => new List<object> { m }) },
                        }
                    ),
                false
            ),
            (
                "another object relative position",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "TrackRelativePosition elsewhere",
                            Fields = { new ReferenceField("_marker", true, () => m) },
                        }
                    ),
                false
            ),
            (
                "holder in generic-only list",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields =
                            {
                                Declared("markers", typeof(IList<FakeMarker>), () =>
                                    new GenericOnlyList<FakeMarker> { m }
                                ),
                            },
                        }
                    ),
                false
            ),
            (
                "holder in generic-only object list",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields =
                            {
                                Declared("items", typeof(IList<object>), () =>
                                    new GenericOnlyList<object> { "label", m }
                                ),
                            },
                        }
                    ),
                false
            ),
            (
                "unenumerable generic-only list",
                (w, m) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields = { Declared("markers", typeof(IList<FakeMarker>), () =>
                                {
                                    var l = new GenericOnlyList<FakeMarker> { m };
                                    l.FailEnumeration = true;
                                    return l;
                                }) },
                        }
                    ),
                true
            ),
            (
                "unreadable generic list declaration",
                (w, _) =>
                    w.Owners.Add(
                        new FakeOwner
                        {
                            Name = "Consumer",
                            Fields =
                            {
                                Declared("markers", typeof(IList<FakeMarker>), () =>
                                    throw new InvalidOperationException("generic list read injected")
                                ),
                            },
                        }
                    ),
                true
            ),
        };
        foreach (var (name, inject, incomplete) in cases)
        {
            var (world, sign, other, session, mapEditor, store) = Session();
            inject(world, sign);
            var runtime = new PatchEngine(new TrackMarkerScene(world, Capability.Unchecked)).Apply(
                Doc(Binding("rebind", At("Nnew", "a", 4)) + "," + Placed("move"))
            );
            Assert(
                !runtime.Outcomes["rebind"].Applied
                    && runtime.Outcomes["rebind"].Failure == FailureKind.Refused
                    && !runtime.Outcomes["move"].Applied,
                name + ": runtime refuses"
            );
            var before = session.ScenePatchFileText;
            var edit = session.Bind(Sign, MarkerBinding.Detached);
            Assert(
                !edit.Applied
                    && edit.Failure == FailureKind.Refused
                    && world.Mutations == 0
                    && mapEditor.UndoGroups.Count == 0
                    && session.ScenePatchFileText == before
                    && store.Patch == null,
                name + ": edit refuses"
            );
            Assert(
                Entry(world, sign) == "S9sc|a|225.6681"
                    && sign.CachedGroup == "ela"
                    && sign.Position[0] == 20
                    && Entry(world, other) == "Sjdl|b|38.6",
                name + ": state preserved"
            );
            Assert(
                session.Bind(Other, MarkerBinding.Detached).Applied == !incomplete,
                name + ": incomplete scan blocks all markers, holder blocks only its marker"
            );
        }
    }

    static void AnEntryLeftOnARemovedSegmentNeedsNoReload()
    {
        var (world, sign, _, session, mapEditor, _) = Session();
        world.Segments.Remove("S9sc");
        Assert(
            world.Registrations(sign).Count == 1 && world.Registrations(sign)[0].Bucket == "S9sc",
            "left-behind entry under removed segment"
        );
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 40))).Applied
                && Entry(world, sign) == "Nnew|a|40"
                && !world.Buckets.Any(b => b.Key == "S9sc" && b.Value.ContainsKey(sign.Id)),
            "repair clears left-behind entry"
        );
        mapEditor.Undo();
        Assert(
            sign.Segment == "S9sc" && world.Registrations(sign).Count == 0,
            "Undo restores broken binding without entry"
        );
        mapEditor.Redo();
        Assert(Entry(world, sign) == "Nnew|a|40", "Redo repairs again");

        (world, sign, _, session, _, _) = Session();
        world.Segments.Remove("S9sc");
        Assert(
            session.Edit(Sign, new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && world.Registrations(sign).Count == 0,
            "placement edit removes left-behind entry"
        );

        (world, sign, _, session, _, _) = Session();
        world.Buckets["Sjdl"]["Mi4f"] = ("a", 1, sign);
        var mutations = world.Mutations;
        var refused = session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 40)));
        Assert(
            !refused.Applied && refused.Failure == FailureKind.Refused && world.Mutations == mutations,
            "duplicate entry on existing segments still refused"
        );
    }

    static void EditingSetReplaceDetachUndoRedo()
    {
        var (world, sign, other, session, mapEditor, _) = Session();
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "b", 12))).Applied
                && Entry(world, sign) == "Nnew|b|12"
                && sign.Position[0] == 20,
            "edit sets binding without moving"
        );
        var item = Only(session);
        var trackMarker = NotNull(NotNull(item["relationships"])["trackMarker"]);
        Assert(
            (string?)trackMarker["segment"] == "Nnew"
                && (string?)trackMarker["end"] == "b"
                && (double)NotNull(trackMarker["distance"]) == 12
                && item["placement"] == null
                && item["active"] == null
                && session.MinimumPatcherVersion == "0.5.0",
            "file records binding only with 0.5.0"
        );
        Assert(
            session.Edit(Sign, new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && sign.Position[0] == 40
                && Entry(world, sign) == "Nnew|b|12"
                && Only(session)["relationships"] != null
                && Only(session)["placement"] != null,
            "placement edit preserves binding"
        );
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Sjdl", "a", 3))).Applied
                && Entry(world, sign) == "Sjdl|a|3"
                && sign.Position[0] == 40,
            "replacement changes binding only"
        );
        Assert(
            session.Bind(Sign, MarkerBinding.Detached).Applied
                && sign.Segment == null
                && world.Registrations(sign).Count == 0
                && sign.Position[0] == 40
                && (bool)NotNull(NotNull(NotNull(Only(session)["relationships"])["trackMarker"])["detach"])
                && sign.CachedGroup == null,
            "detach clears binding, registration, cache"
        );
        mapEditor.Undo();
        Assert(Entry(world, sign) == "Sjdl|a|3" && sign.CachedGroup == "alarka", "Undo detach");
        mapEditor.Undo();
        Assert(
            Entry(world, sign) == "Nnew|b|12" && sign.Position[0] == 40 && sign.CachedGroup == "extension",
            "Undo replace"
        );
        mapEditor.Undo();
        Assert(
            sign.Position[0] == 20 && Entry(world, sign) == "Nnew|b|12" && sign.CachedGroup == "extension",
            "Undo placement"
        );
        mapEditor.Undo();
        Assert(
            Entry(world, sign) == "S9sc|a|225.6681"
                && sign.CachedGroup == "ela"
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Undo first binding"
        );
        for (var i = 0; i < 4; i++)
            mapEditor.Redo();
        Assert(
            sign.Segment == null
                && world.Registrations(sign).Count == 0
                && sign.Position[0] == 40
                && sign.CachedGroup == null
                && Entry(world, other) == "Sjdl|b|38.6"
                && other.CachedGroup == "alarka",
            "Redo reapplies all without touching other"
        );
    }

    static void RefusedFileBindingKeepsHistoryComplete()
    {
        var (world, sign, other, session, mapEditor, store) = Session();
        store.Patch = Doc(Binding("bad", At("Nnew", "a", 1), extra: ",\"markerId\":\"Mkwd\""));
        session.CheckFileVersion();
        Assert(session.UseFileVersion(session.ObservedVersion).Applied, "file version used");
        var outcome = NotNull(session.LastVersionApplication).Outcomes["bad"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Refused
                && Entry(world, sign) == "S9sc|a|225.6681"
                && session.Refusal(Sign) != null
                && session.NotApplied(Sign)?.Kind == FailureKind.Refused,
            "refused binding marks target"
        );
        Assert(session.Remove(Sign).Applied, "Remove of refused binding applies");
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null
                && Entry(world, sign) == "S9sc|a|225.6681"
                && session.Refusal(Sign) != null,
            "Undo restores refused binding without incomplete step"
        );
        world.Unregister(other);
        other.Id = "Mfree";
        world.Load(other);
        mapEditor.Redo();
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null
                && Entry(world, sign) == "Nnew|a|1"
                && session.Refusal(Sign) == null
                && session.NotApplied(Sign) == null,
            "Undo applies the binding once its marker ID is free"
        );
    }

    static void UndoOfAnEditThatFixedARefusedBindingStaysIncomplete()
    {
        var (world, sign, _, session, mapEditor, store) = Session();
        store.Patch = Doc(Binding("bad", At("Nnew", "a", 1), extra: ",\"markerId\":\"Mkwd\""));
        session.CheckFileVersion();
        Assert(
            session.UseFileVersion(session.ObservedVersion).Applied
                && session.Refusal(Sign) != null
                && session.SetMarkerId(Sign, "Mnew", null).Applied
                && sign.Id == "Mnew"
                && Entry(world, sign) == "Nnew|a|1",
            "fixed refused binding"
        );
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation != null
                && Entry(world, sign) == "Nnew|a|1"
                && (string?)Only(session)["markerId"] == "Mnew",
            "Undo to refused binding keeps step incomplete"
        );
    }

    static void UndoOfAnEditWhoseEarlierBindingIsGoneStaysIncomplete()
    {
        var (world, sign, _, session, mapEditor, _) = Session();
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "b", 12))).Applied
                && session.Bind(Sign, MarkerBinding.At(new TrackLocation("Sjdl", "a", 3))).Applied,
            "bind A then B"
        );
        world.Segments.Remove("Nnew");
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation != null
                && Entry(world, sign) == "Sjdl|a|3"
                && (string?)NotNull(NotNull(Only(session)["relationships"])["trackMarker"])["segment"] == "Sjdl"
                && session.Refusal(Sign) == null,
            "Undo to missing segment keeps step incomplete"
        );
    }

    static void EditingRemovalRecomputesUnderlyingRelationship()
    {
        var (world, sign, other, session, mapEditor, _) = Session();
        session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 7)));
        session.Edit(Sign, new Placement(new[] { 1030.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null);
        Assert(
            session.Bind(Sign, null).Applied
                && Entry(world, sign) == "S9sc|a|225.6681"
                && sign.Position[0] == 30
                && Only(session)["relationships"] == null
                && Only(session)["placement"] != null
                && !session.Bind(Sign, null).Applied,
            "clearing binding restores underlying while keeping placement"
        );
        mapEditor.Undo();
        Assert(Entry(world, sign) == "Nnew|a|7", "Undo restores binding");
        Assert(
            session.Bind(Other, MarkerBinding.Detached).Applied
                && world.Registrations(other).Count == 0
                && session.Remove(Sign).Applied
                && Entry(world, sign) == "S9sc|a|225.6681"
                && sign.Position[0] == 20
                && sign.CachedGroup == "ela"
                && world.Registrations(other).Count == 0
                && other.CachedGroup == null,
            "Remove recomputes underlying without touching other"
        );
        mapEditor.Undo();
        Assert(
            Entry(world, sign) == "Nnew|a|7" && sign.Position[0] == 30 && sign.CachedGroup == "extension",
            "Undo Remove restores binding and cache"
        );
        (world, sign, _, session, _, _) = Session();
        session.Bind(Sign, MarkerBinding.Detached);
        Assert(
            session.Bind(Sign, null).Applied
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && Entry(world, sign) == "S9sc|a|225.6681",
            "clearing binding-only modification removes it"
        );
    }

    static void EditingRefusalAndFailureRestore()
    {
        var (world, sign, other, session, mapEditor, _) = Session();
        var before = session.ScenePatchFileText;
        foreach (var bad in new[] { new TrackLocation("Smissing", "a", 1), new TrackLocation("Nnew", "a", 999) })
        {
            var refused = session.Bind(Sign, MarkerBinding.At(bad));
            Assert(
                !refused.Applied
                    && refused.Failure == FailureKind.Refused
                    && session.ScenePatchFileText == before
                    && mapEditor.UndoGroups.Count == 0
                    && Entry(world, sign) == "S9sc|a|225.6681"
                    && world.Mutations == 0,
                "unresolved edit refused without history"
            );
        }
        world.SkipRegister = true;
        var failed = session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 1)));
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && Entry(world, sign) == "S9sc|a|225.6681"
                && session.ScenePatchFileText == before
                && sign.CachedGroup == "ela"
                && other.CachedGroup == "alarka"
                && Entry(world, other) == "Sjdl|b|38.6",
            "failed edit restores binding and caches"
        );
        world.StickyRegistration = true;
        failed = session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 1)));
        Assert(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup, "incomplete edit cleanup reported");
        world.StickyRegistration = false;
        var blocked = session.Bind(Sign, MarkerBinding.Detached);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked, "unverified marker refuses edit");
        foreach (var b in world.Buckets.Values)
            b.Remove("Mi4f");
        world.Load(sign);
        Assert(
            session.Recheck(Sign).Applied
                && Entry(world, sign) == "S9sc|a|225.6681"
                && session.Bind(Sign, MarkerBinding.Detached).Applied,
            "Recheck unblocks"
        );
    }

    static void GizmoGestureKeepsTheBinding()
    {
        var (world, sign, other, capabilities, engine, session, mapEditor) = CapSession();
        var inventory = new SceneInventory(capabilities);
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "b", 6))).Applied
                && Entry(world, sign) == "Nnew|b|6"
                && sign.CachedGroup == "extension",
            "bound before gesture"
        );
        PlacementGesture Begin()
        {
            inventory.Refresh();
            return new PlacementGesture(
                engine,
                session,
                Sign,
                inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, sign)))
            );
        }
        var cancelled = Begin();
        Assert(
            cancelled.Preview(new Placement(new[] { 1035.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                && sign.Position[0] == 35
                && Entry(world, sign) == "Nnew|b|6"
                && sign.CachedGroup == "extension"
                && cancelled.Cancel().Applied
                && sign.Position[0] == 20
                && Entry(world, sign) == "Nnew|b|6"
                && mapEditor.UndoGroups.Count == 1,
            "preview and Cancel keep binding"
        );
        var completed = Begin();
        Assert(
            completed.Preview(new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                && completed.Complete().Applied
                && sign.Position[0] == 40
                && Entry(world, sign) == "Nnew|b|6"
                && sign.CachedGroup == "extension"
                && mapEditor.UndoGroups.Count == 2
                && Only(session)["placement"] != null
                && (string?)NotNull(NotNull(Only(session)["relationships"])["trackMarker"])["segment"] == "Nnew",
            "completed gesture keeps binding"
        );
        mapEditor.Undo();
        Assert(sign.Position[0] == 20 && Entry(world, sign) == "Nnew|b|6", "Undo gesture keeps binding");
        mapEditor.Undo();
        Assert(
            Entry(world, sign) == "S9sc|a|225.6681"
                && sign.CachedGroup == "ela"
                && Entry(world, other) == "Sjdl|b|38.6"
                && other.Position[0] == 70,
            "Undo binding restores native"
        );
    }

    static void PhysicalSnapKeepsTheBinding()
    {
        var (world, sign, other, capabilities, _, session, mapEditor) = CapSession();
        var tracks = new FakeSnapTracks();
        var node = new SelectionCandidate(
            new object(),
            SelectionIdentity.Graph(SelectionKind.TrackNode, "Nend"),
            "Track node Nend",
            "1050,1,2"
        );
        tracks.Items.Add(new SnapGeometry(node, new[] { new double[] { 1050, 1, 2 } }));
        var snap = new SnapController(session, capabilities, tracks);
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 9))).Applied
                && Entry(world, sign) == "Nnew|a|9",
            "bound before snap"
        );
        var inventory = new SceneInventory(capabilities);
        inventory.Refresh();
        var selection = new PendingSelection(tracks, SelectionKind.TrackNode, "Snap physical position");
        selection.Offer(new[] { node });
        Assert(selection.Confirm(), "snap endpoint confirms");
        var request = snap.Prepare(
            Sign,
            inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, sign))),
            selection.Confirmed,
            node
        );
        Assert(
            sign.Position[0] == 20
                && Entry(world, sign) == "Nnew|a|9"
                && snap.Apply(request).Applied
                && sign.Position[0] == 50
                && sign.Rotation[3] == 1
                && Entry(world, sign) == "Nnew|a|9"
                && sign.Segment == "Nnew"
                && sign.CachedGroup == "extension"
                && (string?)NotNull(Only(session)["placement"])["mode"] == "fixed"
                && (string?)NotNull(NotNull(Only(session)["relationships"])["trackMarker"])["segment"] == "Nnew",
            "snap moves object keeping binding"
        );
        mapEditor.Undo();
        Assert(
            sign.Position[0] == 20
                && Entry(world, sign) == "Nnew|a|9"
                && Entry(world, other) == "Sjdl|b|38.6"
                && other.Position[0] == 70,
            "Undo snap keeps binding"
        );
    }

    static void SaveAndReloadReproduceBindingOnce()
    {
        var (_, _, _, session, mapEditor, store) = Session();
        session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "b", 12.25)));
        session.Bind(Other, MarkerBinding.Detached);
        Assert(
            mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"),
            "Save raises dependency to 0.5.0"
        );
        var (fresh, freshSign, freshOther, freshScene) = Setup();
        var engine = new PatchEngine(freshScene);
        Assert(
            engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && Entry(fresh, freshSign) == "Nnew|b|12.25"
                && fresh.Registrations(freshOther).Count == 0,
            "reload reproduces binding and detach"
        );
        engine.Apply(NotNull(store.Patch));
        Assert(
            Entry(fresh, freshSign) == "Nnew|b|12.25" && fresh.Buckets.Values.Sum(b => b.Count) == 1,
            "repeated load keeps one registration"
        );
        var (_, s2, _, reopened, _, _) = Session(store.Patch);
        Assert(
            reopened.Blocked == null && reopened.Bind(Sign, MarkerBinding.Detached).Applied && s2.Segment == null,
            "saved file reopens for editing"
        );
    }

    static void RegistrationWithoutSegmentKeepsEndAndDistanceInReferences()
    {
        const string scene = "BushnellWhittier-MapManager";
        var handle = new object();
        SceneObservation Scan(string end, double distance)
        {
            var rows = ObservedReference
                .MarkerRegistrations(
                    new[] { new MarkerRegistration("S8e0", new ObservedTrackLocation(null, end, distance), true) },
                    new HashSet<string>(StringComparer.Ordinal) { "S8e0" }
                )
                .ToArray();
            return new SceneObservation(
                handle,
                new TargetIdentity(scene, "World/Signs/Speed", "Track.TrackMarker"),
                FamilyId.TrackMarker,
                false,
                Array.Empty<double>(),
                Array.Empty<double>(),
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Track binding",
                new SceneObservationDetails { MarkerId = "Mg6m", ConnectionReferences = rows }
            );
        }
        var before = Scan("b", 113.109);
        foreach (
            var (change, after, current) in new[]
            {
                ("nothing", Scan("b", 113.109), true),
                ("end", Scan("a", 113.109), false),
                ("distance", Scan("b", 98.5), false),
            }
        )
            Assert(
                before.Matches(after) == current,
                "Registration without a segment stays current after a change of " + change + ": " + current
            );
    }

    static void DisabledMarkerKeepsBindingAndDetectsReferenceChange()
    {
        const string scene = "BushnellWhittier-MapManager";
        var fontana = new TargetIdentity(scene, "World/Signs/Speed - Fontana South Curve (3)", "Track.TrackMarker");
        var stored = new TrackLocation("z5w8si", "b", 78.668);
        var reg = new MarkerRegistration(
            "S8e0",
            new ObservedTrackLocation("S8e0", "b", 113.109),
            false,
            new object(),
            ownerIdentity: fontana
        );
        var graph = new HashSet<string>(StringComparer.Ordinal) { "S8e0" };
        SceneObservation Scan(ISet<string> ids)
        {
            var rows = ObservedReference.MarkerRegistrations(new[] { reg }, ids).ToArray();
            return new SceneObservation(
                new object(),
                new TargetIdentity(scene, "World/Large Scenery/Bryson/Bryson Signs/Yard Limit", "Track.TrackMarker"),
                FamilyId.TrackMarker,
                false,
                Array.Empty<double>(),
                Array.Empty<double>(),
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Track binding",
                new SceneObservationDetails
                {
                    MarkerId = "Mg6m",
                    MarkerLocation = stored,
                    DuplicateMarkerId = true,
                    ConnectionReferences = rows,
                    DependencyReferences = new[] { ObservedReference.StoredMarkerBinding(stored, ids) }.Concat(rows),
                }
            );
        }
        var yard = Scan(graph);
        Assert(
            yard.DependencyReferences[0].Status == ReferenceStatus.Missing
                && yard.DependencyReferences[1].Status == ReferenceStatus.Observed
                && Scan(new HashSet<string>(graph) { "z5w8si" }).DependencyReferences[0].Status
                    == ReferenceStatus.Observed
                && yard.MarkerId == "Mg6m"
                && yard.BoundSegmentIds.Single() == "z5w8si"
                && yard.DuplicateMarkerId
                && yard.MatchesItself("Mg6m")
                && yard.Problems.Count == 0,
            "Disabled marker keeps binding and reports stale reference diff"
        );
    }

    static void BindingProposalResolvesNearestAndTies()
    {
        var replacement = new[] { ("west", 0d, 40d), ("east", 40d, 100d), ("siding", 110d, 130d) };
        BindingProposal ProposeAt(double x) =>
            BindingProposal.Find(
                replacement.Select(segment =>
                {
                    var point = Math.Max(segment.Item2, Math.Min(segment.Item3, x));
                    return (new TrackLocation(segment.Item1, "a", point - segment.Item2), Math.Abs(point - x));
                })
            );
        var proposed = ProposeAt(65).Candidates.Single();
        Assert(
            proposed.Segment == "east" && proposed.End == "a" && proposed.Distance == 25,
            "Original track point resolves to east end a at 25 m"
        );
        Assert(
            ProposeAt(40).Candidates.Select(at => at.Segment).SequenceEqual(BothSplitSegments),
            "Tie at split point offers both segments sorted by ID"
        );
        Assert(ProposeAt(200).Candidates.Count == 0, "Track beyond 25 m radius is not proposed");
    }
}
