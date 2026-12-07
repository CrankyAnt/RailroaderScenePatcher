// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class FailureRecoveryTests {
    static string Item(string id, string path, double x = 112, string dependsOn = "[]") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":" + dependsOn + "}";
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"), Q = new TargetIdentity("s", "q", "c");
    static Placement At(double x) => new Placement(new[] { x, 2.0, 3.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });
    static Box NewBox(double x) => new Box { Position = new[] { x, 2.0, 3.0 }, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };

    internal static void Run() {
        WholeScenePatchFileFailuresAreDistinguished(); IncompleteCleanupNamesWhatRemainsAndBlocksRetry();
        ReloadEvaluatesAgainWithoutWithinLoadRetry(); SessionDistinguishesRefusalRestoredAndIncompleteCleanup();
        RecheckRunsFreshChecksAndRefreshDoesNotMutate(); RemainingStateIsHonestWhenItCannotCompare();
        GuidanceNamesCorrectionAndOperationGuide(); PanelResultsDistinguishOutcomesAndKeepTheGuide();
        GameCallFailuresGiveTheGameReason(); PendingRestoredOutputIsNoIncompleteCleanup();
        RetryAfterIncompleteCleanupIsBlockedNotStale(); FailureColourFollowsTheFailureKind();
        PlayerMessagesDoNotSendPlayersToTheJson(); SkippedFailureLeavesTheOutputGuardAlone();
        Console.WriteLine("PASS: failure classification, remaining state, guarded retry, recheck reconciliation and recovery guidance");
    }
    static (Scene scene, Box p, Box q, Box r) World() {
        var scene = new Scene { Origin = 0 };
        var p = NewBox(4); var q = NewBox(5); var r = NewBox(6);
        scene.Objects["p"] = new List<object> { p }; scene.Objects["q"] = new List<object> { q }; scene.Objects["r"] = new List<object> { r };
        return (scene, p, q, r);
    }
    sealed class EditWorld {
        public Scene Scene; public Box P, Q; public Store Store = new Store(); public NativeMapEditor MapEditor = new NativeMapEditor(); public PatchEditingSession Session;
        public SceneInventory Inventory;
        public EditWorld() {
            var w = World(); Scene = w.scene; P = w.p; Q = w.q;
            Scene.Observations = () => new[] { Observation(P, "p"), Observation(Q, "q") };
            Session = new PatchEditingSession(new PatchEngine(Scene), MapEditor, Store); MapEditor.Session = Session;
            Inventory = new SceneInventory(Scene); Inventory.Refresh();
        }
        static SceneObservation Observation(Box box, string path) => new SceneObservation(box, new TargetIdentity("s", path, "c"), "Board", box.Active,
            box.Position.ToArray(), box.Rotation.ToArray(), new string[0], new string[0], new string[0], "Fixed placement");
        public InspectedTarget Pin(TargetIdentity target) { Inventory.Refresh(); return Inventory.Pin(Inventory.Entries.Single(e => e.Identity.Path == target.Path)); }
        public JObject ScenePatchFile => JObject.Parse(Session.ScenePatchFileText);
    }
    sealed class OutputScene : Scene {
        public bool Pending;
        public int OutputCalls;
        public override DependentOutput Output(object target) {
            OutputCalls++;
            return Pending ? new DependentOutput(new string[0], new[] { "terrain tile" }, null) : DependentOutput.None;
        }
        public override void RetryOutput(object target) { }
    }

    static void WholeScenePatchFileFailuresAreDistinguished() {
        var (scene, p, q, r) = World();
        var structural = new PatchEngine(scene).Apply(Doc(Item("keep", "q") + ",\"keep\":{}"));
        Assert(structural.Error != null && structural.Outcomes.Count == 0 && scene.MutationCalls == 0 && q.X == 5, "Structurally invalid file is skipped");
        scene.FailingTarget = p;
        var result = new PatchEngine(scene).Apply(Doc(Item("keep", "q", 50) + "," + Item("missing", "absent") + "," + Item("dependent", "r", 60, "[\"missing\"]") + "," + Item("fail", "p", 70)));
        Assert(result.Error == null && result.Outcomes["keep"].Applied && result.Outcomes["keep"].Failure == FailureKind.None && q.X == 50
            && result.Outcomes["missing"].Failure == FailureKind.Refused && result.Outcomes["dependent"].Failure == FailureKind.DependencyFailed && r.X == 6
            && result.Outcomes["fail"].Failure == FailureKind.Restored && result.Outcomes["fail"].Remaining.Count == 0 && p.X == 4, "Each failure mode classified and isolated");
    }
    static void IncompleteCleanupNamesWhatRemainsAndBlocksRetry() {
        var (scene, p, q, r) = World(); var engine = new PatchEngine(scene);
        Assert(engine.Apply(Doc(Item("first", "q", 40)), "pack").Outcomes["first"].Applied && q.X == 40, "Earlier work applies");
        scene.FailingTarget = p; scene.FailRestore = true;
        var failed = engine.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"];
        Assert(failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count == 1, "Unverified restoration has remaining state");
        scene.FailingTarget = null; scene.FailRestore = false; var calls = scene.MutationCalls;
        var other = engine.Apply(Doc(Item("other", "p", 20) + "," + Item("unrelated", "r", 30)), "other").Outcomes;
        Assert(other["other"].Failure == FailureKind.Blocked && other["other"].Remaining.SequenceEqual(failed.Remaining) && p.X == 90
            && other["unrelated"].Applied && r.X == 30 && scene.MutationCalls == calls + 1 && q.X == 40, "Blocked target leaves unrelated and prior work intact");
    }
    static void ReloadEvaluatesAgainWithoutWithinLoadRetry() {
        var (scene, p, _, _) = World(); var engine = new PatchEngine(scene);
        var json = Doc(Item("move", "p", 90) + "," + Item("keep", "q", 50));
        scene.FailingTarget = p; var first = engine.Apply(json, "pack"); scene.FailingTarget = null;
        var calls = scene.MutationCalls; var again = engine.Apply(json, "pack");
        Assert(first.Outcomes["move"].Failure == FailureKind.Restored && first.Outcomes["keep"].Applied
            && again.Outcomes["move"].Failure == FailureKind.AlreadyFailed && p.X == 4 && again.Outcomes["keep"].Applied && scene.MutationCalls == calls + 1, "Same load skips failed entry");
        engine.Reenter(); Assert(engine.Apply(json, "pack").Outcomes["move"].Applied && p.X == 90, "Next load evaluates again");

        var g = World(); var guarded = new PatchEngine(g.scene);
        g.scene.FailingTarget = g.p; g.scene.FailRestore = true; guarded.Apply(Doc(Item("move", "p", 90)), "pack");
        g.scene.FailingTarget = null; g.scene.FailRestore = false; guarded.Reenter();
        Assert(guarded.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Failure == FailureKind.Blocked, "Retained object stays blocked across reload");
        g.scene.Objects["p"] = new List<object> { NewBox(4) };
        Assert(guarded.Reenter().Released == 1 && guarded.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Applied, "Reloaded object evaluates afresh");
    }
    static void SessionDistinguishesRefusalRestoredAndIncompleteCleanup() {
        var w = new EditWorld();
        Assert(w.Session.Placements.Edit(Q, At(40), null).Applied && w.Q.X == 40, "Independent edit applies");
        var calls = w.Scene.MutationCalls; var groups = w.MapEditor.UndoGroups.Count;
        Assert(w.Session.Placements.Edit(P, null, null).Failure == FailureKind.Refused && w.Scene.MutationCalls == calls, "Empty edit refused without mutation");
        w.Scene.FailNextApplies = 1;
        Assert(w.Session.Placements.Edit(P, At(70), null).Failure == FailureKind.Restored && w.P.X == 4 && w.MapEditor.UndoGroups.Count == groups && w.ScenePatchFile["modifications"].Count() == 1, "Failed edit restores");
        Assert(w.Session.Placements.Edit(P, At(71), null).Applied && w.P.X == 71, "Restored failure accepts immediate retry");
        w.Scene.FailNextApplies = 1; w.Scene.RefuseState = s => s.Placement?.Position[0] != 80; w.Scene.FailRestore = true;
        var incomplete = w.Session.Placements.Edit(P, At(80), null); w.Scene.RefuseState = null; w.Scene.FailRestore = false;
        Assert(incomplete.Failure == FailureKind.IncompleteCleanup && incomplete.Remaining.Count > 0 && w.Session.CleanupUnverified(P)
            && w.Session.RemainingState(P).SequenceEqual(incomplete.Remaining) && (double)w.ScenePatchFile["modifications"]["place-p"]["placement"]["position"][0] == 71, "Incomplete cleanup preserves file");
        calls = w.Scene.MutationCalls;
        var blocked = w.Session.Placements.Edit(P, At(72), null);
        Assert(blocked.Failure == FailureKind.Blocked && blocked.Remaining.SequenceEqual(incomplete.Remaining) && w.Scene.MutationCalls == calls
            && w.Session.Placements.Edit(Q, At(41), null).Applied && w.Q.X == 41, "Further edit blocked while unrelated edit stays open");
    }
    static void RecheckRunsFreshChecksAndRefreshDoesNotMutate() {
        var w = new EditWorld();
        Assert(w.Session.Placements.Edit(P, At(30), null, w.Pin(P)).Applied, "Edit applies"); w.Inventory.Refresh();
        w.Scene.FailNextApplies = 1; w.Scene.RefuseState = s => s.Placement?.Position[0] != 80; w.Scene.FailRestore = true;
        Assert(w.Session.Placements.Edit(P, At(80), null, w.Pin(P)).Failure == FailureKind.IncompleteCleanup, "Cleanup is incomplete");
        w.Scene.RefuseState = null; w.Scene.FailRestore = false; var calls = w.Scene.MutationCalls; w.Inventory.Refresh();
        Assert(w.Scene.MutationCalls == calls && w.P.X == 80 && w.Session.CleanupUnverified(P), "Refresh mutates nothing and keeps guard");
        w.Scene.FailApply = true; var stuck = w.Session.Commits.Recheck(P, w.Pin(P)); w.Scene.FailApply = false;
        Assert(stuck.Failure == FailureKind.IncompleteCleanup && w.Session.CleanupUnverified(P), "Failing recheck keeps guard");
        w.Inventory.Refresh(); var resolves = w.Scene.ResolveCalls;
        Assert(w.Session.Commits.Recheck(P, w.Pin(P)).Applied && w.P.X == 30 && !w.Session.CleanupUnverified(P) && w.Session.RemainingState(P).Count == 0 && w.Scene.ResolveCalls > resolves, "Recheck resolves afresh and lifts guard");
        var stale = w.Pin(P); w.P.X = 31; calls = w.Scene.MutationCalls;
        Assert(w.Session.Commits.Recheck(P, stale).Failure == FailureKind.Refused && w.Scene.MutationCalls == calls, "Stale recheck refused");
        w.P.X = 30; w.Inventory.Refresh(); calls = w.Scene.MutationCalls;
        Assert(w.Session.Commits.Recheck(P, w.Pin(P)).Applied && w.Scene.MutationCalls == calls && w.Session.Placements.Edit(P, At(33), null, w.Pin(P)).Applied && w.P.X == 33, "Agreeing recheck mutates nothing and unblocks");
    }
    static void RemainingStateIsHonestWhenItCannotCompare() {
        var before = new ObjectState(At(4), true);
        foreach (var (name, prior, read, cap) in new (string, ObjectState, Func<ObjectState>, string)[] {
            ("unreadable", before, () => throw new InvalidOperationException("injected read"), null),
            ("unverified capability", before, () => new ObjectState(At(4), true), "mask registration"),
            ("missing prior", null, () => before, null),
            ("changed activity", before, () => new ObjectState(At(4), false), null),
        }) {
            var lines = RemainingState.Describe(prior, read, cap);
            Assert(lines.Count == 1 && (cap == null || lines[0].Contains(cap)), name + ": remaining state count is 1");
        }
    }
    static void GuidanceNamesCorrectionAndOperationGuide() {
        var w = new EditWorld();
        Assert(RecoveryGuidance.For(w.Session.Placements.Edit(Q, At(40), null)) == null, "Applied outcome needs no guidance");
        w.Scene.FailNextApplies = 1; var restored = RecoveryGuidance.For(w.Session.Placements.Edit(P, At(70), null));
        var pin = w.Pin(P); w.P.X = 5; var stale = RecoveryGuidance.For(w.Session.Placements.Edit(P, At(71), null, pin));
        w.Scene.FailNextApplies = 1; w.Scene.RefuseState = s => s.Placement?.Position[0] != 80; w.Scene.FailRestore = true;
        var incomplete = RecoveryGuidance.For(w.Session.Placements.Edit(P, At(80), null)); w.Scene.RefuseState = null; w.Scene.FailRestore = false;
        Assert(restored.Kind == FailureKind.Restored && incomplete.Kind == FailureKind.IncompleteCleanup && stale.Kind == FailureKind.Refused, "Guidance preserves FailureKind");
        foreach (var g in new[] { restored, incomplete, stale })
            Assert(!g.Correction.Contains("JSON") && !g.Correction.Contains("scene-patches.json"), "Guidance corrects in editor, not JSON");
    }
    static void PanelResultsDistinguishOutcomesAndKeepTheGuide() {
        var w = new EditWorld(); var feedback = new EditFeedback();
        bool Run(Func<InspectedTarget, Outcome> change) { w.Inventory.Refresh(); return feedback.Run("Placement", "Placement", null, w.Inventory, w.Inventory.Entries.Single(e => e.Identity.Path == "p"), change); }
        foreach (var (setup, op, kind) in new (Action, Func<InspectedTarget, Outcome>, FailureKind)[] {
            (null, i => w.Session.Placements.Edit(P, null, null, i), FailureKind.Refused),
            (() => w.Scene.FailNextApplies = 1, i => w.Session.Placements.Edit(P, At(70), null, i), FailureKind.Restored),
            (() => { w.Scene.FailNextApplies = 1; w.Scene.RefuseState = s => s.Placement?.Position[0] != 80; w.Scene.FailRestore = true; }, i => w.Session.Placements.Edit(P, At(80), null, i), FailureKind.IncompleteCleanup),
            (() => { w.Scene.RefuseState = null; w.Scene.FailRestore = false; }, i => w.Session.Placements.Edit(P, At(81), null, i), FailureKind.Blocked),
        }) {
            setup?.Invoke();
            Assert(!Run(op) && feedback.Recovery?.Kind == kind, "Panel classifies " + kind);
        }
        Assert(Run(i => w.Session.Commits.Recheck(P, i)) && feedback.Recovery == null, "Recheck clears recovery");
    }
    static void GameCallFailuresGiveTheGameReason() {
        var w = new EditWorld(); var feedback = new EditFeedback();
        Exception game;
        try { throw new ArgumentOutOfRangeException("distance", "Location is past the end of the track"); } catch (Exception e) { game = e; }
        w.Scene.NextApplyFailure = new System.Reflection.TargetInvocationException(game);
        var log = RecordingLog.Capture(true, () => { w.Inventory.Refresh(); feedback.Run("Placement", "Placement", null, w.Inventory, w.Inventory.Entries.Single(e => e.Identity.Path == "p"), i => w.Session.Placements.Edit(P, At(70), null, i)); });
        var detail = log.At(LogLevel.Debug).SingleOrDefault(l => l.Contains("ArgumentOutOfRangeException"));
        Assert(feedback.Result.Contains("Location is past the end of the track") && !feedback.Result.Contains("target of an invocation")
            && detail != null && detail.Contains("Location is past the end of the track") && detail.Contains(nameof(GameCallFailuresGiveTheGameReason)) && !detail.Contains("TargetInvocationException"), "Unwraps reflection exception and logs stack");
        w.Scene.NextApplyFailure = new System.Reflection.TargetInvocationException(game);
        var player = RecordingLog.Capture(false, () => w.Session.Placements.Edit(P, At(71), null));
        Assert(!player.Lines.Any(l => l.Value.Contains("ArgumentOutOfRangeException")), "Player mode omits exception detail");
    }
    static void PendingRestoredOutputIsNoIncompleteCleanup() {
        var scene = new OutputScene { Origin = 0 }; var p = NewBox(4); scene.Objects["p"] = new List<object> { p };
        var session = new PatchEditingSession(new PatchEngine(scene), new NativeMapEditor(), new Store());
        scene.FailNextApplies = 1; scene.Pending = true;
        Assert(session.Placements.Edit(P, At(70), null).Failure == FailureKind.AwaitingOutput && p.X == 4, "Restored edit with pending output waits");
        var waiting = session.Placements.Edit(P, At(71), null);
        Assert(waiting.Failure == FailureKind.AwaitingOutput && waiting.Remaining.Count == 0 && p.X == 4 && !session.CleanupUnverified(P)
            && RecoveryGuidance.For(session.GuardOutcome(P))?.Kind == FailureKind.AwaitingOutput, "Waiting edit is not incomplete cleanup");
        scene.Pending = false; Assert(session.Placements.Edit(P, At(72), null).Applied && p.X == 72, "Edits resume once output completes");

        var engineScene = new OutputScene { Origin = 0 }; engineScene.Objects["p"] = new List<object> { NewBox(4) };
        var engine = new PatchEngine(engineScene); engineScene.FailNextApplies = 1; engineScene.Pending = true;
        Assert(engine.Apply(Doc(Item("move", "p", 90)), "pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput
            && engine.Apply(Doc(Item("other", "p", 91)), "other").Outcomes["other"].Failure == FailureKind.AwaitingOutput, "World-load failure with pending output waits");
    }
    // A pass that doesn't retry failures skips a failed modification without asking whether its object's output settled.
    static void SkippedFailureLeavesTheOutputGuardAlone() {
        var scene = new OutputScene { Origin = 0, FailNextApplies = 1, Pending = true };
        scene.Objects["p"] = new List<object> { NewBox(4) };
        var engine = new PatchEngine(scene);
        var file = Doc(Item("move", "p", 90));
        Assert(engine.Apply(file, "pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput, "Restored change waits for output");
        var asked = scene.OutputCalls;
        var skipped = engine.Apply(file, "pack").Outcomes["move"];
        Assert(skipped.Failure == FailureKind.AlreadyFailed && scene.OutputCalls == asked, "Skipped failure leaves the output guard alone");
    }
    static void RetryAfterIncompleteCleanupIsBlockedNotStale() {
        var w = new EditWorld(); var entry = w.Inventory.Entries.Single(e => e.Identity.Path == "p"); var feedback = new EditFeedback();
        w.Scene.FailNextApplies = 1; w.Scene.RefuseState = s => s.Placement?.Position[0] != 80; w.Scene.FailRestore = true;
        Assert(!feedback.Run("Placement", "Placement", null, w.Inventory, entry, i => w.Session.Placements.Edit(P, At(80), null, i)) && feedback.Recovery?.Kind == FailureKind.IncompleteCleanup && w.P.X == 80, "Cleanup is incomplete");
        w.Scene.RefuseState = null; w.Scene.FailRestore = false; w.Inventory.CheckFreshness(); Assert(w.Inventory.IsStale, "Moved object makes inspection stale");
        var calls = w.Scene.MutationCalls;
        Assert(!feedback.Run("Placement", "Placement", null, w.Inventory, entry, i => w.Session.Placements.Edit(P, At(81), null, i), guard: () => w.Session.GuardOutcome(P))
            && feedback.Recovery?.Kind == FailureKind.Blocked && w.Scene.MutationCalls == calls && w.P.X == 80 && w.Session.GuardOutcome(Q) == null, "Blocked guard runs before stale check");
    }
    static void FailureColourFollowsTheFailureKind() {
        Assert(CommandBand.RecoveryWarning(FailureKind.AwaitingOutput), "AwaitingOutput uses warning colour");
        foreach (var kind in new[] { FailureKind.Refused, FailureKind.DependencyFailed, FailureKind.Restored, FailureKind.IncompleteCleanup, FailureKind.Blocked, FailureKind.AlreadyFailed })
            Assert(!CommandBand.RecoveryWarning(kind), kind + " uses failure colour");
        var scene = new OutputScene { Origin = 0 }; var p = NewBox(4); scene.Objects["p"] = new List<object> { p };
        scene.Observations = () => new[] { new SceneObservation(p, P, "Board", p.Active, p.Position.ToArray(), p.Rotation.ToArray(), new string[0], new string[0], new string[0], "Fixed placement") };
        var session = new PatchEditingSession(new PatchEngine(scene), new NativeMapEditor(), new Store());
        var inventory = new SceneInventory(scene); inventory.Refresh(); var feedback = new EditFeedback();
        scene.FailNextApplies = 1; scene.Pending = true;
        feedback.Run("Placement", "Placement", null, inventory, inventory.Entries.Single(), i => session.Placements.Edit(P, At(70), null, i));
        Assert(feedback.Messages[0].Recovery?.Kind == FailureKind.AwaitingOutput && CommandBand.RecoveryWarning(feedback.Messages[0].Recovery.Kind), "Message carries AwaitingOutput warning kind");
    }
    static void PlayerMessagesDoNotSendPlayersToTheJson() {
        var (scene, p, _, _) = World(); scene.FailingTarget = p; scene.FailRestore = true;
        var rows = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), rows, "0.5.0", "0.6.2");
        var info = "{\"id\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.5.0\"]}}";
        runtime.ApplyLoaded(new[] { LoadedMod.Read("author/pack", info, Doc(Item("move", "p", 90) + "," + Item("missing", "absent"))) }, null);
        Assert(rows.Failures.Count == 2 && rows.Failures.All(r => !r.Message.Contains("Recheck"))
            && rows.Failures.Single(f => f.Operation == "missing").Message.Contains(TargetResolution.TargetMissingAction), "Player rows omit Recheck and include TargetMissingAction");
    }
}
