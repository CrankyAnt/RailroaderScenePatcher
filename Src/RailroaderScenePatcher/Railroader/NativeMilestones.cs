// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class NativeMilestones : IMilestoneScene
{
    static readonly bool hasMilestones =
        MemberCheck.Property<Milestone>("Identifier", typeof(string))
        && MemberCheck.Field<Milestone>("enableFeaturesOnComplete", typeof(List<MapFeature>))
        && MemberCheck.Property<MapFeature>("Unlocked", typeof(bool))
        && MemberCheck.Field<MapFeature>("mapObjectsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Property<MapFeatureManager>("Shared", typeof(MapFeatureManager));

    readonly Dictionary<string, (MapFeature[] Features, string[] Objects)> deliveries = new(StringComparer.Ordinal);
    MapFeatureManager? map;

    public MilestoneUnlock? UnlockOf(string deliveryMilestone)
    {
        MemberCheck.Require(hasMilestones, "The delivery milestones are unavailable");
        return ReadUnlock(deliveryMilestone);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    MilestoneUnlock? ReadUnlock(string deliveryMilestone)
    {
        var current = MapFeatureManager.Shared;
        if (current == null)
            throw new InvalidOperationException("The map features are unavailable");
        if (map != current)
        {
            deliveries.Clear();
            foreach (var milestone in UnityEngine.Object.FindObjectsByType<DeliveryMilestone>(FindObjectsSortMode.None))
            {
                var features = milestone.enableFeaturesOnComplete.Where(feature => feature != null).ToArray();
                deliveries[milestone.Identifier] = (
                    features,
                    features.SelectMany(feature => feature.mapObjectsEnableOnUnlock ?? Array.Empty<string>()).ToArray()
                );
            }
            map = current;
        }
        return deliveries.TryGetValue(deliveryMilestone, out var delivery)
            ? new MilestoneUnlock(delivery.Features.All(feature => feature.Unlocked), delivery.Objects)
            : null;
    }
}
