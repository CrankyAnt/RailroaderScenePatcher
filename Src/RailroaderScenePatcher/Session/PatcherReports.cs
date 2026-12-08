// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Session {
    // What the patcher reports about one load of a world: the status line, the diagnostics the window lists and the
    // rows in the game's Log window. A problem is reported once per load, by its key.
    internal sealed class PatcherReports {
        readonly Func<bool> inMapEditor;
        readonly HashSet<string> reported = new HashSet<string>();
        NativeRows rows;
        string loadId = NewLoadId();

        internal PatcherReports(Func<bool> inMapEditor) {
            this.inMapEditor = inMapEditor;
        }

        internal List<string> Diagnostics { get; } = new List<string>();
        internal string Status { get; set; } = "Initializing";
        // Identifies this load in the game's Log window and tells whether something was already logged for it.
        internal string LoadId => loadId;
        internal NativeRows Rows => rows ?? (rows = new NativeRows(new NativeRowOutput(() => loadId)));

        // Reports a problem to the status line, the diagnostics and the game's Log window, once per key and load.
        internal void Report(string key, string message, string originator = LoadedMod.PatcherId) {
            if (!FirstTime(key)) return;
            Diagnostics.Add(message);
            Status = message;
            Rows.Warning(key, originator, message);
        }

        // True the first time a key is seen in this load.
        internal bool FirstTime(string key) => reported.Add(key);

        internal void AddMapEditorDiagnostic(string message) {
            if (!inMapEditor() || Diagnostics.Contains(message)) return;
            Diagnostics.Add(message);
        }

        internal void FlushRows() => rows?.Flush();

        // Drops the rows that haven't reached the Log window.
        internal void AbandonRows() => rows?.Abandon();

        // Drops the waiting rows and forgets which rows this load already showed.
        internal void ReleaseRows() {
            rows?.Abandon();
            rows = null;
        }

        // The same world loads again: nothing reported for the previous load counts for the new one.
        internal void StartNewLoad() {
            ReleaseRows();
            reported.Clear();
            Diagnostics.Clear();
            loadId = NewLoadId();
        }

        static string NewLoadId() => Guid.NewGuid().ToString("N");
    }
}
