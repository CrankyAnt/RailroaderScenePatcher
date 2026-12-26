// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class NativeMilestones : IMilestoneScene
{
    static readonly bool hasMilestones =
        MemberCheck.Property<Milestone>("Identifier", typeof(string))
        && MemberCheck.Property<Milestone>("Title", typeof(string))
        && MemberCheck.Field<Milestone>("enableFeaturesOnStart", typeof(List<MapFeature>))
        && MemberCheck.Field<Milestone>("enableFeaturesOnComplete", typeof(List<MapFeature>))
        && MemberCheck.Method<TrackConstructionMilestone>(
            "FindForSegment",
            typeof(TrackConstructionMilestone),
            typeof(IEnumerable<Milestone>),
            typeof(TrackSegment)
        )
        && MemberCheck.Field<TrackActivationMilestone>("trackGroups", typeof(List<string>))
        && MemberCheck.Field<MapFeature>("trackGroupsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Property<MapFeature>("Unlocked", typeof(bool))
        && MemberCheck.Field<MapFeature>("mapObjectsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Property<MapFeatureManager>("Shared", typeof(MapFeatureManager));

    const string Unavailable = "The milestones are unavailable";
    Milestone[] milestones = Array.Empty<Milestone>();
    readonly Dictionary<string, (MapFeature[] Features, string[] Objects)> deliveries = new(StringComparer.Ordinal);
    MapFeatureManager? map;

    public IReadOnlyList<(string Id, string Title)> DeliveryMilestones
    {
        get
        {
            MemberCheck.Require(hasMilestones, Unavailable);
            return ReadDeliveries();
        }
    }

    public TrackMilestone? MilestoneOf(string segment)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadMilestoneOf(segment);
    }

    public MilestoneUnlock? UnlockOf(string deliveryMilestone)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadUnlock(deliveryMilestone);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void ReadMap()
    {
        var current = MapFeatureManager.Shared;
        if (current == null)
            throw new InvalidOperationException("The map features are unavailable");
        if (map == current)
            return;
        milestones = UnityEngine.Object.FindObjectsByType<Milestone>(FindObjectsSortMode.None);
        deliveries.Clear();
        foreach (var milestone in milestones.OfType<DeliveryMilestone>())
        {
            var features = milestone.enableFeaturesOnComplete.Where(feature => feature != null).ToArray();
            deliveries[milestone.Identifier] = (
                features,
                features.SelectMany(feature => feature.mapObjectsEnableOnUnlock ?? Array.Empty<string>()).ToArray()
            );
        }
        map = current;
    }

    static string TitleOf(Milestone milestone) =>
        String.IsNullOrWhiteSpace(milestone.Title) ? milestone.Identifier : milestone.Title;

    [MethodImpl(MethodImplOptions.NoInlining)]
    (string, string)[] ReadDeliveries()
    {
        ReadMap();
        return milestones
            .OfType<DeliveryMilestone>()
            .Select(milestone => (milestone.Identifier, Title: TitleOf(milestone)))
            .OrderBy(milestone => milestone.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    TrackMilestone? ReadMilestoneOf(string segment)
    {
        ReadMap();
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var track = graph.GetSegment(segment);
        if (track == null)
            return null;
        var constructing = TrackConstructionMilestone.FindForSegment(milestones, track);
        if (constructing != null)
            return new TrackMilestone(TitleOf(constructing), true);
        if (milestones.OfType<TrackActivationMilestone>().Any(opens => opens.trackGroups.Contains(track.groupId)))
            return null;
        var enabling = milestones.FirstOrDefault(milestone =>
            milestone
                .enableFeaturesOnStart.Concat(milestone.enableFeaturesOnComplete)
                .Any(feature => feature != null && feature.trackGroupsEnableOnUnlock?.Contains(track.groupId) == true)
        );
        return enabling == null ? null : new TrackMilestone(TitleOf(enabling), false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    MilestoneUnlock? ReadUnlock(string deliveryMilestone)
    {
        ReadMap();
        return deliveries.TryGetValue(deliveryMilestone, out var delivery)
            ? new MilestoneUnlock(delivery.Features.All(feature => feature.Unlocked), delivery.Objects)
            : null;
    }
}
