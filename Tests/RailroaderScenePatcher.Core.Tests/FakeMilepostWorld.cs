// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

sealed class FakeMilepostWorld : FakeMarkerWorld
{
    public sealed class Post
    {
        public string Prefix = "T";
        public bool Origin;
        public double Mileage;
        public string? Text,
            Rendered;
        public string Model = "post-mesh";
        public string? TextModel;
    }

    public readonly Dictionary<FakeMarker, Post> Posts = new Dictionary<FakeMarker, Post>();
    public readonly Dictionary<string, FakeMarker?> OriginCache = new Dictionary<string, FakeMarker?>();

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (
            identity.Component != "Helpers.MilePost"
            || (identity.Structure != null && identity.Structure != MilepostScene.Structure)
        )
            return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found)
            ? found.Where(o => Posts.ContainsKey((FakeMarker)o)).ToList()
            : new List<object>();
    }

    public override bool StillIdentifies(object target, TargetIdentity identity) =>
        identity.Component == "Helpers.MilePost"
        && Objects.TryGetValue(identity.Path, out var found)
        && found.Contains(target)
        && Posts.ContainsKey((FakeMarker)target);

    public override string? PlacementProblem(object target) => ((FakeMarker)target).Pattern;

    public bool ChangeMileageOnLocation,
        DropCacheOnLocation;
    public Action? AfterPlacement;

    public override void SetPlacement(object target, double[] position, double[] rotation)
    {
        base.SetPlacement(target, position, rotation);
        AfterPlacement?.Invoke();
    }

    public override void SetLocation(object target, TrackLocation? location)
    {
        base.SetLocation(target, location);
        var m = (FakeMarker)target;
        if (ChangeMileageOnLocation)
        {
            ChangeMileageOnLocation = false;
            Posts[m].Mileage += 1;
        }
        if (DropCacheOnLocation)
        {
            DropCacheOnLocation = false;
            OriginCache.Remove(Posts[m].Prefix);
        }
    }

    public override void SetActive(object target, bool active)
    {
        base.SetActive(target, active);
        var post = Posts[(FakeMarker)target];
        if (active && post.Rendered == null)
        {
            post.Rendered = post.Text;
            post.TextModel = "tmp-mesh-" + post.Text;
        }
    }

    public MilepostState Milepost(object target)
    {
        var m = (FakeMarker)target;
        var post = Posts[m];
        return new MilepostState(
            post.Prefix,
            post.Origin,
            post.Mileage,
            post.Text,
            post.Rendered ?? "",
            post.Model,
            OriginCache.TryGetValue(post.Prefix, out var origin)
                ? MilepostState.CachedAs(origin == null ? null : NameOf(origin))
                : MilepostState.NotCached,
            m.Active
        );
    }

    string NameOf(FakeMarker m) => Objects.First(o => o.Value.Contains(m)).Key;
}
