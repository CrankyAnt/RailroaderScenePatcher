// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace RailroaderScenePatcher.Core.Editing {
    // Where a remembered history state is now. Pruned past states still count as Stands.
    public enum HistoryStep { Stands, Undone, Discarded }

    // Gives every state of the native history a number of its own, so two states are told apart when the native
    // change counts alone cannot: an Undo followed by a new edit has the same count as before, but is another state.
    internal sealed class HistoryIdentity {
        sealed class Token {
            internal long Value;
        }

        readonly ConditionalWeakTable<object, Token> tokens = new ConditionalWeakTable<object, Token>();
        readonly INativeHistory history;
        // The undo and redo stacks at the last observation, oldest group first.
        List<long> undoStates = new List<long>();
        List<long> redoStates = new List<long>();
        readonly HashSet<long> discarded = new HashSet<long>();
        long next;
        // The state below the oldest undo group.
        long floor;
        // The stack tops and sizes when an Undo or Redo began.
        long undoTopAtBegin;
        long redoTopAtBegin;
        int undoCountAtBegin;
        int redoCountAtBegin;
        bool executing;

        internal HistoryIdentity(INativeHistory history) {
            this.history = history;
            floor = ++next;
            Observe();
        }

        internal long Current {
            get {
                Observe();
                return undoStates.Count == 0 ? floor : undoStates[undoStates.Count - 1];
            }
        }

        internal void Observe() {
            if (executing) return;
            var undo = history.UndoGroups.Select(TokenFor).ToList();
            MoveFloor(undo);
            undoStates = undo;
            var redo = history.RedoGroups.Select(TokenFor).ToList();
            foreach (var gone in redoStates) {
                var left = !redo.Contains(gone) && !undo.Contains(gone);
                if (left) discarded.Add(gone);
            }
            redoStates = redo;
        }

        internal HistoryStep StepOf(long state) {
            Observe();
            if (undoStates.Contains(state)) return HistoryStep.Stands;
            if (redoStates.Contains(state)) return HistoryStep.Undone;
            return discarded.Contains(state) ? HistoryStep.Discarded : HistoryStep.Stands;
        }

        internal void Begin() {
            Observe();
            executing = true;
            undoCountAtBegin = history.UndoGroups.Count;
            redoCountAtBegin = history.RedoGroups.Count;
            undoTopAtBegin = undoCountAtBegin == 0 ? 0 : TokenFor(Top(history.UndoGroups));
            redoTopAtBegin = redoCountAtBegin == 0 ? 0 : TokenFor(Top(history.RedoGroups));
        }

        internal void End(bool failed) {
            if (!executing) return;
            executing = false;
            if (!failed) KeepStateOfMovedGroup();
            Observe();
        }

        // Moves the floor when the state below the undo stack is no longer the one last observed.
        void MoveFloor(List<long> undo) {
            if (undoStates.Count == 0) return;
            if (undo.Count == 0) {
                // Only an Undo of the single remaining group reaches the state below the stack.
                var undidOnlyGroup = undoStates.Count == 1 && history.RedoGroups.Any(group => TokenFor(group) == undoStates[0]);
                if (!undidOnlyGroup) floor = ++next;
                return;
            }
            if (undo[0] == undoStates[0]) return;
            // Oldest groups were pruned; floor becomes the newest pruned state.
            var kept = undoStates.IndexOf(undo[0]);
            floor = kept > 0 ? undoStates[kept - 1] : ++next;
        }

        // Native Undo and Redo replace a group with a new one on the other stack; the new group keeps the state number
        // of the group it replaces, so the state after Undo then Redo is the state before both.
        void KeepStateOfMovedGroup() {
            var undo = history.UndoGroups;
            var redo = history.RedoGroups;
            var undid = undo.Count < undoCountAtBegin && redo.Count > redoCountAtBegin;
            var redid = redo.Count < redoCountAtBegin && undo.Count > undoCountAtBegin;
            if (undid) {
                Assign(Top(redo), undoTopAtBegin);
            } else if (redid) {
                Assign(Top(undo), redoTopAtBegin);
            }
        }

        long TokenFor(object group) => tokens.GetValue(group, _ => new Token { Value = ++next }).Value;

        static object Top(IReadOnlyList<object> groups) => groups.Count == 0 ? null : groups[groups.Count - 1];

        void Assign(object group, long value) {
            tokens.Remove(group);
            tokens.Add(group, new Token { Value = value });
        }
    }
}
