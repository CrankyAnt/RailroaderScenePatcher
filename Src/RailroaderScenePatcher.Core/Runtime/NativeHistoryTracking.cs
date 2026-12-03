// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime {
    // Optional checked history capability. Group actions distinguish native work from
    // patcher callbacks without relying on menu names or the native change count.
    public interface INativeHistoryActions {
        IReadOnlyList<Action> GroupActions(object group);
    }

    internal sealed class NativeOnlyHistory : INativeHistory {
        readonly INativeHistory history;
        readonly INativeHistoryActions actions;
        readonly Func<Action, bool> isPatcherAction;
        internal NativeOnlyHistory(INativeHistory history, Func<Action, bool> isPatcherAction) {
            this.history = history;
            actions = history as INativeHistoryActions ?? throw new ArgumentException("History action inspection unavailable", nameof(history));
            this.isPatcherAction = isPatcherAction;
        }
        // Mixed groups retain their native identity; only groups containing exclusively
        // this session's patcher actions disappear from native persistence accounting.
        IReadOnlyList<object> NativeGroups(IReadOnlyList<object> groups) => groups
            .Where(group => actions.GroupActions(group).Any(action => !isPatcherAction(action))).ToArray();
        public IReadOnlyList<object> UndoGroups => NativeGroups(history.UndoGroups);
        public IReadOnlyList<object> RedoGroups => NativeGroups(history.RedoGroups);
        public void Register(Action inverse, string name) => history.Register(inverse, name);
    }

    // Remembers count changes that cannot be attributed to patch-only history.
    public sealed class NativeDirtyTracker {
        readonly INativeHistory history;
        object[] undo;
        int count;
        bool dirty;
        bool initialDirty, executing;
        readonly int cleanCount;
        public bool InitialDirtyPending => initialDirty;

        public NativeDirtyTracker(INativeHistory history, int count, bool initiallyDirty, int cleanCount) {
            this.history = history;
            if (!(history is INativeHistoryActions)) throw new ArgumentException("History action inspection unavailable", nameof(history));
            this.count = count;
            initialDirty = initiallyDirty;
            this.cleanCount = cleanCount;
            undo = history.UndoGroups.ToArray();
        }
        public void BeginHistoryExecution() { executing = true; }
        public void EndHistoryExecution() { executing = false; }
        public bool Observe(int currentCount, bool upgraded) {
            if (executing) return initialDirty || dirty || upgraded;
            var current = history.UndoGroups.ToArray();
            // Grouped work is tracked by the session's history identity. Any count
            // movement beyond its stack-depth change represents ungrouped work.
            var pruned = current.Length == 0 ? 0 : Array.IndexOf(undo, current[0]);
            if (pruned < 0) pruned = 0;
            if (currentCount - count != current.Length - undo.Length + pruned) dirty = true;
            if (currentCount == cleanCount) initialDirty = false;
            undo = current;
            count = currentCount;
            return initialDirty || dirty || upgraded;
        }
        public void Saved(int currentCount) { count = currentCount; undo = history.UndoGroups.ToArray(); dirty = false; initialDirty = false; }
    }
}
