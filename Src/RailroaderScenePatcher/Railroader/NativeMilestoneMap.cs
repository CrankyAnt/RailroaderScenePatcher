// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Progression;
using Model.Ops;
using RailroaderScenePatcher.Core.Editing;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class NativeMilestoneMap
{
    static readonly bool available =
        MemberCheck.Property<Milestone>("Prerequisites", typeof(IReadOnlyList<Milestone>))
        && MemberCheck.Property<TrackConstructionMilestone>("TrackGroupsForReachabilityCheck")
        && MemberCheck.Field<Progression>("enableFeaturesAtStart", typeof(MapFeature[]))
        && MemberCheck.Method<MapFeatureManager>(
            "FeaturesEnablingTrackGroup",
            typeof(IEnumerable<MapFeature>),
            typeof(string)
        )
        && MemberCheck.Method<MapFeatureManager>(
            "FeaturesMakingTrackGroupAvailable",
            typeof(IEnumerable<MapFeature>),
            typeof(string)
        )
        && MemberCheck.Property<MapFeatureManager>("AvailableFeatures", typeof(IEnumerable<MapFeature>))
        && MemberCheck.Method<MapFeature>("ResolveAreasEnableOnUnlock", typeof(IEnumerable<Area>))
        && MemberCheck.Method<MapFeature>("ResolveExcludeIndustries", typeof(IEnumerable<Industry>))
        && MemberCheck.Method<MapFeature>("ResolveIncludeIndustries", typeof(IEnumerable<Industry>))
        && MemberCheck.Method<MapFeature>("ResolveIncludeIndustryComponents", typeof(IEnumerable<IndustryComponent>))
        && MemberCheck.Property<Graph>("AllSegments", typeof(IEnumerable<TrackSegment>))
        && MemberCheck.Property<Graph>("Turntables", typeof(IEnumerable<Turntable>))
        && MemberCheck.Field<Graph>("enabledGroupIds", typeof(List<string>))
        && MemberCheck.Field<Graph>("availableGroupIds", typeof(List<string>))
        && MemberCheck.Property<TrackSegment>("IsRightOfWay", typeof(bool))
        && MemberCheck.Field<Turntable>("nodes", typeof(List<TrackNode>))
        && MemberCheck.Property<OpsController>("AllInterchanges", typeof(Interchange[]))
        && MemberCheck.Property<Interchange>("Industry", typeof(Industry))
        && MemberCheck.Field<Interchange>("trackSpans", typeof(TrackSpan[]))
        && MemberCheck.Method<TrackSpan>("GetSegments", typeof(IReadOnlyCollection<TrackSegment>));

    internal static MilestoneMap Read(IReadOnlyList<Milestone> milestones)
    {
        MemberCheck.Require(available, "The order of milestones is unavailable");
        return ReadMap(milestones);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static MilestoneMap ReadMap(IReadOnlyList<Milestone> milestones)
    {
        var graph = Graph.Shared;
        var ops = OpsController.Shared;
        if (graph == null || ops == null || ops.AllInterchanges == null)
            throw new InvalidOperationException("The track graph or its interchanges are unavailable");
        var features = MapFeatureManager.Shared;
        var fromStart = new HashSet<MapFeature>(
            UnityEngine
                .Object.FindObjectsByType<Progression>(FindObjectsSortMode.None)
                .SelectMany(progression => progression.enableFeaturesAtStart)
        );

        IEnumerable<IReadOnlyCollection<string>> Opening(IEnumerable<MapFeature> opening, bool withoutFeature)
        {
            var any = opening.ToArray();
            if (any.Length == 0 ? withoutFeature : any.Any(fromStart.Contains))
                yield break;
            yield return milestones
                .Where(milestone => NativeMilestones.FeaturesOf(milestone).Any(any.Contains))
                .Select(milestone => milestone.Identifier)
                .ToArray();
        }

        OpenedBy TrackOpening(string group) =>
            new(
                Opening(features.FeaturesEnablingTrackGroup(group), graph.enabledGroupIds.Contains(group))
                    .Concat(
                        Opening(
                            features.FeaturesMakingTrackGroupAvailable(group),
                            graph.availableGroupIds.Contains(group)
                        )
                    )
                    .ToArray()
            );

        OpenedBy InterchangeOpening(Interchange interchange)
        {
            var industry = interchange.Industry;
            var named = features
                .AvailableFeatures.Where(feature => feature.ResolveIncludeIndustries().Contains(industry))
                .ToArray();
            var opening =
                named.Length != 0
                    ? named
                    : features.AvailableFeatures.Where(feature =>
                        feature.ResolveAreasEnableOnUnlock().Any(area => area.Industries.Contains(industry))
                        && !feature.ResolveExcludeIndustries().Contains(industry)
                    );
            return new(
                Opening(opening, withoutFeature: true)
                    .Concat(
                        Opening(
                            features.AvailableFeatures.Where(feature =>
                                feature.ResolveIncludeIndustryComponents().Contains(interchange)
                            ),
                            withoutFeature: true
                        )
                    )
                    .ToArray()
            );
        }

        var segments = graph
            .AllSegments.Where(segment => segment.IsRightOfWay && segment.a != null && segment.b != null)
            .ToArray();
        var laid = new HashSet<TrackSegment>(segments);
        return new MilestoneMap(
            milestones.Select(NeedsOf).ToArray(),
            segments
                .Select(segment => segment.groupId)
                .Where(group => !String.IsNullOrEmpty(group))
                .Distinct()
                .ToDictionary(group => group, TrackOpening),
            segments.Select(segment => (segment.id, segment.groupId ?? "", segment.a.id, segment.b.id)).ToArray(),
            graph
                .Turntables.Select(turntable =>
                    turntable.nodes.Where(node => node != null).Select(node => node.id).ToArray()
                )
                .ToArray(),
            ops.AllInterchanges.Select(interchange =>
                    (
                        (IReadOnlyCollection<string>)
                            interchange
                                .trackSpans.SelectMany(span => span.GetSegments())
                                .Where(laid.Contains)
                                .Select(segment => segment.id)
                                .ToArray(),
                        InterchangeOpening(interchange)
                    )
                )
                .ToArray()
        );
    }

    static MilestoneNeeds NeedsOf(Milestone milestone) =>
        new(
            milestone.Identifier,
            milestone
                .Prerequisites.Where(prerequisite => prerequisite != null)
                .Select(prerequisite => prerequisite.Identifier)
                .ToArray(),
            (milestone as IMilestoneRequiresReachableNeighbor)?.TrackGroupsForReachabilityCheck
        );
}
