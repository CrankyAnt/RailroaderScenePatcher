// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The target key of a scene object: its marker ID and its map position (x, z), which tell objects on one path
    // apart. The key is read the first time the object is resolved or listed and kept, so it is the key from before
    // any modification moved the object.
    internal static class TargetKeyCache {
        static readonly ConditionalWeakTable<GameObject, TargetKey> keys = new ConditionalWeakTable<GameObject, TargetKey>();

        // Null for anything but a game object or component, and for an object whose key can't be read.
        internal static TargetKey Of(object handle) {
            var go = handle as GameObject ?? (handle as Component)?.gameObject;
            if (go == null) return null;
            if (keys.TryGetValue(go, out var known)) return known;
            TargetKey read;
            try {
                read = Read(go);
            } catch (Exception e) when (!(e is OutOfMemoryException)) {
                PatcherLog.Debug(
                    $"Couldn't read the target key for {SceneHierarchy.Label(go)}: {PatcherLog.Reason(e, useBaseException: true)}");
                return null;
            }
            if (read == null) return null;
            keys.Add(go, read);
            return read;
        }

        // The key when it was read before; this never reads it.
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
