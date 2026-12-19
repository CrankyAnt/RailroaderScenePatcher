// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Families;

internal static class ModFamilyRegistry
{
    static readonly ModFamily[] Families =
    {
        new LocationSignFamily(),
        new BridgeFamily(),
        new StationMapIconFamily(),
        new BridgeConstructionFamily(),
        new SpawnPointFamily(),
        TrackMarkerFamily.Descriptor(),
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

    internal static bool TryGet(FamilyId familyId, [NotNullWhen(true)] out ModFamily? family) =>
        ById.TryGetValue(familyId, out family);

    internal static IReadOnlyList<SceneTargetHandler> RegisterEarlyCapabilities(FamilyRegistrationContext context) =>
        Register(Families.Where(family => family.RegisterEarly), context);

    internal static IReadOnlyList<SceneTargetHandler> RegisterWorldCapabilities(FamilyRegistrationContext context)
    {
        try
        {
            context.TerrainWorld = new NativeTerrainWorld();
        }
        catch
        {
            context.TerrainWorld = null;
        }
        try
        {
            var terrain = context.TerrainWorld
                ?? throw new InvalidOperationException("the terrain system is unavailable");
            context.GroundMasks = new GroundMasks(context.GroundMaskWorld = new GroundMaskWorld(terrain));
        }
        catch (Exception e)
        {
            context.GroundMasks = null;
            context.GroundMaskWorld = null;
            PatcherLog.Debug(
                "The patcher couldn't prepare to change ground masks: " + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        AttachMasks(context.MaskHandlers, context.GroundMasks);
        return Register(Families.Where(family => !family.RegisterEarly), context);
    }

    internal static void AttachMasks(IEnumerable<SceneTargetHandler>? handlers, GroundMasks? groundMasks)
    {
        if (handlers == null || groundMasks == null)
            return;
        foreach (var handler in handlers)
            handler.UseMasks(groundMasks);
    }

    static List<SceneTargetHandler> Register(IEnumerable<ModFamily> selected, FamilyRegistrationContext context)
    {
        var maskHandlers = new List<SceneTargetHandler>();
        foreach (var family in selected)
        {
            try
            {
                var handler = family.CreateHandler(context);
                if (handler == null)
                    continue;
                context.Capabilities.Add(handler);
                if (family.MovesGroundMasks)
                {
                    if (context.GroundMasks != null)
                        handler.UseMasks(context.GroundMasks);
                    maskHandlers.Add(handler);
                }
            }
            catch (Exception e)
            {
                family.OnUnavailable(context, PatcherLog.Reason(e, useBaseException: true) ?? "");
            }
        }
        return maskHandlers;
    }
}
