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
    // Bridges MaskComponentBase registrations and terrain tiles via NativeTerrainWorld; the rules live in Core GroundMasks.
    internal sealed class GroundMaskWorld : IGroundMaskWorld {
        // The shared ownership flag lets a new load claim availability before Unity destroys the previous host.
        static readonly WorldOwnedFlag availability = new WorldOwnedFlag();

        readonly NativeTerrainWorld terrain;

        internal GroundMaskWorld(NativeTerrainWorld terrain) {
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            // Construction fails at once if the required terrain mask members are missing.
            TerrainMaskAccess.RequireGroundMaskMembers();
            availability.Take(this);
        }

        internal static bool Available => availability.Held;

        internal static void Release(GroundMaskWorld world) => availability.Release(world);

        internal static bool Holds(GameObject go) => go != null && Components(go).Length != 0;

        // Masks disabled in the scene, such as at Whittier Road Bridge, never register, so they stay out of the holders and
        // the terrain output.
        internal static IReadOnlyList<GameObject> Holders(GameObject go, out bool flattens) {
            var found = go == null ? Array.Empty<MaskComponentBase>() : Components(go).Where(c => c.enabled).ToArray();
            flattens = found.Any(Flattens);
            return found
                .Select(c => c.gameObject)
                .Distinct()
                .ToArray();
        }

        public IReadOnlyList<GroundMaskState> Masks(object target) {
            var go = Object(target);
            return Components(go)
                .Select(mask => State(go.transform, mask))
                .ToArray();
        }

        public void Rebuild(object target, string id) {
            var go = Object(target);
            var mask = Components(go).FirstOrDefault(c => IdOf(go.transform, c) == id)
                ?? throw new InvalidOperationException("The ground mask no longer exists.");
            mask.Rebuild();
        }

        public bool TileLoaded(double[] position) => terrain.TileLoaded(position);

        public void InvalidateTile(double[] position) => terrain.InvalidateTile(position);

        public bool TerrainIdle => terrain.TerrainIdle;

        public double Now => terrain.Now;

        public event Action<double[], double[]> TileBuilt {
            add { terrain.TileBuilt += value; }
            remove { terrain.TileBuilt -= value; }
        }

        static bool Flattens(MaskComponentBase mask) => mask is MapMaskBase shaped && shaped.flattenHeightmap;

        // Transient masks and the object's own board mask, which the location sign family moves, stay out, so each mask
        // moves once.
        static MaskComponentBase[] Components(GameObject go) =>
            go
                .GetComponentsInChildren<MaskComponentBase>(true)
                .Where(c => c != null && !SceneHierarchy.Transient(c.transform, go.transform) && MovedByEdit(c, go))
                .ToArray();

        static bool MovedByEdit(MaskComponentBase mask, GameObject go) {
            var types = mask.gameObject
                .GetComponents<Component>()
                .Where(k => k != null)
                .Select(k => k.GetType().FullName);
            return GroundMasks.MovedByEdit(mask.gameObject == go, types);
        }

        static string IdOf(Transform root, MaskComponentBase mask) {
            var path = mask.transform == root ? "." : RelativePath(root, mask.transform);
            return $"{path}|{mask.GetType().FullName}#{mask.GetInstanceID()}";
        }

        static string RelativePath(Transform root, Transform t) =>
            SceneHierarchy.PathOf(t).Substring(SceneHierarchy.PathOf(root).Length);

        static GameObject Object(object target) =>
            target as GameObject ?? throw new InvalidOperationException("The object no longer exists.");

        GroundMaskState State(Transform root, MaskComponentBase mask) {
            var centre = NativeInventory.MapPosition(mask.transform);
            var registrations = new List<GroundMaskRegistration>();
            var missing = 0;
            var held = TerrainMaskAccess.ModifierKeys(mask).ToArray();
            foreach (var key in held) {
                var stored = terrain.StoredMask(key);
                if (stored == null) missing++;
                else registrations.Add(Registration(stored));
            }
            var enabled = mask.isActiveAndEnabled;
            // Masks without a shape count their held modifier keys.
            var modifiers = mask is MapMaskBase shaped ? Modifiers(shaped) : held.Length;
            var id = IdOf(root, mask);
            var flattens = Flattens(mask);
            var at = new double[] { centre.x, centre.y, centre.z };
            var axis = Axis(mask);
            var expected = Expected(mask, centre);
            return new GroundMaskState(id, mask.gameObject.name, enabled, flattens, at, axis, modifiers, registrations, missing, expected);
        }

        // The expected centre in map coordinates, from MapMaskBase.MakeMaskDescriptor without registering.
        static double[] Expected(MaskComponentBase mask, Vector3 mapCentre) {
            if (!(mask is MapMaskBase shaped)) return null;
            try {
                var fresh = Registration(TerrainMaskAccess.MakeMaskDescriptor(shaped)).Centre;
                var scene = mask.transform.position;
                var x = mapCentre.x + (fresh[0] - scene.x);
                var y = mapCentre.y + (fresh[1] - scene.y);
                var z = mapCentre.z + (fresh[2] - scene.z);
                return new double[] { x, y, z };
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The shape of the ground mask on {mask.gameObject.name} can't be read: {reason}");
                return null;
            }
        }

        // Mirrors the count of MapMaskBase.ApplyModifiers in Railroader 0.6.3: the heightmap and each valid Biome or
        // MaskName target.
        static int Modifiers(MapMaskBase mask) {
            var count = mask.flattenHeightmap ? 1 : 0;
            var list = TerrainMaskAccess.MaskTargets(mask);
            if (list == null) return count;
            foreach (var target in list) {
                if (ModifiesTerrain(target)) count++;
            }
            return count;
        }

        static bool ModifiesTerrain(MaskTarget target) {
            if (target.kind == MaskTargetKind.Biome) return target.biomeCode > 0 && target.biomeCode <= 255;
            return Enum.IsDefined(typeof(MaskName), target.maskName);
        }

        // Mirrors the yaw and swap rule of RectangleMaskDescriptor in Railroader 0.6.3: the axis runs along the longer side.
        static double[] Axis(MaskComponentBase mask) {
            if (!(mask is RectangleMapMask rect)) return null;
            float x = rect.sizeX;
            float z = rect.sizeZ;
            if (Math.Max(x, z) <= 0.001f) return null;
            var rotation = Quaternion.Euler(0f, rect.degrees, 0f) * rect.transform.rotation;
            var forward = rotation * Vector3.forward;
            if (forward.x * forward.x + forward.z * forward.z < 1E-06f) forward = Vector3.Cross(rotation * Vector3.right, Vector3.up);
            var yaw = Mathf.Atan2(forward.x, forward.z) + (x > z ? Mathf.PI / 2 : 0);
            return new double[] { Math.Sin(yaw), 0, Math.Cos(yaw) };
        }

        // RectangleMaskDescriptor stores the long-axis EndpointA and EndpointB in map coordinates, with the centre between
        // them; other shapes use the centre of their bounds.
        static GroundMaskRegistration Registration(IMaskDescriptor descriptor) {
            if (TerrainMaskAccess.TryRectangleEndpoints(descriptor, out var first, out var second)) {
                var centre = (first + second) / 2;
                var along = first - second;
                along.y = 0;
                var axis = along.magnitude <= 0.001f ? null : new double[] { along.normalized.x, 0, along.normalized.z };
                return new GroundMaskRegistration(new double[] { centre.x, centre.y, centre.z }, axis);
            }
            var bounds = descriptor.Bounds;
            return new GroundMaskRegistration(new double[] { bounds.center.x, bounds.center.y, bounds.center.z }, null);
        }
    }
}
