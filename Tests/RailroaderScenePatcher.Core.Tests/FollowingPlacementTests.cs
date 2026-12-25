// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class FollowingPlacementTests
{
    static readonly double S = Math.Sqrt(0.5);
    static readonly double[] Quarter = { 0, S, 0, S };

    static bool Near(double[] a, params double[] b) =>
        a.Length == b.Length && a.Select((v, i) => Math.Abs(v - b[i]) < 1e-6).All(x => x);

    static string Item(string id, string placement, string path = "p", string extra = "") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},"
        + placement
        + extra
        + ",\"dependsOn\":[]}";

    static string Follow(
        string id,
        string anchor,
        string offset = "[2,0,0]",
        string rotation = "[0,0,0,1]",
        string path = "p",
        string extra = ""
    ) => Item(id, FollowingPlacementJson(anchor, offset, rotation), path, extra);

    static readonly string SegmentTrack = TrackLocationAnchor("S1"),
        NodeTrack = TrackNodeAnchor("N1");
    static readonly string[] MapIds = { "map" };

    static (FakeTrackScene scene, Box box) Setup()
    {
        var scene = new FakeTrackScene();
        var box = new Box { Position = new[] { 5.0, 6, 7 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        scene.Objects["p"] = new List<object> { box };
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 200.0, 1, 0 }, Quarter);
        scene.Poses["node:N1"] = new TrackPose(new[] { 300.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        return (scene, box);
    }

    public static void Run()
    {
        ATargetThatIsNoLongerLiveIsSearchedAgain();
        SegmentLocationPlacesRelativeToTrackFrame();
        EndpointAnchorAndRepeatDoNotAccumulate();
        UnresolvedAnchorChangesNothing();
        CapabilitiesReportTrackPoses();
        EditingFollowKeepsPlacementAndFollowsTrackMoves();
        SmallTrackTurnsAreFollowed();
        PlacementEditsKeepFollowingUntilStopped();
        ReconciliationFailureRestoresAndGuards();
        SaveAndReloadReproduceFollowingOnce();
        AnchorFaultsAreInvalidOrUnsupported();
        UnknownAnchorTypeSurvivesSaveAndRefusesEdits();
        Console.WriteLine("PASS: following placement");
    }

    static void SegmentLocationPlacesRelativeToTrackFrame()
    {
        var (scene, box) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Follow("follow", SegmentTrack)));
        Assert(
            result.Error == null
                && result.Outcomes["follow"].Applied
                && Near(box.Position, 100, 1, -2)
                && Near(box.Rotation, Quarter),
            "following placement applies and turns with track"
        );
    }

    static void EndpointAnchorAndRepeatDoNotAccumulate()
    {
        var (scene, box) = Setup();
        var engine = new PatchEngine(scene);
        var doc = Doc(
            Follow(
                "follow",
                NodeTrack,
                "[1,0,4]",
                "[0,"
                    + S.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + ",0,"
                    + S.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + "]"
            )
        );
        for (var i = 0; i < 4; i++)
            Assert(engine.Apply(doc).Outcomes["follow"].Applied, "endpoint application " + i);
        Assert(
            Near(box.Position, 201, 2, 54) && Near(box.Rotation, Quarter),
            "endpoint anchor converges without accumulating"
        );
        scene.Poses["node:N1"] = new TrackPose(new[] { 400.0, 3, 0 }, Quarter);
        Assert(
            new PatchEngine(scene).Apply(doc).Outcomes["follow"].Applied
                && Near(box.Position, 304, 3, -1)
                && Near(box.Rotation, 0, 1, 0, 0),
            "next load follows moved endpoint"
        );
    }

    static void UnresolvedAnchorChangesNothing()
    {
        foreach (
            var track in new[] { "{\"segment\":\"Smissing\",\"end\":\"a\",\"distance\":1}", "{\"node\":\"Nmissing\"}" }
        )
        {
            var (scene, box) = Setup();
            var other = new Box { Position = new[] { 1.0, 1, 1 }, Rotation = new[] { 0.0, 0, 0, 1 } };
            scene.Objects["q"] = new List<object> { other };
            var result = new PatchEngine(scene).Apply(
                Doc(Follow("follow", track) + "," + Follow("independent", SegmentTrack, path: "q"))
            );
            Assert(
                !result.Outcomes["follow"].Applied
                    && result.Outcomes["follow"].Failure == FailureKind.Refused
                    && Near(box.Position, 5, 6, 7)
                    && result.Outcomes["independent"].Applied
                    && Near(other.Position, 100, 1, -2)
                    && scene.MutationCalls == 1,
                "unresolved anchor refused without mutating and isolates independent work"
            );
        }
        var plain = new Scene();
        plain.Objects["p"] = new List<object>
        {
            new Box { Position = new[] { 5.0, 6, 7 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        var refused = new PatchEngine(plain).Apply(Doc(Follow("follow", SegmentTrack)));
        Assert(
            !refused.Outcomes["follow"].Applied
                && refused.Outcomes["follow"].Failure == FailureKind.Refused
                && plain.MutationCalls == 0,
            "scene without track poses refuses following"
        );
    }

    static void CapabilitiesReportTrackPoses()
    {
        var (tracks, box) = Setup();
        var capabilities = new SceneCapabilities(() => MapIds) { Tracks = tracks };
        capabilities.Add(tracks);
        Assert(
            new PatchEngine(capabilities).Apply(Doc(Follow("follow", SegmentTrack))).Outcomes["follow"].Applied
                && Near(box.Position, 100, 1, -2),
            "composed scene evaluates following"
        );
        var without = new SceneCapabilities(() => MapIds);
        without.Add(tracks);
        Assert(
            !new PatchEngine(without).Apply(Doc(Follow("follow", SegmentTrack))).Outcomes["follow"].Applied,
            "composed scene without track source refuses"
        );
    }

    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");

    static void ATargetThatIsNoLongerLiveIsSearchedAgain()
    {
        var (scene, box, session, _, _) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        scene.Live = (target, identity) => ReferenceEquals(target, box) && identity.Path == "p";
        session.ReconcileFollowingAndPads();
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 1, 0 }, Quarter);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 15, 6, 7),
            "moved track moves the live object"
        );
        scene.Live = (_, _) => false;
        var searches = scene.ResolveCalls;
        session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls > searches, "non-live target re-searched immediately");
    }

    static (FakeTrackScene scene, Box box, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(
        string? patch = null
    )
    {
        var (scene, box) = Setup();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store);
        mapEditor.Session = session;
        return (scene, box, session, mapEditor, store);
    }

    static Newtonsoft.Json.Linq.JObject Only(PatchEditingSession session) =>
        NotNull(
            (Newtonsoft.Json.Linq.JObject?)
                NotNull(Newtonsoft.Json.Linq.JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                    .Single()
                    .First
        );

    static double[] Numbers(Newtonsoft.Json.Linq.JToken token) => token.Select(v => (double)v).ToArray();

    static void EditingFollowKeepsPlacementAndFollowsTrackMoves()
    {
        var (scene, box, session, mapEditor, _) = Session();
        Assert(
            session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10))).Applied
                && Near(box.Position, 5, 6, 7)
                && Near(box.Rotation, 0, 0, 0, 1),
            "Follow keeps current placement"
        );
        var placement = NotNull(Only(session)["placement"]);
        Assert(
            String.Join(",", NotNull((Newtonsoft.Json.Linq.JObject?)placement).Properties().Select(p => p.Name))
                == "mode,anchor,offset,rotation,lastPlace"
                && (string?)placement["mode"] == "following"
                && String.Join(
                    ",",
                    NotNull((Newtonsoft.Json.Linq.JObject?)placement["anchor"])
                        .Properties()
                        .Select(p => p.Name + "=" + p.Value)
                ) == "type=track,segment=S1,end=a,distance=10"
                && Near(Numbers(NotNull(placement["offset"])), -7, 5, -95)
                && Near(Numbers(NotNull(placement["lastPlace"]?["position"])), 105, 6, 7)
                && Near(Numbers(NotNull(placement["lastPlace"]?["rotation"])), 0, 0, 0, 1),
            "file records the track location anchor, track-frame offset and last place"
        );
        Assert(
            mapEditor.UndoGroups.Count == 1
                && session.MinimumPatcherVersion == "0.5.0"
                && session.HasTrackUpdates
                && session.FollowingOf(P)?.Anchor.ToString() == "S1|a|10",
            "Follow records 1 group and version 0.5.0"
        );
        var text = session.ScenePatchFileText;
        var mutations = scene.MutationCalls;
        Assert(
            session.ReconcileFollowingAndPads().Count == 0 && scene.MutationCalls == mutations,
            "unchanged track mutates nothing"
        );
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 2, 0 }, Quarter);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(box.Position, 15, 7, 7)
                && Near(box.Rotation, 0, 0, 0, 1),
            "moved track carries object"
        );
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 2, 0 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(box.Position, 103, 7, -95)
                && Near(box.Rotation, 0, -S, 0, S),
            "turned track turns object"
        );
        Assert(
            session.ScenePatchFileText == text && mapEditor.UndoGroups.Count == 1,
            "reconcile writes neither file nor history"
        );
        mapEditor.Undo();
        Assert(
            Near(box.Position, 5, 6, 7)
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && session.ReconcileFollowingAndPads().Count == 0
                && !session.HasTrackUpdates
                && session.FollowingOf(P) == null,
            "Undo removes following"
        );
        mapEditor.Redo();
        Assert(Near(box.Position, 103, 7, -95), "Redo follows current track pose");
        Assert(
            !session.Follow(P, FollowAnchor.Endpoint("Nmissing")).Applied && mapEditor.UndoGroups.Count == 1,
            "unresolved track refused without history"
        );
    }

    static void SmallTrackTurnsAreFollowed()
    {
        var (scene, box, session, _, _) = Session();
        scene.Poses["node:N1"] = new TrackPose(new[] { 105.0, 6, 7 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            session.Follow(P, FollowAnchor.Endpoint("N1")).Applied && session.ReconcileFollowingAndPads().Count == 0,
            "follows endpoint"
        );
        foreach (var degrees in new[] { 0.3, 0.35, 0.05 })
        {
            var half = degrees * Math.PI / 360;
            scene.Poses["node:N1"] = new TrackPose(
                new[] { 105.0, 6, 7 },
                new[] { 0.0, Math.Sin(half), 0, Math.Cos(half) }
            );
            var turned = session.ReconcileFollowingAndPads();
            Assert(
                turned.Count == 1
                    && turned[0].Value.Applied
                    && Near(box.Rotation, 0, Math.Sin(half), 0, Math.Cos(half))
                    && Near(box.Position, 5, 6, 7)
                    && session.ReconcileFollowingAndPads().Count == 0,
                "small turn " + degrees + " deg followed"
            );
        }
    }

    static void PlacementEditsKeepFollowingUntilStopped()
    {
        var (scene, box, session, mapEditor, _) = Session();
        session.Follow(P, FollowAnchor.Endpoint("N1"));
        Assert(
            session.Edit(P, new Placement(new[] { 310.0, 2, 60 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && Near(box.Position, 210, 2, 60),
            "placement edit moves following object"
        );
        var placement = NotNull(Only(session)["placement"]);
        Assert(
            (string?)placement["mode"] == "following"
                && String.Join(
                    ",",
                    NotNull((Newtonsoft.Json.Linq.JObject?)placement["anchor"])
                        .Properties()
                        .Select(p => p.Name + "=" + p.Value)
                ) == "type=track,node=N1"
                && Near(Numbers(NotNull(placement["offset"])), 10, 0, 10),
            "placement edit keeps following the track node with updated offset"
        );
        scene.Poses["node:N1"] = new TrackPose(new[] { 320.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        session.ReconcileFollowingAndPads();
        Assert(Near(box.Position, 230, 2, 60), "edited offset follows endpoint");
        Assert(
            session.Edit(P, null, false).Applied
                && (string?)NotNull(Only(session)["placement"])["mode"] == "following"
                && !box.Active,
            "activity edit keeps following"
        );
        Assert(
            session.StopFollowing(P).Applied
                && Near(box.Position, 230, 2, 60)
                && (string?)NotNull(Only(session)["placement"])["mode"] == "fixed"
                && Only(session)["active"] != null,
            "StopFollowing converts to fixed keeping activity"
        );
        scene.Poses["node:N1"] = new TrackPose(new[] { 400.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            session.ReconcileFollowingAndPads().Count == 0
                && Near(box.Position, 230, 2, 60)
                && !session.StopFollowing(P).Applied,
            "fixed placement no longer follows or stops again"
        );
        mapEditor.Undo();
        Assert(
            Near(box.Position, 310, 2, 60) && (string?)NotNull(Only(session)["placement"])["mode"] == "following",
            "Undo of Stop resumes following at current pose"
        );
    }

    static void ReconciliationFailureRestoresAndGuards()
    {
        var (scene, box, session, _, _) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 1, 0 }, Quarter);
        scene.FailNextApplies = 1;
        var failed = session.ReconcileFollowingAndPads().Single().Value;
        Assert(
            !failed.Applied && failed.Failure == FailureKind.Restored && Near(box.Position, 5, 6, 7),
            "failed reconciliation restores captured placement"
        );
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 15, 6, 7),
            "restored object follows on next reconciliation"
        );
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 220.0, 1, 0 }, Quarter);
        scene.FailApply = true;
        var unverified = session.ReconcileFollowingAndPads().Single().Value;
        scene.FailApply = false;
        Assert(
            !unverified.Applied && unverified.Failure == FailureKind.IncompleteCleanup,
            "unverified restoration reported"
        );
        var blocked = session.ReconcileFollowingAndPads().Single().Value;
        var blockedEdit = session.Edit(P, null, false);
        Assert(
            !blocked.Applied
                && blocked.Failure == FailureKind.Blocked
                && !blockedEdit.Applied
                && blockedEdit.Failure == FailureKind.Blocked,
            "guarded object blocks reconciliation and edits"
        );
        Assert(session.Recheck(P).Applied && Near(box.Position, 25, 6, 7), "Recheck reconciles and unblocks");
        scene.Poses.Remove("S1|a|10");
        var lost = session.ReconcileFollowingAndPads().Single().Value;
        Assert(
            !lost.Applied && lost.Failure == FailureKind.Refused && Near(box.Position, 25, 6, 7),
            "unresolved track leaves object untouched"
        );
    }

    static void SaveAndReloadReproduceFollowingOnce()
    {
        var (_, _, session, mapEditor, store) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        Assert(
            mapEditor.Save() == null
                && store.Info.Contains("crankyant/scene-patcher >=0.5.0")
                && NotNull(store.Patch).Contains("\"mode\": \"following\""),
            "Save writes following and 0.5.0 dependency"
        );
        var (fresh, freshBox) = Setup();
        fresh.Poses["S1|a|10"] = new TrackPose(new[] { 250.0, 1, 0 }, Quarter);
        var engine = new PatchEngine(fresh);
        Assert(
            engine.Apply(NotNull(store.Patch)).Outcomes.Values.Single().Applied && Near(freshBox.Position, 55, 6, 7),
            "reload places relative to track pose"
        );
        engine.Apply(NotNull(store.Patch));
        Assert(Near(freshBox.Position, 55, 6, 7) && fresh.Objects["p"].Count == 1, "repeated load converges");
        var reopened = Session(store.Patch);
        Assert(
            reopened.session.Blocked == null && reopened.session.StopFollowing(P).Applied,
            "saved file reopens for editing"
        );
        var unloaded = Session(NotNull(store.Patch).Replace("\"path\": \"p\"", "\"path\": \"absent\""));
        Assert(unloaded.session.MinimumPatcherVersion == "0.5.0", "unloaded target still needs 0.5.0");
    }

    const string Independent =
        "\"independent\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";

    static void AnchorFaultsAreInvalidOrUnsupported()
    {
        string Placement(string members) =>
            "\"placement\":{\"mode\":\"following\"," + members + ",\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}";
        string Anchor(string anchor) => Placement("\"anchor\":" + anchor);
        string LastPlace(string place) => "\"anchor\":" + SegmentTrack + ",\"lastPlace\":" + place;
        string Place(string position, string rotation) =>
            "{\"position\":" + position + ",\"rotation\":" + rotation + "}";
        var rows = new (string name, string placement, bool unsupported)[]
        {
            (
                "missing anchor",
                "\"placement\":{\"mode\":\"following\",\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}",
                false
            ),
            ("anchor is a string", Anchor("\"S1\""), false),
            ("anchor is an array", Anchor("[]"), false),
            ("anchor is null", Anchor("null"), false),
            ("type missing", Anchor("{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}"), false),
            ("type is a number", Anchor("{\"type\":1,\"node\":\"N1\"}"), false),
            ("type is blank", Anchor("{\"type\":\" \",\"node\":\"N1\"}"), false),
            ("type is null", Anchor("{\"type\":null,\"node\":\"N1\"}"), false),
            ("track with type alone", Anchor("{\"type\":\"track\"}"), false),
            ("segment blank", Anchor("{\"type\":\"track\",\"segment\":\"\",\"end\":\"a\",\"distance\":10}"), false),
            ("segment is a number", Anchor("{\"type\":\"track\",\"segment\":1,\"end\":\"a\",\"distance\":10}"), false),
            (
                "end outside a and b",
                Anchor("{\"type\":\"track\",\"segment\":\"S1\",\"end\":\"c\",\"distance\":10}"),
                false
            ),
            ("end missing", Anchor("{\"type\":\"track\",\"segment\":\"S1\",\"distance\":10}"), false),
            (
                "distance is a string",
                Anchor("{\"type\":\"track\",\"segment\":\"S1\",\"end\":\"a\",\"distance\":\"10\"}"),
                false
            ),
            (
                "distance negative",
                Anchor("{\"type\":\"track\",\"segment\":\"S1\",\"end\":\"a\",\"distance\":-1}"),
                false
            ),
            ("node blank", Anchor("{\"type\":\"track\",\"node\":\" \"}"), false),
            ("node is a number", Anchor("{\"type\":\"track\",\"node\":7}"), false),
            ("node mixed with segment", Anchor("{\"type\":\"track\",\"node\":\"N1\",\"segment\":\"S1\"}"), false),
            (
                "node mixed with location",
                Anchor("{\"type\":\"track\",\"node\":\"N1\",\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}"),
                false
            ),
            ("node with an extra field", Anchor("{\"type\":\"track\",\"node\":\"N1\",\"note\":\"x\"}"), false),
            (
                "location with an extra field",
                Anchor("{\"type\":\"track\",\"segment\":\"S1\",\"end\":\"a\",\"distance\":10,\"note\":\"x\"}"),
                false
            ),
            ("location with detach", Anchor("{\"type\":\"track\",\"detach\":true}"), false),
            (
                "offset too short",
                "\"placement\":{\"mode\":\"following\",\"anchor\":"
                    + SegmentTrack
                    + ",\"offset\":[1,2],\"rotation\":[0,0,0,1]}",
                false
            ),
            (
                "zero rotation",
                "\"placement\":{\"mode\":\"following\",\"anchor\":"
                    + SegmentTrack
                    + ",\"offset\":[0,0,0],\"rotation\":[0,0,0,0]}",
                false
            ),
            ("unknown anchor type", Anchor("{\"type\":\"prop\",\"id\":\"Station\"}"), true),
            ("anchor type differs in case", Anchor("{\"type\":\"Track\",\"node\":\"N1\"}"), true),
            (
                "unknown anchor type with track fields",
                Anchor("{\"type\":\"road\",\"segment\":\"S1\",\"end\":\"c\"}"),
                true
            ),
            ("unknown placement member", Placement("\"anchor\":" + SegmentTrack + ",\"position\":[0,0,0]"), true),
            ("last place without rotation", Placement(LastPlace("{\"position\":[0,0,0]}")), false),
            ("last place with a zero rotation", Placement(LastPlace(Place("[0,0,0]", "[0,0,0,0]"))), false),
            ("last place isn't an object", Placement(LastPlace("[0,0,0]")), true),
            (
                "last place with an extra field",
                Placement(LastPlace("{\"position\":[0,0,0],\"rotation\":[0,0,0,1],\"mode\":\"fixed\"}")),
                true
            ),
            (
                "other unknown mode",
                "\"placement\":{\"mode\":\"orbit\",\"anchor\":"
                    + SegmentTrack
                    + ",\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}",
                true
            ),
        };
        foreach (var (name, placement, unsupported) in rows)
        {
            var (scene, box) = Setup();
            var other = new Box { Position = new[] { 9.0, 9, 9 }, Rotation = new[] { 0.0, 0, 0, 1 } };
            scene.Objects["q"] = new List<object> { other };
            var result = new PatchEngine(scene).Apply(Doc(Item("bad", placement), Independent));
            var bad = result.Outcomes["bad"];
            Assert(
                !bad.Applied
                    && bad.Failure == FailureKind.Refused
                    && bad.Cause == FailureCause.InvalidDefinition
                    && bad.MapEditorOnly == unsupported,
                name + ": refused as " + (unsupported ? "unsupported" : "invalid")
            );
            Assert(
                Near(box.Position, 5, 6, 7)
                    && scene.PoseQueries == 0
                    && result.Outcomes["independent"].Applied
                    && Near(other.Position, -99, 2, 3)
                    && scene.MutationCalls == 1,
                name + ": refused before any change while the other modification applies"
            );
        }
    }

    static void UnknownAnchorTypeSurvivesSaveAndRefusesEdits()
    {
        const string future =
            "\"future\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"prop\",\"prop\":\"Bryson depot\",\"height\":1.50,\"turn\":[0.0,1e0]},\"offset\":[1.0,2.50,3],\"rotation\":[0,0,0,1.000]},\"dependsOn\":[]}";
        var patch = Doc(future, Independent);
        var (scene, box) = Setup();
        var other = new Box { Position = new[] { 9.0, 9, 9 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        scene.Objects["q"] = new List<object> { other };
        var store = new Store
        {
            Patch = patch,
            Info =
                "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}",
        };
        var mapEditor = new NativeMapEditor();
        var engine = new PatchEngine(scene);
        var applied = engine.Apply(patch, "author/pack");
        Assert(
            !applied.Outcomes["future"].Applied
                && applied.Outcomes["future"].MapEditorOnly
                && applied.Outcomes["independent"].Applied
                && Near(box.Position, 5, 6, 7),
            "unknown anchor type left as map-editor-only while the other modification applies"
        );
        var session = new PatchEditingSession(engine, mapEditor, store);
        mapEditor.Session = session;
        var mutations = scene.MutationCalls;
        Assert(
            session.Blocked == null
                && session.ReconcileFollowingAndPads().Count == 0
                && scene.MutationCalls == mutations
                && scene.PoseQueries == 0
                && Near(box.Position, 5, 6, 7),
            "reconciliation skips the unknown anchor type"
        );
        Assert(session.MinimumPatcherVersion == "0.5.0", "unknown anchor type still needs 0.5.0");
        var q = new TargetIdentity("s", "q", "c");
        Assert(
            session.Edit(q, new Placement(new[] { 4.0, 5, 6 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && mapEditor.Save() == null,
            "the other modification is edited and saved"
        );
        var written = NotNull(store.Patch);
        var saved = NotNull(Newtonsoft.Json.Linq.JObject.Parse(written)["modifications"])["future"];
        var original = NotNull(Newtonsoft.Json.Linq.JObject.Parse(patch)["modifications"])["future"];
        Assert(
            Newtonsoft.Json.Linq.JToken.DeepEquals(saved, original)
                && written.Contains("1.50")
                && written.Contains("2.50")
                && written.Contains("1.000")
                && written.Contains("1e0")
                && written.Contains("0.0,"),
            "unknown anchor type keeps its content and numeric literals across Save"
        );
        Assert(
            String.Join(
                ",",
                NotNull((Newtonsoft.Json.Linq.JObject?)NotNull(NotNull(saved)["placement"])["anchor"])
                    .Properties()
                    .Select(p => p.Name)
            ) == "type,height,prop,turn",
            "unknown anchor members follow type in ordinal order"
        );
        Assert(
            store.Info.Contains("crankyant/scene-patcher >=0.9.0") && !store.Info.Contains(">=0.5.0"),
            "Save keeps a higher patcher minimum"
        );
        var refusals = new (string name, Func<Outcome> edit)[]
        {
            ("activity", () => session.Edit(P, null, false)),
            ("placement", () => session.Edit(P, new Placement(new[] { 1.0, 1, 1 }, new[] { 0.0, 0, 0, 1 }), null)),
            ("follow", () => session.Follow(P, FollowAnchor.Endpoint("N1"))),
            ("stop following", () => session.StopFollowing(P)),
        };
        foreach (var (name, edit) in refusals)
        {
            var outcome = edit();
            Assert(
                !outcome.Applied
                    && Near(box.Position, 5, 6, 7)
                    && Newtonsoft.Json.Linq.JToken.DeepEquals(
                        NotNull(
                            Newtonsoft.Json.Linq.JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]
                        )["future"],
                        original
                    ),
                name + " edit of the unknown anchor type refused without change"
            );
        }
    }
}
