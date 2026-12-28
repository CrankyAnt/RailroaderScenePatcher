// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Messages;
using Game.Mow;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using Track;

namespace RailroaderScenePatcher.Railroader;

internal sealed class MilestoneSteps
{
    const string Unavailable = "The state of track and map features is unavailable",
        TrackAppears = "Track appears";
    static readonly bool available =
        MemberCheck.Field<Milestone>("disableFeaturesOnComplete", typeof(List<MapFeature>))
        && MemberCheck.Field<MapFeature>("identifier", typeof(string))
        && new[]
        {
            "gameObjectsEnableOnUnlock",
            "mapObjectsEnableOnUnlock",
            "areaIdsEnableOnUnlock",
            "includeIndustryIds",
            "includeIndustryComponentIds",
        }.All(name => MemberCheck.Field<MapFeature>(name, typeof(Array)))
        && MemberCheck.Method<MapFeatureManager>("SetFeatureEnables", typeof(void), typeof(Dictionary<string, bool>))
        && MemberCheck.Property<TrackSegment>("IsRightOfWay", typeof(bool))
        && MemberCheck.Property<TrackSegment>("ConstructionState", typeof(TrackConstructionState))
        && MemberCheck.Property<TrackConditionController>("Shared", typeof(TrackConditionController))
        && MemberCheck.Method<TrackConditionController>(
            "GetUnconstructedState",
            typeof(TrackConstructionState),
            typeof(TrackSegment)
        )
        && MemberCheck.Method<TrackConditionController>(
            "SetConstructionState",
            typeof(void),
            typeof(TrackSegment),
            typeof(TrackConstructionState),
            typeof(int)
        )
        && MemberCheck.Method<TrackConditionController>(
            "PopulateSnapshotForSave",
            typeof(void),
            typeof(Snapshot).MakeByRefType()
        )
        && MemberCheck.Method<TrackConditionController>("PopulateFromSnapshot", typeof(void), typeof(Snapshot))
        && MemberCheck.Method<TrackConditionController>("MirrorToSegmentCache", typeof(void), typeof(TrackSegment));

    readonly struct Step(string name, bool started, TrackConstructionState unfinished, bool completed = false)
    {
        internal string Name { get; } = name;
        internal bool Started { get; } = started;
        internal TrackConstructionState Unfinished { get; } = unfinished;
        internal bool Completed { get; } = completed;
    }

    sealed class EarlierState(MapFeatureManager map, Dictionary<string, bool> features, Snapshot track)
    {
        internal MapFeatureManager Map { get; } = map;
        internal Dictionary<string, bool> Features { get; } = features;
        internal Snapshot Track { get; } = track;
        internal Dictionary<TrackSegment, TrackConstructionState> Segments { get; } = new();
    }

    internal NativeMilestones Milestones { get; } = new();
    (string Milestone, int Step, EarlierState Earlier)? stepped;

    internal (IReadOnlyList<string> Names, int Shown) Read(string milestone)
    {
        MemberCheck.Require(available, Unavailable);
        return ReadSteps(milestone);
    }

    internal void Show(string milestone, int step)
    {
        MemberCheck.Require(available, Unavailable);
        LeaveUnless(milestone);
        ShowStep(milestone, step);
    }

