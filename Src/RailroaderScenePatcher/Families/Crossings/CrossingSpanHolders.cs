// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using Track;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Which crossing controller holds each detection span. The index is rebuilt after discovery, scene changes and
    // coverage edits (Invalidate).
    internal static class CrossingSpanHolders {
        static Dictionary<Component, GameObject> holders;
        static ulong holdersScenes;

        internal static void Invalidate() {
            holders = null;
        }

        internal static GameObject HolderOf(Component heldSpan) {
            if (CrossingDeviceWorld.Unavailable != null || heldSpan == null) return null;
            var scenes = SceneSignature();
            if (holders == null || holdersScenes != scenes) {
                holders = Index();
                holdersScenes = scenes;
            }
            return holders.TryGetValue(heldSpan, out var holder) && holder != null ? holder : null;
        }

        // The first controller by instance ID claims a span that several controllers hold.
        static Dictionary<Component, GameObject> Index() {
            var found = new Dictionary<Component, GameObject>();
            var controllers = Resources.FindObjectsOfTypeAll<GradeCrossingController>()
                .Where(c => c != null && SceneHierarchy.Loaded(c.gameObject))
                .OrderBy(c => c.GetInstanceID());
            foreach (var owner in controllers) {
                if (owner.circuitSets == null) continue;
                foreach (var set in owner.circuitSets) {
                    if (set == null) continue;
                    Claim(found, set.approachA, owner.gameObject);
                    Claim(found, set.island, owner.gameObject);
                    Claim(found, set.approachB, owner.gameObject);
                }
            }
            return found;
        }

        static void Claim(Dictionary<Component, GameObject> found, TrackSpan span, GameObject owner) {
            if (span != null && !found.ContainsKey(span)) found[span] = owner;
        }

        // FNV-1a over the handle and loaded state of every scene.
        static ulong SceneSignature() {
            ulong hash = 14695981039346656037UL;
            for (var i = 0; i < SceneManager.sceneCount; i++) {
                var scene = SceneManager.GetSceneAt(i);
                hash = (hash ^ (uint)scene.handle) * 1099511628211UL;
                hash = (hash ^ (scene.isLoaded ? 1U : 0U)) * 1099511628211UL;
            }
            return hash;
        }
    }
}
