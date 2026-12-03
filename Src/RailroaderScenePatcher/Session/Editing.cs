// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Core;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session {
    // The native map editor's own undo manager, read through the internal members this capability checks.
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

    // One attached native map editor: its session, history and files.
    internal sealed class MapEditorAttachment : IDisposable {
        internal readonly MapEditor MapEditor;
        internal readonly UndoManager Manager;
        internal readonly PatchEditingSession Session;
        internal readonly string PatchPath;
        // The window's red line for this native map editor: a patcher failure, also written once as a player error, or
        // the refusal of an editing action.
        internal readonly EditingFault Fault = new EditingFault();
        internal Action VersionChanged = () => { };
        internal Action<string> SaveRefused = _ => { };
        // The scene patch file the Save and history lines are about: the edited mod's identifier, as the load lines name it.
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
            // The native controller rebuilds the title and Save button on this notification before this handler accounts for
            // the change, so a patch-only edit refreshes them again. Undo and Redo refresh once their history identity settled.
            Session.OutstandingMayHaveChanged = RefreshChrome;
            handler = () => {
                try { Session.HistoryChanged(); var ignored = NativeDirty; }
                catch (Exception e) { Fault.Fail(EditingFailure.HistoryTracking, PatcherLog.Reason(e, useBaseException: true)); }
            };
            Manager.DidChange += handler;
        }
        // The native map editor values every change of the outstanding work passes through: an edit, Undo and Redo move the change
        // count, a completed Save moves the clean count.
        internal string ChangeKey => MapEditorAccess.UpgradedOnLoad(MapEditor) + "|" + Manager.ChangeCount + "|" + MapEditorAccess.CleanChangeCount(MapEditor);
        // Tracks native work separately from patch-only history and retains unexplained count changes until Save.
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
        // The native title and Save button read the dirty state when they are built; rebuild them after the accounting changed.
        internal void RefreshChrome() {
            try {
                var controller = MapEditorController.Shared;
                var window = controller == null ? null : MapEditorAccess.WindowOf(controller);
                if (window != null) window.RefreshChrome();
            } catch (Exception e) { Fault.Fail(EditingFailure.ChromeRefresh, PatcherLog.Reason(e, useBaseException: true)); }
        }
        public void Dispose() { Manager.DidChange -= handler; }
    }
}
