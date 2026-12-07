// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // One classification of the loaded World roots: the verdict of each scene object and part, and what follows from them.
    // Read in one pass and not changed afterwards.
    internal sealed class WorldClassification {
        internal static readonly WorldClassification Empty = new WorldClassification();

        // Keep initial map placement per Transform across classifications.
        static readonly ConditionalWeakTable<Transform, double[]> mapPositions = new ConditionalWeakTable<Transform, double[]>();

        readonly Dictionary<GameObject, SceneObjectVerdict> verdicts = new Dictionary<GameObject, SceneObjectVerdict>();
        readonly Dictionary<GameObject, PartVerdict> parts = new Dictionary<GameObject, PartVerdict>();
        readonly Dictionary<GameObject, bool> crossingMembership = new Dictionary<GameObject, bool>();
        readonly Dictionary<GameObject, GameObject> membershipRoots = new Dictionary<GameObject, GameObject>();
        // Animator-driven transforms below the World roots.
        readonly HashSet<Transform> driven = new HashSet<Transform>();
        // Top scene objects that hold pickable toggles, so interactive bindings are only read for them.
        readonly HashSet<GameObject> toggleRoots = new HashSet<GameObject>();
        // Shares HierarchyNode instances across classification, parts and crossing membership in this pass.
        readonly Dictionary<Transform, HierarchyNode> nodes = new Dictionary<Transform, HierarchyNode>();
        ILookup<GameObject, GameObject> rangeParts = Enumerable.Empty<GameObject>().ToLookup(part => part);
        // Shared crossing names include their place in crossbuck names (CrossbuckIdentity.CrossbuckName).
        ISet<string> sharedCrossingNames = new HashSet<string>();

        WorldClassification() { }

        internal IReadOnlyDictionary<GameObject, SceneObjectVerdict> Verdicts => verdicts;
        internal IReadOnlyDictionary<GameObject, PartVerdict> Parts => parts;
        // Whether each crossbuck or piece of crossing equipment is a member of its crossing, by object.
        internal IReadOnlyDictionary<GameObject, bool> CrossingMembership => crossingMembership;
        // The group or crossing each part or member moves with.
        internal IReadOnlyDictionary<GameObject, GameObject> MembershipRoots => membershipRoots;
        // The parts that move with each root, the inverse of MembershipRoots.
        internal ILookup<GameObject, GameObject> RangeParts => rangeParts;
        internal HashSet<Transform> Driven => driven;
        internal HashSet<GameObject> ToggleRoots => toggleRoots;
        internal ISet<string> SharedCrossingNames => sharedCrossingNames;

        // Classifies the World roots; evidence gives the classification evidence of the current load attempt.
        internal static WorldClassification Read(IReadOnlyList<GameObject> worlds, Func<ClassificationEvidence> evidence) {
            var reading = new WorldClassification();
            foreach (var world in worlds) SceneryAccess.AddDrivenTransforms(world.transform, reading.driven);
            foreach (var world in worlds) reading.ReadWorld(world, evidence);
            reading.rangeParts = reading.membershipRoots.ToLookup(pair => pair.Value, pair => pair.Key);
            var crossbuckPaths = reading.verdicts.Values
                .Where(v => v.Disposition == GroupDisposition.Group && v.Crossbuck)
                .Select(v => v.Path);
            reading.sharedCrossingNames = CrossbuckIdentity.SharedCrossingNames(crossbuckPaths);
            return reading;
        }

        void ReadWorld(GameObject world, Func<ClassificationEvidence> evidence) {
            var worldNode = HierarchyNode.Get(world.transform, driven, nodes);
            var classified = SceneObjectRules.Classify(worldNode, evidence());
            foreach (var verdict in classified) verdicts[TransformOf(verdict.Node).gameObject] = verdict;
            foreach (var group in classified.Where(v => v.Disposition == GroupDisposition.Group)) ReadGroup(group);
            var crossbuckHolders = classified
                .Where(v => v.Crossbuck)
                .Select(v => TransformOf(v.Node).parent)
                .Distinct();
            foreach (var holder in crossbuckHolders) ReadCrossingMembership(holder, CrossbucksBelow(holder));
            foreach (var controller in world.GetComponentsInChildren<GradeCrossingController>(true)) {
                if (controller == null) continue;
                var controllerNode = HierarchyNode.Get(controller.transform, driven, nodes);
                if (SceneObjectRules.ScopeExclusion(controllerNode) != null) continue;
                ReadCrossingMembership(controller.transform, EquipmentBelow(controller));
            }
        }

        // Groups with unreadable parts keep their root entry and log one diagnostic.
        void ReadGroup(SceneObjectVerdict group) {
            var topObject = TransformOf(group.Node);
            if (topObject.GetComponentsInChildren<KeyValuePickableToggle>(true).Length != 0) toggleRoots.Add(topObject.gameObject);
            GroupReads.ReadParts(topObject, () => ReadParts(group, topObject.gameObject));
        }

        void ReadParts(SceneObjectVerdict group, GameObject topObject) {
            foreach (var part in SceneObjectParts.Parts(new[] { group }, MapPosition)) {
                var go = TransformOf(part.Node).gameObject;
                parts[go] = part;
                var movesWithGroup = part.Disposition != PartDisposition.NotListed && !SceneObjectParts.StaysInPlace(part.Node);
                if (movesWithGroup) membershipRoots[go] = topObject;
            }
        }

        IEnumerable<Transform> CrossbucksBelow(Transform holder) =>
            holder.Cast<Transform>().Where(child => verdicts.TryGetValue(child.gameObject, out var verdict) && verdict.Crossbuck);

        static IEnumerable<Transform> EquipmentBelow(GradeCrossingController controller) {
            return controller.GetComponentsInChildren<Transform>(true)
                .Where(child => child != controller.transform && child.GetComponents<Component>().Any(IsCrossingEquipment));
        }

        static bool IsCrossingEquipment(Component component) {
            if (component == null || component is Transform) return false;
            var family = NativeSceneObjects.FamilyOf(component);
            return family == ExistingEquipmentScene.MastFamily || family == ExistingEquipmentScene.BellFamily;
        }

        // The eligible objects below root are read lazily, inside the guard that skips the group on a failure.
        void ReadCrossingMembership(Transform root, IEnumerable<Transform> eligible) {
            GroupReads.ReadParts(root, () => {
                var candidates = eligible
                    .Where(child => !SceneHierarchy.Transient(child, root))
                    .Select(child => new HierarchyNode(child, driven))
                    .ToArray();
                var members = GroupRange.GroupMembers(candidates, MapPosition);
                foreach (var candidate in candidates) {
                    var go = candidate.Transform.gameObject;
                    crossingMembership[go] = members.Contains(candidate);
                    membershipRoots[go] = root.gameObject;
                }
            });
        }

        static Transform TransformOf(IHierarchyNode node) => ((HierarchyNode)node).Transform;

        static IReadOnlyList<double> MapPosition(IHierarchyNode node) {
            var position = mapPositions.GetValue(TransformOf(node), transform => {
                var at = NativeInventory.MapPosition(transform);
                return new[] { (double)at.x, at.y, at.z };
            });
            return position.All(value => !Double.IsNaN(value) && !Double.IsInfinity(value)) ? position : null;
        }
    }
}
