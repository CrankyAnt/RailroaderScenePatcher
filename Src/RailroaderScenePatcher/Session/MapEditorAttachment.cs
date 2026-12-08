// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Core;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session {
    // The patcher's hold on one open Map Editor: the editing session on the edited mod's scene patch file, tied to
    // the Map Editor's own Undo history and to its account of unsaved work. It lives until the Map Editor closes.
    internal sealed class MapEditorAttachment : IDisposable {
        internal readonly MapEditor MapEditor;
        internal readonly UndoManager Manager;
        internal readonly PatchEditingSession Session;
        internal readonly string PatchPath;
        internal readonly EditingFault Fault = new EditingFault();
        internal Action VersionChanged = () => { };
        internal Action<string> SaveRefused = _ => { };

        readonly Action historyChanged;
        readonly NativeDirtyTracker nativeDirty;

        internal MapEditorAttachment(PatchEngine engine, MapEditor mapEditor) {
            MapEditor = mapEditor ?? throw new ArgumentNullException(nameof(mapEditor));
            Manager = mapEditor.UndoManager ?? throw new MissingMemberException("Native undo manager unavailable");
            MapEditorAccess.RequireMapEditorDirtyFields();
            var cleanCount = MapEditorAccess.CleanChangeCount(MapEditor);
            // Read now, so a game build without this field fails the attachment and not a later frame.
            _ = MapEditorAccess.UpgradedOnLoad(MapEditor);
            var storage = ModScenePatchFiles.ActiveStorage();
            PatchPath = storage.PatchPath;
            var history = new NativeHistory(Manager);
            Session = new PatchEditingSession(engine, history, storage, ModScenePatchFiles.PatcherId, ModScenePatchFiles.EditedModId());
            nativeDirty = new NativeDirtyTracker(history, ChangeCount, ChangeCount != cleanCount, cleanCount);
            // The Map Editor rebuilds its title and Save button before historyChanged runs, so an edit of the scene
            // patch file alone, an Undo or a Redo refreshes them afterward.
            Session.OutstandingMayHaveChanged = RefreshChrome;
            historyChanged = () => {
                try {
                    Session.History.Changed();
                    var ignored = NativeDirty;
                } catch (Exception e) {
                    Fault.Fail(EditingFailure.HistoryTracking, PatcherLog.Reason(e, useBaseException: true));
                }
            };
            Manager.DidChange += historyChanged;
        }

        internal string FileLabel => "[" + Session.ScenePatchFileKey + "] scene patch file";

        // Changes with everything that decides whether the Map Editor has unsaved work: the upgrade on load, the
        // change count (edits, Undo and Redo) and the change count at the last Save.
        internal string ChangeKey =>
            $"{MapEditorAccess.UpgradedOnLoad(MapEditor)}|{Manager.ChangeCount}|{MapEditorAccess.CleanChangeCount(MapEditor)}";

        int ChangeCount => Manager.ChangeCount;

        // True while the Map Editor's own data has unsaved changes. Edits of the scene patch file alone don't count,
        // and a change of the count that no known step explains counts until Save.
        internal bool NativeDirty {
            get {
                var initialPending = nativeDirty.InitialDirtyPending;
                var dirty = nativeDirty.Observe(ChangeCount, MapEditorAccess.UpgradedOnLoad(MapEditor));
                if (initialPending && !nativeDirty.InitialDirtyPending) Session.History.AlignNativeClean();
                return dirty;
            }
        }

        // What is still to save, as one text.
        internal string Outstanding() {
            var list = Session.Saving.Outstanding(NativeDirty);
            return list.Count == 0 ? "none" : String.Join(", ", list.Select(PatchEditingSession.DisplayItem));
        }

        internal void BeginHistoryExecution() {
            nativeDirty.BeginHistoryExecution();
            Session.History.BeginExecution();
        }

        internal void EndHistoryExecution(Exception error) {
            try {
                Session.History.EndExecution(error);
            } finally {
                nativeDirty.EndHistoryExecution();
            }
        }

        internal void NativeSaved() => nativeDirty.Saved(ChangeCount);

        // Rebuilds the Map Editor's title and Save button after the account of unsaved work changed.
        internal void RefreshChrome() {
            try {
                var controller = MapEditorController.Shared;
                var window = controller == null ? null : MapEditorAccess.WindowOf(controller);
                if (window != null) window.RefreshChrome();
            } catch (Exception e) {
                Fault.Fail(EditingFailure.ChromeRefresh, PatcherLog.Reason(e, useBaseException: true));
            }
        }

        public void Dispose() => Manager.DidChange -= historyChanged;
    }
}
