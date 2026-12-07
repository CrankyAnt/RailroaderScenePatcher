// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // BulkScenery (Pile and LogPond) in a group: it lays out in map space and registers a culling sphere at its transform,
    // so a moved group must lay its piles out again and check that their spheres followed.
    internal static class GroupPiles {
        // Comparison tolerances: 1 cm and 0.01 degrees for placements, 10 cm for spheres.
        const double SameDistance = 0.01;
        const double SameAngle = 0.01;
        const double SphereDistance = 0.1;

        // The placement each pile was last laid out at, so gizmo drags only rebuild the piles that moved.
        static readonly Dictionary<BulkScenery, Placement> laidOut = new Dictionary<BulkScenery, Placement>();

        internal static Refusal Refusal(GameObject root) => Refusal(root.GetComponentsInChildren<BulkScenery>(true));

        // Piles are read lazily through game members; without them a group holding piles can't be edited.
        internal static Refusal Refusal(Component[] components) {
            var hasPile = false;
            var hasPond = false;
            foreach (var component in components) {
                if (!(component is BulkScenery bulk)) continue;
                if (bulk is LogPond) hasPond = true;
                else hasPile = true;
            }
            if (!hasPile && !hasPond) return null;
            if (CullingAccess.HasBulkMembers) return null;
            return new Refusal(RefusalCode.Members, SceneObjectRefusals.BulkMembersRefusal(hasPile, hasPond));
        }

        // Records where newly observed piles stand and forgets destroyed ones.
        internal static void Remember(List<BulkScenery> piles) {
            if (piles.Count == 0) return;
            var gone = laidOut.Keys
                .Where(pile => pile == null)
                .ToList();
            foreach (var pile in gone) laidOut.Remove(pile);
            foreach (var pile in piles) {
                if (!laidOut.ContainsKey(pile)) laidOut[pile] = PlacementOf(pile);
            }
        }

        // Updates the culling sphere of each moved pile; visible piles regenerate their logs and destroy the collider mesh
        // they replaced. The sphere must match the new map placement and radius, or the edit fails and rolls back.
        internal static void Refresh(GameObject root) {
            if (Refusal(root) != null) return;
            foreach (var pile in root.GetComponentsInChildren<BulkScenery>(true)) {
                var now = PlacementOf(pile);
                if (laidOut.TryGetValue(pile, out var was) && Same(was, now)) continue;
                var token = pile.isActiveAndEnabled ? CullingAccess.BulkToken(pile) : null;
                // Disabled or unregistered piles lay out by themselves when they are enabled again.
                if (token == null || token.IsRemoved) {
                    laidOut[pile] = now;
                    continue;
                }
                pile.RequestUpdateCullingPosition();
                if (CullingAccess.BulkVisible(pile)) Rebuild(pile);
                CheckSphere(pile, token, now);
                laidOut[pile] = now;
            }
        }

        // Pile rebuilds allocate a new collider mesh without destroying the old one.
        static void Rebuild(BulkScenery pile) {
            var replaced = ColliderMesh(pile);
            pile.Rebuild();
            if (replaced != null && replaced != ColliderMesh(pile)) UnityEngine.Object.Destroy(replaced);
        }

        static void CheckSphere(BulkScenery pile, CullingManager.Token token, Placement now) {
            var index = token.Index;
            var all = CullingAccess.Spheres(token.Manager);
            var kind = StorageDisplays.BulkKind(pile.GetType().FullName);
            if (all == null || index < 0 || index >= all.Length) {
                throw new InvalidOperationException($"The culling sphere of the {kind} {pile.name} isn't registered.");
            }
            var centre = GroupCullers.Map(all[index].position, pile.transform);
            var strayed = Distance(centre, now.Position) > SphereDistance;
            if (strayed || Math.Abs(all[index].radius - CullingAccess.BulkCullingRadius(pile)) > SameDistance) {
                var message = $"The culling sphere of the {kind} {pile.name} didn't move with it to its new position.";
                throw new InvalidOperationException(message);
            }
        }

        // LogPond builds no collider.
        static Mesh ColliderMesh(BulkScenery bulk) {
            var holder = bulk is Pile pile ? CullingAccess.PileColliderObject(pile) : null;
            var collider = holder == null ? null : holder.GetComponent<MeshCollider>();
            return collider == null ? null : collider.sharedMesh;
        }

        static Placement PlacementOf(BulkScenery pile) => GroupWorld.MapPlacement(pile.transform);

        static bool Same(Placement a, Placement b) =>
            Distance(a.Position, b.Position) <= SameDistance && Quaternion.Angle(Rotation(a), Rotation(b)) <= SameAngle;

        static Quaternion Rotation(Placement placement) {
            var r = placement.Rotation;
            return new Quaternion((float)r[0], (float)r[1], (float)r[2], (float)r[3]);
        }

        static double Distance(double[] a, double[] b) {
            var x = a[0] - b[0];
            var y = a[1] - b[1];
            var z = a[2] - b[2];
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
