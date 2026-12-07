// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.World;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The classification rules' view of one loaded scene object. Each fact is read from the game once, when a rule first asks.
    internal sealed class HierarchyNode : IHierarchyNode {
        internal readonly Transform Transform;
        // The animator-driven transforms of the classification this node belongs to.
        readonly HashSet<Transform> driven;
        // Shares the nodes of one classification pass, or null for a node on its own.
        readonly Dictionary<Transform, HierarchyNode> cache;
        Component[] raw;
        string[] components;
        bool physical;
        IHierarchyNode[] children;
        string name;
        bool hasParent;
        IHierarchyNode parent;
        bool? family;
        bool? lod;
        bool? collider;
        bool? directionalLight;
        bool? patcherOwned;

        internal HierarchyNode(Transform transform, HashSet<Transform> driven, Dictionary<Transform, HierarchyNode> cache = null) {
            Transform = transform;
            this.driven = driven;
            this.cache = cache;
        }

        internal static HierarchyNode Get(Transform transform, HashSet<Transform> driven, Dictionary<Transform, HierarchyNode> cache) {
            if (transform == null) return null;
            if (cache == null) return new HierarchyNode(transform, driven, null);
            if (!cache.TryGetValue(transform, out var node)) {
                node = new HierarchyNode(transform, driven, cache);
                cache[transform] = node;
            }
            return node;
        }

        public string Name => name ?? (name = Transform.name);

        public IHierarchyNode Parent {
            get {
                if (!hasParent) {
                    hasParent = true;
                    parent = Get(Transform.parent, driven, cache);
                }
                return parent;
            }
        }

        public IReadOnlyList<IHierarchyNode> Children {
            get {
                if (children == null) {
                    children = new IHierarchyNode[Transform.childCount];
                    for (var i = 0; i < children.Length; i++) children[i] = Get(Transform.GetChild(i), driven, cache);
                }
                return children;
            }
        }

        public IReadOnlyList<string> Components {
            get {
                Read();
                return components;
            }
        }

        public bool Physical {
            get {
                Read();
                return physical;
            }
        }

        // Only queried for objects below a listed top scene object.
        public bool LodLevel => lod ?? (lod = IsLodLevel(Transform)).Value;

        public bool DirectionalLight =>
            directionalLight ?? (directionalLight = AnyComponent(c => c is Light light && light.type == LightType.Directional)).Value;

        public bool Collider => collider ?? (collider = AnyComponent(c => c is Collider)).Value;

        // Only queried for candidates and crossing children.
        public bool HasFamily =>
            family ?? (family = AnyComponent(c => c != null && !(c is Transform) && NativeSceneObjects.FamilyOf(c) != null)).Value;

        public bool PatcherOwned => patcherOwned ?? (patcherOwned = ModObjectWorld.IsModObject(Transform.gameObject)).Value;

        public IHierarchyNode Source {
            get {
                var source = PatcherOwned ? ModObjectWorld.SourceOf(Transform.gameObject) : null;
                return source == null ? null : Get(source.transform, driven, cache);
            }
        }

        public IReadOnlyList<IHierarchyNode> ConstructionTargets {
            get {
                var targets = NativeSceneObjects.ConstructionTargets(Transform.gameObject);
                if (targets == null || targets.Length == 0) return Array.Empty<IHierarchyNode>();
                var result = new IHierarchyNode[targets.Length];
                for (var i = 0; i < targets.Length; i++) result[i] = Get(targets[i].transform, driven, cache);
                return result;
            }
        }

        public bool Serialized => (Transform.gameObject.hideFlags & HideFlags.DontSave) == 0;
        public bool Animated => driven.Contains(Transform);
        public int? Layer => Transform.gameObject.layer;

        public string MarkerId {
            get {
                var marker = FirstComponent<TrackMarker>();
                try {
                    return marker == null ? null : CrossingObjectWorld.OriginalMarkerId(marker);
                } catch {
                    return null;
                }
            }
        }

        public string MarkerType {
            get {
                var marker = FirstComponent<TrackMarker>();
                return marker is null ? null : NativeSceneObjects.MarkerKind(marker);
            }
        }

        public string SynchronizedText => FirstComponent<TextSynchronizer>()?.text;
        public string ShownText => FirstComponent<TMPro.TMP_Text>()?.text;

        public override bool Equals(object obj) => obj is HierarchyNode node && Transform == node.Transform;
        public override int GetHashCode() => Transform.GetHashCode();

        // True when all renderers at or below t are controlled by an ancestor LODGroup.
        static bool IsLodLevel(Transform t) {
            var holder = LodGroupAbove(t);
            if (holder == null) return false;
            var levels = new HashSet<Renderer>(holder.GetLODs()
                .SelectMany(level => level.renderers ?? new Renderer[0])
                .Where(r => r != null));
            var own = t.GetComponentsInChildren<Renderer>(true)
                .Where(r => r != null && SceneObjectRules.GivesPresence(r.GetType().FullName, true, false, false))
                .ToArray();
            return own.Length != 0 && own.All(levels.Contains);
        }

        static LODGroup LodGroupAbove(Transform t) {
            for (var up = t.parent; up != null; up = up.parent) {
                var holder = up.GetComponent<LODGroup>();
                if (holder != null) return holder;
            }
            return null;
        }

        bool AnyComponent(Func<Component, bool> matches) {
            Read();
            return raw.Any(matches);
        }

        T FirstComponent<T>() where T : Component {
            Read();
            for (var i = 0; i < raw.Length; i++) {
                if (raw[i] is T found) return found;
            }
            return null;
        }

        void Read() {
            if (components != null) return;
            raw = Transform.GetComponents<Component>();
            var names = new List<string>(raw.Length);
            var hasPresence = false;
            for (var i = 0; i < raw.Length; i++) {
                var c = raw[i];
                if (c == null) continue;
                var fullName = c.GetType().FullName;
                names.Add(fullName);
                // Visual effects (e.g. fireflies) have renderers but no physical presence for track conflicts.
                if (!hasPresence && SceneObjectRules.GivesPresence(fullName, c is Renderer, c is Collider, c is Light)) hasPresence = true;
            }
            components = names.ToArray();
            physical = hasPresence;
        }
    }
}
