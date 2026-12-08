// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public sealed class PadGeometry {
        public PadGeometry(string signature, TrackLocation source, double[] origin, bool cullingAligned,
            string curves = null, string curveToken = null, double? length = null) {
            Signature = signature;
            Source = source;
            Origin = origin;
            CullingAligned = cullingAligned;
            Curves = curves;
            CurveToken = curveToken;
            Length = length;
        }
        public string Signature { get; }
        public bool Generated => Signature != null;
        public TrackLocation Source { get; }
        public IReadOnlyList<double> Origin { get; }
        // False when the registered culling sphere fails to enclose the generated pad bounds.
        public bool CullingAligned { get; }
        public string Curves { get; }
        public string CurveToken { get; }
        public double? Length { get; }
    }
    public interface ICrossingPadWorld : ITrackMarkerWorld {
        PadGeometry Geometry(object pad);
        double PadLength(object pad);
        void SetPadLength(object pad, double length);
        void CheckPadLength(TrackLocation location, double length);
        void Generate(object pad);
        string SourceCurves(object pad);
        // Cheap token of surrounding raw curves; matching tokens avoid invoking the curve builder.
        string CurveToken(object pad);
    }
    // Pad geometry follows its track location rather than object placement, so detaching is refused.
    public sealed class CrossingPadScene : MarkerTargetHandler {
        public const string Structure = "crossing-pad-v1", RequiredVersion = "0.5.0";
        internal const string LengthMember = "padLength";
        internal const string LengthOnlyForPads = "Only crossing pads have an editable pad length.";
        internal const string NeedsTrack = "Set the pad's track binding before changing its length.";
        internal const string PlacementRefusal = "This crossing pad's track binding places it. Remove placement from the modification "
            + "and set relationships.trackMarker to move the pad along the track.";
        public const string InvalidLength = "Enter a positive number of meters for the pad length.";
        internal static double CheckedLength(double value) {
            var length = (float)value;
            if (!(length > 0) || Single.IsInfinity(length)) throw new InvalidPatchDefinitionException(InvalidLength);
            return length;
        }
        public static string DisplayLength(double? value) => value.HasValue ? ShownNumber.Text(value.Value) : "unknown";
        readonly ICrossingPadWorld padWorld;
        // Tracks curve hashes across checks so live track drags only regenerate once curves settle.
        readonly ConditionalWeakTable<object, string> unsettled = new ConditionalWeakTable<object, string>();
        public CrossingPadScene(ICrossingPadWorld world, Capability capability, GroundMasks masks = null)
            : base(world, Structure, new GeneratedGeometry(world), capability, masks) {
            padWorld = world;
        }
        public override FamilyId FamilyId => FamilyId.CrossingPad;
        public override bool SupportsPadLength => true;
        internal override bool IsCrossingPad(object target) => true;
        public override TrackLocation StoredBinding(object target, TrackLocation location) => StoredLocation(location);
        // Run shared marker checks first so duplicate-marker-ID refusals report before pad-specific errors.
        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            if (state?.Marker != null && state.Marker.IsDetached)
                throw new InvalidPatchDefinitionException(
                    "This pad needs a track binding. To move it, bind it to another track location. To hide it, disable it");
            if (state?.PadLength is double length) {
                var location = state.Marker?.Location ?? padWorld.Location(target);
                var unbound = location == null || (state.Marker == null && Relationship.Unresolved(location) != null);
                if (unbound) throw new InvalidPatchDefinitionException(NeedsTrack);
                padWorld.CheckPadLength(location, length);
            }
        }
        // Normalize end-b locations to end-a because the game's pad builder measures from end a.
        public TrackLocation StoredLocation(TrackLocation location) {
            if (location?.End != "b") return location;
            var lengths = padWorld.SegmentLengths(location.Segment) ?? Array.Empty<double>();
            return lengths.Count == 1 && location.Distance >= 0 && location.Distance <= lengths[0] + TrackLocation.DistanceTolerance
                ? PadDistance.FromEndA(location, lengths[0]) : location;
        }
        sealed class Snapshot {
            internal double Length;
            internal object Marker;
        }
        public override object Capture(object target) =>
            new Snapshot { Length = padWorld.PadLength(target), Marker = Relationship.Capture(target) };
        public override ObjectState Read(object target) => Relationship.Read(target).WithPadLength(padWorld.PadLength(target));
        public override void Apply(object target, ObjectState state) => Apply(target, state, false);
        void Apply(object target, ObjectState state, bool followUpdate) => Masks.Write(target, () => {
            if (state.PadLength is double length && padWorld.PadLength(target) != length) padWorld.SetPadLength(target, length);
            Relationship.Apply(target, state, followUpdate);
            if (state.PadLength is double expected && padWorld.PadLength(target) != expected)
                throw new InvalidOperationException("The rebuilt pad's length didn't match the new setting.");
        });
        public override void ApplyFollowUpdate(object target, ObjectState state) => Apply(target, state, true);
        // Debounces curve-changed reports across two checks so live track drags regenerate once settled.
        public override string DerivedProblem(object target, ObjectState desired) {
            var problem = base.DerivedProblem(target, desired);
            if (problem != GeneratedGeometry.CurvesChanged) {
                unsettled.Remove(target);
                return problem;
            }
            var curves = padWorld.SourceCurves(target);
            if (unsettled.TryGetValue(target, out var seen) && seen == curves) return problem;
            unsettled.Remove(target);
            unsettled.Add(target, curves);
            return null;
        }
        public override bool Restore(object target, object snapshot) => Masks.Restore(target, () => {
            var captured = (Snapshot)snapshot;
            if (padWorld.PadLength(target) != captured.Length) padWorld.SetPadLength(target, captured.Length);
            return Relationship.Restore(target, captured.Marker) && padWorld.PadLength(target) == captured.Length;
        });
        sealed class GeneratedGeometry : MarkerConsumer {
            internal const string CurvesChanged = "the track curves the pad follows have changed since its geometry was generated";
            readonly ICrossingPadWorld world;
            internal GeneratedGeometry(ICrossingPadWorld world) { this.world = world; }
            public override object Capture(object target) => world.Geometry(target);
            public override void Refresh(object target, bool resolvable, bool following, bool explicitApply) {
                if (Problem(target, resolvable, following, explicitApply) != null) world.Generate(target);
            }
            // Edits and reconciliation check recorded curves; restoration verifies the captured mesh signature instead.
            // Rejects stale geometry when location, pad origin, length, or culling sphere no longer match.
            public override string Problem(object target, bool resolvable, bool following, bool checkRecordedCurves) {
                var geometry = world.Geometry(target) ?? throw new InvalidOperationException("The pad geometry is unavailable");
                if (!resolvable)
                    return geometry.Generated ? "the pad still has generated geometry although its marker location does not resolve" : null;
                var location = world.Location(target);
                if (!geometry.Generated) return $"the patcher couldn't find a pad mesh at {location}";
                if (!TrackLocation.Same(geometry.Source, location))
                    return $"the pad geometry was generated from {geometry.Source?.ToString() ?? "an unknown location"} "
                        + $"instead of {location}";
                if (!MarkerRelationship.Near(geometry.Origin, world.Position(target)))
                    return "the game built the pad at a different position";
                if (geometry.Length != world.PadLength(target)) return "the game built the pad at a different length";
                if (!geometry.CullingAligned) return "the pad's culling sphere does not follow its generated geometry";
                var checkCurves = following || (checkRecordedCurves && geometry.Curves != null);
                if (checkCurves && (geometry.Curves == null || CurvesDiffer(target, geometry))) return CurvesChanged;
                return null;
            }
            // Matching non-null CurveTokens skip expensive SourceCurves comparison.
            bool CurvesDiffer(object target, PadGeometry geometry) {
                var token = world.CurveToken(target);
                if (token != null && geometry.CurveToken != null && token == geometry.CurveToken) return false;
                return geometry.Curves != world.SourceCurves(target);
            }
            public override string Restored(object target, object captured) {
                var before = (PadGeometry)captured;
                var after = world.Geometry(target);
                if (before.Generated && after?.Signature != before.Signature)
                    return $"the regenerated pad geometry {after?.Signature ?? "none"} differs from the captured geometry "
                        + before.Signature;
                return null;
            }
        }
    }
}
