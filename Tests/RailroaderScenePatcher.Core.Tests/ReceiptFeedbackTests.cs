// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class ReceiptFeedbackTests {
    internal static void Run() {
        var feedback = new EditFeedback();
        feedback.GeneralPlaces.Add("Copy ID");
        feedback.Inspecting(new object());
        feedback.View("placement/Follow"); feedback.Report("Copy ID", "copied", StatusTone.Plain, FeedbackKind.CopyId); feedback.View("placement/Gizmo");
        Check(feedback.Result == "copied", "Opening Gizmo keeps general Copy ID");
        feedback.Report(EditFeedback.GizmoPlace, "placed", StatusTone.Plain, FeedbackKind.Gizmo);
        Check(feedback.Messages.Count == 2 && feedback.Messages[0].Text == "placed" && feedback.Messages[1].Text == "copied", "Gizmo result stands above Copy ID");
        feedback.Report(EditFeedback.GizmoPlace, "cancelled", StatusTone.Plain, FeedbackKind.Gizmo);
        Check(feedback.Messages.Count == 2 && feedback.Messages[0].Text == "cancelled" && feedback.Messages[1].Text == "copied", "Cancelled drag replaces gizmo result and keeps Copy ID");
        var queue = new RequestQueue(feedback);
        queue.Enqueue(EditFeedback.GizmoPlace, "Gizmo", () => { }, RequestKind.Gizmo);
        Check(queue.Cancel("cancelled before running") && feedback.Messages.Count == 2 && feedback.Messages[1].Text == "copied", "Cancelled queued Gizmo keeps Copy ID");
        feedback.Refuse(EditFeedback.GizmoPlace, "Gizmo", "preflight blocked", RequestQueue.FeedbackKindFor(RequestKind.Gizmo));
        Check(feedback.Messages.Count == 2 && feedback.Messages[1].Text == "copied", "Queued Gizmo preflight refusal keeps Copy ID");
        Exception? wrappedStale = null;
        try { EditRefusal.Check(() => throw new RefusalException(RefusalCode.StaleInventory, "The inventory is stale.")); } catch (Exception e) { wrappedStale = e; }
        Check(wrappedStale != null && Refusal.CodeOf(wrappedStale) == RefusalCode.StaleInventory, "EditRefusal preserves StaleInventory code");
        feedback.Report(EditFeedback.GizmoPlace, "Gizmo unavailable: " + wrappedStale!.Message, StatusTone.Bad, FeedbackKind.Gizmo, Refusal.CodeOf(wrappedStale));
        Check(feedback.Messages.Count == 2, "Stale gizmo report keeps Copy ID");
        feedback.InventoryCurrent();
        Check(feedback.Messages.Count == 1 && feedback.Messages[0].Text == "copied", "InventoryCurrent clears wrapped stale Gizmo refusal");
        feedback.Refuse("Snap", "Snap target", new RefusalException(RefusalCode.StaleInventory, "The inventory is stale."), useBaseException: true);
        Check(feedback.Messages.Count == 1 && feedback.Messages[0].RefusalCode == RefusalCode.StaleInventory, "Exception refusal carries StaleInventory code");
        feedback.InventoryCurrent();
        Check(feedback.Messages.Count == 0, "InventoryCurrent clears caught stale exception refusal");
        feedback.Inspecting(new object());
        Check(feedback.Messages.Count == 0, "New object clears both results");

        DiscardedHistoryUsesFeedback();

        var store = new Store { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), store);
        feedback = new EditFeedback();
        feedback.Report("Scene patch file", "applied", StatusTone.Plain);
        store.Patch = DocWith("", "\"other\":true,");
        session.CheckFileVersion(); feedback.ObserveFileVersion(session.FileVersionSnapshot, "Scene patch file");
        Check(session.VersionState == FileVersionState.Changed && feedback.Messages.Count == 0, "Version change clears old result");
        feedback.Report("Scene patch file", "old", StatusTone.Plain);
        store.Patch = "{broken"; session.CheckFileVersion();
        feedback.ObserveFileVersion(session.FileVersionSnapshot, "Scene patch file");
        Check(session.VersionState == FileVersionState.Repair && feedback.Messages.Count == 0, "Repair state clears old result");
        feedback.Report("Scene patch file", "refused", StatusTone.Plain); feedback.Follow("Undo/Redo", "warning", StatusTone.Plain);
        store.Patch = Doc(); session.CheckFileVersion(); feedback.ObserveFileVersion(session.FileVersionSnapshot, "Scene patch file");
        Check(session.VersionState == FileVersionState.None && feedback.Messages.Count == 1 && feedback.Result == "warning", "Restored file clears file result only");
    }

    internal static void DiscardedHistoryUsesFeedback() {
        var scene = new Scene();
        scene.Objects["p"] = new List<object> { new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } } };
        var history = new NativeMapEditor(); var store = new Store { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(scene), history, store); history.Session = session;
        Check(session.Edit(new TargetIdentity("s", "p", "c"), null, false).Applied, "Fixture edit applied");
        store.Patch = DocWith("", "\"retained\":true,");
        session.CheckFileVersion();
        Check(session.UseFileVersion().Applied, "Fixture version choice applied");
        session.BeginHistoryExecution(); session.EndHistoryExecution(new Exception("native history failure"));
        var warning = session.IncompleteOperation;
        var exitBefore = session.ExitWarning(false);
        var feedback = new EditFeedback(); session.HistoryNotice = feedback.QueueHistoryNotice;
        history.Undo(); feedback.HistoryMoved(); feedback.FlushHistoryNotice();
        Check(session.IncompleteOperation == warning && !String.IsNullOrEmpty(feedback.Result)
            && feedback.Result != warning && session.ExitWarning(false) == exitBefore, "Undo discarded step keeps native warning");
        history.Redo(); feedback.HistoryMoved(); feedback.FlushHistoryNotice();
        Check(!String.IsNullOrEmpty(feedback.Result) && feedback.Result != warning
            && session.IncompleteOperation == warning && history.CanUndo, "Redo reports discarded step and keeps warning");
    }
}

