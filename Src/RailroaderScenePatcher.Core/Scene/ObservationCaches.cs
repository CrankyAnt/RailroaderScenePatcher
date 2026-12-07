// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // What the outliner reads per observation, started afresh with each loaded world and kept across its snapshots.
    // Keyed by observation reference: an edit replaces the observation, so an entry never goes stale. Every cache is
    // null before the first world is prepared and after a reset.
    internal static class ObservationCaches {
        internal static Dictionary<SceneObservation, double[]> Measured { get; private set; }
        internal static Dictionary<SceneObservation, double[]> Placed { get; private set; }
        internal static Dictionary<SceneObservation, ScenePlace> Places { get; private set; }
        internal static Dictionary<SceneObservation, SceneClass> Classes { get; private set; }
        internal static Dictionary<SceneObservation, string> SearchTags { get; private set; }

        internal static void Start() {
            Places = new Dictionary<SceneObservation, ScenePlace>();
            Measured = new Dictionary<SceneObservation, double[]>();
            Placed = new Dictionary<SceneObservation, double[]>();
            Classes = new Dictionary<SceneObservation, SceneClass>();
            SearchTags = new Dictionary<SceneObservation, string>();
        }

        internal static void Reset() {
            Places = null;
            Measured = null;
            Placed = null;
            Classes = null;
            SearchTags = null;
        }

        // Prunes the keys of replaced observations once they pass the slack beyond the snapshot's entries.
        internal static void Trim(IReadOnlyList<SceneObservation> entries) {
            if (Measured.Count <= entries.Count * 2 + 500) return;
            var live = new HashSet<SceneObservation>(entries);
            foreach (var cache in new IDictionary[] { Measured, Placed, Places, Classes, SearchTags }) {
                var stale = cache.Keys
                    .Cast<SceneObservation>()
                    .Where(key => !live.Contains(key))
                    .ToArray();
                foreach (var key in stale) cache.Remove(key);
            }
        }
    }
}
