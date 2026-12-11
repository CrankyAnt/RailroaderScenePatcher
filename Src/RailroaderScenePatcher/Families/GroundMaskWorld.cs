// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Map.Runtime.MapModifiers;
using Map.Runtime.MaskComponents;
using Map.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Bridges MaskComponentBase registrations and terrain tiles via NativeTerrainWorld (rules in Core GroundMasks).
    internal sealed class GroundMaskWorld : IGroundMaskWorld {
        readonly NativeTerrainWorld terrain;
        // Shared ownership flag ensures a new load claims availability before Unity destroys the prior host.
        static readonly WorldOwnedFlag availability = new WorldOwnedFlag();
        internal static bool Available => availability.Held;
        internal GroundMaskWorld(NativeTerrainWorld terrain) {
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            // Fail adapter construction upfront if required terrain mask members are missing.
            TerrainMaskAccess.RequireGroundMaskMembers();
            availability.Take(this);
        }
        internal static void Release(GroundMaskWorld? world) => availability.Release(world);
        internal static bool Holds(GameObject go) => go != null && Components(go).Length != 0;
        // Scene-disabled masks (e.g. Whittier Road Bridge) never register, so exclude them from holders and terrain output.
        internal static IReadOnlyList<GameObject> Holders(GameObject go, out bool flattens) {
            var found = go == null ? Array.Empty<MaskComponentBase>() : Components(go).Where(c => c.enabled).ToArray();
            flattens = found.Any(Flattens);
            return found.Select(c => c.gameObject).Distinct().ToArray();
        }
        static bool Flattens(MaskComponentBase mask) => mask is MapMaskBase shaped && shaped.flattenHeightmap;
        // Exclude transient masks and the object's own board mask (owned by location sign family) so each mask moves once.
        static MaskComponentBase[] Components(GameObject go) =>
            go.GetComponentsInChildren<MaskComponentBase>(true).Where(c => c != null && !Transient(c.transform, go.transform)
                && GroundMasks.MovedByEdit(c.gameObject == go, c.gameObject.GetComponents<Component>().Where(k => k != null).Select(k => k.GetType().FullName))).ToArray();
        static bool Transient(Transform child, Transform root) {
            for (var t = child; t != null && t != root; t = t.parent) if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return true;
            return false;
        }
        static string IdOf(Transform root, MaskComponentBase mask) => (mask.transform == root ? "." : SceneHierarchy.PathOf(mask.transform).Substring(SceneHierarchy.PathOf(root).Length)) + "|" + mask.GetType().FullName + "#" + mask.GetInstanceID();
        static GameObject Object(object target) => target as GameObject ?? throw new InvalidOperationException("The object no longer exists.");
        public IReadOnlyList<GroundMaskState> Masks(object target) {
            var go = Object(target);
            return Components(go).Select(mask => State(go.transform, mask)).ToArray();
        }
        GroundMaskState State(Transform root, MaskComponentBase mask) {
            var centre = NativeInventory.MapPosition(mask.transform);
            var registrations = new List<GroundMaskRegistration>(); var missing = 0;
            var held = TerrainMaskAccess.ModifierKeys(mask).ToArray();
            foreach (var key in held) {
                var stored = terrain.StoredMask(key);
                if (stored == null) { missing++; continue; }
                registrations.Add(Registration(stored));
            }
            var enabled = mask.isActiveAndEnabled;
            // Non-shaped masks count held modifier keys directly.
            var modifiers = mask is MapMaskBase shaped ? Modifiers(shaped) : held.Length;
            return new GroundMaskState(IdOf(root, mask), mask.gameObject.name, enabled, Flattens(mask), new double[] { centre.x, centre.y, centre.z }, Axis(mask), modifiers, registrations, missing, Expected(mask, centre));
        }
        // Compute expected center in map coordinates from MapMaskBase.MakeMaskDescriptor without registering.
        static double[] Expected(MaskComponentBase mask, Vector3 mapCentre) {
            if (!(mask is MapMaskBase shaped)) return null;
            try {
                var fresh = Registration(TerrainMaskAccess.MakeMaskDescriptor(shaped)).Centre;
                var scene = mask.transform.position;
                return new double[] { mapCentre.x + (fresh[0] - scene.x), mapCentre.y + (fresh[1] - scene.y), mapCentre.z + (fresh[2] - scene.z) };
            } catch (Exception e) { PatcherLog.Debug("The shape of the ground mask on " + mask.gameObject.name + " can't be read: " + PatcherLog.Reason(e, useBaseException: true)); return null; }
        }
        // Mirrors MapMaskBase.ApplyModifiers count (heightmap + valid Biome/MaskName targets) in Railroader 0.6.3.
        static int Modifiers(MapMaskBase mask) {
            var count = mask.flattenHeightmap ? 1 : 0;
            var list = TerrainMaskAccess.MaskTargets(mask);
            if (list == null) return count;
            foreach (var target in list) {
                if (target.kind == MaskTargetKind.Biome) { if (target.biomeCode > 0 && target.biomeCode <= 255) count++; }
                else if (Enum.IsDefined(typeof(MaskName), target.maskName)) count++;
            }
            return count;
        }
        // Mirrors RectangleMaskDescriptor yaw/swap rule in Railroader 0.6.3 (axis runs along the longer side).
        static double[] Axis(MaskComponentBase mask) {
            if (!(mask is RectangleMapMask rect)) return null;
            float x = rect.sizeX, z = rect.sizeZ;
            if (Math.Max(x, z) <= 0.001f) return null;
            var rotation = Quaternion.Euler(0f, rect.degrees, 0f) * rect.transform.rotation;
            var forward = rotation * Vector3.forward;
            if (forward.x * forward.x + forward.z * forward.z < 1E-06f) forward = Vector3.Cross(rotation * Vector3.right, Vector3.up);
            var yaw = Mathf.Atan2(forward.x, forward.z) + (x > z ? Mathf.PI / 2 : 0);
            return new double[] { Math.Sin(yaw), 0, Math.Cos(yaw) };
        }
        // RectangleMaskDescriptor stores long-axis EndpointA/B in map coordinates (midpoint = center); other shapes use bounds center.
        static GroundMaskRegistration Registration(IMaskDescriptor descriptor) {
            if (TerrainMaskAccess.TryRectangleEndpoints(descriptor, out var first, out var second)) {
                var centre = (first + second) / 2; var along = first - second; along.y = 0;
                return new GroundMaskRegistration(new double[] { centre.x, centre.y, centre.z }, along.magnitude <= 0.001f ? null : new double[] { along.normalized.x, 0, along.normalized.z });
            }
            var bounds = descriptor.Bounds;
            return new GroundMaskRegistration(new double[] { bounds.center.x, bounds.center.y, bounds.center.z }, null);
        }
        public void Rebuild(object target, string id) {
            var go = Object(target);
            var mask = Components(go).FirstOrDefault(c => IdOf(go.transform, c) == id) ?? throw new InvalidOperationException("The ground mask no longer exists.");
            mask.Rebuild();
        }
        public bool TileLoaded(double[] position) => terrain.TileLoaded(position);
        public void InvalidateTile(double[] position) => terrain.InvalidateTile(position);
        public bool TerrainIdle => terrain.TerrainIdle;
        public double Now => terrain.Now;
        public event Action<double[], double[]> TileBuilt { add { terrain.TileBuilt += value; } remove { terrain.TileBuilt -= value; } }
    }
}
