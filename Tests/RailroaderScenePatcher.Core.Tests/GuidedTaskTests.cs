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

static class GuidedTaskTests {
    static SceneObservation Target(string path, object handle = null, string component = "Marker") =>
        new SceneObservation(handle ?? new object(), new TargetIdentity("scene", path, component), "Generic track marker", true,
            new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, Array.Empty<ObservedBinding>(), Array.Empty<string>(), Array.Empty<string>(), "placement");

    internal static void Run() {
        StarterPlacementMarkerOffersTheWreckSetting();
        AppliedStepFollowsNativeHistory();
        CrossingControllerMovesItsSetupAndKeepsItsActivity();
        TaskStateMachineRules();
        FeedbackViewAndRefreshRules();
    }

    static void StarterPlacementMarkerOffersTheWreckSetting() {
        var tasks = GuidedTaskState.Tasks.ToList();
        const string reader = StarterPlacements.ReaderPrefix + "ewh-steam, car placement 3 of 3: cars rr/gb-gondola3; wreck: no";
        Check(tasks.IndexOf(GuidedTaskKind.Wreck) == tasks.IndexOf(GuidedTaskKind.StarterPlacement) + 1
            && StarterPlacements.WreckTaskReason(true, null, new[] { reader }) == null
            && StarterPlacements.WreckTaskReason(true, null, Array.Empty<string>()) == StarterPlacements.WreckReason(null, Array.Empty<string>())
            && StarterPlacements.WreckTaskReason(true, "placements unavailable", new[] { reader }) == StarterPlacements.WreckReason("placements unavailable", new[] { reader })
            && StarterPlacements.WreckTaskReason(false, null, new[] { reader }) != null
            && GuidedTaskState.TargetBlock(GuidedTaskKind.Wreck, new TargetIdentity("scene", "Ela Bridge Scenery", "Game.Mow.TrackConstructionScenery", ConstructionSceneryScene.Structure)) != null,
            "Wreck task gating and ordering");

        var state = new GuidedTaskState();
        state.Start(GuidedTaskKind.Wreck, Target("starter"), new[] { "No" });
        state.SetValues(new[] { "Yes" }); state.Review(); state.Back();
        Check(state.Kind == GuidedTaskKind.Wreck && state.Step == GuidedTaskStep.Values && state.Draft[0] == "Yes"
            && EnteredEditValues.FieldReason(null, new[] { "No" }, new[] { "No" }, StarterPlacements.SameWreck) != null
            && EnteredEditValues.FieldReason(null, new[] { "Yes" }, new[] { "No" }, StarterPlacements.SameWreck) == null, "Wreck draft and unchanged check");
    }

