// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class ReloadDecisionTests
{
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");
    static readonly double[] Identity = { 0.0, 0.0, 0.0, 1.0 };

    static Placement PlacementAt(double x) => new Placement(new[] { x, 2.0, 3.0 }, Identity);

    internal static void Run()
    {
        KeepEditorPreservesUnknownNumber();
        FileVersionUpdatesPlacement();
        ReloadDiscardsWorkTracksUnsavedState();
        ReloadRequiresAnExplicitDecision();
        ReloadSaveFailureKeepsOutstandingWork();
        ReloadFeedbackFollowsActualSessionState();
        ReloadPreservesSaveFailureDetails();
        PendingFileChoicePreventsSaveBeforeReload();
        Console.WriteLine("PASS: explicit reload decisions and partial-save protection");
    }

    static void FileVersionUpdatesPlacement()
    {
        var initial = Doc(
            SceneMod("move", "s", "p", "c", "", new[] { 112.0, 2, 3 }).Replace("\"structure\":\"\",", "")
        );
        var w = new EditSessionWorld(initial);
        w.Store.Patch = initial.Replace("[112,2,3]", "[114,2,3]");
        w.Session.CheckFileVersion();
        Assert(
            w.Session.UseFileVersion(w.Session.ObservedVersion).Applied && w.Box.X == 14,
            "Using file version applies its placement"
        );
    }

    static void KeepEditorPreservesUnknownNumber()
    {
        var initial = DocWith("", "\"issue59Retained\":{\"number\":0.10},");
        var w = new EditSessionWorld(initial);
        w.Store.Patch = initial.Replace("\"number\":0.10", "\"number\":0.10,\"outside\":true");
        w.Session.CheckFileVersion();
        Assert(w.Session.UseFileVersion(w.Session.ObservedVersion).Applied, "Use file version applies");
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        w.Store.Patch = w.Store.Patch.Replace("0.10", "0.20");
        w.Session.CheckFileVersion();
        Assert(
            w.Session.KeepEditorVersion(w.Session.ObservedVersion).Applied
                && w.MapEditor.Save() == null
                && w.Store.Patch.Contains("\"number\": 0.10,"),
            "Keep and Save preserve unknown number literal"
        );
        w.Store.Patch = w.Store.Patch.Replace("0.10", "0.20");
        w.Session.CheckFileVersion();
        Assert(
            w.Session.Edit(P, PlacementAt(112), null).Applied
                && w.Session.KeepEditorVersion(w.Session.ObservedVersion).Applied
                && w.MapEditor.Save() == null
                && w.Store.Patch.Contains("\"number\": 0.10,"),
            "Edit and Save preserve unknown number literal"
        );
    }

    static void PendingFileChoicePreventsSaveBeforeReload()
    {
        var w = new EditSessionWorld();
        w.Store.Patch = DocWith("", "\"extra\":true,");
        w.Session.CheckFileVersion();
        int saves = 0,
            reloads = 0;
        Assert(
            !w.Session.CanSaveForReload
                && w.Session.Reload(ReloadChoice.Save, () => false, () => saves++, () => reloads++) != null
                && saves == 0
                && reloads == 0,
            "Pending version choice blocks Save and reload"
        );
    }

    static void ReloadDiscardsWorkTracksUnsavedState()
    {
        var w = new EditSessionWorld();
        Assert(!w.Session.ReloadDiscardsWork(w.MapEditor.NativeDirty), "Saved state reports no discardable work");
        w.MapEditor.NativeEdit(7);
        Assert(w.Session.ReloadDiscardsWork(w.MapEditor.NativeDirty), "Unsaved native work reports discardable work");
    }

    static void ReloadRequiresAnExplicitDecision()
    {
        var w = new EditSessionWorld();
        var reloads = 0;
        w.Session.Edit(P, PlacementAt(112), null);
        w.MapEditor.NativeEdit(7);
        Assert(
            w.Session.Reload(
                ReloadChoice.Cancel,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 0
                && w.MapEditor.NativeWrites == 0
                && w.MapEditor.IsDirty
                && w.Box.X == 12,
            "Cancel keeps work"
        );
        Assert(
            w.Session.Reload(
                ReloadChoice.Save,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 1
                && !w.MapEditor.IsDirty
                && NotNull(w.Saved["modifications"]).Count() == 1
                && w.MapEditor.NativeValue == 7,
            "Save reloads after writing all"
        );
        w.Session.Edit(P, PlacementAt(130), null);
        var writes = w.Store.PatchWrites;
        Assert(
            w.Session.Reload(
                ReloadChoice.Discard,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 2
                && w.Store.PatchWrites == writes
                && w.MapEditor.IsDirty,
            "Discard reloads without saving"
        );
    }

    static void ReloadSaveFailureKeepsOutstandingWork()
    {
        var w = new EditSessionWorld();
        var reloads = 0;
        w.Session.Edit(P, PlacementAt(112), null);
        w.MapEditor.NativeEdit(7);
        w.MapEditor.FailNative = true;
        var message = w.Session.Reload(
            ReloadChoice.Save,
            () => w.MapEditor.NativeDirty,
            () => w.MapEditor.Save(),
            () => reloads++
        );
        Assert(
            message != null
                && message.Contains("native write injected")
                && reloads == 0
                && w.Store.PatchWrites == 1
                && w.MapEditor.IsDirty
                && w.Box.X == 12
                && w.MapEditor.NativeValue == 7,
            "Partial Save blocks reload"
        );
        Assert(
            w.Session.Reload(
                ReloadChoice.Cancel,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 0
                && w.MapEditor.CanUndo,
            "Cancel preserves work and history"
        );
        w.MapEditor.FailNative = false;
        Assert(
            w.Session.Reload(
                ReloadChoice.Save,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 1
                && w.Store.PatchWrites == 1
                && !w.MapEditor.IsDirty,
            "Retry completes writes before reload"
        );
        w.MapEditor.NativeEdit(8);
        w.MapEditor.ThrowInNativeAction = true;
        w.MapEditor.Undo();
        Assert(
            w.Session.Reload(
                ReloadChoice.Save,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) != null
                && reloads == 1,
            "Save cannot silently discard unrecovered history"
        );
        Assert(
            w.Session.Reload(
                ReloadChoice.Discard,
                () => w.MapEditor.NativeDirty,
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 2,
            "Explicit discard remains available"
        );
    }

    static void ReloadFeedbackFollowsActualSessionState()
    {
        var w = new EditSessionWorld();
        Assert(w.Session.ReloadRequirement == null, "Clean session needs no reload");
        w.Session.Edit(P, PlacementAt(112), false);
        Assert(w.Session.ReloadRequirement == null, "Effective live update needs no reload");
        w.MapEditor.Undo();
        w.MapEditor.Redo();
        w.Session.Remove(P);
        Assert(w.Session.ReloadRequirement == null, "Undo, Redo, and removal keep no stale reload flag");
        w.MapEditor.NativeEdit(3);
        w.MapEditor.ThrowInNativeAction = true;
        w.MapEditor.Undo();
        Assert(w.Session.ReloadRequirement != null, "Unrecovered native history sets reload requirement");
        w.MapEditor.Save();
        Assert(w.Session.ReloadRequirement != null, "Save does not clear unrecovered history requirement");
    }

    static void ReloadPreservesSaveFailureDetails()
    {
        var w = new EditSessionWorld();
        var reloads = 0;
        var message = w.Session.Reload(
            ReloadChoice.Save,
            () => false,
            () =>
            {
                throw new IOException(
                    "completed writes: scene patch file; outstanding: map data",
                    new IOException("disk cause")
                );
            },
            () => reloads++
        );
        Assert(reloads == 0 && message != null, "A thrown Save blocks the reload and reports the failure");
    }
}
