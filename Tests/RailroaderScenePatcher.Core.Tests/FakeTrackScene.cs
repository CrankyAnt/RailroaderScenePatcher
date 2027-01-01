// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class FakeTrackScene : Scene, ITrackPoseScene, INativeObjectScene, IMilestoneScene
{
    public Func<object, TargetIdentity, bool>? Live;
    public override bool HasLiveness => true;

    public override bool IsLive(object target, TargetIdentity identity) => Live != null && Live(target, identity);

    public Func<ObjectState, Refusal?>? Refuses;

    public override void CheckRelationships(object target, ObjectState state)
    {
        if (Refuses?.Invoke(state) is { } refusal)
            throw new RefusalException(refusal);
        base.CheckRelationships(target, state);
    }

    public Dictionary<string, TrackPose> Poses = new Dictionary<string, TrackPose>();
    public Dictionary<string, List<double>> Lengths = new Dictionary<string, List<double>>();
    public Func<FollowAnchor, TrackPose?>? PoseAt;
    public FollowAnchor? LastAnchor;
    public int PoseQueries;

    public bool HasTrackGraph => true;

    public IReadOnlyList<double> SegmentLengths(string segment) =>
        Lengths.TryGetValue(segment, out var lengths) ? lengths
        : Poses.Keys.Any(key => key.StartsWith(segment + "|", StringComparison.Ordinal)) ? new[] { 1000.0 }
        : Array.Empty<double>();

    public bool HasNode(string node) => Poses.ContainsKey("node:" + node);

    public TrackPose TrackPose(FollowAnchor anchor)
    {
        PoseQueries++;
        if (PoseAt?.Invoke(anchor) is { } placed)
        {
            LastAnchor = anchor;
            return placed;
        }
        if (!Poses.TryGetValue(anchor.ToString(), out var pose))
            throw new InvalidOperationException("Track anchor " + anchor + " does not resolve");
        return pose;
    }

    public TrackLocation? TrackAt(double[] position) => null;

    public readonly Dictionary<string, object?> Natives = new Dictionary<string, object?>();

    public readonly HashSet<string> Unlinkable = new HashSet<string>();

    public bool HasLinkable(string name) => Natives.ContainsKey(name);

    public bool HasObject(string name) => HasLinkable(name) || Unlinkable.Contains(name);

    public string? KindOf(string name) => HasLinkable(name) ? "Prop" : null;

    public bool IsDisabled(string name) => false;

    public readonly Dictionary<string, (string Id, string Version)> PropMods =
        new Dictionary<string, (string Id, string Version)>();

    public bool FailPropMods;

    public (string Id, string Version)? PropModOf(string name) =>
        FailPropMods ? throw new InvalidOperationException("lookup injected")
        : PropMods.TryGetValue(name, out var mod) ? mod
        : ((string Id, string Version)?)null;

    public NativeSelection? Selection => null;

    public void SelectObject(string? name) { }

    public double[]? PositionOf(string name) => null;

    public object? Find(string name) => Natives.TryGetValue(name, out var spawned) ? spawned : null;

    public readonly Dictionary<string, SegmentBuild> Builds = new Dictionary<string, SegmentBuild>();

    public SegmentBuild? BuildOf(string segment) =>
        Builds.TryGetValue(segment, out var build) ? build : (SegmentBuild?)null;

    public readonly Dictionary<string, string[]> Unlocks = new Dictionary<string, string[]>();

    public bool MilestonesUnavailable;

    public IReadOnlyList<(string Id, string Title)> MilestonesOf(MilestoneKind kind) =>
        MilestonesUnavailable ? throw new InvalidOperationException("The map features are unavailable")
        : kind == MilestoneKind.Activation ? Array.Empty<(string, string)>()
        : kind == MilestoneKind.Delivery ? Unlocks.Keys.Select(id => (id, "Title " + id)).ToArray()
        : TrackMilestones.Values.Select(milestone => (milestone.Id, milestone.Title)).Distinct().ToArray();

    public readonly Dictionary<string, (MilestoneProgress Progress, string[] Prerequisites)> Progressions =
        new Dictionary<string, (MilestoneProgress Progress, string[] Prerequisites)>();

    public readonly List<string> CompletionCalls = new List<string>();

    public readonly HashSet<string> FailingCompletions = new HashSet<string>();

    public MilestoneStatus? StatusOf(string milestone) =>
        Progressions.TryGetValue(milestone, out var state)
            ? new MilestoneStatus(
                state.Progress,
                state.Prerequisites.All(required => Progressions[required].Progress == MilestoneProgress.Completed)
            )
            : (MilestoneStatus?)null;

    public void Complete(string milestone)
    {
        CompletionCalls.Add(milestone);
        if (FailingCompletions.Contains(milestone))
            throw new InvalidOperationException("The industry of the milestone is missing");
        Progressions[milestone] = (MilestoneProgress.Completed, Progressions[milestone].Prerequisites);
    }

    public IReadOnlyList<string> SegmentsOf(string milestone) =>
        TrackMilestones.Where(pair => pair.Value.Id == milestone).Select(pair => pair.Key).ToArray();

    public IReadOnlyList<double[]> PlacesOf(string milestone) => Array.Empty<double[]>();

    public readonly Dictionary<string, TrackMilestone> TrackMilestones = new Dictionary<string, TrackMilestone>();

    public TrackMilestone? MilestoneOf(string segment) =>
        TrackMilestones.TryGetValue(segment, out var milestone) ? milestone : (TrackMilestone?)null;

    public string? ActivationOf(string segment) => null;

    public MilestoneMap ReadOrder() => throw new NotSupportedException();

    public IReadOnlyList<string>? UnlocksOf(string deliveryMilestone) =>
        Unlocks.TryGetValue(deliveryMilestone, out var objects) ? objects : null;

    public MilestoneProgress? ProgressOf(string milestone) =>
        Progressions.TryGetValue(milestone, out var state) ? state.Progress
        : Unlocks.ContainsKey(milestone) || TrackMilestones.Values.Any(known => known.Id == milestone)
            ? MilestoneProgress.NotStarted
        : (MilestoneProgress?)null;

    public IReadOnlyList<string> PrerequisitesOf(string milestone) =>
        Progressions.TryGetValue(milestone, out var state) ? state.Prerequisites : Array.Empty<string>();
}
