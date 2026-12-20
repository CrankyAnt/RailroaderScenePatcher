// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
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
        ARefusedSaveWritesNoTerrain();
        UnrecoveredHistoryStopsSaveAndReloadBeforeItWrites();
        APartialSaveNamesEveryWrite();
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
                && w.Session.Reload(ReloadChoice.Save, () => false, new Terrain(w), () => saves++, () => reloads++)
                    != null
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
                new Terrain(w),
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
                new Terrain(w),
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
                new Terrain(w),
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
            new Terrain(w),
            () => w.MapEditor.Save(),
            () => reloads++
        );
        Assert(
            message != null
                && message.Message.Contains("native write injected")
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
                new Terrain(w),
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
                new Terrain(w),
                () => w.MapEditor.Save(),
                () => reloads++
            ) == null
                && reloads == 1
                && w.Store.PatchWrites == 1
                && !w.MapEditor.IsDirty,
            "Retry completes writes before reload"
        );
    }

    static void UnrecoveredHistoryStopsSaveAndReloadBeforeItWrites()
    {
        var w = Edited();
        w.MapEditor.NativeEdit(8);
        w.MapEditor.ThrowInNativeAction = true;
        w.MapEditor.Undo();
        var terrain = new Terrain(w, 2);
        Assert(
            !w.Session.CanSaveAndReload
                && terrain.SaveAndReload() is { Writes: null }
                && terrain.Writes == 0
                && terrain.Reloads == 0
                && w.Store.PatchWrites == 0
                && w.Store.InfoWrites == 0
                && w.MapEditor.NativeWrites == 0,
            "Unrecovered history stops Save and Reload before any write"
        );
        Assert(
            w.MapEditor.Save() == null && w.Store.PatchWrites == 1 && w.MapEditor.NativeWrites == 1,
            "Save by itself keeps writing the current changes"
        );
        Assert(
            terrain.SaveAndReload(ReloadChoice.Discard) == null && terrain.Writes == 0 && terrain.Reloads == 1,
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

    sealed class Terrain(EditSessionWorld world, int edited = 0) : ITerrainEdits
    {
        int tiles = edited,
            dirty = edited;
        internal int Locked,
            Writes,
            Reloads;
        internal bool FailAfterWriting;

        public int UnsavedTiles => tiles;

        public void Save()
        {
            var written = dirty - Locked;
            Writes += written;
            dirty -= written;
            if (FailAfterWriting)
                throw new IOException("terrain manifest write injected");
            tiles -= written;
            if (Locked != 0)
                throw new IOException("terrain tile write injected");
            tiles = 0;
        }

        internal ReloadStop? SaveAndReload(ReloadChoice choice = ReloadChoice.Save) =>
            world.Session.Reload(
                choice,
                () => world.MapEditor.NativeDirty,
                this,
                () =>
                {
                    if (world.MapEditor.Save() is { } failure)
                        throw new IOException(failure);
                },
                () => Reloads++
            );
    }

    static EditSessionWorld Edited()
    {
        var w = new EditSessionWorld();
        Assert(w.Session.Edit(P, PlacementAt(112), null).Applied, "Fixture edit");
        w.MapEditor.NativeEdit(7);
        return w;
    }

    static void ARefusedSaveWritesNoTerrain()
    {
        var w = Edited();
        var info = w.Store.Info;
        w.Store.Info = info.Replace(
            "\"rr/game >=0.6.2\"",
            "\"crankyant/scene-patcher >=0.1.0\",\"crankyant/scene-patcher >=0.2.0\""
        );
        var terrain = new Terrain(w, 1);
        Assert(
            terrain.SaveAndReload() != null
                && terrain.Writes == 0
                && terrain.Reloads == 0
                && w.Store.PatchWrites == 0
                && w.Store.InfoWrites == 0
                && w.MapEditor.NativeWrites == 0,
            "A dependency that the patcher can't raise refuses the save before the terrain is written"
        );
        w.Store.Info = info;
        Assert(
            terrain.SaveAndReload() == null && terrain.Writes == 1 && terrain.Reloads == 1 && !w.MapEditor.IsDirty,
            "The corrected dependency saves and reloads"
        );
    }

    static void APartialSaveNamesEveryWrite()
    {
        const string patch = PatchEditingSession.PatchData,
            map = PatchEditingSession.NativeData,
            metadata = PatchEditingSession.Metadata,
            ground = PatchEditingSession.TerrainData,
            some = PatchEditingSession.WrittenTerrain,
            others = PatchEditingSession.UnwrittenTerrain;
        var none = Array.Empty<string>();
        foreach (
            var (name, fail, written, left, unknown, tiles) in new (
                string,
                Action<EditSessionWorld, Terrain, bool>,
                string[],
                string[],
                string[],
                int
            )[]
            {
                (
                    "one terrain tile",
                    (_, t, on) => t.Locked = on ? 1 : 0,
                    new[] { some },
                    new[] { others, map, patch, metadata },
                    none,
                    2
                ),
                (
                    "every terrain tile",
                    (_, t, on) => t.Locked = on ? 2 : 0,
                    none,
                    new[] { map, patch, metadata },
                    new[] { ground },
                    2
                ),
                (
                    "terrain manifest",
                    (_, t, on) => t.FailAfterWriting = on,
                    none,
                    new[] { map, patch, metadata },
                    new[] { ground },
                    2
                ),
                (
                    "scene patch file",
                    (w, _, on) => w.Store.FailPatch = on,
                    new[] { ground, metadata },
                    new[] { map, patch },
                    none,
                    2
                ),
                (
                    "map data",
                    (w, _, on) => w.MapEditor.FailNative = on,
                    new[] { ground, metadata, patch },
                    new[] { map },
                    none,
                    2
                ),
            }
        )
        {
            var w = Edited();
            var terrain = new Terrain(w, 2);
            fail(w, terrain, true);
            var stop = terrain.SaveAndReload();
            var writes = NotNull(stop?.Writes);
            Assert(
                terrain.Reloads == 0
                    && Same(writes.Completed, written)
                    && Same(writes.Outstanding, left)
                    && Same(writes.Uncertain, unknown),
                "A failed write of the " + name + " reports every write: " + stop?.Message
            );
            fail(w, terrain, false);
            Assert(
                terrain.SaveAndReload() == null
                    && terrain.Writes == tiles
                    && terrain.UnsavedTiles == 0
                    && terrain.Reloads == 1
                    && !w.MapEditor.IsDirty,
                "The next save writes the rest after " + name
            );
        }

        static bool Same(IReadOnlyList<string> found, string[] expected) =>
            found.Count == expected.Length && found.ToHashSet().SetEquals(expected);
    }

    static void ReloadPreservesSaveFailureDetails()
    {
        var w = new EditSessionWorld();
        var reloads = 0;
        var message = w.Session.Reload(
            ReloadChoice.Save,
            () => false,
            new Terrain(w),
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
