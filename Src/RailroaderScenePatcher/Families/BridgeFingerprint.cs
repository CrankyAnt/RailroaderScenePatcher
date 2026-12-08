// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System;
using Game.Mow;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;
using Trestle = AutoTrestle.AutoTrestle;

namespace RailroaderScenePatcher.Families {
    // Exact text fingerprints of bridge colliders, nearby trestles and construction controllers, compared across a move.
    internal static class BridgeFingerprint {
        const float TrestleRadius = 250f;

        static string Exact(float n) => n.ToString("R", CultureInfo.InvariantCulture);
        static string Exact(Vector3 v) => $"{Exact(v.x)},{Exact(v.y)},{Exact(v.z)}";
        static string Exact(Quaternion q) => $"{Exact(q.x)},{Exact(q.y)},{Exact(q.z)},{Exact(q.w)}";

        // Fingerprints one collider relative to the bridge root; the caller decides what counts as enabled.
        internal static ColliderState ColliderStateOf(Transform root, Collider c, bool enabled) {
            var t = c.transform;
            var chainActive = true;
            for (var node = t; node != null && node != root; node = node.parent) chainActive &= node.gameObject.activeSelf;
            var local = root.InverseTransformPoint(t.position);
            var turn = Quaternion.Inverse(root.rotation) * t.rotation;
            var id = $"{Relative(root, t)}|{c.GetType().FullName}|{c.GetInstanceID()}";
            var shape = Shape(c);
            var active = c.gameObject.activeInHierarchy;
            var position = SceneHierarchy.Coordinates(local);
            var rotation = SceneHierarchy.Coordinates(turn);
            var follows = BoundsFollow(c);
            return new ColliderState(id, shape, enabled, chainActive, active, position, rotation, follows);
        }

        // The path of t below root, "." for root itself.
        internal static string Relative(Transform root, Transform t) => t == root ? "." : $"{Relative(root, t.parent)}/{t.name}";

        internal static string Shape(Collider c) {
            var common = $"{c.GetType().FullName} trigger={c.isTrigger} layer={c.gameObject.layer} contactOffset={Exact(c.contactOffset)}";
            var specific = c switch {
                BoxCollider box => $" center={Exact(box.center)} size={Exact(box.size)}",
                SphereCollider sphere => $" center={Exact(sphere.center)} radius={Exact(sphere.radius)}",
                CapsuleCollider capsule => CapsuleShape(capsule),
                MeshCollider mesh => MeshShape(mesh),
                _ => "",
            };
            return common + specific;
        }

        static string CapsuleShape(CapsuleCollider capsule) {
            var size = $"radius={Exact(capsule.radius)} height={Exact(capsule.height)}";
            return $" center={Exact(capsule.center)} {size} direction={capsule.direction}";
        }

        static string MeshShape(MeshCollider mesh) {
            var shared = mesh.sharedMesh;
            var id = shared == null ? 0 : shared.GetInstanceID();
            var vertices = shared == null ? 0 : shared.vertexCount;
            return $" mesh={id} vertices={vertices} convex={mesh.convex} cooking={mesh.cookingOptions}";
        }

        // Primitive collider world bounds center on transformed center; mesh colliders use native contact checks.
        internal static bool BoundsFollow(Collider c) {
            if (!c.enabled || !c.gameObject.activeInHierarchy) return true;
            var center = PrimitiveCenter(c);
            if (center == null) return true;
            return (c.bounds.center - c.transform.TransformPoint(center.Value)).magnitude <= 0.01f;
        }

        static Vector3? PrimitiveCenter(Collider c) => c switch {
            BoxCollider box => box.center,
            SphereCollider sphere => sphere.center,
            CapsuleCollider capsule => capsule.center,
            _ => (Vector3?)null,
        };

        // Describes a construction controller that switches parts of the bridge.
        internal static void AppendController(StringBuilder text, TrackConstructionScenery controller, GameObject bridge) {
            var entries = new StringBuilder();
            var references = false;
            foreach (var entry in controller.entries) {
                var targets = entry.targets;
                var ids = String.Join(",", targets.Select(InstanceIdOrNull));
                entries.Append($" entry={entry.trackConstructionState}/{entry.condition}:{ids}");
                references |= targets.Any(g => g != null && g.transform.IsChildOf(bridge.transform));
            }
            if (!references) return;
            var t = controller.transform;
            var placement = $"{SceneHierarchy.PathOf(t)} local={Exact(t.localPosition)} {Exact(t.localRotation)}";
            var state = $"active={controller.gameObject.activeSelf} enabled={controller.enabled}";
            var segments = String.Join(",", controller.segmentIds ?? Array.Empty<string>());
            text.Append($"construction {controller.GetInstanceID()} {placement} {state} segments={segments}{entries}").AppendLine();
        }

        static string InstanceIdOrNull(GameObject g) => g == null ? "null" : g.GetInstanceID().ToString(CultureInfo.InvariantCulture);

        internal static string DescribeTrestles(IEnumerable<Trestle> selected) {
            var text = new StringBuilder();
            foreach (var trestle in selected) {
                if (trestle == null) {
                    text.AppendLine("trestle destroyed");
                    continue;
                }
                text.Append(DescribeTrestle(trestle)).AppendLine();
            }
            return text.ToString();
        }

        static string DescribeTrestle(Trestle c) {
            var t = c.transform;
            var parent = t.parent == null ? 0 : t.parent.GetInstanceID();
            var placement = $"parent={parent} local={Exact(t.localPosition)} {Exact(t.localRotation)} {Exact(t.localScale)}";
            var activity = $"active={c.gameObject.activeSelf}/{c.gameObject.activeInHierarchy} enabled={c.enabled}";
            var generated = SceneryAccess.HasGenerated(c);
            var points = ControlPoints(c);
            var beams = BeamDigest(c);
            var identity = $"{c.GetInstanceID()} {SceneHierarchy.PathOf(t)}";
            return $"trestle {identity} {placement} {activity} generated={generated}{points} beams={beams}";
        }

        static string ControlPoints(Trestle c) {
            if (c.controlPoints == null) return "";
            var text = new StringBuilder();
            foreach (var point in c.controlPoints) {
                var value = point == null ? "null" : $"{Exact(point.position)}/{Exact(point.rotation)}";
                text.Append(" point=").Append(value);
            }
            return text.ToString();
        }

        // The number of generated beams and a SHA-256 digest of their matrices.
        static string BeamDigest(Trestle c) {
            var matrices = new StringBuilder();
            var count = 0;
            var beams = SceneryAccess.BeamMatrices(c);
            if (beams != null) {
                foreach (var m in beams) {
                    for (var i = 0; i < 16; i++) matrices.Append(Exact(m[i])).Append(',');
                    matrices.Append(';');
                    count++;
                }
            }
            using (var sha = SHA256.Create()) {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(matrices.ToString()));
                return $"{count} {BitConverter.ToString(hash).Replace("-", "")}";
            }
        }

        internal static Trestle[] TrestlesNear(Vector3 center) =>
            Resources.FindObjectsOfTypeAll<Trestle>()
                .Where(c => c != null && SceneHierarchy.Loaded(c.gameObject) && Near(c, center))
                .OrderBy(c => c.GetInstanceID())
                .ToArray();

        static bool Near(Trestle c, Vector3 center) {
            if (Within(c.transform.position, center)) return true;
            if (c.controlPoints == null) return false;
            return c.controlPoints.Any(point => point != null && Within(c.transform.TransformPoint(point.position), center));
        }

        static bool Within(Vector3 position, Vector3 center) => (position - center).magnitude <= TrestleRadius;
    }
}
