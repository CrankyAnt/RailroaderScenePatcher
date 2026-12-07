// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class NativeDirtyTests {
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly Placement At120 = new Placement(new[] { 120.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });

    static (ActionMapEditor history, Store store, PatchEditingSession session, NativeDirtyTracker dirty) Setup(
        bool withBox = false, int maxLevels = 50, string patch = null, bool preEdit = false, bool initialDirty = false) {
        var scene = new Scene();
        if (withBox) scene.Objects["p"] = new List<object> { new Box { Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } } };
        var history = new ActionMapEditor { MaxLevels = maxLevels }; var store = new Store { Patch = patch };
        var session = new PatchEditingSession(new PatchEngine(scene), history, store); history.Session = session;
        if (preEdit) history.NativeEdit(1);
        return (history, store, session, new NativeDirtyTracker(history, history.ChangeCount, initialDirty, 0));
    }

    public static void Run() {
        var (history, _, session, dirty) = Setup();
        history.ChangeCount++; Assert(session.Saving.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData), "Ungrouped native edit outstanding");
        history.ChangeCount--; Assert(dirty.Observe(history.ChangeCount, false), "Returning to clean count does not clear ungrouped edit");
        dirty.Saved(history.ChangeCount); Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears ungrouped edit");
        history.NativeEdit(1);
        Assert(new NativeDirtyTracker(history, history.ChangeCount, true, 0).Observe(history.ChangeCount, false), "Pre-existing unsaved work stays outstanding");
        InitiallyDirtyClearsOnUndoToNativeCleanCount(); InitiallyDirtyDoesNotClearUnexplainedChange();
        DeferredAlignmentFollowsSuccessfulHistory(); FailedHistoryKeepsNativeWorkOutstanding();
        PatchOnlyHistoryDoesNotDirtyNativeData(); DiscardedHistoryDuringNativeTransition();
        CoalescedNativeAndPatchChangesRemainDirty(); GroupedNativeUndoReturnsToSavedState(); PruningHistoryDoesNotLatchPatchOnlyWork();
    }
    static void DiscardedHistoryDuringNativeTransition() {
        var (history, store, session, dirty) = Setup(withBox: true, patch: Doc());
        history.HistoryStarted = dirty.BeginHistoryExecution; session.HistoryNotice = _ => dirty.Observe(history.ChangeCount, false); history.HistoryFinished = dirty.EndHistoryExecution;
        Assert(session.Placements.Edit(P, null, false).Applied, "Fixture edit failed");
        dirty.Observe(history.ChangeCount, false);
        store.Patch = store.Patch.Replace("\"modifications\"", "\"retained\":true,\"modifications\"");
        session.VersionRecovery.CheckFileVersion(); Assert(session.VersionRecovery.UseFileVersion().Applied, "Fixture version choice failed");
        history.Undo(); Assert(!session.Saving.IsDirty(dirty.Observe(history.ChangeCount, false)), "Discarded Undo does not dirty title");
        history.Redo(); Assert(!session.Saving.IsDirty(dirty.Observe(history.ChangeCount, false)), "Discarded Redo does not dirty title");
    }
    static void DeferredAlignmentFollowsSuccessfulHistory() {
        var (history, _, session, _) = Setup();
        session.History.BeginExecution(); history.NativeEdit(1); session.History.AlignNativeClean(); session.History.EndExecution(null);
        Assert(!session.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Deferred alignment uses settled history");
        history.NativeEdit(2); Assert(session.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData), "Divergence after alignment is outstanding");
    }
    static void FailedHistoryKeepsNativeWorkOutstanding() {
        var (history, _, session, _) = Setup();
        session.History.BeginExecution(); history.NativeEdit(1); session.History.AlignNativeClean(); session.History.EndExecution(new Exception("history failure"));
        Assert(session.Saving.Outstanding(false).Contains(PatchEditingSession.NativeData) && session.IncompleteOperation != null, "Failed history stays unrecovered");
    }
    static void InitiallyDirtyClearsOnUndoToNativeCleanCount() {
        var (history, _, session, dirty) = Setup(preEdit: true, initialDirty: true);
        bool Observe() { var p = dirty.InitialDirtyPending; var r = dirty.Observe(history.ChangeCount, false); if (p && !dirty.InitialDirtyPending) session.History.AlignNativeClean(); return r; }
        Assert(session.Saving.Outstanding(Observe()).Contains(PatchEditingSession.NativeData), "Pre-existing edit outstanding");
        history.Undo(); Assert(!session.Saving.Outstanding(Observe()).Contains(PatchEditingSession.NativeData), "Undo to clean count clears pre-existing work");
        history.Redo(); Assert(session.Saving.Outstanding(Observe()).Contains(PatchEditingSession.NativeData), "Redo keeps pre-existing work outstanding");
    }
    static void InitiallyDirtyDoesNotClearUnexplainedChange() {
        var (history, _, _, dirty) = Setup(preEdit: true, initialDirty: true);
        history.ChangeCount++; Assert(dirty.Observe(history.ChangeCount, false), "Unexplained work outstanding");
        history.ChangeCount--; dirty.Observe(history.ChangeCount, false);
        history.Undo(); Assert(dirty.Observe(history.ChangeCount, false), "Returning to clean count does not clear unexplained work");
        dirty.Saved(history.ChangeCount); Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears unexplained work");
    }
    static void PatchOnlyHistoryDoesNotDirtyNativeData() {
        var (history, _, session, dirty) = Setup(withBox: true);
        Assert(session.Placements.Edit(P, At120, null).Applied && !dirty.Observe(history.ChangeCount, false), "Patch-only edit does not dirty native");
        history.Undo(); Assert(!dirty.Observe(history.ChangeCount, false), "Undo of patch edit does not dirty native");
        history.Redo(); Assert(!dirty.Observe(history.ChangeCount, false), "Redo of patch edit does not dirty native");
        history.ChangeCount++; Assert(session.Saving.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData), "Ungrouped native edit outstanding");
        history.Undo(); Assert(dirty.Observe(history.ChangeCount, false), "Undo of patch edit keeps native latch");
        dirty.Saved(history.ChangeCount); Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears latch");
    }
    static void CoalescedNativeAndPatchChangesRemainDirty() {
        var (history, _, session, dirty) = Setup(withBox: true);
        history.ChangeCount++; Assert(session.Placements.Edit(P, At120, null).Applied && dirty.Observe(history.ChangeCount, false), "Coalesced edits stay dirty");
        dirty.Saved(history.ChangeCount); history.ChangeCount++; history.Undo();
        Assert(dirty.Observe(history.ChangeCount, false), "Native edit stays dirty when patch Undo cancels count change");
    }
    static void GroupedNativeUndoReturnsToSavedState() {
        var (history, _, session, dirty) = Setup();
        history.NativeEdit(1); Assert(session.Saving.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData), "Grouped edit outstanding");
        history.Undo(); Assert(!session.Saving.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData), "Undo returns to saved state");
    }
    static void PruningHistoryDoesNotLatchPatchOnlyWork() {
        var (history, _, session, _) = Setup(withBox: true, maxLevels: 2);
        history.NativeEdit(1); history.NativeEdit(2); session.Saving.CompleteNativeSave();
        var dirty = new NativeDirtyTracker(history, history.ChangeCount, false, history.ChangeCount);
        Assert(session.Placements.Edit(P, At120, null).Applied && !dirty.Observe(history.ChangeCount, false), "Pruning for patch-only edit does not dirty native");
    }
}
