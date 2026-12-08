// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The debug log summary of the scene object checks.
    public static class SceneObjectChecks {
        public const int ListLimit = 30;

        // Collapses verdicts exceeding listLimit to counts so debug logs stay readable.
        public static IEnumerable<string> Summary(IEnumerable<KeyValuePair<string, string>> checks, int listLimit = ListLimit) {
            var all = (checks ?? Enumerable.Empty<KeyValuePair<string, string>>()).ToArray();
            yield return $"Checked {all.Length} candidate scene objects. Counts by result:";
            var verdicts = all
                .GroupBy(check => check.Value, StringComparer.Ordinal)
                .OrderByDescending(verdict => verdict.Count())
                .ThenBy(verdict => verdict.Key, StringComparer.Ordinal);
            foreach (var verdict in verdicts) {
                var count = verdict.Count();
                var objects = count == 1 ? "object" : "objects";
                yield return $"{count} {objects}: {verdict.Key}";
                if (count > listLimit) continue;
                foreach (var path in verdict.Select(check => check.Key).OrderBy(path => path, StringComparer.Ordinal)) {
                    yield return $"  {path}";
                }
            }
        }
    }
}
