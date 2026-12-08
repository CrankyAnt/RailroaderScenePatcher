// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Core;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session {
    // The Map Editor's Undo and Redo history as the editing session reads it and adds steps to it.
    internal sealed class NativeHistory : INativeHistory, INativeHistoryActions {
        readonly UndoManager manager;

        internal NativeHistory(UndoManager manager) {
            this.manager = manager ?? throw new MissingMemberException("Native undo history members unavailable");
            MapEditorAccess.RequireUndoStacks(manager);
            // Reading every group's actions now fails the attachment when this game build keeps them differently.
            foreach (var group in UndoGroups.Concat(RedoGroups)) GroupActions(group);
        }

        public IReadOnlyList<object> UndoGroups => MapEditorAccess.OldestUndoGroups(manager);
        public IReadOnlyList<object> RedoGroups => MapEditorAccess.OldestRedoGroups(manager);

        public IReadOnlyList<Action> GroupActions(object group) => MapEditorAccess.UndoGroupActions(group);

        public void Register(Action inverse, string name) => manager.RegisterUndo(inverse, name);
    }
}
