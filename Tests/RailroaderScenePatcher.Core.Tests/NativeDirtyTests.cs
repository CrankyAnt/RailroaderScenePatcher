// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class NativeDirtyTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly double[] Identity = { 0.0, 0.0, 0.0, 1.0 };
    static readonly Placement At120 = new Placement(new[] { 120.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0, 1.0 });

    static (ActionMapEditor history, Store store, PatchEditingSession session, NativeDirtyTracker dirty) Setup(
        bool withBox = false,
        int maxLevels = 50,
        string? patch = null,
        bool preEdit = false,
        bool initialDirty = false
    )
    {
        var scene = new Scene();
        if (withBox)
            scene.Objects["p"] = new List<object> { new Box { Rotation = Identity } };
        var history = new ActionMapEditor { MaxLevels = maxLevels };
        var store = new Store { Patch = patch };
        var session = new PatchEditingSession(new PatchEngine(scene), history, store);
        history.Session = session;
        if (preEdit)
            history.NativeEdit(1);
        return (history, store, session, new NativeDirtyTracker(history, history.ChangeCount, initialDirty, 0));
    }

    public static void Run()
    {
        var (history, _, session, dirty) = Setup();
        history.ChangeCount++;
        Assert(
            session.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData),
            "Ungrouped native edit outstanding"
        );
        history.ChangeCount--;
        Assert(dirty.Observe(history.ChangeCount, false), "Returning to clean count does not clear ungrouped edit");
        dirty.Saved(history.ChangeCount);
        Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears ungrouped edit");
        history.NativeEdit(1);
        Assert(
            new NativeDirtyTracker(history, history.ChangeCount, true, 0).Observe(history.ChangeCount, false),
            "Pre-existing unsaved work stays outstanding"
        );
        InitiallyDirtyClearsOnUndoToNativeCleanCount();
        InitiallyDirtyDoesNotClearUnexplainedChange();
        DeferredAlignmentFollowsSuccessfulHistory();
        FailedHistoryKeepsNativeWorkOutstanding();
        PatchOnlyHistoryDoesNotDirtyNativeData();
        DiscardedHistoryDuringNativeTransition();
        CoalescedNativeAndPatchChangesRemainDirty();
        GroupedNativeUndoReturnsToSavedState();
        PruningHistoryDoesNotLatchPatchOnlyWork();
        DiscardedHistoryKeepsTheIncompleteOperation();
    }

    static void DiscardedHistoryDuringNativeTransition()
    {
        var (history, store, session, dirty) = Setup(withBox: true, patch: Doc());
        history.HistoryStarted = () =>
        {
            dirty.BeginHistoryExecution();
            dirty.Observe(history.ChangeCount, false);
        };
        history.HistoryFinished = dirty.EndHistoryExecution;
        Assert(session.Edit(P, null, false).Applied, "Fixture edit failed");
        dirty.Observe(history.ChangeCount, false);
        store.Patch = NotNull(store.Patch).Replace("\"modifications\"", "\"retained\":true,\"modifications\"");
        session.CheckFileVersion();
        Assert(session.UseFileVersion(session.ObservedVersion).Applied, "Fixture version choice failed");
        history.Undo();
        Assert(!session.IsDirty(dirty.Observe(history.ChangeCount, false)), "Discarded Undo does not dirty title");
        history.Redo();
        Assert(!session.IsDirty(dirty.Observe(history.ChangeCount, false)), "Discarded Redo does not dirty title");
    }

    static void DeferredAlignmentFollowsSuccessfulHistory()
    {
        var (history, _, session, _) = Setup();
        session.BeginHistoryExecution();
        history.NativeEdit(1);
        session.AlignNativeCleanHistory();
        session.EndHistoryExecution(null);
        Assert(
            !session.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Deferred alignment uses settled history"
        );
        history.NativeEdit(2);
        Assert(
            session.Outstanding(false).Contains(PatchEditingSession.NativeData),
            "Divergence after alignment is outstanding"
        );
    }

    static void FailedHistoryKeepsNativeWorkOutstanding()
    {
        var (history, _, session, _) = Setup();
        session.BeginHistoryExecution();
        history.NativeEdit(1);
        session.AlignNativeCleanHistory();
        session.EndHistoryExecution(new InjectedFailureException("history failure"));
        Assert(
            session.Outstanding(false).Contains(PatchEditingSession.NativeData) && session.IncompleteOperation != null,
            "Failed history stays unrecovered"
        );
    }

    static void InitiallyDirtyClearsOnUndoToNativeCleanCount()
    {
        var (history, _, session, dirty) = Setup(preEdit: true, initialDirty: true);
        bool Observe()
        {
            var p = dirty.InitialDirtyPending;
            var r = dirty.Observe(history.ChangeCount, false);
            if (p && !dirty.InitialDirtyPending)
                session.AlignNativeCleanHistory();
            return r;
        }
        Assert(
            session.Outstanding(Observe()).Contains(PatchEditingSession.NativeData),
            "Pre-existing edit outstanding"
        );
        history.Undo();
        Assert(
            !session.Outstanding(Observe()).Contains(PatchEditingSession.NativeData),
            "Undo to clean count clears pre-existing work"
        );
        history.Redo();
        Assert(
            session.Outstanding(Observe()).Contains(PatchEditingSession.NativeData),
            "Redo keeps pre-existing work outstanding"
        );
    }

    static void InitiallyDirtyDoesNotClearUnexplainedChange()
    {
        var (history, _, _, dirty) = Setup(preEdit: true, initialDirty: true);
        history.ChangeCount++;
        Assert(dirty.Observe(history.ChangeCount, false), "Unexplained work outstanding");
        history.ChangeCount--;
        dirty.Observe(history.ChangeCount, false);
        history.Undo();
        Assert(dirty.Observe(history.ChangeCount, false), "Returning to clean count does not clear unexplained work");
        dirty.Saved(history.ChangeCount);
        Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears unexplained work");
    }

    static void PatchOnlyHistoryDoesNotDirtyNativeData()
    {
        var (history, _, session, dirty) = Setup(withBox: true);
        Assert(
            session.Edit(P, At120, null).Applied && !dirty.Observe(history.ChangeCount, false),
            "Patch-only edit does not dirty native"
        );
        history.Undo();
        Assert(!dirty.Observe(history.ChangeCount, false), "Undo of patch edit does not dirty native");
        history.Redo();
        Assert(!dirty.Observe(history.ChangeCount, false), "Redo of patch edit does not dirty native");
        history.ChangeCount++;
        Assert(
            session.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData),
            "Ungrouped native edit outstanding"
        );
        history.Undo();
        Assert(dirty.Observe(history.ChangeCount, false), "Undo of patch edit keeps native latch");
        dirty.Saved(history.ChangeCount);
        Assert(!dirty.Observe(history.ChangeCount, false), "Native Save clears latch");
    }

    static void CoalescedNativeAndPatchChangesRemainDirty()
    {
        var (history, _, session, dirty) = Setup(withBox: true);
        history.ChangeCount++;
        Assert(
            session.Edit(P, At120, null).Applied && dirty.Observe(history.ChangeCount, false),
            "Coalesced edits stay dirty"
        );
        dirty.Saved(history.ChangeCount);
        history.ChangeCount++;
        history.Undo();
        Assert(
            dirty.Observe(history.ChangeCount, false),
            "Native edit stays dirty when patch Undo cancels count change"
        );
    }

    static void GroupedNativeUndoReturnsToSavedState()
    {
        var (history, _, session, dirty) = Setup();
        history.NativeEdit(1);
        Assert(
            session.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData),
            "Grouped edit outstanding"
        );
        history.Undo();
        Assert(
            !session.Outstanding(dirty.Observe(history.ChangeCount, false)).Contains(PatchEditingSession.NativeData),
            "Undo returns to saved state"
        );
    }

    static void PruningHistoryDoesNotLatchPatchOnlyWork()
    {
        var (history, _, session, _) = Setup(withBox: true, maxLevels: 2);
        history.NativeEdit(1);
        history.NativeEdit(2);
        session.CompleteNativeSave();
        var dirty = new NativeDirtyTracker(history, history.ChangeCount, false, history.ChangeCount);
        Assert(
            session.Edit(P, At120, null).Applied && !dirty.Observe(history.ChangeCount, false),
            "Pruning for patch-only edit does not dirty native"
        );
    }

    static void DiscardedHistoryKeepsTheIncompleteOperation()
    {
        var (history, store, session, _) = Setup(withBox: true, patch: Doc());
        Assert(session.Edit(P, null, false).Applied, "Fixture edit failed");
        store.Patch = DocWith("", "\"retained\":true,");
        session.CheckFileVersion();
        Assert(session.UseFileVersion(session.ObservedVersion).Applied, "Fixture version choice failed");
        session.BeginHistoryExecution();
        session.EndHistoryExecution(new InjectedFailureException("native history failure"));
        var warning = session.IncompleteOperation;
        var exit = session.ExitWarning(false);
        Assert(warning != null && exit != null, "Failed history leaves an incomplete operation");
        history.Undo();
        Assert(
            session.IncompleteOperation == warning && session.ExitWarning(false) == exit && history.CanRedo,
            "Undo of a discarded step keeps the incomplete operation"
        );
        history.Redo();
        Assert(
            session.IncompleteOperation == warning && session.ExitWarning(false) == exit && history.CanUndo,
            "Redo of a discarded step keeps the incomplete operation"
        );
    }
}
