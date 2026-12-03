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
    // The scene ground masks at and below a scene object as the game holds them: the mask components
    // (Map.Runtime.MaskComponents.MaskComponentBase), the keys of their registrations in the terrain system, and that
    // system's tiles via NativeTerrainWorld. The rules live in Core's GroundMasks.
    internal sealed class GroundMaskWorld : IGroundMaskWorld {
        readonly NativeTerrainWorld terrain;
        // Whether a world reads and rebuilds the masks in this load: without one, a group that holds a mask is refused.
        // The world that checked the members owns it. When the map context changes, the next host's world takes it
        // before Unity destroys the earlier host, whose teardown then leaves it standing (WorldOwnedFlag).
        static readonly WorldOwnedFlag availability = new WorldOwnedFlag();
        internal static bool Available => availability.Held;
        internal GroundMaskWorld(NativeTerrainWorld terrain) {
            this.terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            // The members this world reads are checked here: a missing one fails the adapter with its name, not an edit.
            TerrainMaskAccess.RequireGroundMaskMembers();
            availability.Take(this);
        }
        internal static void Release(GroundMaskWorld world) => availability.Release(world);
        // Whether a scene ground mask stands at or below the object, by the scene's own objects.
        internal static bool Holds(GameObject go) => go != null && Components(go).Length != 0;
        // The scene objects at and below the object that hold a mask the inspector names, and whether one of those
        // masks flattens the height. A mask whose component the scene disabled, as on the Whittier Road Bridge, registers
        // nothing wherever its object stands, so it gives no dependency line and no terrain output.
        internal static IReadOnlyList<GameObject> Holders(GameObject go, out bool flattens) {
            var found = go == null ? Array.Empty<MaskComponentBase>() : Components(go).Where(c => c.enabled).ToArray();
            flattens = found.Any(Flattens);
            return found.Select(c => c.gameObject).Distinct().ToArray();
        }
        static bool Flattens(MaskComponentBase mask) => mask is MapMaskBase shaped && shaped.flattenHeightmap;
        // What the game builds while it runs does not count, as for the parts of a group. A mask follows its holder
        // whichever edit moves it, a board's mask below the edited object included; only the edited object's own board
        // mask stays with the board family (GroundMasks.MovedByEdit), so each mask is handled once.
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
            // A mask of another kind than the shaped ones makes its modifiers in its own way: it counts what it holds.
            var modifiers = mask is MapMaskBase shaped ? Modifiers(shaped) : held.Length;
            return new GroundMaskState(IdOf(root, mask), mask.gameObject.name, enabled, Flattens(mask), new double[] { centre.x, centre.y, centre.z }, Axis(mask), modifiers, registrations, missing, Expected(mask, centre));
        }
        // The centre a registration of the shaped mask made now would hold, in map coordinates: the shape the mask makes
        // at its current pose (MapMaskBase.MakeMaskDescriptor, which only builds the descriptor), read as Registration
        // reads a stored one, moved from the scene to the map by the holder's own offset. Null for another kind of mask
        // or a shape that can't be read.
        static double[] Expected(MaskComponentBase mask, Vector3 mapCentre) {
            if (!(mask is MapMaskBase shaped)) return null;
            try {
                var fresh = Registration(TerrainMaskAccess.MakeMaskDescriptor(shaped)).Centre;
                var scene = mask.transform.position;
                return new double[] { mapCentre.x + (fresh[0] - scene.x), mapCentre.y + (fresh[1] - scene.y), mapCentre.z + (fresh[2] - scene.z) };
            } catch (Exception e) { PatcherLog.Debug("The shape of the ground mask on " + mask.gameObject.name + " can't be read: " + PatcherLog.Reason(e, useBaseException: true)); return null; }
        }
        // The terrain modifiers a shaped mask makes when it registers. Railroader 0.6.3, Map.Runtime.dll,
        // MapMaskBase.ApplyModifiers: one HeightmapModifier when flattenHeightmap is set, and one MaskModifier for each
        // mask target that TryCreateModifier accepts: a Biome target with a biome code from 1 to 255, and any other
        // target whose mask name the MaskName enum defines. MaskComponentBase.AddModifier stores one key for each.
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
        // The direction a rectangle mask's shape has on the ground where its object stands. Railroader 0.6.3,
        // Map.Runtime.dll: RectangleMapMask.MakeMaskDescriptor passes Quaternion.Euler(0, degrees, 0) * transform.rotation
        // and the size (sizeX, 0, sizeZ) to RectangleMaskDescriptor, whose constructor takes MaskRotation.YawDegrees of
        // that rotation, swaps the sides and adds 90 degrees when sizeX is the longer one, and lays the axis along the
        // longer side. A rectangle of size zero and every other kind of mask has no direction.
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
        // A stored rectangle shape (RectangleMaskDescriptor) holds the two ends of its long axis: EndpointA and EndpointB
        // are the centre plus and minus half the axis, so their midpoint is the centre the mask was made at. Any other
        // shape counts with the centre of its bounds. MapManager.AddModifier offsets a modifier added in world
        // coordinates to map coordinates (OffsetBy), which moves both ends alike, and the modifiers keep their shape as
        // given (HeightmapModifier and MaskModifier store it unchanged).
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
