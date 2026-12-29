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
    const string Unavailable = "The state of track and map features is unavailable";
    static readonly bool available =
        MemberCheck.Field<Milestone>("disableFeaturesOnComplete", typeof(List<MapFeature>))
        && MemberCheck.Field<MapFeature>("identifier", typeof(string))
        && MemberCheck.Method<MapFeatureManager>("SetFeatureEnables", typeof(void), typeof(Dictionary<string, bool>))
        && MemberCheck.Property<Graph>("AllSegments", typeof(IEnumerable<TrackSegment>))
        && MemberCheck.Method<Graph>("GetSegment", typeof(TrackSegment), typeof(string))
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

    readonly EarlierState<bool> features = new();
    readonly EarlierState<TrackConstructionState> track = new();
    readonly Dictionary<string, Snapshot.Mow.SegmentData?> trackData = new(StringComparer.Ordinal);
    readonly Dictionary<string, MilestoneProgress> viewed = new(StringComparer.Ordinal);
    MapFeatureManager? map;

    internal MilestoneSteps() =>
        Milestones = new(id => viewed.TryGetValue(id, out var progress) ? progress : MilestoneProgress.Completed);

    internal NativeMilestones Milestones { get; }
    internal bool Viewing { get; private set; }
    internal IReadOnlyCollection<string> Viewed => viewed.Keys;

    internal (IReadOnlyList<ShownMoment> Moments, int Shown) Read(string milestone)
    {
        MemberCheck.Require(available, Unavailable);
        return ReadMoments(Milestones.Find(milestone));
    }

    internal bool Show(IEnumerable<(string Milestone, ShownMoment Moment)> view)
    {
        Viewing = true;
        MemberCheck.Require(available, Unavailable);
        return ShowMoments(view);
    }

    internal bool Leave()
    {
        Viewing = false;
        if (viewed.Count == 0)
            return false;
        viewed.Clear();
        try
        {
            Restore(features.TakeBack(), track.TakeBack());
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
        trackData.Clear();
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    (ShownMoment[] Moments, int Shown) ReadMoments(Milestone milestone)
    {
        var segments = SegmentsOf(milestone);
        var phases = PhasesOf(segments);
        var moments = MilestoneView.MomentsOf(KindOf(milestone), phases.Select(NativeTrackPoses.NameOf));
        var progress = Milestones.ProgressOf(milestone.Identifier);
        return (
            moments,
            Array.FindLastIndex(moments, moment =>
                moment.Progress == progress
                && (
                    progress != MilestoneProgress.InProgress
                    || segments.All(segment => segment.ConstructionState == Unfinished(segment, moment, phases))
                )
            )
        );
    }

    bool Shows(Milestone milestone, ShownMoment moment) =>
        Milestones.ProgressOf(milestone.Identifier) == moment.Progress
        && FeaturesAt(milestone, moment.Progress).All(pair => pair.Key.Unlocked == pair.Value)
        && TrackAt(milestone, moment).All(segment => segment.Current == segment.Wanted);

    [MethodImpl(MethodImplOptions.NoInlining)]
    bool ShowMoments(IEnumerable<(string Milestone, ShownMoment Moment)> view)
    {
        var shown = view.Select(item => (Milestone: Milestones.Find(item.Milestone), item.Moment))
            .Where(item => !Shows(item.Milestone, item.Moment))
            .ToArray();
        if (shown.Length == 0)
            return false;
        map = MapFeatureManager.Shared;
        foreach (var (milestone, moment) in shown)
            viewed[milestone.Identifier] = moment.Progress;
        var switched = features.Change(
            shown
                .SelectMany(item => FeaturesAt(item.Milestone, item.Moment.Progress))
                .Select(pair => (pair.Key.identifier, pair.Key.Unlocked, pair.Value))
        );
        var built = track.Change(shown.SelectMany(item => TrackAt(item.Milestone, item.Moment)));
        RememberData(built.Keys);
        if (switched.Count != 0)
            MissingObjectWarnings.Silence(() => map.SetFeatureEnables(switched));
        SetStates(built);
        return true;
    }

    IEnumerable<(string Id, TrackConstructionState Current, TrackConstructionState Wanted)> TrackAt(
        Milestone milestone,
        ShownMoment moment
    )
    {
        var segments = SegmentsOf(milestone);
        var phases = PhasesOf(segments);
        return segments.Select(segment => (segment.id, segment.ConstructionState, Unfinished(segment, moment, phases)));
    }

    void RememberData(IEnumerable<string> segments)
    {
        var added = segments.Where(segment => !trackData.ContainsKey(segment)).ToArray();
        if (added.Length == 0)
            return;
        var now = ReadTrackData();
        foreach (var segment in added)
            trackData.Add(
                segment,
                now.mow.Segments.TryGetValue(segment, out var data) ? data : (Snapshot.Mow.SegmentData?)null
            );
    }

    static Snapshot ReadTrackData()
    {
        var now = default(Snapshot);
        TrackConditionController.Shared.PopulateSnapshotForSave(ref now);
        return now;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Restore(Dictionary<string, bool> earlierFeatures, Dictionary<string, TrackConstructionState> earlierTrack)
    {
        if (map == null)
            return;
        if (earlierFeatures.Count != 0)
            MissingObjectWarnings.Silence(() => map.SetFeatureEnables(earlierFeatures));
        if (earlierTrack.Count == 0)
            return;
        SetStates(earlierTrack);
        var now = ReadTrackData();
        foreach (var pair in trackData)
            if (pair.Value is { } data)
                now.mow.Segments[pair.Key] = data;
            else
                now.mow.Segments.Remove(pair.Key);
        TrackConditionController.Shared.PopulateFromSnapshot(now);
        foreach (var segment in earlierTrack.Keys.Select(Graph.Shared.GetSegment).Where(segment => segment != null))
            TrackConditionController.Shared.MirrorToSegmentCache(segment);
    }

    static void SetStates(Dictionary<string, TrackConstructionState> states)
    {
        foreach (var pair in states)
            if (Graph.Shared.GetSegment(pair.Key) is var segment && segment != null)
                TrackConditionController.Shared.SetConstructionState(segment, pair.Value);
    }

    static TrackConstructionState[] PhasesOf(IEnumerable<TrackSegment> segments) =>
        NativeTrackPoses
            .InBuildOrder(
                segments.Aggregate(TrackConstructionState.Complete, (all, segment) =>
                    all | TrackConditionController.GetUnconstructedState(segment)
                )
            )
            .ToArray();

    static TrackConstructionState Unfinished(TrackSegment segment, ShownMoment moment, TrackConstructionState[] phases)
    {
        if (moment.Progress == MilestoneProgress.Completed)
            return TrackConstructionState.Complete;
        var unbuilt = TrackConditionController.GetUnconstructedState(segment);
        return moment.FinishedPhase is not { } finished
            ? unbuilt
            : phases
                .SkipWhile(phase => NativeTrackPoses.NameOf(phase) != finished)
                .Skip(1)
                .Aggregate(TrackConstructionState.Complete, (left, phase) => left | unbuilt & phase);
    }

    TrackSegment[] SegmentsOf(Milestone milestone) =>
        milestone is TrackConstructionMilestone constructing
            ? Milestones.TrackOf(constructing).Where(segment => segment.IsRightOfWay).ToArray()
            : Array.Empty<TrackSegment>();

    static MilestoneKind KindOf(Milestone milestone) =>
        milestone switch
        {
            TrackConstructionMilestone => MilestoneKind.Construction,
            TrackActivationMilestone => MilestoneKind.Activation,
            _ => MilestoneKind.Delivery,
        };

    static Dictionary<MapFeature, bool> FeaturesAt(Milestone milestone, MilestoneProgress progress)
    {
        var states = new Dictionary<MapFeature, bool>();
        void Set(List<MapFeature> changed, bool unlocked)
        {
            foreach (var feature in changed.Where(feature => feature != null))
                states[feature] = unlocked;
        }
        Set(milestone.disableFeaturesOnComplete, true);
        Set(milestone.enableFeaturesOnComplete, false);
        Set(milestone.enableFeaturesOnStart, progress != MilestoneProgress.NotStarted);
        if (progress == MilestoneProgress.Completed)
        {
            Set(milestone.enableFeaturesOnComplete, true);
            Set(milestone.disableFeaturesOnComplete, false);
        }
        return states;
    }
}