static class ReceiptPriorityTests {
    internal static void Run() {
        foreach (var (working, choice, expected) in new[] {
            (true, false, EditFeedback.PrimaryMessage.Working),
            (false, true, EditFeedback.PrimaryMessage.WorldChoice),
            (false, false, EditFeedback.PrimaryMessage.BackupDiagnosis),
        }) Check(EditFeedback.Primary(true, working, choice) == expected, "Static primary priority: " + expected);

        var store = new BackupStore { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), store);
        var feedback = new EditFeedback();
        feedback.ChoiceConfirmed(session.FileVersionSnapshot);
        store.Patch = "{\n broken"; session.CheckFileVersion();
        Check(session.KeepEditorVersion().Applied && EditFeedback.Primary(session.FileVersionSnapshot, false, false) == EditFeedback.PrimaryMessage.BackupDiagnosis
            && feedback.Primary(session.FileVersionSnapshot, false, false, true) == EditFeedback.PrimaryMessage.BackupDiagnosis, "Newer backup overrides confirmation");
        feedback.Report("Placement", "prev", StatusTone.Plain); feedback.ChoiceConfirmed(session.FileVersionSnapshot);
        Check(feedback.Primary(session.FileVersionSnapshot, false, false, true) == EditFeedback.PrimaryMessage.ConfirmedChoice
            && feedback.Primary(session.FileVersionSnapshot, true, false, true) == EditFeedback.PrimaryMessage.Working, "Confirmed choice / working priority");
        feedback.Report("Placement", "next", StatusTone.Plain);
        Check(feedback.Primary(session.FileVersionSnapshot, false, false, true) == EditFeedback.PrimaryMessage.Reported
            && feedback.Primary(session.FileVersionSnapshot, false, false, false) == EditFeedback.PrimaryMessage.BackupDiagnosis, "Reported / released backup priority");
        var diagnosis = session.ScenePatchFileDiagnostics[0];
        session.BeginSave();
        Check(EditFeedback.Primary(session.FileVersionSnapshot, false, false) == EditFeedback.PrimaryMessage.None
            && session.LastBackup != null && session.ScenePatchFileDiagnostics.Count > 0 && session.ScenePatchFileDiagnostics[0] == diagnosis,
            "Save releases footer slot and retains backup diagnosis");
    }
}

static class ReloadRequestTests {
    internal static void Run() {
        var owner = new ReloadReturn("reload-request-test/" + Guid.NewGuid());
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        try {
            var id = owner.Capture("map", 1, new[] { 1.0, 2.0, 3.0 }, now);
            string reason = null;
            Check(!owner.CanReload(now, text => reason = text) && !String.IsNullOrEmpty(reason)
                && owner.CanReload(now.AddMinutes(6), _ => throw new Exception("Expired return still blocks reload")), "Blocked / expired reload");
            id = owner.Capture("map", 1, new[] { 1.0, 2.0, 3.0 }, now);
            owner.MarkRequested(id, "map", 2, now);
            Check(owner.Complete(id, "map", 2, new[] { 1.0, 2.0, 3.0 }, now) && owner.CanReload(now, _ => { }), "Completed return allows reload");
        } finally { owner.Cancel(); }
    }
}

static class ExitPromptTests {
    internal static void Run() {
        var store = new Store { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), store);
        store.Patch = DocWith("", "\"other\":true,"); session.CheckFileVersion();
        Check(session.ExitWarning(false) == null && !String.IsNullOrEmpty(session.ExitPrompt(false)), "Pending version choice prompts on exit");
        store.Patch = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{},\"extra\":\"unterminated";
        session.CheckFileVersion();
        Check(!String.IsNullOrEmpty(session.ExitPrompt(false)), "Repair state prompts on exit");
    }
}
