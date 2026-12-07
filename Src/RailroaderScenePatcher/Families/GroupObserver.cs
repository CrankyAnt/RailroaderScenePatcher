// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Reads one observation of a scene object group: its placement and activity, its parts relative to the top object,
    // its cullers and their spheres, and for bridges its colliders and nearby track scenery.
    internal sealed class GroupObserver {
        // The nearby AutoTrestles of each bridge, pinned at the first observation so moves compare the same set.
        static readonly Dictionary<GameObject, AutoTrestle.AutoTrestle[]> trestles =
            new Dictionary<GameObject, AutoTrestle.AutoTrestle[]>();

        readonly GameObject root;
        readonly Transform frame;
        readonly GameObject listingRoot;
        readonly Func<Transform, bool> moves;
        readonly List<Transform> transforms = new List<Transform>();
        readonly List<SimpleCuller> simpleCullers = new List<SimpleCuller>();
        readonly HashSet<Transform> simplyCulled = new HashSet<Transform>();
        readonly List<RendererCuller> rendererCullers = new List<RendererCuller>();
        readonly List<GameObjectCuller> objectCullers = new List<GameObjectCuller>();
        readonly List<BulkScenery> piles = new List<BulkScenery>();
        SimpleCuller ownSimple;
        // The path of each saved part relative to the top object.
        Dictionary<Transform, string> paths;
        IReadOnlyList<ObservedRegion> regions;

        GroupObserver(GameObject root, GameObject listingRoot, Func<Transform, bool> moves) {
            this.root = root;
            frame = root.transform;
            this.listingRoot = listingRoot;
            this.moves = moves;
        }

        internal static void ForgetTrestles() => trestles.Clear();

        // listingRoot overrides the object whose cullers list the parts; moves names runtime-animated transforms beyond
        // SceneObjectRules.
        internal static GroupObservation Observe(GameObject root, GameObject listingRoot, Func<Transform, bool> moves) =>
            new GroupObserver(root, listingRoot, moves).Observation();

        GroupObservation Observation() {
            SortComponents();
            GroupPiles.Remember(piles);
            var state = new ObjectState(GroupWorld.MapPlacement(frame), WorldActivity.Enabled(root));
            var listedBy = objectCullers
                .Select(GroupCullers.ListedBy)
                .ToArray();
            var listed = new HashSet<GameObject>(listedBy.SelectMany(switched => switched));
            SceneVerdicts.Verdicts();
            var parts = Parts(Quaternion.Inverse(frame.rotation), listed);
            var cullers = Cullers(listedBy);
            var ownGroup = CullingAccess.Group(ownSimple);
            var verdict = SceneVerdicts.VerdictOf(root);
            // Bridge edits check colliders; rail bridges also check nearby track-owned scenery.
            var isGroup = verdict?.Disposition == GroupDisposition.Group;
            var bridge = isGroup && (verdict.Bridge == BridgeKind.Rail || verdict.Bridge == BridgeKind.Road);
            var rail = bridge && verdict.Bridge == BridgeKind.Rail;
            // Only bridge observations read collider world bounds; the edits sync physics after they write.
            if (bridge) Physics.SyncTransforms();
            var ownSwitches = ownGroup == null ? (bool?)null : ownGroup.enabled;
            var colliders = bridge ? Colliders(frame) : null;
            var scenery = rail ? TrackScenery(root) : null;
            var suppressed = GroupSuppression.IsSuppressed(root);
            return new GroupObservation(state, parts, cullers, frame.parent, ownSwitches, colliders, scenery, suppressed);
        }

        void SortComponents() {
            foreach (var component in root.GetComponentsInChildren<Component>(true)) {
                switch (component) {
                    case null:
                        break;
                    case Transform transform:
                        transforms.Add(transform);
                        break;
                    case SimpleCuller simple:
                        simpleCullers.Add(simple);
                        simplyCulled.Add(simple.transform);
                        if (simple.transform == frame && ownSimple == null) ownSimple = simple;
                        break;
                    case RendererCuller renderer:
                        rendererCullers.Add(renderer);
                        break;
                    case GameObjectCuller listing:
                        objectCullers.Add(listing);
                        break;
                    case BulkScenery pile:
                        piles.Add(pile);
                        break;
                }
            }
        }

        // Runtime-generated parts and everything below them stay out; parts under a separate part are separate too.
        List<GroupPart> Parts(Quaternion toLocal, HashSet<GameObject> listed) {
            var parts = new List<GroupPart>(transforms.Count);
            paths = new Dictionary<Transform, string>(transforms.Count) { [frame] = "." };
            var transient = new HashSet<Transform>();
            var separate = new Dictionary<Transform, bool>(transforms.Count) { [frame] = false };
            foreach (var part in transforms) {
                if (part == frame) continue;
                var parent = part.parent;
                var saved = (part.gameObject.hideFlags & HideFlags.DontSave) == 0;
                if (!saved || (parent != null && transient.Contains(parent))) {
                    transient.Add(part);
                    continue;
                }
                var path = parent != null && paths.TryGetValue(parent, out var parentPath)
                    ? $"{parentPath}/{part.name}"
                    : Relative(frame, part);
                paths[part] = path;
                var inherited = parent != null && separate.TryGetValue(parent, out var parentSeparate) && parentSeparate;
                var isSeparate = GroupMembership.OwnSeparateBranchNoRefresh(part.gameObject) ?? inherited;
                separate[part] = isSeparate;
                parts.Add(Part(part, path, toLocal, listed, isSeparate));
            }
            return parts;
        }

        GroupPart Part(Transform part, string path, Quaternion toLocal, HashSet<GameObject> listed, bool separate) {
            var go = part.gameObject;
            var local = frame.InverseTransformPoint(part.position);
            var turn = toLocal * part.rotation;
            // The invariant checks leave out the own activity of parts a culler or game switch controls.
            var switched = simplyCulled.Contains(part) || listed.Contains(go) || GameSwitches.Switched(go);
            var active = switched ? WorldActivity.Serialized(go, listingRoot) : WorldActivity.OwnActivity(go);
            var parent = part.parent == frame ? null : part.parent.gameObject;
            var animated = SceneVerdicts.Animated(part, frame) || (moves != null && moves(part));
            var id = $"{path}#{part.GetInstanceID()}";
            return new GroupPart(id, Coordinates(local), Coordinates(turn), active, switched, go, parent, animated, separate);
        }

        List<GroupCuller> Cullers(GameObject[][] listedBy) {
            var cullers = new List<GroupCuller>(simpleCullers.Count + rendererCullers.Count + objectCullers.Count);
            regions = WorldActivity.OwnSpheres(root);
            foreach (var culler in simpleCullers) cullers.Add(Simple(culler));
            foreach (var culler in rendererCullers) {
                var token = CullingAccess.Token(culler);
                cullers.Add(Registered(culler, token, culler.radius, Array.Empty<GameObject>(), CullerKind.Renderer));
            }
            for (var i = 0; i < objectCullers.Count; i++) {
                var culler = objectCullers[i];
                var token = CullingAccess.Token(culler);
                cullers.Add(Registered(culler, token, culler.radius, listedBy[i], CullerKind.GameObject));
            }
            return cullers;
        }

        // Reports both the live sphere radius and the serialized culler radius.
        GroupCuller Simple(SimpleCuller culler) {
            var group = CullingAccess.Group(culler);
            var spheres = CullingAccess.Spheres(culler);
            var hasSphere = spheres != null && spheres.Length > 0;
            var reachable = culler.transform == frame || culler.transform.parent.gameObject.activeInHierarchy;
            var holds = GroupCullers.Switching(group) && hasSphere && reachable;
            var serialized = culler.radius;
            var radius = hasSphere ? spheres[0].radius : serialized;
            var id = CullerId(culler);
            var centre = holds ? GroupCullers.Map(spheres[0].position, culler.transform) : null;
            var position = GroupCullers.Map(culler.transform.position, culler.transform);
            var regionsOf = RegionsOf(culler);
            return new GroupCuller(id, centre, position, radius, serialized, culler.gameObject, null, CullerKind.Simple, culler, regionsOf);
        }

        GroupCuller Registered(Component culler, CullingManager.Token token, float serialized, GameObject[] listed, CullerKind kind) {
            var id = CullerId(culler);
            var centre = GroupCullers.RegisteredCentre(token, culler.transform);
            var position = GroupCullers.Map(culler.transform.position, culler.transform);
            var radius = GroupCullers.SphereRadius(token, serialized);
            return new GroupCuller(id, centre, position, radius, serialized, culler.gameObject, listed, kind, culler, RegionsOf(culler));
        }

        string CullerId(Component culler) {
            var path = paths.TryGetValue(culler.transform, out var known) ? known : Relative(frame, culler.transform);
            return $"{path}|{culler.GetType().FullName}";
        }

        IEnumerable<ObservedRegion> RegionsOf(Component culler) =>
            regions.Count == 0 ? (IEnumerable<ObservedRegion>)regions : regions.Where(r => ReferenceEquals(r.Culler, culler));

        static string TrackScenery(GameObject root) {
            if (!trestles.TryGetValue(root, out var selected)) {
                trestles[root] = selected = BridgeFingerprint.TrestlesNear(root.transform.position);
            }
            return BridgeFingerprint.DescribeTrestles(selected);
        }

        // Compares the colliders saved with the scene; runtime-generated objects stay out.
        static IEnumerable<ColliderState> Colliders(Transform root) {
            var found = new List<ColliderState>();
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) {
                if (c == null || SceneHierarchy.Transient(c.transform, root)) continue;
                var enabled = c.enabled || GroupSuppression.Suppressed(root.gameObject, c);
                found.Add(BridgeFingerprint.ColliderStateOf(root, c, enabled));
            }
            return found;
        }

        static string Relative(Transform root, Transform t) => t == root ? "." : $"{Relative(root, t.parent)}/{t.name}";

        static double[] Coordinates(Vector3 v) => SceneHierarchy.Coordinates(v);

        static double[] Coordinates(Quaternion q) => SceneHierarchy.Coordinates(q);
    }
}
