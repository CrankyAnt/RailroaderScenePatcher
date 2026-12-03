// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System;
using Map.Runtime.MaskComponents;
using Map.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // JIT-isolated access to non-public Map.Runtime terrain and ground-mask internals (ADR 0004).
    internal static class TerrainMaskAccess {
        static readonly bool hasModifierStorage = MemberCheck.Field(MemberCheck.FieldType<MapManager>("_maskModifiers"), "_modifiers")
            && MemberCheck.Field(MemberCheck.FieldType<MapManager>("_heightmapModifiers"), "_modifiers");
        static readonly bool hasModifierKeys = MemberCheck.Field<MaskComponentBase>("_modifierKeys", typeof(HashSet<string>));
        static readonly bool hasMapMaskMembers = MemberCheck.Field<MapMaskBase>("maskTargets", typeof(List<MaskTarget>))
            && MemberCheck.Method<MapMaskBase>("MakeMaskDescriptor", typeof(IMaskDescriptor));
        static readonly bool hasRectangleEndpoints = MemberCheck.Field<RectangleMaskDescriptor>("EndpointA", typeof(Vector3))
            && MemberCheck.Field<RectangleMaskDescriptor>("EndpointB", typeof(Vector3));

        internal static void RequireBoardTerrainMembers() =>
            MemberCheck.Require(hasModifierStorage && hasModifierKeys, "Board registration members unavailable");

        internal static void RequireGroundMaskMembers() =>
            MemberCheck.Require(hasModifierKeys && hasMapMaskMembers, "The ground mask registration members are unavailable.");

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static IMaskDescriptor StoredMask(MapManager terrain, string key) {
            if (terrain == null || key == null) return null;
            var maskStore = terrain._maskModifiers?._modifiers ?? throw new MissingMemberException("Terrain modifier storage unavailable");
            if (maskStore.TryGetValue(key, out var maskMod)) return maskMod.Mask;
            var heightStore = terrain._heightmapModifiers?._modifiers ?? throw new MissingMemberException("Terrain modifier storage unavailable");
            return heightStore.TryGetValue(key, out var heightMod) ? heightMod.Mask : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] internal static HashSet<string> ModifierKeys(MaskComponentBase mask) => mask?._modifierKeys;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static List<MaskTarget> MaskTargets(MapMaskBase mask) => mask?.maskTargets;
        [MethodImpl(MethodImplOptions.NoInlining)] internal static IMaskDescriptor MakeMaskDescriptor(MapMaskBase mask) => mask.MakeMaskDescriptor();

        internal static bool TryRectangleEndpoints(IMaskDescriptor descriptor, out Vector3 a, out Vector3 b) {
            if (hasRectangleEndpoints && descriptor is RectangleMaskDescriptor rectangle) {
                ReadRectangleEndpoints(rectangle, out a, out b);
                return true;
            }
            a = default; b = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ReadRectangleEndpoints(RectangleMaskDescriptor descriptor, out Vector3 a, out Vector3 b) {
            a = descriptor.EndpointA;
            b = descriptor.EndpointB;
        }
    }

    // Shared terrain-system adapter for location signs and ground masks: owns the MapManager
    // tile-built subscription, tile status/invalidation, and stored mask lookup without coupling families.
    internal sealed class NativeTerrainWorld : ITerrainWorld, IDisposable {
        MapManager terrain;
        readonly Action<Bounds> tileHandler;
        readonly InstanceSubscription tiles;

        public event Action<double[], double[]> TileBuilt;

        internal NativeTerrainWorld() {
            terrain = MapManager.Instance ?? throw new InvalidOperationException("the terrain system is unavailable");
            TerrainMaskAccess.RequireBoardTerrainMembers();
            _ = terrain.PendingInvalidationCount;
            _ = terrain.IsTerrainWorkIdle();
            tileHandler = OnTileBuilt;
            tiles = new InstanceSubscription(t => ((MapManager)t).OnTileBuilt += tileHandler, t => ((MapManager)t).OnTileBuilt -= tileHandler);
            tiles.Bind(terrain);
        }

        internal IMaskDescriptor StoredMask(string key) => TerrainMaskAccess.StoredMask(terrain, key);
        Vector2Int Tile(double[] position) => terrain.TilePositionFromPoint(new Vector3((float)position[0], (float)position[1], (float)position[2]));
        public bool TileLoaded(double[] position) => terrain.IsTileHeld(Tile(position));
        public void InvalidateTile(double[] position) => terrain.Invalidate(Tile(position));
        public bool TerrainIdle => terrain.IsTerrainWorkIdle() && terrain.PendingInvalidationCount == 0;
        public double Now => Time.realtimeSinceStartup;
        void OnTileBuilt(Bounds bounds) => TileBuilt?.Invoke(new double[] { bounds.min.x, bounds.min.y, bounds.min.z }, new double[] { bounds.max.x, bounds.max.y, bounds.max.z });

        // A load attempt over a retained world can find a replaced map manager.
        internal void Rebind() {
            var current = MapManager.Instance;
            if (current == null || ReferenceEquals(current, terrain)) return;
            tiles.Bind(current);
            terrain = current;
        }

        public void Dispose() { tiles?.Dispose(); }
    }
}
