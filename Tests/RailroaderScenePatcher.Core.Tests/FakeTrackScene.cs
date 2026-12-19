// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class FakeTrackScene : Scene, ITrackPoseScene
{
    public Func<object, TargetIdentity, bool>? Live;
    public override bool HasLiveness => true;

    public override bool IsLive(object target, TargetIdentity identity) => Live != null && Live(target, identity);

    public Dictionary<string, TrackPose> Poses = new Dictionary<string, TrackPose>();
    public int PoseQueries;

    public TrackPose TrackPose(FollowAnchor anchor)
    {
        PoseQueries++;
        if (!Poses.TryGetValue(anchor.ToString(), out var pose))
            throw new InvalidOperationException("Track anchor " + anchor + " does not resolve");
        return pose;
    }

    public TrackLocation? TrackAt(double[] position) => null;
}