    internal bool LeaveUnless(string? milestone)
    {
        if (stepped is not { } left || left.Milestone == milestone)
            return false;
        stepped = null;
        Milestones.ShownBeforeStart = null;
        try
        {
            Restore(left.Earlier);
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't return the map to its previous state after you stepped through a milestone. "
                    + WindowGuidance.ReloadMapEditor
                    + " "
                    + PatcherLog.ReportToAuthor,
                e
            );
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    (IReadOnlyList<string>, int) ReadSteps(string id)
    {
        var milestone = Milestones.Find(id);
        var segments = SegmentsOf(milestone);
        var steps = StepsOf(milestone, segments);
        bool IsShown(Step step) =>
            FeaturesAt(milestone, step).All(pair => pair.Key.Unlocked == pair.Value || step.Completed && !pair.Value)
            && (!step.Started || segments.All(segment => segment.ConstructionState == Unfinished(segment, step)));
        return (
            steps.Select(step => step.Name).ToArray(),
            stepped is { } now && now.Milestone == id && now.Step < steps.Count && IsShown(steps[now.Step])
                ? now.Step
                : steps.FindLastIndex(IsShown)
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void ShowStep(string id, int index)
    {
        var milestone = Milestones.Find(id);
        var segments = SegmentsOf(milestone);
        var step = StepsOf(milestone, segments)[index];
        var features = FeaturesAt(milestone, step);
        var earlier = stepped?.Earlier ?? Remember(features.Keys);
        foreach (var segment in segments.Where(segment => !earlier.Segments.ContainsKey(segment)))
            earlier.Segments.Add(segment, segment.ConstructionState);
        stepped = (id, index, earlier);
        Milestones.ShownBeforeStart = step.Started ? null : id;
        MapFeatureManager.Shared.SetFeatureEnables(
            features.ToDictionary(pair => pair.Key.identifier, pair => pair.Value)
        );
        foreach (var segment in segments)
            SetState(segment, Unfinished(segment, step));
    }

    static EarlierState Remember(IEnumerable<MapFeature> features)
    {
        var track = default(Snapshot);
        TrackConditionController.Shared.PopulateSnapshotForSave(ref track);
        return new EarlierState(
            MapFeatureManager.Shared,
            features.ToDictionary(feature => feature.identifier, feature => feature.Unlocked),
            track
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Restore(EarlierState earlier)
    {
        if (earlier.Map == null)
            return;
        earlier.Map.SetFeatureEnables(earlier.Features);
        foreach (var pair in earlier.Segments)
            SetState(pair.Key, pair.Value);
        TrackConditionController.Shared.PopulateFromSnapshot(earlier.Track);
        foreach (var segment in earlier.Segments.Keys)
            TrackConditionController.Shared.MirrorToSegmentCache(segment);
    }

    static void SetState(TrackSegment segment, TrackConstructionState state)
    {
        if (segment.ConstructionState != state)
            TrackConditionController.Shared.SetConstructionState(segment, state);
    }

    static TrackConstructionState Unfinished(TrackSegment segment, Step step) =>
        TrackConditionController.GetUnconstructedState(segment) & step.Unfinished;

    static TrackSegment[] SegmentsOf(Milestone milestone) =>
        milestone is TrackConstructionMilestone constructing
            ? Graph
                .Shared.SegmentsInGroups(constructing.constructTrackGroups, includeGroupDisabled: true)
                .Where(segment => segment.IsRightOfWay)
                .ToArray()
            : Array.Empty<TrackSegment>();

    static Dictionary<MapFeature, bool> FeaturesAt(Milestone milestone, Step step)
    {
        var features = new Dictionary<MapFeature, bool>();
        void Set(List<MapFeature> changed, bool unlocked)
        {
            foreach (var feature in changed.Where(feature => feature != null))
                features[feature] = unlocked;
        }
        Set(milestone.disableFeaturesOnComplete, true);
        Set(milestone.enableFeaturesOnComplete, false);
        Set(milestone.enableFeaturesOnStart, step.Started);
        if (step.Completed)
        {
            Set(milestone.enableFeaturesOnComplete, true);
            Set(milestone.disableFeaturesOnComplete, false);
        }
        return features;
    }

    static bool CompletionShows(Milestone milestone)
    {
        var started = milestone.enableFeaturesOnStart.Where(feature => feature != null).ToArray();
        var laid = new HashSet<string>(started.SelectMany(GroupsOf));
        return milestone
            .enableFeaturesOnComplete.Except(started)
            .Concat(milestone.disableFeaturesOnComplete)
            .Where(feature => feature != null)
            .Any(feature =>
                feature.gameObjectsEnableOnUnlock is { Length: > 0 }
                || feature.mapObjectsEnableOnUnlock is { Length: > 0 }
                || feature.areaIdsEnableOnUnlock is { Length: > 0 }
                || feature.includeIndustryIds is { Length: > 0 }
                || feature.includeIndustryComponentIds is { Length: > 0 }
                || GroupsOf(feature).Any(group => !laid.Contains(group))
            );
    }

    static string[] GroupsOf(MapFeature feature) => feature.trackGroupsEnableOnUnlock ?? Array.Empty<string>();

    static List<Step> StepsOf(Milestone milestone, TrackSegment[] segments)
    {
        const TrackConstructionState complete = TrackConstructionState.Complete;
        var steps = new List<Step>();
        if (milestone is not TrackConstructionMilestone)
        {
            steps.Add(new("Not completed", started: false, complete));
            if (milestone.enableFeaturesOnStart.Any(feature => feature != null && GroupsOf(feature).Length > 0))
                steps.Add(new(TrackAppears, started: true, complete));
            steps.Add(new("Completed", started: true, complete, completed: true));
            return steps;
        }
        var unfinished = segments.Aggregate(complete, (all, segment) =>
            all | TrackConditionController.GetUnconstructedState(segment)
        );
        steps.Add(new("No track", started: false, unfinished));
        steps.Add(new(TrackAppears, started: true, unfinished));
        foreach (var phase in NativeTrackPoses.InBuildOrder(unfinished).ToArray())
        {
            unfinished &= ~phase;
            steps.Add(new(MilestoneMoment.PhaseLabel(NativeTrackPoses.NameOf(phase)), started: true, unfinished));
        }
        var built = new Step("Fully built", started: true, complete, completed: true);
        if (!CompletionShows(milestone))
            steps.RemoveAt(steps.Count - 1);
        steps.Add(built);
        return steps;
    }
}
