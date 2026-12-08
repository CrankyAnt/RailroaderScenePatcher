// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The group range, and the largest set of parts that lie within it of each other.
    public static class GroupRange {
        // 373 m = diagonal of a 1920 x 1080 view looking straight down from 250 m strategy camera orbit distance.
        const double Range = 373.0;

        public static bool WithinGroupRange(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a == null || b == null) return false;
            var x = a[0] - b[0];
            var y = a[1] - b[1];
            var z = a[2] - b[2];
            return x * x + y * y + z * z <= Range * Range;
        }

        // The located parts that all lie within the group range of each other: every located part when they all do, else the
        // largest such set, the first in hierarchy order on a tie.
        public static ISet<IHierarchyNode> GroupMembers(
            IReadOnlyList<IHierarchyNode> parts,
            Func<IHierarchyNode, IReadOnlyList<double>> mapPosition) {
            var positions = parts.Select(mapPosition).ToArray();
            var located = Enumerable.Range(0, parts.Count).Where(i => positions[i] != null).ToArray();
            var near = NearPairs(positions, located, out var allNear);
            var members = allNear ? located : LargestNearSet(near, located);
            return new HashSet<IHierarchyNode>(members.Select(i => parts[i]));
        }

        static bool[,] NearPairs(IReadOnlyList<double>[] positions, int[] located, out bool allNear) {
            var near = new bool[positions.Length, positions.Length];
            allNear = true;
            for (var i = 0; i < located.Length; i++) {
                for (var j = 0; j < i; j++) {
                    var a = located[i];
                    var b = located[j];
                    near[a, b] = near[b, a] = WithinGroupRange(positions[a], positions[b]);
                    allNear &= near[a, b];
                }
            }
            return near;
        }

        // Branch and bound: each branch adds parts in hierarchy order, and the first maximum is the tie winner.
        static int[] LargestNearSet(bool[,] near, int[] located) {
            var chosen = new List<int>();
            var best = Array.Empty<int>();
            void Search(IReadOnlyList<int> candidates) {
                if (chosen.Count > best.Length) best = chosen.ToArray();
                if (chosen.Count + candidates.Count <= best.Length) return;
                if (chosen.Count + BucketCount(near, candidates) <= best.Length) return;
                for (var i = 0; i < candidates.Count && chosen.Count + candidates.Count - i > best.Length; i++) {
                    var candidate = candidates[i];
                    chosen.Add(candidate);
                    var laterInRange = candidates
                        .Skip(i + 1)
                        .Where(other => near[candidate, other])
                        .ToArray();
                    Search(laterInRange);
                    chosen.RemoveAt(chosen.Count - 1);
                }
            }
            Search(located);
            return best;
        }

        // Parts in one bucket are mutually out of range, so any answer can take at most one per bucket.
        static int BucketCount(bool[,] near, IReadOnlyList<int> candidates) {
            var buckets = new List<List<int>>();
            foreach (var candidate in candidates) {
                var bucket = buckets.FirstOrDefault(held => held.All(other => !near[candidate, other]));
                if (bucket == null) {
                    bucket = new List<int>();
                    buckets.Add(bucket);
                }
                bucket.Add(candidate);
            }
            return buckets.Count;
        }
    }
}
