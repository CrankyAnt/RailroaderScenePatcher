// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

class FakeInspectionScene : IInspectionScene
{
    public string[] Maps = { "map" };
    public List<SceneObservation> Objects = new List<SceneObservation>();
    public Dictionary<object, object>? Holders;
    public Dictionary<object, FamilyId[]>? Below;

    public FakeInspectionScene() { }

    public FakeInspectionScene(IEnumerable<SceneObservation>? objects, params string[] maps)
    {
        if (objects != null)
            Objects.AddRange(objects);
        if (maps != null && maps.Length != 0)
            Maps = maps;
    }

    public virtual IEnumerable<string> MapIds => Maps;

    public virtual IEnumerable<SceneObservation> Discover() => Objects;

    public virtual IEnumerable<SceneObservation?> DiscoverInSteps() => Discover();

    public virtual SceneObservation? Observe(object handle, TargetIdentity identity) =>
        Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle) && o.Identity.Component == identity.Component);

    public virtual IEnumerable<SceneObservation?>? ObserveRelated(object handle, TargetIdentity identity) => null;

    public virtual bool Present(object handle) => false;

    public virtual IEnumerable<UnlistedRule?> CheckedObjects() => Array.Empty<UnlistedRule?>();

    public virtual object? HolderOf(object handle) =>
        Holders != null && Holders.TryGetValue(handle, out var holder) ? holder : null;

    public virtual IReadOnlyList<FamilyId>? FamiliesBelow(object handle) =>
        Below != null && Below.TryGetValue(handle, out var families) ? families : null;
}

class FakeTrackPoses : ITrackPoseScene, IContinuousTrack
{
    public Dictionary<string, TrackPose> Poses = new Dictionary<string, TrackPose>();
    public HashSet<(string, string)> Joints = new HashSet<(string, string)>();

    public bool Continues(string fromSegment, string toSegment, double within) =>
        Joints.Contains((fromSegment, toSegment)) || Joints.Contains((toSegment, fromSegment));

    public TrackPose? DefaultPose;
    public Func<double[], TrackLocation?>? Lookup;

    public bool HasTrackGraph => true;

    public FakeTrackPoses() { }

    public FakeTrackPoses(TrackPose defaultPose)
    {
        DefaultPose = defaultPose;
    }

    public FakeTrackPoses(Func<double[], TrackLocation?> lookup)
    {
        Lookup = lookup;
    }

    public Func<string, IReadOnlyList<double>>? Lengths;

    public IReadOnlyList<double> SegmentLengths(string segment) => Lengths?.Invoke(segment) ?? new[] { 1000.0 };

    public bool HasNode(string node) => true;

    public virtual TrackPose TrackPose(FollowAnchor anchor) =>
        Poses.TryGetValue(anchor.ToString(), out var pose)
            ? pose
            : DefaultPose ?? throw new InvalidOperationException("Track anchor " + anchor + " is missing");

    public virtual TrackLocation? TrackAt(double[] position) => Lookup?.Invoke(position);

    public SegmentBuild? BuildOf(string segment) => null;
}
