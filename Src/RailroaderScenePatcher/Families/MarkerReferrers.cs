// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;
using ReferenceObserver = System.Action<object, RailroaderScenePatcher.Core.Editing.ReferenceField, object, System.Exception>;

namespace RailroaderScenePatcher.Families {
    // Finds the serialized fields of scene components that point at a track marker.
    internal static class MarkerReferrers {
        internal static ReferenceScan Scan(IEnumerable<MonoBehaviour> owners, ReferenceObserver observe = null) {
            var walk = Walk(observe);
            foreach (var owner in owners) walk.Add(owner);
            return walk.Finish();
        }

        internal static ReferenceScan.Walk Walk(ReferenceObserver observe = null) =>
            ReferenceScan.Begin(TrackMarkerAccess.ReferenceFields, IsMarker, Describe, observe);

        internal static string Describe(object owner) {
            if (owner is Component c && c != null) return $"{c.GetType().FullName} on {SceneHierarchy.PathOf(c.transform)}";
            return Convert.ToString(owner);
        }

        static bool IsMarker(object item) => item is TrackMarker m && m != null;
    }
}
