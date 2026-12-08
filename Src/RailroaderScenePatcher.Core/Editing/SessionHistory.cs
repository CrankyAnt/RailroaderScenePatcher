// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // The editing session's side of the Map Editor's Undo and Redo history: registers the steps of scene patch edits,
    // and tells whether the history stands where the last Save left it.
    internal sealed class SessionHistory {
        readonly PatchEditingSession session;
        readonly INativeHistory history;
        // Numbers the states of the whole history.
        readonly HistoryIdentity states;
        // Numbers the states that native map edits alone make; null when the history can't tell its steps apart.
        readonly HistoryIdentity nativeStates;
        // The steps this session registered, to tell them from native map edits.
        readonly ConditionalWeakTable<Action, object> patchActions = new ConditionalWeakTable<Action, object>();
        long savedState;
        long savedNativeState;
        bool executing;
        // The native history was declared clean during an Undo or Redo; that takes effect when the Undo or Redo ends.
        bool alignNativeCleanPending;

        internal SessionHistory(PatchEditingSession session, INativeHistory history) {
            this.session = session;
            this.history = history;
            states = new HistoryIdentity(history);
            savedState = states.Current;
            if (!(history is INativeHistoryActions)) return;
            nativeStates = new HistoryIdentity(new NativeOnlyHistory(history, action => patchActions.TryGetValue(action, out _)));
            savedNativeState = nativeStates.Current;
        }

        internal long Current => states.Current;

        // Set when native Undo or Redo threw, leaving an open partial group.
        internal string Unrecovered { get; private set; }

        internal bool ChangedSinceSave => states.Current != savedState;

        // True when native map data changed since the last Save; without native step tracking, any step counts.
        internal bool NativeChangedSinceSave =>
            nativeStates == null ? ChangedSinceSave : nativeStates.Current != savedNativeState;

        internal HistoryStep StepOf(long state) => states.StepOf(state);

        // Registers a step of a scene patch edit. A removal that is being gathered into one step takes it instead.
        internal void Register(Action action, string name) {
            if (session.Cleanup.TryCaptureAction(action)) return;
            patchActions.Add(action, new object());
            history.Register(action, name);
        }

        // Registers the step of an edit to one modification. Its replay gets the file version and import generations
        // of now, so the step can tell later that a file version choice or an import discarded the edit.
        internal void RecordStep(string name, string key, Action<int, int> replay) {
            var generation = session.VersionRecovery.VersionGeneration;
            var keyGeneration = session.Imports.KeyGeneration(key);
            session.Imports.RecordStepKey(key);
            Register(() => replay(generation, keyGeneration), name);
        }

        // True when a file version choice or an import discarded the edit that a step with these generations made.
        internal bool Superseded(string key, int generation, int keyGeneration) =>
            generation != session.VersionRecovery.VersionGeneration || keyGeneration != session.Imports.KeyGeneration(key);

        internal void BeginExecution() {
            executing = true;
            states.Begin();
            nativeStates?.Begin();
        }

        internal void EndExecution(Exception error) {
            var failed = error != null;
            states.End(failed);
            nativeStates?.End(failed);
            executing = false;
            if (alignNativeCleanPending && !failed) AlignNativeClean();
            alignNativeCleanPending = false;
            if (!failed) return;
            Unrecovered = $"Undo or Redo stopped on an error: {PatcherLog.Reason(error)}."
                + " Undo history couldn't be recovered; further edits might not be recorded."
                + " Save still writes the current changes. Reload the Map Editor to clear its unsaved status.";
            session.IncompleteOperation = Unrecovered;
        }

        internal void Changed() {
            states.Observe();
            nativeStates?.Observe();
            if (!executing) session.OutstandingMayHaveChanged?.Invoke();
        }

        // Takes the native history as it stands for the saved state.
        internal void AlignNativeClean() {
            if (executing) {
                alignNativeCleanPending = true;
            } else if (nativeStates != null) {
                savedNativeState = nativeStates.Current;
            }
        }

        internal void MarkSaved() {
            savedState = states.Current;
            if (nativeStates != null) savedNativeState = nativeStates.Current;
        }
    }
}
