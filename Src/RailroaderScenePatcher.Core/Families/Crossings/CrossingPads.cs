// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class PadShape(IEnumerable<(IReadOnlyList<double> Position, IReadOnlyList<float> Vertices)> pieces)
{
    readonly (IReadOnlyList<double> Position, IReadOnlyList<float> Vertices)[] pieces = pieces.ToArray();

    public bool Matches(PadShape? other) =>
        ReferenceEquals(this, other)
        || other != null
            && pieces.Length == other.pieces.Length
            && pieces
                .Zip(other.pieces, (a, b) =>
                    PlacementMath.Near(a.Position, b.Position) && NearVertices(a.Vertices, b.Vertices)
                )
                .All(near => near);

    static bool NearVertices(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!(Math.Abs((double)a[i] - b[i]) <= PlacementMath.PositionTolerance))
                return false;
        return true;
    }
}

public sealed class PadGeometry
{
    public PadGeometry(
        PadShape? shape,
        TrackLocation? source,
        double[]? origin,
        bool cullingAligned,
        string? curves = null,
        string? curveToken = null,
        double? length = null,
        bool awaitsBuild = false
    )
    {
        Shape = shape;
        Source = source;
        Origin = origin;
        CullingAligned = cullingAligned;
        Curves = curves;
        CurveToken = curveToken;
        Length = length;
        AwaitsBuild = awaitsBuild;
    }

    public PadShape? Shape { get; }
    public bool Generated => Shape != null;
    public TrackLocation? Source { get; }
    public IReadOnlyList<double>? Origin { get; }
    public bool CullingAligned { get; }
    public string? Curves { get; }
    public string? CurveToken { get; }
    public double? Length { get; }
    public bool AwaitsBuild { get; }
}

public interface ICrossingPadWorld : ITrackMarkerWorld
{
    PadGeometry Geometry(object pad);
    double PadLength(object pad);
    void SetPadLength(object pad, double length);
    void CheckPadLength(TrackLocation location, double length);
    void Generate(object pad);
    void ClearGeometry(object pad);
    string? SourceCurves(object pad);
    string? CurveToken(object pad);
}

public sealed class CrossingPadScene : MarkerTargetHandler
{
    public const string Structure = "crossing-pad-v1",
        RequiredVersion = "0.5.0";
    internal const string LengthMember = "padLength";
    internal const string LengthOnlyForPads = "Only crossing pads have an editable pad length.";
    internal const string NeedsTrack = "Set the pad's track binding before changing its length.";
    internal const string PlacementRefusal =
        "The track binding determines this crossing pad's position. Remove placement from the modification and set relationships.trackMarker to move the pad along the track.";
    public const string InvalidLength = "Enter a positive number of meters for the pad length.";

    internal static double CheckedLength(double value)
    {
        var length = (float)value;
        if (!(length > 0) || Single.IsInfinity(length))
            throw new InvalidPatchDefinitionException(InvalidLength);
        return length;
    }

    public static string DisplayLength(double? value) => value.HasValue ? DisplayText.Number(value.Value) : "unknown";

    readonly ICrossingPadWorld padWorld;
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string?> unsettled =
        new System.Runtime.CompilerServices.ConditionalWeakTable<object, string?>();

    public CrossingPadScene(ICrossingPadWorld world, Capability capability, GroundMasks? masks = null)
        : base(world, Structure, new GeneratedGeometry(world), capability, masks)
    {
        padWorld = world;
    }

    public override FamilyId FamilyId => FamilyId.CrossingPad;
    public override bool SupportsPadLength => true;

    internal override bool IsCrossingPad(object target) => true;

    public override TrackLocation StoredBinding(object target, TrackLocation location) => StoredLocation(location);

    public override void CheckRelationships(object target, ObjectState state)
    {
        base.CheckRelationships(target, state);
        if (state.Marker != null && state.Marker.IsDetached)
            throw new InvalidPatchDefinitionException(
                "This pad needs a track binding. To move it, bind it to another track location. To hide it, disable it"
            );
        if (state.PadLength is double length)
        {
            var location = state.Marker?.Location ?? padWorld.Location(target);
            if (location == null || (state.Marker == null && StateEditor.Unresolved(location) != null))
                throw new InvalidPatchDefinitionException(NeedsTrack);
            padWorld.CheckPadLength(location, length);
        }
    }

    public TrackLocation StoredLocation(TrackLocation location)
    {
        if (location.End != "b")
            return location;
        var lengths = padWorld.SegmentLengths(location.Segment);
        return TrackLocationRule.Fault(location, lengths, TrackMargin.File) == TrackLocationFault.None
            ? PadDistance.FromEndA(location, lengths[0])
            : location;
    }

