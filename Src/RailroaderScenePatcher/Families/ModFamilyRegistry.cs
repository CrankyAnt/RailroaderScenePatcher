// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;

namespace RailroaderScenePatcher {
    // Registry of migrated Mod family modules for NativeInventory observation and EntryPoint capability wiring.
    internal static class ModFamilyRegistry {
        static readonly ModFamily[] Families = {
            new LocationSignFamily(),
            new BridgeFamily(),
            new StationMapIconFamily(),
            new BridgeConstructionFamily(),
            new SpawnPointFamily(),
            TrackMarkerWorld.Descriptor(),
            MilepostFamily.Descriptor(),
            StarterPlacementFamily.Descriptor(),
        };

        static readonly Dictionary<FamilyId, ModFamily> ById = Families.ToDictionary(family => family.FamilyId);

        internal static bool TryGet(FamilyId familyId, out ModFamily family) => ById.TryGetValue(familyId, out family);

        internal static bool MovesGroundMasks(FamilyId familyId) =>
            ById.TryGetValue(familyId, out var family) && family.MovesGroundMasks;

        internal static IReadOnlyList<SceneTargetHandler> RegisterEarlyCapabilities(FamilyRegistrationContext context) =>
            Register(Families.Where(family => family.RegisterEarly), context);

        internal static IReadOnlyList<SceneTargetHandler> RegisterWorldCapabilities(FamilyRegistrationContext context) =>
            Register(Families.Where(family => !family.RegisterEarly), context);

        internal static void AttachMasks(IEnumerable<SceneTargetHandler> handlers, GroundMasks groundMasks) {
            if (handlers == null) return;
            foreach (var handler in handlers) handler.UseMasks(groundMasks);
        }

        static IReadOnlyList<SceneTargetHandler> Register(IEnumerable<ModFamily> selected, FamilyRegistrationContext context) {
            var maskHandlers = new List<SceneTargetHandler>();
            foreach (var family in selected) {
                try {
                    var handler = family.CreateHandler(context);
                    context.Capabilities.Add(handler);
                    if (family.MovesGroundMasks) maskHandlers.Add(handler);
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e, useBaseException: true);
                    family.OnUnavailable(context, reason);
                }
            }
            return maskHandlers;
        }
    }
}
