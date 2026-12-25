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

sealed class PadPiece(IReadOnlyList<double> position, IReadOnlyList<float> vertices)
{
    public IReadOnlyList<double> Position { get; } = position;
    public IReadOnlyList<float> Vertices { get; } = vertices;

    public PadPiece Displaced(double x) => new PadPiece(new[] { Position[0] + x, Position[1], Position[2] }, Vertices);

    public PadPiece Reshaped(float start, float end) =>
        new PadPiece(Position, Vertices.Select((v, i) => i % 3 != 0 ? v : v + (i == 0 ? start : end)).ToArray());
}

sealed class FakePadWorld : FakeMarkerWorld, ICrossingPadWorld
{
    sealed class Mesh
    {
        public string? Text,
            Curves,
            Token;
        public PadShape? Shape;
        public TrackLocation? Source;
        public double[]? Origin;
        public bool CullingAligned = true;
        public double Length;
        public bool Cleared;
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

    public Func<PadPiece[], PadPiece[]>? Rebuilt;

    public string MeshText(FakeMarker pad) => meshes.TryGetValue(pad, out var mesh) ? mesh.Text ?? "none" : "none";

    PadShape? Shape(FakeMarker m, TrackLocation? preview = null)
    {
        if (Text(m, preview) == null || (preview ?? Location(m)) is not { } at)
            return null;
        var side = (at.Segment + (Shapes.TryGetValue(at.Segment, out var bent) ? bent : "")).Sum(c => c);
        var (start, end) = ((float)(at.Distance - PadLength(m) / 2), (float)(at.Distance + PadLength(m) / 2));
        PadPiece Board(float x) => new PadPiece(Position(m), new[] { start, 0, side + x, end, 0, side + x });
        var pieces = new[] { Board(0), Board(1.5f) };
        return new PadShape((Rebuilt?.Invoke(pieces) ?? pieces).Select(piece => (piece.Position, piece.Vertices)));
    }

    string? Text(FakeMarker m, TrackLocation? preview = null)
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
        Text(m) == null
            ? null
            : m.Segment + ":" + (Shapes.TryGetValue(NotNull(m.Segment), out var bent) ? bent : "original");

    public void Generated(FakeMarker m) => meshes[m] = new Mesh { Text = Text(m), Shape = Shape(m) };

    public PadGeometry Geometry(object target)
    {
        var m = (FakeMarker)target;
        return meshes.TryGetValue(m, out var mesh)
            ? new PadGeometry(
                mesh.Shape,
                mesh.Source,
                mesh.Origin,
                mesh.CullingAligned,
                mesh.Curves,
                mesh.Token,
                mesh.Length,
                mesh.Shape == null && !mesh.Cleared
            )
            : new PadGeometry(null, null, null, true, awaitsBuild: true);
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
        if (Location(m) is { } at && SegmentLengths(at.Segment) is { Count: > 0 } lengths && at.Distance > lengths[0])
            throw new InvalidOperationException("Distance is greater than length");
        var text = EmptyGenerate ? null : Text(m);
        EmptyGenerate = false;
        meshes[m] = new Mesh
        {
            Text = text,
            Shape = text == null ? null : Shape(m),
            Source = text == null ? null : Location(m),
            Origin = text == null ? null : Position(m),
            CullingAligned = !StaleCulling,
            Length = PadLength(m),
            Curves = text == null ? null : Curves(m),
            Token = text == null || TokenUnavailable ? null : Curves(m),
        };
    }

    public void ClearGeometry(object target)
    {
        Mutations++;
        meshes[(FakeMarker)target] = new Mesh { Cleared = true };
    }

    public void Unbuilt(FakeMarker m) => meshes.Remove(m);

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
                Text = world.Text(pad, location),
                Shape = world.Shape(pad, location),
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
