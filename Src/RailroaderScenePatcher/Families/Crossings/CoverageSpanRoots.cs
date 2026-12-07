// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Hosts the spans the patcher owns under one root per map scene, so they unload with the map without being saved.
    internal static class CoverageSpanRoots {
        static readonly Dictionary<Scene, GameObject> roots = new Dictionary<Scene, GameObject>();

        internal static GameObject OwnedRoot(Scene scene) => roots.TryGetValue(scene, out var root) && root != null ? root : null;

        internal static bool Owns(Component value) {
            return value != null && OwnedRoot(value.gameObject.scene) == value.transform.root.gameObject;
        }

        // The scene's root, created on first use; roots of unloaded scenes are forgotten then.
        internal static GameObject Root(Scene scene) {
            var root = OwnedRoot(scene);
            if (root != null) return root;
            var stale = roots
                .Where(pair => pair.Value == null)
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var gone in stale) roots.Remove(gone);
            root = new GameObject(InventoryPresentationState.CoverageRoot) { hideFlags = HideFlags.DontSave };
            SceneManager.MoveGameObjectToScene(root, scene);
            roots[scene] = root;
            return root;
        }
    }
}
