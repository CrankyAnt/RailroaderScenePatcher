// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

sealed class FakePadWorld : FakeMarkerWorld, ICrossingPadWorld
{
    sealed class Mesh
    {
        public string? Signature,
            Curves,
            Token;
        public TrackLocation? Source;
        public double[]? Origin;
        public bool CullingAligned = true;
        public double Length;
    }

    readonly Dictionary<FakeMarker, Mesh> meshes = new Dictionary<FakeMarker, Mesh>();
    readonly Dictionary<object, double> lengths = new Dictionary<object, double>();

    public double PadLength(object target) => lengths.TryGetValue(target, out var value) ? value : 20;

    public void SetPadLength(object target, double length)
    {
        Mutations++;
        lengths[target] = length;
    }

    public void CheckPadLength(TrackLocation location, double length) { }

    public int Generations;
    public readonly Dictionary<FakeMarker, int> PadGenerations = new Dictionary<FakeMarker, int>();
    public readonly Dictionary<string, string> Shapes = new Dictionary<string, string>();
    public bool FailGenerate,
        EmptyGenerate,
        StaleCulling,
        TokenUnavailable;

    public override bool StillIdentifies(object target, TargetIdentity identity)
    {
        return identity.Component == "Track.TrackMarker"
            && Objects.TryGetValue(identity.Path, out var found)
            && found.Contains(target);
    }

    public string? CurveToken(object target) => TokenUnavailable ? null : Curves((FakeMarker)target);

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (
            identity.Component != "Track.TrackMarker"
            || (identity.Structure != null && identity.Structure != CrossingPadScene.Structure)
        )
            return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found : new List<object>();
    }

    string? Signature(FakeMarker m, TrackLocation? preview = null)
    {
        var loc = preview ?? Location(m);
        if (loc == null || SegmentLengths(loc.Segment).Count == 0 || loc.Distance > SegmentLengths(loc.Segment)[0])
            return null;
        var shape = Shapes.TryGetValue(loc.Segment, out var bent) ? "~" + bent : "";
        return loc
            + "@"
            + Position(m)[0].ToString(System.Globalization.CultureInfo.InvariantCulture)
            + shape
            + (PadLength(m) == 20 ? "" : "/" + CrossingPadScene.DisplayLength(PadLength(m)));
    }

    public string? SourceCurves(object target) => Curves((FakeMarker)target);

    string? Curves(FakeMarker m) =>
        Signature(m) == null
            ? null
            : m.Segment + ":" + (Shapes.TryGetValue(NotNull(m.Segment), out var bent) ? bent : "original");

    public void Generated(FakeMarker m) => meshes[m] = new Mesh { Signature = Signature(m) };

    public PadGeometry Geometry(object target)
    {
        var m = (FakeMarker)target;
        return meshes.TryGetValue(m, out var mesh)
            ? new PadGeometry(
                mesh.Signature,
                mesh.Source,
                mesh.Origin,
                mesh.CullingAligned,
                mesh.Curves,
                mesh.Token,
                mesh.Length
            )
            : new PadGeometry(null, null, null, true);
    }

    public void Generate(object target)
    {
        Mutations++;
        Generations++;
        var m = (FakeMarker)target;
        PadGenerations[m] = PadGenerations.TryGetValue(m, out var n) ? n + 1 : 1;
        if (FailGenerate)
        {
            FailGenerate = false;
            throw new InvalidOperationException("generation injected");
        }
        var signature = EmptyGenerate ? null : Signature(m);
        EmptyGenerate = false;
        meshes[m] = new Mesh
        {
            Signature = signature,
            Source = signature == null ? null : Location(m),
            Origin = signature == null ? null : Position(m),
            CullingAligned = !StaleCulling,
            Length = PadLength(m),
            Curves = signature == null ? null : Curves(m),
            Token = signature == null || TokenUnavailable ? null : Curves(m),
        };
    }

    internal IPadBindingPreview Preview(FakeMarker pad) => new DragPreview(this, pad);

    sealed class DragPreview : IPadBindingPreview
    {
        readonly FakePadWorld world;
        readonly FakeMarker pad;
        readonly Mesh? original;

        internal DragPreview(FakePadWorld world, FakeMarker pad)
        {
            this.world = world;
            this.pad = pad;
            world.meshes.TryGetValue(pad, out original);
        }

        public void Rebuild(TrackLocation location)
        {
            world.Generations++;
            world.meshes[pad] = new Mesh
            {
                Signature = world.Signature(pad, location),
                Source = location,
                CullingAligned = true,
            };
        }

        public void Dispose()
        {
            if (original == null)
                world.meshes.Remove(pad);
            else
                world.meshes[pad] = original;
        }
    }
}
