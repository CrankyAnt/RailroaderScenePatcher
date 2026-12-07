// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RailroaderScenePatcher.Families {
    // Tells whether the loaded World roots changed since the last classification. The signature covers World down to
    // the top scene objects; deeper changes wait for whole discovery. It leaves out what the list never shows: objects
    // the game doesn't save, and everything below a child of World that a rule excludes. The game builds and removes
    // such objects (track, terrain) as the camera moves; counting them made every such change read the whole
    // classification again.
    internal sealed class WorldSignature {
        // FNV-1a offset basis and prime.
        const ulong EmptyHash = 14695981039346656037UL;
        const ulong Prime = 1099511628211UL;
        const uint SceneEnd = 0x9E3779B9U;
        const string ChangedCategories =
            "Checking again which scene objects the outliner lists. Objects added, removed or moved below these World children: ";

        // Per child of World: whether a rule excludes everything below it, kept until the next whole discovery.
        readonly Dictionary<Transform, bool> excludedCategories = new Dictionary<Transform, bool>();
        // The signature of each child of World at the last classification.
        readonly Dictionary<Transform, ulong> categoryHashes = new Dictionary<Transform, ulong>();
        // The signature of each child of World in the current frame.
        readonly Dictionary<Transform, ulong> categoryHashesNow = new Dictionary<Transform, ulong>();
        ulong classifiedHash;

        // The loaded World roots and their signature in one frame.
        internal sealed class LoadedWorlds {
            internal LoadedWorlds(IReadOnlyList<GameObject> worlds, ulong hash) {
                Worlds = worlds;
                Hash = hash;
            }

            internal IReadOnlyList<GameObject> Worlds { get; }
            internal ulong Hash { get; }
        }

        // Finds the World roots of the loaded scenes and their signature; driven belongs to the last classification.
        internal LoadedWorlds Read(HashSet<Transform> driven) {
            var worlds = new List<GameObject>();
            var hash = EmptyHash;
            categoryHashesNow.Clear();
            for (var i = 0; i < SceneManager.sceneCount; i++) {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                hash = Mix(hash, (uint)scene.handle);
                foreach (var root in scene.GetRootGameObjects()) {
                    if (root == null || SceneHierarchy.Get(root, SceneObjectRules.WorldTransformer) == null) continue;
                    worlds.Add(root);
                    AddWorld(root.transform, driven, ref hash);
                }
                hash = Mix(hash, SceneEnd);
            }
            return new LoadedWorlds(worlds, hash);
        }

        internal bool Matches(ulong hash) => classifiedHash == hash;

        // Keeps the signatures of this frame as the ones of the classification that follows.
        internal void KeepCategories() {
            categoryHashes.Clear();
            foreach (var pair in categoryHashesNow) categoryHashes[pair.Key] = pair.Value;
        }

        internal void Classified(ulong hash) => classifiedHash = hash;

        internal void Forget() {
            excludedCategories.Clear();
            categoryHashes.Clear();
        }

        internal void LogChangedCategories() {
            if (!PatcherLog.DebugEnabled) return;
            var changed = categoryHashesNow
                .Where(pair => !categoryHashes.TryGetValue(pair.Key, out var before) || before != pair.Value)
                .Select(pair => pair.Key.name)
                .ToArray();
            var removed = categoryHashes.Keys.Count(key => !categoryHashesNow.ContainsKey(key));
            var changedNames = changed.Length == 0 ? "none" : String.Join(", ", changed);
            var removedNote = removed == 0 ? "" : $" World children that no longer exist: {removed}.";
            PatcherLog.Debug($"{ChangedCategories}{changedNames}.{removedNote}");
        }

        static ulong Mix(ulong hash, uint value) => (hash ^ value) * Prime;

        void AddWorld(Transform world, HashSet<Transform> driven, ref ulong hash) {
            hash = Mix(hash, (uint)world.GetInstanceID());
            var count = world.childCount;
            var saved = 0U;
            for (var i = 0; i < count; i++) {
                var category = world.GetChild(i);
                if (!Saved(category)) continue;
                saved++;
                AddCategory(category, driven, ref hash);
            }
            hash = Mix(hash, saved);
        }

        void AddCategory(Transform category, HashSet<Transform> driven, ref ulong hash) {
            var own = EmptyHash;
            Walk(category, 1, ref own, ExcludedCategory(category, driven));
            categoryHashesNow[category] = own;
            hash = Mix(Mix(hash, (uint)own), (uint)(own >> 32));
        }

        static void Walk(Transform t, int depth, ref ulong hash, bool leaf) {
            hash = Mix(hash, (uint)t.GetInstanceID());
            if (leaf || depth >= 3) return;
            var count = t.childCount;
            var saved = 0U;
            for (var i = 0; i < count; i++) {
                var child = t.GetChild(i);
                if (!Saved(child)) continue;
                saved++;
                Walk(child, depth + 1, ref hash, false);
            }
            hash = Mix(hash, saved);
        }

        static bool Saved(Transform t) => (t.gameObject.hideFlags & HideFlags.DontSave) == 0;

        bool ExcludedCategory(Transform category, HashSet<Transform> driven) {
            if (!excludedCategories.TryGetValue(category, out var excluded)) {
                excluded = SceneObjectRules.CategoryExclusion(new HierarchyNode(category, driven)) != null;
                excludedCategories[category] = excluded;
            }
            return excluded;
        }
    }
}
