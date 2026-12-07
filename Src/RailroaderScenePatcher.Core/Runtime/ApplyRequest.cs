// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Which modifications of a scene patch file one apply pass covers.
    internal enum ApplyRoute {
        // Every modification, after the world has loaded.
        All,
        // Only fixed placements of map spawn points, before a new game reads them.
        EarlySpawns,
        // Only the modification of one marker and what it depends on, before the game checks that marker.
        EarlyMarker
    }

    // What one apply pass over a scene patch file is asked to do.
    internal sealed class ApplyRequest {
        ApplyRequest(ApplyRoute route, string json, string scenePatchFileKey) {
            Route = route;
            Json = json;
            ScenePatchFileKey = scenePatchFileKey ?? throw new ArgumentNullException(nameof(scenePatchFileKey));
        }

        internal ApplyRoute Route { get; }
        internal string Json { get; }
        internal string ScenePatchFileKey { get; }
        // Set for an edit: each edited modification applies only to the object it was inspected on.
        internal IReadOnlyDictionary<string, InspectedTarget> InspectedTargets { get; private set; }
        // Retries the modifications that already failed during this load, while respecting cleanup guards.
        internal bool RetryFailures { get; private set; }
        // Per marker ID that another scene patch file also declares: the refusal for a modification that declares it.
        // Null leaves it to the pass to find the conflicts.
        internal IReadOnlyDictionary<string, string> MarkerConflicts { get; private set; }
        // The early marker route only: the marker, the game's marker object when known, and what other mods target.
        internal TargetIdentity Marker { get; private set; }
        internal object NativeTarget { get; private set; }
        internal IEnumerable<(string Scene, string Path)> OtherTargets { get; private set; }

        internal static ApplyRequest All(
            string json, string scenePatchFileKey, IReadOnlyDictionary<string, InspectedTarget> inspectedTargets = null,
            bool retryFailures = false, IReadOnlyDictionary<string, string> markerConflicts = null) {
            return new ApplyRequest(ApplyRoute.All, json, scenePatchFileKey) {
                InspectedTargets = inspectedTargets,
                RetryFailures = retryFailures,
                MarkerConflicts = markerConflicts
            };
        }

        internal static ApplyRequest EarlySpawns(string json, string scenePatchFileKey) =>
            new ApplyRequest(ApplyRoute.EarlySpawns, json, scenePatchFileKey);

        internal static ApplyRequest EarlyMarker(
            string json, string scenePatchFileKey, TargetIdentity marker, object nativeTarget,
            IReadOnlyDictionary<string, string> markerConflicts, IEnumerable<(string Scene, string Path)> otherTargets) {
            return new ApplyRequest(ApplyRoute.EarlyMarker, json, scenePatchFileKey) {
                MarkerConflicts = markerConflicts,
                Marker = marker,
                NativeTarget = nativeTarget,
                OtherTargets = otherTargets
            };
        }
    }
}
