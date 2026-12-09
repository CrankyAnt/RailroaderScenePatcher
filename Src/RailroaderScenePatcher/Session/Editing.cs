// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Core;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session {
    internal delegate Outcome? SessionEdit(PatchEditingSession session, InspectedTarget inspection);

    internal sealed class NativeHistory : INativeHistory, INativeHistoryActions {
        readonly UndoManager manager;
        internal NativeHistory(UndoManager manager) {
            this.manager = manager ?? throw new MissingMemberException("Native undo history members unavailable");
            MapEditorAccess.RequireUndoStacks(manager);
            foreach (var group in UndoGroups.Concat(RedoGroups)) GroupActions(group);
        }
        public IReadOnlyList<object> UndoGroups => MapEditorAccess.OldestUndoGroups(manager);
        public IReadOnlyList<object> RedoGroups => MapEditorAccess.OldestRedoGroups(manager);
        public IReadOnlyList<Action> GroupActions(object group) => MapEditorAccess.UndoGroupActions(group);
        public void Register(Action inverse, string name) { manager.RegisterUndo(inverse, name); }
    }

    internal sealed class MapEditorAttachment : IDisposable {
        internal readonly MapEditor MapEditor;
        internal readonly UndoManager Manager;
        internal readonly PatchEditingSession Session;
        internal readonly string PatchPath;
        internal readonly EditingFault Fault = new EditingFault();
        internal Action VersionChanged = () => { };
        internal Action<string> SaveRefused = _ => { };
        internal string FileLabel => "[" + Session.ScenePatchFileKey + "] scene patch file";
        internal string Outstanding() { var list = Session.Outstanding(NativeDirty); return list.Count == 0 ? "none" : String.Join(", ", list.Select(PatchEditingSession.DisplayItem)); }
        readonly Action handler;
        readonly NativeDirtyTracker nativeDirty;
        int ChangeCount => Manager.ChangeCount;
        internal MapEditorAttachment(PatchEngine engine, MapEditor mapEditor) {
            MapEditor = mapEditor ?? throw new ArgumentNullException(nameof(mapEditor));
            Manager = mapEditor.UndoManager ?? throw new MissingMemberException("Native undo manager unavailable");
            MapEditorAccess.RequireMapEditorDirtyFields();
            var cleanCount = MapEditorAccess.CleanChangeCount(MapEditor);
            var upgraded = MapEditorAccess.UpgradedOnLoad(MapEditor);
            var storage = ModScenePatchFiles.ActiveStorage(); PatchPath = storage.PatchPath;
            var history = new NativeHistory(Manager);
            Session = new PatchEditingSession(engine, history, storage, ModScenePatchFiles.PatcherId, ModScenePatchFiles.EditedModId());
            nativeDirty = new NativeDirtyTracker(history, ChangeCount, ChangeCount != cleanCount, cleanCount);
            // Native controller rebuilds title/Save before this handler runs, so patch-only edits and Undo/Redo refresh chrome afterward.
            Session.OutstandingMayHaveChanged = RefreshChrome;
            handler = () => {
                try { Session.HistoryChanged(); var ignored = NativeDirty; }
                catch (Exception e) { Fault.Fail(EditingFailure.HistoryTracking, PatcherLog.Reason(e, useBaseException: true) ?? ""); }
            };
            Manager.DidChange += handler;
        }
        // Key covering all native editor dirtiness inputs: load-upgrade flag, ChangeCount (edits/Undo/Redo), and CleanChangeCount (Save).
        internal string ChangeKey => MapEditorAccess.UpgradedOnLoad(MapEditor) + "|" + Manager.ChangeCount + "|" + MapEditorAccess.CleanChangeCount(MapEditor);
        // Tracks native edits separately from patch-only history and preserves unexplained count changes until Save.
        internal bool NativeDirty {
            get {
                var initialPending = nativeDirty.InitialDirtyPending;
                var dirty = nativeDirty.Observe(ChangeCount, MapEditorAccess.UpgradedOnLoad(MapEditor));
                if (initialPending && !nativeDirty.InitialDirtyPending) Session.AlignNativeCleanHistory();
                return dirty;
            }
        }
        internal void BeginHistoryExecution() { nativeDirty.BeginHistoryExecution(); Session.BeginHistoryExecution(); }
        internal void EndHistoryExecution(Exception error) { try { Session.EndHistoryExecution(error); } finally { nativeDirty.EndHistoryExecution(); } }
        internal void NativeSaved() => nativeDirty.Saved(ChangeCount);
        // Rebuild native title and Save button after dirty accounting changes.
        internal void RefreshChrome() {
            try {
                var controller = MapEditorController.Shared;
                var window = controller == null ? null : MapEditorAccess.WindowOf(controller);
                if (window != null) window.RefreshChrome();
            } catch (Exception e) { Fault.Fail(EditingFailure.ChromeRefresh, PatcherLog.Reason(e, useBaseException: true) ?? ""); }
        }
        public void Dispose() { Manager.DidChange -= handler; }
    }
}
