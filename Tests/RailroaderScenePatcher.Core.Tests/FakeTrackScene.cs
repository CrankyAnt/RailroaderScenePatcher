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

    public NativeSelection? Selection => null;

    public void SelectObject(string? name) { }

    public double[]? PositionOf(string name) => null;

    public object? Find(string name) => Natives.TryGetValue(name, out var spawned) ? spawned : null;

    public readonly Dictionary<string, SegmentBuild> Builds = new Dictionary<string, SegmentBuild>();

    public SegmentBuild? BuildOf(string segment) =>
        Builds.TryGetValue(segment, out var build) ? build : (SegmentBuild?)null;

    public readonly Dictionary<string, MilestoneUnlock> Unlocks = new Dictionary<string, MilestoneUnlock>();

    public bool MilestonesUnavailable;

    public IReadOnlyList<(string Id, string Title)> DeliveryMilestones =>
        MilestonesUnavailable
            ? throw new InvalidOperationException("The map features are unavailable")
            : Unlocks.Keys.Select(id => (id, "Title " + id)).ToArray();

    public IReadOnlyList<(string Id, string Title)> ConstructionMilestones =>
        TrackMilestones.Values.Select(milestone => (milestone.Id, milestone.Title)).Distinct().ToArray();

    public IReadOnlyList<string> SegmentsOf(string milestone) =>
        TrackMilestones.Where(pair => pair.Value.Id == milestone).Select(pair => pair.Key).ToArray();

    public readonly Dictionary<string, TrackMilestone> TrackMilestones = new Dictionary<string, TrackMilestone>();

    public TrackMilestone? MilestoneOf(string segment) =>
        TrackMilestones.TryGetValue(segment, out var milestone) ? milestone : (TrackMilestone?)null;

    public MilestoneUnlock? UnlockOf(string deliveryMilestone) =>
        Unlocks.TryGetValue(deliveryMilestone, out var unlock) ? unlock : (MilestoneUnlock?)null;
}
