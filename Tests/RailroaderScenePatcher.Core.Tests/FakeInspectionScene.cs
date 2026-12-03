// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Reusable test double for IInspectionScene: backs simple list-based inventories directly and
// offers virtual hooks for stepped, single-object, related, holder, and checked-object scenes.
class FakeInspectionScene : IInspectionScene {
    public string[] Maps = { "map" };
    public List<SceneObservation> Objects = new List<SceneObservation>();
    public List<string> Checks;
    public Dictionary<object, object> Holders;

    public FakeInspectionScene() { }
    public FakeInspectionScene(IEnumerable<SceneObservation> objects, params string[] maps) {
        if (objects != null) Objects.AddRange(objects);
        if (maps != null && maps.Length != 0) Maps = maps;
    }

    public virtual IEnumerable<string> MapIds => Maps;
    public virtual IEnumerable<SceneObservation> Discover() => Objects;
    public virtual IEnumerable<SceneObservation> DiscoverInSteps() => Discover();
    public virtual bool CanObserveSingle => false;
    public virtual SceneObservation Observe(object handle, TargetIdentity identity) => null;
    public virtual bool CanObserveRelated => false;
    public virtual IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) => null;
    public virtual bool Present(object handle) => false;
    public virtual IEnumerable<string> CheckedObjects() => Checks ?? (IEnumerable<string>)Array.Empty<string>();
    public virtual bool SupportsHolders => Holders != null;
    public virtual object HolderOf(object handle) => Holders != null && Holders.TryGetValue(handle, out var holder) ? holder : null;
}

// Reusable test double for ITrackPoseScene: supports fixed poses, per-anchor lookup, and nearest-track lookup.
class FakeTrackPoses : ITrackPoseScene {
    public Dictionary<string, TrackPose> Poses = new Dictionary<string, TrackPose>();
    public TrackPose DefaultPose;
    public Func<double[], TrackLocation> Lookup;

    public FakeTrackPoses() { }
    public FakeTrackPoses(TrackPose defaultPose) { DefaultPose = defaultPose; }
    public FakeTrackPoses(Func<double[], TrackLocation> lookup) { Lookup = lookup; }

    public virtual TrackPose TrackPose(TrackAnchor anchor) =>
        Poses.TryGetValue(anchor.ToString(), out var pose) ? pose
        : DefaultPose ?? throw new InvalidOperationException("Track anchor " + anchor + " is missing");

    public virtual TrackLocation TrackAt(double[] position) => Lookup?.Invoke(position);
}
