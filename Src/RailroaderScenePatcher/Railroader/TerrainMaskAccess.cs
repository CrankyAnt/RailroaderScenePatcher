// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Map.Runtime;
using Map.Runtime.MaskComponents;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public Map.Runtime terrain and ground-mask internals (ADR 0004).
    internal static class TerrainMaskAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasModifierStorage = CheckModifierStorage();
        static readonly bool hasModifierKeys = typeof(MaskComponentBase).GetField("_modifierKeys", Flags)?.FieldType == typeof(HashSet<string>);
        static readonly bool hasMapMaskMembers = typeof(MapMaskBase).GetField("maskTargets", Flags)?.FieldType == typeof(List<MaskTarget>)
            && HarmonyHost.FindMethod(typeof(MapMaskBase), "MakeMaskDescriptor")?.ReturnType == typeof(IMaskDescriptor);
        static readonly bool hasRectangleEndpoints = typeof(RectangleMaskDescriptor).GetField("EndpointA", Flags)?.FieldType == typeof(Vector3)
            && typeof(RectangleMaskDescriptor).GetField("EndpointB", Flags)?.FieldType == typeof(Vector3);

        static bool CheckModifierStorage() {
            var masks = typeof(MapManager).GetField("_maskModifiers", Flags);
            var heights = typeof(MapManager).GetField("_heightmapModifiers", Flags);
            return masks != null && heights != null
                && masks.FieldType.GetField("_modifiers", Flags) != null
                && heights.FieldType.GetField("_modifiers", Flags) != null;
        }

        internal static void RequireBoardTerrainMembers() {
            if (!hasModifierStorage || !hasModifierKeys) throw new MissingMemberException("Board registration members unavailable");
        }

        internal static void RequireGroundMaskMembers() {
            if (!hasModifierKeys || !hasMapMaskMembers) throw new MissingMemberException("The ground mask registration members are unavailable.");
        }

        internal static IMaskDescriptor StoredMask(MapManager terrain, string key) {
            if (terrain == null || key == null) return null;
            if (!hasModifierStorage) throw new MissingMemberException("Terrain modifier storage unavailable");
            return ReadStoredMask(terrain, key);
        }

        internal static HashSet<string> ModifierKeys(MaskComponentBase mask) {
            if (mask == null) return null;
            if (!hasModifierKeys) throw new MissingFieldException(typeof(MaskComponentBase).FullName, "_modifierKeys");
            return ReadModifierKeys(mask);
        }

        internal static List<MaskTarget> MaskTargets(MapMaskBase mask) {
            if (mask == null) return null;
            if (!hasMapMaskMembers) throw new MissingFieldException(typeof(MapMaskBase).FullName, "maskTargets");
            return ReadMaskTargets(mask);
        }

        internal static IMaskDescriptor MakeMaskDescriptor(MapMaskBase mask) {
            if (!hasMapMaskMembers) throw new MissingMethodException(typeof(MapMaskBase).FullName, "MakeMaskDescriptor");
            return CallMakeMaskDescriptor(mask);
        }

        internal static bool TryRectangleEndpoints(IMaskDescriptor descriptor, out Vector3 a, out Vector3 b) {
            if (hasRectangleEndpoints && descriptor is RectangleMaskDescriptor rectangle) {
                ReadRectangleEndpoints(rectangle, out a, out b);
                return true;
            }
            a = default;
            b = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IMaskDescriptor ReadStoredMask(MapManager terrain, string key) {
            var maskStore = terrain._maskModifiers?._modifiers;
            if (maskStore == null) throw new MissingMemberException("Terrain modifier storage unavailable");
            if (maskStore.TryGetValue(key, out var maskMod)) return maskMod.Mask;
            var heightStore = terrain._heightmapModifiers?._modifiers;
            if (heightStore == null) throw new MissingMemberException("Terrain modifier storage unavailable");
            return heightStore.TryGetValue(key, out var heightMod) ? heightMod.Mask : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static HashSet<string> ReadModifierKeys(MaskComponentBase mask) => mask._modifierKeys;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<MaskTarget> ReadMaskTargets(MapMaskBase mask) => mask.maskTargets;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IMaskDescriptor CallMakeMaskDescriptor(MapMaskBase mask) => mask.MakeMaskDescriptor();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ReadRectangleEndpoints(RectangleMaskDescriptor descriptor, out Vector3 a, out Vector3 b) {
            a = descriptor.EndpointA;
            b = descriptor.EndpointB;
        }
    }
}
