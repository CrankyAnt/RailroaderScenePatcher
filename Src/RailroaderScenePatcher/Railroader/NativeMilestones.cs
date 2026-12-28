// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Core;
using Game.Progression;
using Game.State;
using Model.Ops;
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
        && MemberCheck.Field<TrackConstructionMilestone>("constructTrackGroups", typeof(List<string>))
        && MemberCheck.Method<Graph>(
            "SegmentsInGroups",
            typeof(IEnumerable<TrackSegment>),
            typeof(IReadOnlyList<string>),
            typeof(bool)
        )
        && MemberCheck.Field<TrackActivationMilestone>("trackGroups", typeof(List<string>))
        && MemberCheck.Field<MapFeature>("trackGroupsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Property<MapFeature>("Unlocked", typeof(bool))
        && MemberCheck.Field<MapFeature>("mapObjectsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Property<MapFeatureManager>("Shared", typeof(MapFeatureManager));

    static readonly bool hasPlaces =
        hasMilestones
        && MemberCheck.Property<TrackSegment>("Curve", typeof(BezierCurve))
        && MemberCheck.Field<MapFeature>("gameObjectsEnableOnUnlock", typeof(GameObject[]));

    static readonly bool hasOrder =
        hasMilestones && MemberCheck.Property<Milestone>("Prerequisites", typeof(IReadOnlyList<Milestone>));

    static readonly bool hasProgress =
        MemberCheck.Property<StateManager>("IsSandbox", typeof(bool))
        && MemberCheck.Property<Progression>("Shared", typeof(Progression))
        && MemberCheck.Property<Progression>("Milestones", typeof(Milestone[]))
        && MemberCheck.Property<Milestone>("Identifier", typeof(string))
        && MemberCheck.Property<Milestone>("State", typeof(MilestoneState));

    static readonly bool hasTrackState =
        MemberCheck.Property<TrackSegment>("ConstructionState", typeof(TrackConstructionState))
        && MemberCheck.Property<Graph>("AllSegments", typeof(IEnumerable<TrackSegment>))
        && MemberCheck.Field<Graph>("enabledGroupIds", typeof(List<string>))
        && MemberCheck.Field<Graph>("availableGroupIds", typeof(List<string>))
        && MemberCheck.Field<MapFeature>("trackGroupsAvailableOnUnlock", typeof(string[]))
        && MemberCheck.Field<MapFeature>("gameObjectsEnableOnUnlock", typeof(GameObject[]))
        && MemberCheck.Field<MapFeature>("areaIdsEnableOnUnlock", typeof(string[]))
        && MemberCheck.Field<MapFeature>("includeIndustryIds", typeof(string[]))
        && MemberCheck.Field<MapFeature>("includeIndustryComponentIds", typeof(string[]));

    static readonly bool canComplete =
        hasProgress
        && MemberCheck.Property<StateManager>("Shared", typeof(StateManager))
        && MemberCheck.Property<StateManager>("IsSessionReady", typeof(bool))
        && MemberCheck.Property<StateManager>("IsHost", typeof(bool))
        && MemberCheck.Method<Progression>("Advance", typeof(void), typeof(Milestone))
        && MemberCheck.Property<Milestone>("PrerequisitesCompleted", typeof(bool))
        && MemberCheck.Property<DeliveryMilestone>("industryComponent", typeof(ProgressionIndustryComponent));

    const string Unavailable = "The milestones are unavailable",
        ProgressionUnavailable = "Railroad progression is unavailable";
    Milestone[] milestones = Array.Empty<Milestone>();
    readonly Dictionary<string, string[]> unlocks = new(StringComparer.Ordinal);
    MapFeatureManager? map;

    (int Frame, ILookup<string, TrackSegment> ByGroup)? track;

    internal Dictionary<string, MilestoneProgress> Viewed { get; } = new(StringComparer.Ordinal);

    public IReadOnlyList<(string Id, string Title)> MilestonesOf(MilestoneKind kind)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return kind switch
        {
            MilestoneKind.Construction => Listed<TrackConstructionMilestone>(),
            MilestoneKind.Activation => Listed<TrackActivationMilestone>(),
            _ => Listed<DeliveryMilestone>(),
        };
    }

    public MilestoneStatus? StatusOf(string milestone)
    {
        if (ModScenePatchFiles.IsMapEditor)
            return null;
        MemberCheck.Require(canComplete, ProgressionUnavailable);
        return ReadStatus(milestone);
    }

    public void Complete(string milestone)
    {
        MemberCheck.Require(canComplete, ProgressionUnavailable);
        CompleteInProgression(milestone);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static MilestoneStatus? ReadStatus(string id)
    {
        var railroad = StateManager.Shared;
        if (railroad == null || !railroad.IsSessionReady || !StateManager.IsHost || StateManager.IsSandbox)
            return null;
        return InProgression(id) is { } milestone
            ? new MilestoneStatus(ProgressOf(milestone), milestone.PrerequisitesCompleted)
            : null;
    }

    static Milestone? InProgression(string id)
    {
        var progression = Progression.Shared;
        return progression == null
            ? null
            : progression.Milestones.FirstOrDefault(milestone => milestone.Identifier == id);
    }

    static MilestoneProgress ProgressOf(Milestone milestone) =>
        milestone.State switch
        {
            MilestoneState.NotStarted => MilestoneProgress.NotStarted,
            MilestoneState.Completed => MilestoneProgress.Completed,
            _ => MilestoneProgress.InProgress,
        };

    public MilestoneProgress? ProgressOf(string milestone)
    {
        MemberCheck.Require(hasMilestones && hasProgress && hasTrackState, Unavailable);
        return ReadProgress(milestone);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    MilestoneProgress? ReadProgress(string id)
    {
        ReadMap();
        var milestone = milestones.FirstOrDefault(milestone => milestone.Identifier == id);
        if (milestone == null)
            return null;
        if (!ModScenePatchFiles.IsMapEditor && !StateManager.IsSandbox)
            return InProgression(id) is { } played ? ProgressOf(played) : MilestoneProgress.NotStarted;
        var completing = milestone.enableFeaturesOnComplete.Where(feature => feature != null).ToArray();
        var viewed = Viewed.TryGetValue(id, out var progress) ? progress : MilestoneProgress.Completed;
        var startOnMap = milestone.enableFeaturesOnStart.All(feature => feature == null || IsOnMap(feature));
        var started = startOnMap && viewed != MilestoneProgress.NotStarted;
        var completed =
            completing.Length == 0
                ? started && viewed == MilestoneProgress.Completed
                : startOnMap && completing.All(feature => feature.Unlocked);
        return completed && IsBuilt(milestone) ? MilestoneProgress.Completed
            : started ? MilestoneProgress.InProgress
            : MilestoneProgress.NotStarted;
    }

    static bool IsOnMap(MapFeature feature) =>
        feature.Unlocked
        || AddsOnlyTrack(feature)
            && Graph.Shared is var graph
            && graph != null
            && (feature.trackGroupsEnableOnUnlock ?? Array.Empty<string>()).All(graph.enabledGroupIds.Contains)
            && (feature.trackGroupsAvailableOnUnlock ?? Array.Empty<string>()).All(graph.availableGroupIds.Contains);

    static bool AddsOnlyTrack(MapFeature feature) =>
        new Array?[]
        {
            feature.gameObjectsEnableOnUnlock,
            feature.mapObjectsEnableOnUnlock,
            feature.areaIdsEnableOnUnlock,
            feature.includeIndustryIds,
            feature.includeIndustryComponentIds,
        }.All(added => added is not { Length: > 0 });

    bool IsBuilt(Milestone milestone) =>
        milestone is not TrackConstructionMilestone constructing
        || TrackOf(constructing).All(segment => segment.ConstructionState == TrackConstructionState.Complete);

    internal IEnumerable<TrackSegment> TrackOf(TrackConstructionMilestone milestone)
    {
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var read =
            track is { } kept && kept.Frame == Time.frameCount
                ? kept
                : (Frame: Time.frameCount, ByGroup: graph.AllSegments.ToLookup(segment => segment.groupId));
        track = read;
        return milestone.constructTrackGroups.Distinct().SelectMany(group => read.ByGroup[group]);
    }

    internal IEnumerable<string> NotCompleted()
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        ReadMap();
        return milestones
            .Select(milestone => milestone.Identifier)
            .Where(id => ProgressOf(id) != MilestoneProgress.Completed);
    }

    public IReadOnlyList<string> PrerequisitesOf(string milestone)
    {
        MemberCheck.Require(hasOrder, Unavailable);
        return ReadPrerequisites(milestone);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    string[] ReadPrerequisites(string id)
    {
        ReadMap();
        return milestones.Where(milestone => milestone.Identifier == id).SelectMany(PrerequisitesOf).ToArray();
    }

    internal static IEnumerable<string> PrerequisitesOf(Milestone milestone) =>
        milestone.Prerequisites.Where(required => required != null).Select(required => required.Identifier);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CompleteInProgression(string id)
    {
        var progression = Progression.Shared;
        var milestone = progression.Milestones.First(milestone => milestone.Identifier == id);
        if (milestone is DeliveryMilestone delivery && delivery.industryComponent == null)
            throw new InvalidOperationException("This delivery milestone's industry isn't on the map");
        progression.Advance(milestone);
    }

    public IReadOnlyList<string> SegmentsOf(string milestone)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadSegments(milestone);
    }

    public IReadOnlyList<double[]> PlacesOf(string milestone) =>
        hasPlaces ? ReadPlaces(milestone) : Array.Empty<double[]>();

    public TrackMilestone? MilestoneOf(string segment)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadMilestoneOf(segment);
    }

    public string? ActivationOf(string segment)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadActivationOf(segment);
    }

    public MilestoneMap ReadOrder()
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        ReadMap();
        return NativeMilestoneMap.Read(milestones);
    }

    public IReadOnlyList<string>? UnlocksOf(string deliveryMilestone)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        return ReadUnlocks(deliveryMilestone);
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
        unlocks.Clear();
        foreach (var milestone in milestones.OfType<DeliveryMilestone>())
            unlocks[milestone.Identifier] = milestone
                .enableFeaturesOnComplete.Where(feature => feature != null)
                .SelectMany(feature => feature.mapObjectsEnableOnUnlock ?? Array.Empty<string>())
                .ToArray();
        map = current;
    }

    internal Milestone Find(string id)
    {
        MemberCheck.Require(hasMilestones, Unavailable);
        ReadMap();
        return milestones.First(milestone => milestone.Identifier == id);
    }

    static string TitleOf(Milestone milestone) =>
        String.IsNullOrWhiteSpace(milestone.Title) ? milestone.Identifier : milestone.Title;

    [MethodImpl(MethodImplOptions.NoInlining)]
    (string, string)[] Listed<T>()
        where T : Milestone
    {
        ReadMap();
        return milestones
            .OfType<T>()
            .Select(milestone => (milestone.Identifier, Title: TitleOf(milestone)))
            .OrderBy(milestone => milestone.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    string[] ReadSegments(string id)
    {
        ReadMap();
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var groups = milestones.Where(milestone => milestone.Identifier == id).SelectMany(GroupsOf).ToArray();
        return graph
            .SegmentsInGroups(groups, includeGroupDisabled: true)
            .Select(segment => segment.id)
            .Where(segment => ReadMilestoneOf(segment)?.Id == id)
            .ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    double[][] ReadPlaces(string id)
    {
        var milestone = Find(id);
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        return graph
            .SegmentsInGroups(GroupsOf(milestone).ToArray(), includeGroupDisabled: true)
            .Where(segment => segment.a != null && segment.b != null)
            .Select(segment => segment.Curve.GetPoint(.5f))
            .Concat(
                FeaturesOf(milestone)
                    .SelectMany(feature => feature.gameObjectsEnableOnUnlock ?? Array.Empty<GameObject>())
                    .Where(unlocked => unlocked != null)
                    .SelectMany(unlocked => unlocked.GetComponentsInChildren<Renderer>(true))
                    .Select(renderer => SceneCoordinates.MapPosition(renderer.transform))
            )
            .Select(place => new double[] { place.x, place.y, place.z })
            .ToArray();
    }

    static IEnumerable<string> GroupsOf(Milestone milestone) =>
        (
            milestone switch
            {
                TrackConstructionMilestone constructing => constructing.constructTrackGroups,
                TrackActivationMilestone opening => opening.trackGroups,
                _ => Enumerable.Empty<string>(),
            }
        ).Concat(EnabledGroups(milestone));

    static IEnumerable<string> EnabledGroups(Milestone milestone) =>
        FeaturesOf(milestone).SelectMany(feature => feature.trackGroupsEnableOnUnlock ?? Array.Empty<string>());

    internal static IEnumerable<MapFeature> FeaturesOf(Milestone milestone) =>
        milestone.enableFeaturesOnStart.Concat(milestone.enableFeaturesOnComplete).Where(feature => feature != null);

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
            return new TrackMilestone(constructing.Identifier, TitleOf(constructing), true);
        if (ActivationWith(track) != null)
            return null;
        var enabling = milestones.FirstOrDefault(milestone => EnabledGroups(milestone).Contains(track.groupId));
        return enabling == null ? null : new TrackMilestone(enabling.Identifier, TitleOf(enabling), false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    string? ReadActivationOf(string segment)
    {
        ReadMap();
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var track = graph.GetSegment(segment);
        var opening = track == null ? null : ActivationWith(track);
        return opening == null ? null : opening.Identifier;
    }

    TrackActivationMilestone? ActivationWith(TrackSegment track) =>
        milestones
            .OfType<TrackActivationMilestone>()
            .FirstOrDefault(opens => opens.trackGroups.Contains(track.groupId));

    [MethodImpl(MethodImplOptions.NoInlining)]
    string[]? ReadUnlocks(string deliveryMilestone)
    {
        ReadMap();
        return unlocks.TryGetValue(deliveryMilestone, out var objects) ? objects : null;
    }
}
