// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;

namespace RailroaderScenePatcher {
    // Registry of migrated Mod family modules for NativeInventory observation and EntryPoint capability wiring.
    internal static class ModFamilyRegistry {
        static readonly IModFamily[] Families = {
            new BridgeFamily(),
            new StationMapIconFamily(),
        };

        static readonly Dictionary<FamilyId, IModFamily> ById = Families.ToDictionary(family => family.FamilyId);

        internal static bool TryGet(FamilyId familyId, out IModFamily family) => ById.TryGetValue(familyId, out family);

        internal static bool MovesGroundMasks(FamilyId familyId) =>
            ById.TryGetValue(familyId, out var family) && family.MovesGroundMasks;

        internal static void RegisterCapabilities(SceneCapabilities capabilities, GroundMasks groundMasks) {
            foreach (var family in Families) {
                try {
                    capabilities.Add(family.CreateHandler(groundMasks));
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e, useBaseException: true);
                    capabilities.AddUnavailable(family.Structure, reason);
                    PatcherLog.Debug(family.UnavailableLogPrefix + reason);
                }
            }
        }
    }
}
