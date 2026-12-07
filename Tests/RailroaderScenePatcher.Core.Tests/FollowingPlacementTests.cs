// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

// A controlled scene whose track segment locations and endpoints have native poses in map coordinates.
class TrackScene : Scene, ITrackPoseScene {
    // Whether a target resolved earlier is still the object of its identity, answered without searching the scene.
    public Func<object, TargetIdentity, bool> Live;
    public override bool HasLiveness => true;
    public override bool IsLive(object target, TargetIdentity identity) => Live != null && Live(target, identity);
    public Dictionary<string, TrackPose> Poses = new Dictionary<string, TrackPose>();
    public int PoseQueries;
    public TrackPose TrackPose(FollowAnchor anchor) {
        PoseQueries++;
        if (!Poses.TryGetValue(anchor.ToString(), out var pose)) throw new InvalidOperationException("Track anchor " + anchor + " does not resolve");
        return pose;
    }
    public TrackLocation TrackAt(double[] position) => null;
}
static class FollowingPlacementTests {
    static readonly double S = Math.Sqrt(0.5);
    // Rotation of 90 degrees about the vertical axis: the track's forward axis turns from +z to +x and its +x offset to -z.
    static readonly double[] Quarter = { 0, S, 0, S };
    static bool Near(double[] a, params double[] b) => a.Length == b.Length && a.Select((v, i) => Math.Abs(v - b[i]) < 1e-6).All(x => x);
    static string Follow(string id, string track, string offset = "[2,0,0]", string rotation = "[0,0,0,1]", string path = "p", string extra = "") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"trackFollowing\",\"track\":" + track +
        ",\"offset\":" + offset + ",\"rotation\":" + rotation + "}" + extra + ",\"dependsOn\":[]}";
    const string SegmentTrack = "{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10}", NodeTrack = "{\"node\":\"N1\"}";
    static (TrackScene scene, Box box) Setup() {
        var scene = new TrackScene(); var box = new Box { Position = new[] { 5.0, 6, 7 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        scene.Objects["p"] = new List<object> { box };
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 200.0, 1, 0 }, Quarter);
        scene.Poses["node:N1"] = new TrackPose(new[] { 300.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        return (scene, box);
    }
    public static void Run() {
        ReconciliationDoesNotSearchTheSceneEachTime();
        SegmentLocationPlacesRelativeToTrackFrame();
        EndpointAnchorAndRepeatDoNotAccumulate();
        UnresolvedAnchorChangesNothing();
        CapabilitiesReportTrackPoses();
        EditingFollowKeepsPlacementAndFollowsTrackMoves();
        SmallTrackTurnsAreFollowed();
        PlacementEditsKeepFollowingUntilStopped();
        ReconciliationFailureRestoresAndGuards();
        SaveAndReloadReproduceFollowingOnce();
        Console.WriteLine("PASS: track-following placement");
    }
    static void SegmentLocationPlacesRelativeToTrackFrame() {
        var (scene, box) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Follow("follow", SegmentTrack)));
        Assert(result.Error == null && result.Outcomes["follow"].Applied
            && Near(box.Position, 100, 1, -2) && Near(box.Rotation, Quarter), "track-following placement applies and turns with track");
    }
    static void EndpointAnchorAndRepeatDoNotAccumulate() {
        var (scene, box) = Setup();
        var engine = new PatchEngine(scene);
        var doc = Doc(Follow("follow", NodeTrack, "[1,0,4]", "[0," + S.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",0," + S.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]"));
        for (var i = 0; i < 4; i++) Assert(engine.Apply(doc).Outcomes["follow"].Applied, "endpoint application " + i);
        Assert(Near(box.Position, 201, 2, 54) && Near(box.Rotation, Quarter), "endpoint anchor converges without accumulating");
        scene.Poses["node:N1"] = new TrackPose(new[] { 400.0, 3, 0 }, Quarter);
        Assert(new PatchEngine(scene).Apply(doc).Outcomes["follow"].Applied && Near(box.Position, 304, 3, -1) && Near(box.Rotation, 0, 1, 0, 0), "next load follows moved endpoint");
    }
    static void UnresolvedAnchorChangesNothing() {
        foreach (var track in new[] { "{\"segment\":\"Smissing\",\"end\":\"a\",\"distance\":1}", "{\"node\":\"Nmissing\"}" }) {
            var (scene, box) = Setup();
            var other = new Box { Position = new[] { 1.0, 1, 1 }, Rotation = new[] { 0.0, 0, 0, 1 } }; scene.Objects["q"] = new List<object> { other };
            var result = new PatchEngine(scene).Apply(Doc(Follow("follow", track) + "," + Follow("independent", SegmentTrack, path: "q")));
            Assert(!result.Outcomes["follow"].Applied && result.Outcomes["follow"].Failure == FailureKind.Refused
                && Near(box.Position, 5, 6, 7) && result.Outcomes["independent"].Applied && Near(other.Position, 100, 1, -2) && scene.MutationCalls == 1,
                "unresolved anchor refused without mutating and isolates independent work");
        }
        foreach (var bad in new[] {
            Follow("bad", "{\"segment\":\"S1\",\"end\":\"c\",\"distance\":1}"), Follow("bad", "{\"node\":\"N1\",\"segment\":\"S1\"}"), Follow("bad", "{}"),
            Follow("bad", SegmentTrack, "[1,2]"), Follow("bad", SegmentTrack, rotation: "[0,0,0,0]"), Follow("bad", SegmentTrack, extra: "").Replace("\"offset\"", "\"position\"")
        }) {
            var (scene, _) = Setup();
            var result = new PatchEngine(scene).Apply(Doc(bad));
            Assert(!result.Outcomes["bad"].Applied && result.Outcomes["bad"].Failure == FailureKind.Refused && scene.MutationCalls == 0 && scene.PoseQueries == 0, "malformed track-following refused before query or mutation");
        }
        var plain = new Scene(); plain.Objects["p"] = new List<object> { new Box { Position = new[] { 5.0, 6, 7 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        var refused = new PatchEngine(plain).Apply(Doc(Follow("follow", SegmentTrack)));
        Assert(!refused.Outcomes["follow"].Applied && refused.Outcomes["follow"].Failure == FailureKind.Refused && plain.MutationCalls == 0, "scene without track poses refuses track-following");
    }
    static void CapabilitiesReportTrackPoses() {
        var (tracks, box) = Setup();
        var capabilities = new SceneCapabilities(() => new[] { "map" }) { Tracks = tracks };
        capabilities.Add(tracks);
        Assert(new PatchEngine(capabilities).Apply(Doc(Follow("follow", SegmentTrack))).Outcomes["follow"].Applied && Near(box.Position, 100, 1, -2), "composed scene evaluates track-following");
        var without = new SceneCapabilities(() => new[] { "map" }); without.Add(tracks);
        Assert(!new PatchEngine(without).Apply(Doc(Follow("follow", SegmentTrack))).Outcomes["follow"].Applied, "composed scene without track source refuses");
    }
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static void ReconciliationDoesNotSearchTheSceneEachTime() {
        var (scene, box, session, _, _) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        var searches = scene.ResolveCalls;
        for (var i = 0; i < 10; i++) session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls - searches >= 10, "without liveness check searches every reconciliation");
        scene.Live = (target, identity) => ReferenceEquals(target, box) && identity.Path == "p";
        session.ReconcileFollowingAndPads();
        searches = scene.ResolveCalls;
        for (var i = 0; i < 10; i++) session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls == searches, "live target not searched each time");
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 1, 0 }, Quarter);
        Assert(session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 15, 6, 7) && scene.ResolveCalls > searches, "moved track moves object and resolves target");
        searches = scene.ResolveCalls;
        for (var i = 0; i < 25; i++) session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls == searches, "within 40 reconciliations does not search again");
        for (var i = 0; i < 15; i++) session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls > searches && scene.ResolveCalls - searches <= 3, "re-searches on 40th reconciliation");
        scene.Live = (_, _) => false;
        searches = scene.ResolveCalls;
        session.ReconcileFollowingAndPads();
        Assert(scene.ResolveCalls > searches, "non-live target re-searched immediately");
    }
    static (TrackScene scene, Box box, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(string patch = null) {
        var (scene, box) = Setup();
        var store = new Store { Patch = patch }; var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        return (scene, box, session, mapEditor, store);
    }
    static Newtonsoft.Json.Linq.JObject Only(PatchEditingSession session) => (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(session.ScenePatchFileText)["modifications"].Single().First;
    static double[] Numbers(Newtonsoft.Json.Linq.JToken token) => token.Select(v => (double)v).ToArray();
    static void EditingFollowKeepsPlacementAndFollowsTrackMoves() {
        var (scene, box, session, mapEditor, _) = Session();
        Assert(session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10))).Applied && Near(box.Position, 5, 6, 7) && Near(box.Rotation, 0, 0, 0, 1), "Follow keeps current placement");
        var placement = Only(session)["placement"];
        Assert((string)placement["mode"] == "trackFollowing" && (string)placement["track"]["segment"] == "S1" && (string)placement["track"]["end"] == "a" && (double)placement["track"]["distance"] == 10
            && Near(Numbers(placement["offset"]), -7, 5, -95), "file records track and track-frame offset");
        Assert(mapEditor.UndoGroups.Count == 1 && session.MinimumPatcherVersion == "0.5.0" && session.HasFollowingPlacement && session.FollowingOf(P)?.Anchor.ToString() == "S1|a|10", "Follow records 1 group and version 0.5.0");
        var text = session.ScenePatchFileText; var mutations = scene.MutationCalls;
        Assert(session.ReconcileFollowingAndPads().Count == 0 && scene.MutationCalls == mutations, "unchanged track mutates nothing");
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 2, 0 }, Quarter);
        Assert(session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 15, 7, 7) && Near(box.Rotation, 0, 0, 0, 1), "moved track carries object");
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 2, 0 }, new[] { 0.0, 0, 0, 1 });
        Assert(session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 103, 7, -95) && Near(box.Rotation, 0, -S, 0, S), "turned track turns object");
        Assert(session.ScenePatchFileText == text && mapEditor.UndoGroups.Count == 1, "reconcile writes neither file nor history");
        mapEditor.Undo();
        Assert(Near(box.Position, 5, 6, 7) && session.ScenePatchFileText.Contains("\"modifications\": {}") && session.ReconcileFollowingAndPads().Count == 0 && !session.HasFollowingPlacement && session.FollowingOf(P) == null, "Undo removes following");
        mapEditor.Redo();
        Assert(Near(box.Position, 103, 7, -95), "Redo follows current track pose");
        Assert(!session.Follow(P, FollowAnchor.Endpoint("Nmissing")).Applied && mapEditor.UndoGroups.Count == 1, "unresolved track refused without history");
    }
    static void SmallTrackTurnsAreFollowed() {
        var (scene, box, session, _, _) = Session();
        scene.Poses["node:N1"] = new TrackPose(new[] { 105.0, 6, 7 }, new[] { 0.0, 0, 0, 1 });
        Assert(session.Follow(P, FollowAnchor.Endpoint("N1")).Applied && session.ReconcileFollowingAndPads().Count == 0, "follows endpoint");
        foreach (var degrees in new[] { 0.3, 0.35, 0.05 }) {
            var half = degrees * Math.PI / 360;
            scene.Poses["node:N1"] = new TrackPose(new[] { 105.0, 6, 7 }, new[] { 0.0, Math.Sin(half), 0, Math.Cos(half) });
            var turned = session.ReconcileFollowingAndPads();
            Assert(turned.Count == 1 && turned[0].Value.Applied && Near(box.Rotation, 0, Math.Sin(half), 0, Math.Cos(half)) && Near(box.Position, 5, 6, 7)
                && session.ReconcileFollowingAndPads().Count == 0, "small turn " + degrees + " deg followed");
        }
    }
    static void PlacementEditsKeepFollowingUntilStopped() {
        var (scene, box, session, mapEditor, _) = Session();
        session.Follow(P, FollowAnchor.Endpoint("N1"));
        Assert(session.Edit(P, new Placement(new[] { 310.0, 2, 60 }, new[] { 0.0, 0, 0, 1 }), null).Applied && Near(box.Position, 210, 2, 60), "placement edit moves following object");
        var placement = Only(session)["placement"];
        Assert((string)placement["mode"] == "trackFollowing" && (string)placement["track"]["node"] == "N1" && Near(Numbers(placement["offset"]), 10, 0, 10), "placement edit keeps following with updated offset");
        scene.Poses["node:N1"] = new TrackPose(new[] { 320.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        session.ReconcileFollowingAndPads();
        Assert(Near(box.Position, 230, 2, 60), "edited offset follows endpoint");
        Assert(session.Edit(P, null, false).Applied && (string)Only(session)["placement"]["mode"] == "trackFollowing" && !box.Active, "activity edit keeps following");
        Assert(session.StopFollowing(P).Applied && Near(box.Position, 230, 2, 60) && (string)Only(session)["placement"]["mode"] == "fixed" && Only(session)["active"] != null, "StopFollowing converts to fixed keeping activity");
        scene.Poses["node:N1"] = new TrackPose(new[] { 400.0, 2, 50 }, new[] { 0.0, 0, 0, 1 });
        Assert(session.ReconcileFollowingAndPads().Count == 0 && Near(box.Position, 230, 2, 60) && !session.StopFollowing(P).Applied, "fixed placement no longer follows or stops again");
        mapEditor.Undo();
        Assert(Near(box.Position, 310, 2, 60) && (string)Only(session)["placement"]["mode"] == "trackFollowing", "Undo of Stop resumes following at current pose");
    }
    static void ReconciliationFailureRestoresAndGuards() {
        var (scene, box, session, _, _) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 210.0, 1, 0 }, Quarter);
        scene.FailNextApplies = 1;
        var failed = session.ReconcileFollowingAndPads().Single().Value;
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && Near(box.Position, 5, 6, 7), "failed reconciliation restores captured placement");
        Assert(session.ReconcileFollowingAndPads().Single().Value.Applied && Near(box.Position, 15, 6, 7), "restored object follows on next reconciliation");
        scene.Poses["S1|a|10"] = new TrackPose(new[] { 220.0, 1, 0 }, Quarter);
        scene.FailApply = true;
        var unverified = session.ReconcileFollowingAndPads().Single().Value;
        scene.FailApply = false;
        Assert(!unverified.Applied && unverified.Failure == FailureKind.IncompleteCleanup, "unverified restoration reported");
        var blocked = session.ReconcileFollowingAndPads().Single().Value;
        var blockedEdit = session.Edit(P, null, false);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked && !blockedEdit.Applied && blockedEdit.Failure == FailureKind.Blocked, "guarded object blocks reconciliation and edits");
        Assert(session.Recheck(P).Applied && Near(box.Position, 25, 6, 7), "Recheck reconciles and unblocks");
        scene.Poses.Remove("S1|a|10");
        var lost = session.ReconcileFollowingAndPads().Single().Value;
        Assert(!lost.Applied && lost.Failure == FailureKind.Refused && Near(box.Position, 25, 6, 7), "unresolved track leaves object untouched");
    }
    static void SaveAndReloadReproduceFollowingOnce() {
        var (_, _, session, mapEditor, store) = Session();
        session.Follow(P, FollowAnchor.At(new TrackLocation("S1", "a", 10)));
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0") && store.Patch.Contains("trackFollowing"), "Save writes following and 0.5.0 dependency");
        var (fresh, freshBox) = Setup();
        fresh.Poses["S1|a|10"] = new TrackPose(new[] { 250.0, 1, 0 }, Quarter);
        var engine = new PatchEngine(fresh);
        Assert(engine.Apply(store.Patch).Outcomes.Values.Single().Applied && Near(freshBox.Position, 55, 6, 7), "reload places relative to track pose");
        engine.Apply(store.Patch);
        Assert(Near(freshBox.Position, 55, 6, 7) && fresh.Objects["p"].Count == 1, "repeated load converges");
        var reopened = Session(store.Patch);
        Assert(reopened.session.Blocked == null && reopened.session.StopFollowing(P).Applied, "saved file reopens for editing");
        var unloaded = Session(store.Patch.Replace("\"path\": \"p\"", "\"path\": \"absent\""));
        Assert(unloaded.session.MinimumPatcherVersion == "0.5.0", "unloaded target still needs 0.5.0");
    }
}
