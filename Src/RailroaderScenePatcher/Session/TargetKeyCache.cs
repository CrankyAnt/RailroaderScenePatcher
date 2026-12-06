// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Caches initial TargetKeys (marker ID and map x/z) on first resolution/listing before any mod edits move the object.
    internal static class TargetKeyCache {
        static readonly ConditionalWeakTable<GameObject, TargetKey> keys = new ConditionalWeakTable<GameObject, TargetKey>();
        internal static TargetKey Of(object handle) {
            var go = handle as GameObject ?? (handle as Component)?.gameObject;
            if (go == null) return null;
            if (keys.TryGetValue(go, out var known)) return known;
            TargetKey read;
            try { read = Read(go); }
            catch (Exception e) when (!(e is OutOfMemoryException)) {
                PatcherLog.Debug("Couldn't read the target key for " + go.scene.name + "/" + SceneHierarchy.PathOf(go.transform) + ": " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
            if (read == null) return null;
            keys.Add(go, read);
            return read;
        }
        // Query already-cached key without triggering a read.
        internal static TargetKey Known(GameObject go) => go != null && keys.TryGetValue(go, out var known) ? known : null;
        static TargetKey Read(GameObject go) {
            string markerId = null;
            var marker = go.GetComponent<Track.TrackMarker>();
            if (marker != null) markerId = marker.id;
            var map = NativeInventory.MapPosition(go.transform);
            if (Single.IsNaN(map.x) || Single.IsNaN(map.z) || Single.IsInfinity(map.x) || Single.IsInfinity(map.z)) return null;
            return new TargetKey(String.IsNullOrEmpty(markerId) ? null : markerId, new double[] { map.x, map.z });
        }
    }
}
