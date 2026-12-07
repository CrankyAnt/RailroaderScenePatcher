// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Editing {
    // The writes one Save completed and the writes it left outstanding.
    public sealed class SaveReport {
        internal SaveReport(IEnumerable<string> completed, IEnumerable<string> outstanding, string error) {
            Completed = completed.ToArray();
            Outstanding = outstanding.ToArray();
            Error = error;
        }

        public IReadOnlyList<string> Completed { get; }
        public IReadOnlyList<string> Outstanding { get; }
        public string Error { get; }

        public string WriteStatus =>
            $"Completed writes: {CompletedList(Completed)}. Outstanding: {DisplayList(Outstanding)}. Edits remain in memory.";

        internal static string CompletedList(IReadOnlyCollection<string> completed) =>
            completed.Count == 0 ? "none" : DisplayList(completed);

        internal static string DisplayList(IEnumerable<string> items) =>
            String.Join(", ", items.Select(PatchEditingSession.DisplayItem));
    }
}
