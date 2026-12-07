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
        feedback.View("placement/Follow"); feedback.Report("Copy ID", "copied"); feedback.View("placement/Gizmo");
        Check(feedback.Result == "copied", "Opening Gizmo keeps general Copy ID");
        feedback.Report(CommandBand.GizmoPlace, "placed");
        Check(feedback.Messages.Count == 2 && feedback.Messages[0].Text == "placed" && feedback.Messages[1].Text == "copied", "Gizmo result stands above Copy ID");
        feedback.Report(CommandBand.GizmoPlace, "cancelled");
        Check(feedback.Messages.Count == 2 && feedback.Messages[0].Text == "cancelled" && feedback.Messages[1].Text == "copied", "Cancelled drag replaces gizmo result and keeps Copy ID");
        feedback.Inspecting(new object());
        Check(feedback.Messages.Count == 0, "New object clears both results");

        DiscardedHistoryUsesFeedback();

        var store = new Store { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(new Scene()), new NativeMapEditor(), store);
        feedback = new EditFeedback();
        feedback.Report("Scene patch file", "applied");
        store.Patch = DocWith("", "\"other\":true,");
        feedback.CheckFileVersion(session, "Scene patch file");
        Check(session.VersionRecovery.VersionState == FileVersionState.Changed && feedback.Messages.Count == 0, "Version change clears old result");
        feedback.Report("Scene patch file", "old");
        store.Patch = "{broken"; session.VersionRecovery.CheckFileVersion();
        feedback.ObserveFileVersion(session, "Scene patch file");
        Check(session.VersionRecovery.VersionState == FileVersionState.Repair && feedback.Messages.Count == 0, "Repair state clears old result");
        feedback.Report("Scene patch file", "refused"); feedback.Follow("Undo/Redo", "warning");
        store.Patch = Doc(); feedback.CheckFileVersion(session, "Scene patch file");
        Check(session.VersionRecovery.VersionState == FileVersionState.None && feedback.Messages.Count == 1 && feedback.Result == "warning", "Restored file clears file result only");
    }

    internal static void DiscardedHistoryUsesFeedback() {
        var scene = new Scene();
        scene.Objects["p"] = new List<object> { new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } } };
        var history = new NativeMapEditor(); var store = new Store { Patch = Doc() };
        var session = new PatchEditingSession(new PatchEngine(scene), history, store); history.Session = session;
        Check(session.Placements.Edit(new TargetIdentity("s", "p", "c"), null, false).Applied, "Fixture edit applied");
        store.Patch = DocWith("", "\"retained\":true,");
        session.VersionRecovery.CheckFileVersion();
        Check(session.VersionRecovery.UseFileVersion().Applied, "Fixture version choice applied");
        session.History.BeginExecution(); session.History.EndExecution(new Exception("native history failure"));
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
        feedback.ChoiceConfirmed(session);
        store.Patch = "{\n broken"; session.VersionRecovery.CheckFileVersion();
        Check(session.VersionRecovery.KeepEditorVersion().Applied && EditFeedback.Primary(session, false, false) == EditFeedback.PrimaryMessage.BackupDiagnosis
            && feedback.Primary(session, false, false, true) == EditFeedback.PrimaryMessage.BackupDiagnosis, "Newer backup overrides confirmation");
        feedback.Report("Placement", "prev"); feedback.ChoiceConfirmed(session);
        Check(feedback.Primary(session, false, false, true) == EditFeedback.PrimaryMessage.ConfirmedChoice
            && feedback.Primary(session, true, false, true) == EditFeedback.PrimaryMessage.Working, "Confirmed choice / working priority");
        feedback.Report("Placement", "next");
        Check(feedback.Primary(session, false, false, true) == EditFeedback.PrimaryMessage.Reported
            && feedback.Primary(session, false, false, false) == EditFeedback.PrimaryMessage.BackupDiagnosis, "Reported / released backup priority");
        var diagnosis = session.VersionRecovery.ScenePatchFileDiagnostics[0];
        session.Saving.Begin();
        Check(EditFeedback.Primary(session, false, false) == EditFeedback.PrimaryMessage.None
            && session.VersionRecovery.LastBackup != null && session.VersionRecovery.ScenePatchFileDiagnostics.Count > 0 && session.VersionRecovery.ScenePatchFileDiagnostics[0] == diagnosis,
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
        store.Patch = DocWith("", "\"other\":true,"); session.VersionRecovery.CheckFileVersion();
        Check(session.ExitWarning(false) == null && !String.IsNullOrEmpty(session.ReloadAdvisor.ExitPrompt(false)), "Pending version choice prompts on exit");
        store.Patch = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{},\"extra\":\"unterminated";
        session.VersionRecovery.CheckFileVersion();
        Check(!String.IsNullOrEmpty(session.ReloadAdvisor.ExitPrompt(false)), "Repair state prompts on exit");
    }
}