    static void AppliedStepFollowsNativeHistory() {
        var scene = new Scene();
        scene.Objects["p"] = new List<object> { new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), editor, new Store());
        editor.Session = session;
        var p = new TargetIdentity("s", "p", "c"); var x = 150.0;
        GuidedTaskState Applied(bool known = true) {
            var g = new GuidedTaskState();
            g.Start(GuidedTaskKind.Placement, Target("p"), new[] { "1", "2", "3", "0", "0", "0" }); g.Review();
            Check(session.Edit(p, new Placement(new[] { x++, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "Guided edit applied");
            if (known) g.Complete(true, null, null, session.HistoryState); else g.Complete(true, null, null);
            return g;
        }

        var state = Applied();
        var complete = state.AppliedText(session.StepOf);
        Check(!String.IsNullOrEmpty(complete), "Applied status present");
        editor.NativeEdit(5); Check(state.AppliedText(session.StepOf) == complete, "Later edit keeps status");
        editor.Undo(); editor.Undo();
        var undone = state.AppliedText(session.StepOf);
        Check(!String.IsNullOrEmpty(undone) && undone != complete, "Undo status distinct");
        editor.Redo(); Check(state.AppliedText(session.StepOf) == complete, "Redo restores complete status");
        editor.Undo(); editor.NativeEdit(7);
        var discarded = state.AppliedText(session.StepOf);
        Check(!String.IsNullOrEmpty(discarded) && discarded != complete && discarded != undone, "Discarded status distinct");

        editor.MaxLevels = 2;
        var pruned = Applied();
        for (var i = 0; i < 4; i++) editor.NativeEdit(10 + i);
        Check(pruned.AppliedText(session.StepOf) == complete, "Pruned step stays complete");

        editor.MaxLevels = 50;
        var next = Applied();
        next.AnotherTask();
        Check(next.Step == GuidedTaskStep.Target && next.AppliedText(session.StepOf) == null, "AnotherTask leaves Applied");
        next.Start(GuidedTaskKind.Activity, Target("p"), new[] { "Yes" }); next.Review(); next.Complete(true, null, null);
        editor.Undo();
        Check(next.AppliedText(session.StepOf) == complete, "New task forgets earlier step");

        var unknown = Applied(known: false); editor.Undo();
        Check(unknown.AppliedText(session.StepOf) == complete, "Unknown step keeps complete status");
    }

    static void CrossingControllerMovesItsSetupAndKeepsItsActivity() {
        foreach (var crossing in new[] {
            new TargetIdentity("scene", "crossing", "other", CrossingCoverageScene.Structure),
            new TargetIdentity("scene", "crossing", CrossingCoverageScene.ComponentType, null)
        }) {
            Check(GuidedTaskState.TargetBlock(GuidedTaskKind.Activity, crossing) != null, "Crossing blocks Activity");
            foreach (var task in new[] { GuidedTaskKind.Placement, GuidedTaskKind.Snap, GuidedTaskKind.Binding, GuidedTaskKind.DetachBinding, GuidedTaskKind.StarterPlacement })
                Check(GuidedTaskState.TargetBlock(task, crossing) == null, "Crossing allows " + task);
        }
        var marker = new TargetIdentity("scene", "marker", "Track.TrackMarker", TrackMarkerScene.Structure);
        foreach (GuidedTaskKind task in Enum.GetValues(typeof(GuidedTaskKind)))
            Check(GuidedTaskState.TargetBlock(task, marker) == null, "Marker allows " + task);
        Check(GuidedTaskState.TargetBlock(GuidedTaskKind.Placement, new TargetIdentity("scene", "other", CrossingCoverageScene.ComponentType, TrackMarkerScene.Structure)) == null,
            "Explicit structure overrides component fallback");
    }

    static void TaskStateMachineRules() {
        var first = Target("first"); var second = Target("second");
        var sameHandle = Target("first", first.Handle, "Other");
        var values = new[] { "1", "2" };
        var state = new GuidedTaskState();
        state.Start(GuidedTaskKind.Placement, first, values); values[0] = "changed";
        Check(state.Enabled && state.Step == GuidedTaskStep.Values && state.Kind == GuidedTaskKind.Placement
            && ReferenceEquals(state.Target, first) && state.Draft[0] == "1", "Start pins target and copies values");

        var edited = new[] { "draft" }; state.SetValues(edited); edited[0] = "outside"; state.Draft[0] = "outside again";
        Check(state.Draft[0] == "draft", "Draft isolates arrays");

        foreach (var step in new[] { GuidedTaskStep.Values, GuidedTaskStep.Review }) {
            if (step == GuidedTaskStep.Review) state.Review();
            foreach (var candidate in new[] { second, sameHandle, null })
                Check(!state.Select(candidate) && ReferenceEquals(state.Target, first) && state.Draft[0] == "draft" && !String.IsNullOrEmpty(state.Message), "Pinned " + step + " blocks select");
        }
        state.Back(); Check(state.Step == GuidedTaskStep.Values && state.Draft[0] == "draft", "Back from Review keeps draft");
        state.Back(); Check(state.Step == GuidedTaskStep.Target && state.Target == null && state.Draft.Length == 0 && state.Select(second), "Back from Values clears draft");

        state = new GuidedTaskState(); state.Open();
        Check(state.Enabled && state.Step == GuidedTaskStep.Target && state.Select(first) && ReferenceEquals(state.Target, first)
            && state.Select(second) && ReferenceEquals(state.Target, second), "Target permits selection changes");
        state.Review("ignored", "ignored"); state.Complete(true, "ignored", "ignored");
        Check(state.Step == GuidedTaskStep.Target && state.Message == null && state.Recovery == null && !state.Success, "Target ignores Review/Complete");

        state.Start(GuidedTaskKind.Binding, first, new[] { "binding" }); state.Complete(true, "ignored", "ignored");
        Check(state.Step == GuidedTaskStep.Values && state.Message == null && !state.Success && state.Draft[0] == "binding", "Values ignores Complete");
        state.Review(); state.Review("stale", "refresh");
        Check(state.Step == GuidedTaskStep.Review && state.Message == "stale" && state.Recovery == "refresh" && state.Draft[0] == "binding", "Review updates refusal");
        state.Back();
        Check(state.Step == GuidedTaskStep.Values && state.Message == null && state.Recovery == null && !state.Success && state.Draft[0] == "binding", "Back clears Review outcome");

        state.Review("stale", "refresh"); state.Complete(false, "failed", "retry");
        Check(state.Step == GuidedTaskStep.Review && !state.Success && state.Recovery == "retry" && state.Draft[0] == "binding", "Failure stays in Review");
        state.Complete(true, "applied", null); state.Review("ignored", "ignored"); state.Complete(false, "ignored", "ignored");
        Check(state.Step == GuidedTaskStep.Applied && state.Success && state.Message == "applied" && state.Recovery == null && state.Select(second), "Applied guards and select");
        state.Back();
        Check(state.Step == GuidedTaskStep.Applied && ReferenceEquals(state.Target, first) && ReferenceEquals(state.BackToInspector(), first) && !state.Enabled && state.Draft.Length == 0, "BackToInspector resets");

        state.Start(GuidedTaskKind.Activity, first, new[] { "active" }); state.Review(); state.Complete(true, "applied", null); state.AnotherTask();
        Check(state.Enabled && state.Step == GuidedTaskStep.Target && state.Target == null && state.Draft.Length == 0, "AnotherTask returns to Target");
        state.Start(GuidedTaskKind.Snap, first, new[] { "track" }); state.Cancel();
        Check(!state.Enabled && state.Target == null && state.Draft.Length == 0, "Cancel discards task");

        state.Start(GuidedTaskKind.DetachBinding, first, Array.Empty<string>());
        Check(state.Step == GuidedTaskStep.Values && state.Draft.Length == 0, "Empty start");
        state.SetValues(new[] { "draft" }); state.Review("refused", "recover");
        var threw = false;
        try { state.Start(GuidedTaskKind.Placement, second, null); } catch (NullReferenceException) { threw = true; }
        Check(threw && state.Enabled && state.Step == GuidedTaskStep.Review && state.Kind == GuidedTaskKind.DetachBinding
            && ReferenceEquals(state.Target, first) && state.Draft[0] == "draft" && state.Message == "refused" && state.Recovery == "recover" && !state.Success, "Failed Start preserves state");
    }

    static void FeedbackViewAndRefreshRules() {
        var feedback = new EditFeedback(); var first = new object();
        void ReturnPreserved() { feedback.Inspecting(first); feedback.View("guided"); feedback.Report("Placement", "done", StatusTone.Plain); feedback.View("inspector/placement", preserve: true); }
        ReturnPreserved();
        Check(feedback.Result == "done", "Preserved return keeps result");
        feedback.View("inspector/connections"); Check(feedback.Result == "", "Tab change clears result");
        foreach (Action clear in new Action[] { () => feedback.HistoryMoved(), () => feedback.Inspecting(new object()) }) {
            ReturnPreserved(); clear();
            Check(feedback.Result == "", "Event clears preserved result");
        }
        feedback.Inspecting(first); feedback.View("guided"); feedback.Report("Placement", "done", StatusTone.Plain); feedback.View("inspector/placement", preserve: false);
        Check(feedback.Result == "", "Non-preserved view change clears result");

        feedback.Inspecting(first); feedback.View("guided/Values");
        feedback.Refuse("Placement", "Move", "stale"); feedback.Refreshed();
        Check(feedback.Messages.Count == 0, "Refresh clears refusal");
        feedback.Report("Placement", "done", StatusTone.Plain); feedback.Inspecting(first); feedback.View("guided/Values");
        Check(feedback.Result == "done", "Refresh preserves context");
        feedback.View("guided/Review"); Check(feedback.Messages.Count == 0, "View change clears post-refresh result");
        feedback.Report("Placement", "done", StatusTone.Plain); feedback.Inspecting(new object());
        Check(feedback.Messages.Count == 0, "Different object clears result");

        feedback.Inspecting(new object()); feedback.View("guided/Values");
        feedback.Refuse("Placement", "Move", "invalid"); feedback.View("guided/Review");
        Check(feedback.Messages.Count == 0, "Review clears Values refusal");
        feedback.Refuse("Placement", "Move", "stale"); feedback.View("guided/Target");
        Check(feedback.Messages.Count == 0, "Target clears Review refusal");
        feedback.View("guided/Review"); feedback.Report("Placement", "done", StatusTone.Plain); feedback.View("guided/Applied", preserve: true);
        Check(feedback.Result == "done", "Applied keeps result");
        feedback.View("inspector/placement", preserve: true);
        Check(feedback.Result == "done", "Inspector return keeps Apply result");
    }
}
