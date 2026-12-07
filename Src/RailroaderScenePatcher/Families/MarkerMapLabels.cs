// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Map;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The map labels under a marker that the map registered, and the track group the map dims each one by.
    internal static class MarkerMapLabels {
        internal static void Refresh(object marker) {
            var builder = MapBuilder.Shared;
            foreach (var label in Registered(marker).ToArray()) {
                builder.Remove(label);
                builder.Add(label);
            }
        }

        internal static string Problem(object marker) {
            var builder = MapBuilder.Shared;
            if (builder == null) return null;
            var registered = UiAccess.MapLabels(builder);
            foreach (var label in Registered(marker)) {
                registered.TryGetValue(label, out var cached);
                var current = UiAccess.TrackGroupIdFor(label);
                if (cached == current) continue;
                var path = SceneHierarchy.PathOf(label.transform);
                return $"the map label {path} is dimmed by track group {cached ?? "none"} instead of {current ?? "none"}";
            }
            return null;
        }

        static IEnumerable<MapLabel> Registered(object marker) {
            var builder = MapBuilder.Shared;
            if (builder == null) return Enumerable.Empty<MapLabel>();
            var registered = UiAccess.MapLabels(builder);
            return ((GameObject)marker)
                .GetComponentsInChildren<MapLabel>(true)
                .Where(l => l != null && registered.ContainsKey(l));
        }
    }
}
