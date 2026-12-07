// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // One pass that compares a fresh discovery with the inventory entries: each entry must match exactly one current object.
    // Record and Conclude take the entries as the inventory holds them at that call.
    internal sealed class FreshnessComparison {
        readonly Dictionary<object, List<int>> byHandle;
        readonly int[] matches;
        readonly SceneObservation[] sameObjectObservations;

        internal FreshnessComparison(IReadOnlyList<SceneObservation> entries) {
            byHandle = IndexByHandle(entries);
            matches = new int[entries.Count];
            sameObjectObservations = new SceneObservation[entries.Count];
        }

        internal int Seen { get; private set; }

        // Counts one current observation; returns why it is stale when an entry now matches more than one object, else null.
        internal string Record(IReadOnlyList<SceneObservation> entries, SceneObservation current) {
            Seen++;
            if (!byHandle.TryGetValue(current.Handle, out var indices)) return null;
            string duplicate = null;
            foreach (var i in indices) {
                var entry = entries[i];
                if (SceneInventory.SameObject(entry, current)) sameObjectObservations[i] = current;
                if (!entry.Matches(current)) continue;
                matches[i]++;
                if (matches[i] > 1) duplicate ??= $"{entry.Identity.Label} matches {matches[i]} objects";
            }
            return duplicate;
        }

        // Fresh when every entry matched exactly one object; a changed pad binding is retried once when allowRetry is set.
        internal FreshnessVerdict Conclude(IReadOnlyList<SceneObservation> entries, bool allowRetry) {
            if (Seen != entries.Count) return FreshnessVerdict.Stale($"{Seen} observations instead of {entries.Count}");
            for (var i = 0; i < matches.Length; i++) {
                var count = matches[i];
                if (count == 1) continue;
                var expected = entries[i];
                if (count > 1) return FreshnessVerdict.Stale($"{expected.Identity.Label} is observed {count} times");
                var current = sameObjectObservations[i];
                // Confirm a different serialized pad binding with one new discovery.
                var padBindingChanged = current != null
                    && expected.Family == SceneFamilies.CrossingPad
                    && !TrackLocation.Same(expected.MarkerLocation, current.MarkerLocation);
                if (allowRetry && padBindingChanged) return FreshnessVerdict.TryAgain;
                return FreshnessVerdict.Stale(expected.Identity.Label + Change(expected, current, padBindingChanged));
            }
            return FreshnessVerdict.Fresh;
        }

        static string Change(SceneObservation expected, SceneObservation current, bool padBindingChanged) {
            if (current == null) return " changed or is missing";
            var difference = padBindingChanged ? current.Difference(expected) : expected.Difference(current);
            return $" changed ({difference})";
        }

        static Dictionary<object, List<int>> IndexByHandle(IReadOnlyList<SceneObservation> entries) {
            var index = new Dictionary<object, List<int>>(entries.Count, ByIdentity.Instance);
            for (var i = 0; i < entries.Count; i++) {
                var handle = entries[i].Handle;
                if (!index.TryGetValue(handle, out var list)) index[handle] = list = new List<int>(1);
                list.Add(i);
            }
            return index;
        }
    }

    // How a freshness comparison ended: fresh, stale with a reason, or worth one more discovery.
    internal readonly struct FreshnessVerdict {
        FreshnessVerdict(bool retry, string staleReason) {
            Retry = retry;
            StaleReason = staleReason;
        }

        internal static FreshnessVerdict Fresh => default;
        internal static FreshnessVerdict TryAgain => new FreshnessVerdict(true, null);

        internal bool Retry { get; }
        internal string StaleReason { get; }

        internal static FreshnessVerdict Stale(string reason) => new FreshnessVerdict(false, reason);
    }
}
