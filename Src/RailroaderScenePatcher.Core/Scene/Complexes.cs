// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Which group objects form complexes, and which object anchors each complex.
    public static class Complexes {
        // Outermost group wins; bridge constructions take switched targets, crossings drop whistle signs, and synchronizers do
        // not group piles.
        public static IReadOnlyList<Complex> Of(IReadOnlyList<GroupObject> objects) {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            var anchors = new Anchors(objects);
            var members = new Dictionary<KeyValuePair<ComplexKind, object>, List<int>>();
            var order = new List<KeyValuePair<ComplexKind, object>>();
            for (var index = 0; index < objects.Count; index++) {
                var item = objects[index];
                var key = item == null ? null : anchors.KeyOf(item);
                if (key == null) continue;
                if (!members.TryGetValue(key.Value, out var list)) {
                    members[key.Value] = list = new List<int>();
                    order.Add(key.Value);
                }
                list.Add(index);
            }
            return order
                .Where(key => members[key].Count > 1)
                .Select(key => ComplexOf(key, members[key], objects))
                .ToArray();
        }

        static Complex ComplexOf(KeyValuePair<ComplexKind, object> key, List<int> held, IReadOnlyList<GroupObject> objects) {
            var withRoot = key.Key == ComplexKind.SceneObject && held.Any(i => objects[i].ChildObject);
            var root = withRoot ? AnchorIndex(key.Value, held, objects) : -1;
            return new Complex(key.Key, key.Value, held.AsReadOnly(), root);
        }

        // The member that is the anchor itself, or -1.
        static int AnchorIndex(object anchor, List<int> held, IReadOnlyList<GroupObject> objects) {
            foreach (var i in held) {
                var node = objects[i].Node;
                if (ReferenceEquals(node, anchor) || Equals(node, anchor)) return i;
            }
            return -1;
        }

        static KeyValuePair<ComplexKind, object> Key(ComplexKind kind, object anchor) =>
            new KeyValuePair<ComplexKind, object>(kind, anchor);

        static bool ContainsAny(IEnumerable<object> nodes, HashSet<object> set) {
            foreach (var node in nodes) {
                if (node != null && set.Contains(node)) return true;
            }
            return false;
        }

        // The objects that can anchor a complex, read once from all group objects.
        sealed class Anchors {
            readonly HashSet<object> crossings;
            readonly HashSet<object> tops;
            // Each construction target, and the nearest inventory object above a non-inventory target, by its controller.
            readonly Dictionary<object, object> switched = new Dictionary<object, object>();
            readonly Dictionary<object, object> holders = new Dictionary<object, object>();

            internal Anchors(IReadOnlyList<GroupObject> objects) {
                var present = objects.Where(o => o != null).ToArray();
                crossings = new HashSet<object>(present.Where(o => o.CrossingController).Select(o => o.Node));
                tops = new HashSet<object>(present.Where(o => o.TopSceneObject).Select(o => o.Node));
                var controllers = present.Where(o => o.ConstructionController).ToArray();
                foreach (var controller in controllers) {
                    foreach (var target in controller.Targets) {
                        if (!switched.ContainsKey(target)) switched[target] = controller.Node;
                    }
                }
                var nodes = new HashSet<object>(present.Select(o => o.Node));
                foreach (var controller in controllers) AddHolders(controller, nodes);
            }

            internal KeyValuePair<ComplexKind, object>? KeyOf(GroupObject item) {
                if (item.ConstructionController) return Key(ComplexKind.RailBridgeConstruction, item.Node);
                var controller = ConstructionOf(item);
                if (controller != null) return Key(ComplexKind.RailBridgeConstruction, controller);
                // Controllerless crossings group only when no crossing controller sits above them.
                if (item.Crossing != null && !ContainsAny(item.Above, crossings)) {
                    return Key(ComplexKind.GradeCrossingSetup, item.Crossing);
                }
                return RootKey(item);
            }

            // Non-inventory targets attach only their nearest inventory ancestor to the construction, not its siblings.
            void AddHolders(GroupObject controller, HashSet<object> nodes) {
                for (var t = 0; t < controller.Targets.Count && t < controller.TargetsAbove.Count; t++) {
                    if (nodes.Contains(controller.Targets[t])) continue;
                    var holder = controller.TargetsAbove[t].FirstOrDefault(node => node != null && nodes.Contains(node));
                    if (holder != null && !holders.ContainsKey(holder)) holders[holder] = controller.Node;
                }
            }

            // The controller of the outermost construction the item belongs to, or null.
            object ConstructionOf(GroupObject item) {
                if (switched.Count == 0) return null;
                var controller = switched.TryGetValue(item.Node, out var own) ? own : null;
                foreach (var node in item.Above) {
                    if (node != null && switched.TryGetValue(node, out var outer)) controller = outer;
                }
                if (controller == null && holders.TryGetValue(item.Node, out var held)) controller = held;
                return controller;
            }

            KeyValuePair<ComplexKind, object>? RootKey(GroupObject item) {
                var root = CanAnchor(item.Node) ? item.Node : null;
                var below = false;
                // Above runs nearest-first, so the last match is the outermost root.
                foreach (var node in item.Above) {
                    if (node == null || !CanAnchor(node)) continue;
                    root = node;
                    below = true;
                }
                // Crossings drop the whistle signs below them.
                if (root == null || (below && item.TrackMarker && crossings.Contains(root))) return null;
                var kind = crossings.Contains(root) ? ComplexKind.GradeCrossingSetup : ComplexKind.SceneObject;
                return Key(kind, root);
            }

            bool CanAnchor(object node) => crossings.Contains(node) || tops.Contains(node);
        }
    }

    // One complex: its anchor and the indices of its members in the group objects it was formed from.
    public sealed class Complex {
        internal Complex(ComplexKind kind, object anchor, IReadOnlyList<int> members, int root) {
            Kind = kind;
            Anchor = anchor;
            Members = members;
            Root = root;
        }

        public ComplexKind Kind { get; }
        public object Anchor { get; }
        public IReadOnlyList<int> Members { get; }
        // Top scene object with parts (-1 if none); represents the group beyond GroupDistance and hides among parts closer in.
        public int Root { get; }
    }

    public enum ComplexKind { GradeCrossingSetup, SceneObject, RailBridgeConstruction }

    // One object that may join a complex, with the facts about it and the objects above it that complexes are formed from.
    public sealed class GroupObject {
        public GroupObject(
            object node,
            IEnumerable<object> above,
            bool crossingController = false,
            bool trackMarker = false,
            bool topSceneObject = false,
            bool childObject = false,
            bool constructionController = false,
            IEnumerable<object> targets = null,
            IEnumerable<IEnumerable<object>> targetsAbove = null,
            object crossing = null) {
            Node = node ?? throw new ArgumentNullException(nameof(node));
            Above = above ?? Enumerable.Empty<object>();
            CrossingController = crossingController;
            TrackMarker = trackMarker;
            TopSceneObject = topSceneObject;
            ChildObject = childObject;
            ConstructionController = constructionController;
            Targets = targets == null ? Array.Empty<object>() : targets.Where(target => target != null).ToArray();
            TargetsAbove = targetsAbove == null ? Array.Empty<IReadOnlyList<object>>() : targetsAbove.Select(Listed).ToArray();
            Crossing = crossing;
        }

        // Crossing anchor for a crossbuck/pad without a controller (shared parents include pad marker ID); null otherwise.
        public object Crossing { get; }
        public object Node { get; }
        public IEnumerable<object> Above { get; }
        public bool TopSceneObject { get; }
        public bool ChildObject { get; }
        public bool ConstructionController { get; }
        public IReadOnlyList<object> Targets { get; }
        // Ancestors per target (nearest first); non-inventory targets bind to their nearest inventory ancestor (e.g., bridge
        // steel/abutments).
        public IReadOnlyList<IReadOnlyList<object>> TargetsAbove { get; }
        public bool CrossingController { get; }
        // Non-pad track markers under a crossing controller are whistle signs (no dedicated game component).
        public bool TrackMarker { get; }

        static IReadOnlyList<object> Listed(IEnumerable<object> above) => above == null ? Array.Empty<object>() : above.ToArray();
    }
}
