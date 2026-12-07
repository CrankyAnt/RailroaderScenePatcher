// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Families {
    /// <summary>
    /// Central registry of all <see cref="ModFamily"/> modules for inventory observation and capability wiring.
    /// </summary>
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
            SceneObjectFamily.Top(),
            SceneObjectFamily.Child(),
            CrossingPadWorld.Descriptor(),
            CrossingCoverageWorld.Descriptor(),
            new CrossingObjectWorld(),
            CrossingEquipmentFamily.Mast(),
            CrossingEquipmentFamily.Bell(),
            new TrackSpanFamily(),
        };

        static readonly Dictionary<FamilyId, ModFamily> ById = Families.ToDictionary(family => family.FamilyId);

        /// <summary>Looks up a registered family descriptor by its <see cref="FamilyId"/>.</summary>
        internal static bool TryGet(FamilyId familyId, out ModFamily family) => ById.TryGetValue(familyId, out family);

        /// <summary>Registers families marked <see cref="ModFamily.RegisterEarly"/> before world terrain setup.</summary>
        internal static IReadOnlyList<SceneTargetHandler> RegisterEarlyCapabilities(FamilyRegistrationContext context) =>
            Register(Families.Where(family => family.RegisterEarly), context);

        /// <summary>Initializes terrain and ground-mask support and registers remaining world families.</summary>
        internal static IReadOnlyList<SceneTargetHandler> RegisterWorldCapabilities(FamilyRegistrationContext context) {
            try {
                context.TerrainWorld = new NativeTerrainWorld();
            } catch {
                context.TerrainWorld = null;
            }
            try {
                if (context.TerrainWorld == null) throw new InvalidOperationException("the terrain system is unavailable");
                context.GroundMaskWorld = new GroundMaskWorld(context.TerrainWorld);
                context.GroundMasks = new GroundMasks(context.GroundMaskWorld);
            } catch (Exception e) {
                context.GroundMasks = null;
                context.GroundMaskWorld = null;
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The patcher couldn't prepare to change ground masks: {reason}");
            }
            AttachMasks(context.MaskHandlers, context.GroundMasks);
            return Register(Families.Where(family => !family.RegisterEarly), context);
        }

        internal static void AttachMasks(IEnumerable<SceneTargetHandler> handlers, GroundMasks groundMasks) {
            if (handlers == null) return;
            foreach (var handler in handlers) handler.UseMasks(groundMasks);
        }

        static IReadOnlyList<SceneTargetHandler> Register(IEnumerable<ModFamily> selected, FamilyRegistrationContext context) {
            var maskHandlers = new List<SceneTargetHandler>();
            foreach (var family in selected) {
                try {
                    var handler = family.CreateHandler(context);
                    if (handler == null) continue;
                    context.Capabilities.Add(handler);
                    if (family.MovesGroundMasks) {
                        if (context.GroundMasks != null) handler.UseMasks(context.GroundMasks);
                        maskHandlers.Add(handler);
                    }
                } catch (Exception e) {
                    var reason = PatcherLog.Reason(e, useBaseException: true);
                    family.OnUnavailable(context, reason);
                }
            }
            return maskHandlers;
        }
    }
}
