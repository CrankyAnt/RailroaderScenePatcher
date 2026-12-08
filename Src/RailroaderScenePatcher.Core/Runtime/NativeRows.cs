// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    // Before the game's message collector runs, native rows only write to its file log and aren't shown to the player.
    public interface INativeRowOutput {
        bool Ready { get; }
        void Warning(string originator, string message, string key);
        void Notice(string originator, string message, string key);
    }

    // Delivered rows are logged by the game; undeliverable rows fall back once to player-mode PatcherLog on failure or Abandon.
    public sealed class NativeRows {
        sealed class Row {
            internal string Key, Originator, Message, Load;
            internal bool Notice;
        }
        static string In(Row row) => row.Load == null ? "" : row.Load + ": ";
        readonly INativeRowOutput output;
        readonly List<Row> pending = new List<Row>();
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        public NativeRows(INativeRowOutput output) { this.output = output ?? throw new ArgumentNullException(nameof(output)); }
        // Deduplicate warnings by key per load; notices replace an earlier pending notice with the same key.
        public void Warning(string key, string originator, string message) => Add(key, originator, message, false);
        public void Notice(string key, string originator, string message) {
            var waiting = pending.FirstOrDefault(r => r.Notice && r.Key == key);
            if (waiting == null) {
                Add(key, originator, message, true, true);
                return;
            }
            waiting.Originator = originator;
            waiting.Message = message;
            Flush();
        }
        void Add(string key, string originator, string message, bool notice, bool replace = false) {
            if (!replace && !seen.Add("w/" + key)) return;
            pending.Add(new Row { Key = key, Originator = originator, Message = message, Notice = notice, Load = LoadAttempt.Current });
            Flush();
        }
        public void Flush() {
            bool ready;
            try {
                ready = output.Ready;
            } catch {
                ready = false;
            }
            if (!ready) return;
            while (pending.Count != 0) {
                var row = pending[0];
                try {
                    if (row.Notice) output.Notice(row.Originator, row.Message, row.Key);
                    else output.Warning(row.Originator, row.Message, row.Key);
                } catch (Exception e) {
                    PatcherLog.Debug(() => $"{In(row)}Couldn't show a message in the Log window. Row {row.Key} from {row.Originator}: {e}");
                    Abandon();
                    return;
                }
                pending.RemoveAt(0);
            }
        }
        public void Abandon() {
            var rows = pending.ToArray();
            pending.Clear();
            foreach (var row in rows) {
                var warning = $"{In(row)}Couldn't show a message in the Log window: {row.Originator}: {row.Message}";
                if (!warning.EndsWith(PatcherLog.ReportToAuthor, StringComparison.Ordinal)) warning += " " + PatcherLog.ReportToAuthor;
                PatcherLog.Warning(warning);
            }
        }
    }
}
