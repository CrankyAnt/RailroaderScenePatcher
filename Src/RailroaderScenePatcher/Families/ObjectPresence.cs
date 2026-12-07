// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The map points where an object is present: the corners of its meshes, colliders and piles, or its lights when it
    // has no shape. Runtime-generated objects, such as pile colliders, don't count, so presence doesn't depend on the camera.
    internal static class ObjectPresence {
        // The presence corners of the part in map coordinates; objects at or below an object in without don't count.
        internal static IReadOnlyList<IReadOnlyList<double>> Corners(Transform part, IReadOnlyList<object> without) {
            var skip = (without ?? new object[0])
                .OfType<GameObject>()
                .Where(go => go != null)
                .Select(go => go.transform)
                .ToArray();
            bool Counts(Component c) => c != null && !skip.Any(c.transform.IsChildOf) && !SceneHierarchy.Transient(c.transform, part);
            var points = new List<Vector3>();
            // An inactive or meshless renderer, or a collider without bounds, counts at its object's position.
            void Add(IEnumerable<Vector3> corners, Component c) {
                var found = corners.ToList();
                if (found.Count == 0) found.Add(c.transform.position);
                points.AddRange(found);
            }
            foreach (var shape in part.GetComponentsInChildren<Renderer>(true)) {
                var givesPresence = SceneObjectRules.GivesPresence(shape.GetType().FullName, true, false, false);
                if (Counts(shape) && givesPresence) Add(Corners(shape), shape);
            }
            var shapes = points.Count;
            foreach (var collider in part.GetComponentsInChildren<Collider>(true)) {
                if (Counts(collider)) Add(Corners(collider), collider);
            }
            // BulkScenery has no saved renderer or collider; its culling sphere stands for it.
            if (CullingAccess.HasBulkMembers) {
                foreach (var pile in part.GetComponentsInChildren<BulkScenery>(true)) {
                    if (!Counts(pile)) continue;
                    var radius = CullingAccess.BulkCullingRadius(pile);
                    for (var i = 0; i < 8; i++) points.Add(pile.transform.position + Sign(i) * radius);
                    shapes++;
                }
            }
            if (shapes == 0) {
                foreach (var light in part.GetComponentsInChildren<Light>(true)) {
                    if (Counts(light)) points.Add(light.transform.position);
                }
            }
            var moves = NativeInventory.MovesWithOrigin(part);
            return points
                .Select(point => MapPoint(point, moves))
                .ToArray();
        }

        internal static IReadOnlyList<double> Anchor(Transform part) => MapPoint(part.position, NativeInventory.MovesWithOrigin(part));

        static IReadOnlyList<double> MapPoint(Vector3 point, bool moves) {
            var map = NativeInventory.MapPosition(point, moves);
            return new double[] { map.x, map.y, map.z };
        }

        // The corners of the collider's shape in scene coordinates; a shape without local bounds uses its world bounds
        // while it is enabled and active.
        internal static IEnumerable<Vector3> Corners(Collider collider) {
            var local = LocalBounds(collider);
            if (local == null) {
                if (!collider.enabled || !collider.gameObject.activeInHierarchy) yield break;
                var bounds = collider.bounds;
                for (var i = 0; i < 8; i++) yield return bounds.center + Vector3.Scale(bounds.extents, Sign(i));
                yield break;
            }
            foreach (var corner in Corners(local.Value, collider.transform.localToWorldMatrix)) yield return corner;
        }

        static Bounds? LocalBounds(Collider collider) {
            switch (collider) {
                case BoxCollider box:
                    return new Bounds(box.center, box.size);
                case SphereCollider sphere:
                    return new Bounds(sphere.center, Vector3.one * sphere.radius * 2);
                case CapsuleCollider capsule:
                    var size = Vector3.one * capsule.radius * 2;
                    size[capsule.direction] = Math.Max(capsule.height, capsule.radius * 2);
                    return new Bounds(capsule.center, size);
                case MeshCollider mesh when mesh.sharedMesh != null:
                    return mesh.sharedMesh.bounds;
                default:
                    return null;
            }
        }

        static IEnumerable<Vector3> Corners(Renderer shape) {
            if (!TryFrame(shape, out var local, out var matrix)) yield break;
            foreach (var corner in Corners(local, matrix)) yield return corner;
        }

        // The renderer's local bounds and the matrix that places them in the scene.
        static bool TryFrame(Renderer shape, out Bounds local, out Matrix4x4 matrix) {
            if (shape is SkinnedMeshRenderer skinned) {
                local = skinned.localBounds;
                matrix = (skinned.rootBone != null ? skinned.rootBone : skinned.transform).localToWorldMatrix;
                return true;
            }
            var filter = shape.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) {
                local = filter.sharedMesh.bounds;
                matrix = shape.transform.localToWorldMatrix;
                return true;
            }
            if (!shape.gameObject.activeInHierarchy) {
                local = default;
                matrix = default;
                return false;
            }
            local = shape.bounds;
            matrix = Matrix4x4.identity;
            return true;
        }

        static IEnumerable<Vector3> Corners(Bounds local, Matrix4x4 matrix) {
            for (var i = 0; i < 8; i++) yield return matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, Sign(i)));
        }

        static Vector3 Sign(int i) => new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
    }
}