    sealed class Snapshot
    {
        internal Snapshot(double length, object marker)
        {
            Length = length;
            Marker = marker;
        }

        internal double Length { get; }
        internal object Marker { get; }
    }

    public override object Capture(object target) =>
        new Snapshot(padWorld.PadLength(target), StateEditor.Capture(target));

    public override ObjectState Read(object target) =>
        StateEditor.Read(target).WithPadLength(padWorld.PadLength(target));

    public override void Apply(object target, ObjectState state) => Apply(target, state, false);

    void Apply(object target, ObjectState state, bool followUpdate) => Masks.Write(target, () =>
        {
            if (state.PadLength is double length && padWorld.PadLength(target) != length)
                padWorld.SetPadLength(target, length);
            StateEditor.Apply(target, state, followUpdate);
            if (state.PadLength is double expected && padWorld.PadLength(target) != expected)
                throw new InvalidOperationException("The rebuilt pad's length didn't match the new setting.");
        });

    public override void ApplyFollowUpdate(object target, ObjectState state) => Apply(target, state, true);

    public override string? DerivedProblem(object target, ObjectState desired)
    {
        var problem = StateEditor.DerivedProblem(target, desired);
        if (problem is not { CurvesChanged: true })
        {
            unsettled.Remove(target);
            return problem?.Text;
        }
        var curves = padWorld.SourceCurves(target);
        if (unsettled.TryGetValue(target, out var seen) && seen == curves)
            return problem.Text;
        unsettled.Remove(target);
        unsettled.Add(target, curves);
        return null;
    }

    public override bool Restore(object target, object snapshot) => Masks.Restore(target, () =>
        {
            var captured = (Snapshot)snapshot;
            if (padWorld.PadLength(target) != captured.Length)
                padWorld.SetPadLength(target, captured.Length);
            return StateEditor.Restore(target, captured.Marker) && padWorld.PadLength(target) == captured.Length;
        });

    sealed class GeneratedGeometry : MarkerConsumer
    {
        readonly ICrossingPadWorld world;

        internal GeneratedGeometry(ICrossingPadWorld world)
        {
            this.world = world;
        }

        public override object Capture(object target) => world.Geometry(target);

        public override void Refresh(object target, bool resolvable, bool following, bool explicitApply)
        {
            if (Problem(target, resolvable, following, explicitApply) == null)
                return;
            if (resolvable)
                world.Generate(target);
            else
                world.ClearGeometry(target);
        }

        public override ConsumerProblem? Problem(
            object target,
            bool resolvable,
            bool following,
            bool checkRecordedCurves
        )
        {
            var geometry = world.Geometry(target);
            if (Mismatch(target, geometry, resolvable) is { } mismatch)
                return new ConsumerProblem(mismatch);
            var checkCurves = resolvable && (following || (checkRecordedCurves && geometry.Curves != null));
            return checkCurves && (geometry.Curves == null || CurvesDiffer(target, geometry))
                ? new ConsumerProblem(
                    "the track curves the pad follows have changed since its geometry was generated",
                    curvesChanged: true
                )
                : null;
        }

        string? Mismatch(object target, PadGeometry geometry, bool resolvable)
        {
            if (!resolvable)
                return geometry.Generated || geometry.AwaitsBuild
                    ? "the game still draws or builds the pad even though the patcher can't find the marker's location on the track"
                    : null;
            var location = world.Location(target);
            if (!geometry.Generated)
                return "the patcher couldn't find a pad mesh at " + location?.Display;
            if (!TrackLocation.Same(geometry.Source, location))
                return "the pad geometry was generated from "
                    + (geometry.Source?.Display ?? "an unknown location")
                    + " instead of "
                    + location?.Display;
            if (!MarkerStateEditor.Near(geometry.Origin, world.Position(target)))
                return "the game built the pad at a different position";
            if (geometry.Length != world.PadLength(target))
                return "the game built the pad with a different length";
            if (!geometry.CullingAligned)
                return "the pad's culling sphere does not follow its generated geometry";
            return null;
        }

        bool OnTrack(object target) =>
            world.Location(target) is { } location
            && TrackLocationRule.Problem(location, world.SegmentLengths(location.Segment)) == null;

        bool CurvesDiffer(object target, PadGeometry geometry)
        {
            var token = world.CurveToken(target);
            if (token != null && geometry.CurveToken != null && token == geometry.CurveToken)
                return false;
            return geometry.Curves != world.SourceCurves(target);
        }

        public override string? Restored(object target, object captured)
        {
            var before = (PadGeometry)captured;
            var after = world.Geometry(target);
            return OnTrack(target) && before.Shape is { } shape && !shape.Matches(after.Shape)
                ? "the regenerated pad geometry differs from the captured geometry"
                : null;
        }
    }
}
