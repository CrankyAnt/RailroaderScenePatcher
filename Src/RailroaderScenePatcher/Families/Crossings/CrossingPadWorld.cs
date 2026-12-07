// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Core;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // TrackCurveMeshBuilder generates once on first visibility and ignores rebinds until Generate runs again.
    // Queuing the culling token updates native visibility after rebuilding the mesh and moving its sphere.
    internal sealed class CrossingPadWorld : TrackMarkerWorld, ICrossingPadWorld {
        // Last generated geometry inputs per builder, valid while its mesh matches.
        sealed class Record {
            internal string Signature;
            internal string Curves;
            internal string CurveToken;
            internal TrackLocation Source;
            internal double[] Origin;
            internal double Length;
        }

        // The message of the ArgumentException native generation throws when the track is too short for the pad.
        internal const string ShortTrack = "is greater than length";

        readonly ConditionalWeakTable<TrackCurveMeshBuilder, Record> records = new ConditionalWeakTable<TrackCurveMeshBuilder, Record>();
        readonly PadMeshSignatures signatures;

        internal CrossingPadWorld() : this(checkPrerequisites: true) { }

        CrossingPadWorld(bool checkPrerequisites) : base(checkPrerequisites) {
            signatures = new PadMeshSignatures(Position);
            if (!checkPrerequisites) return;
            CrossingAccess.RequirePadBuilderMembers();
            CullingAccess.RequireManagerQueue();
        }

        public override FamilyId FamilyId => FamilyId.CrossingPad;
        public override bool RegisterEarly => false;
        public override bool MovesGroundMasks => true;
        public override bool IsCrossingPad => true;

        internal new static CrossingPadWorld Descriptor() => new CrossingPadWorld(checkPrerequisites: false);

        internal static Refusal PadRefusal(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The crossing pad's scene isn't loaded");
            var markers = go.GetComponents<TrackMarker>();
            if (markers.Length != 1) {
                return CountRefusal(markers.Length, "The object has no track marker", "The object has several track markers");
            }
            var missingScript = go.GetComponents<Component>().Any(c => c == null);
            if (missingScript) return new Refusal(RefusalCode.Structure, "Missing script on the pad object");
            var builders = go.GetComponents<TrackCurveMeshBuilder>();
            if (builders.Length != 1) {
                const string several = "The object has several crossing-pad builders";
                return CountRefusal(builders.Length, "The object has no crossing-pad builder", several);
            }
            if (go.GetComponent<MilePost>() != null) return new Refusal(RefusalCode.OnMilepost, "Edit this object as a milepost");
            var marker = markers[0];
            var type = marker.type.ToString();
            if (type != "Crossing" && type != "Generic") {
                var detail = $"The patcher can edit pad markers of type Crossing or Generic. This marker is {type}";
                return new Refusal(RefusalCode.Structure, detail);
            }
            var unbuildable = CrossingAccess.MeshContainer(builders[0]) == null || CrossingAccess.MeshProfile(builders[0]) == null;
            if (unbuildable) {
                const string detail = "The game can't build the crossing pad without its mesh container and mesh profile";
                return new Refusal(RefusalCode.Structure, detail);
            }
            // Allow colocated TrackRelativePosition and TrackCurveMeshBuilder _marker refs; reject external caching holders and
            // track-group activity.
            const string groupActivity = "The track group switches this crossing pad on and off. The patcher can't edit this pad";
            return MarkerRefusals.Consumers(go, marker, references, setups, (owner, field) => ColocatedMarkerReference(go, owner, field),
                placementOnly, groupActivityRefusal: groupActivity);
        }

        internal static string PadProblem(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false) {
            return PadRefusal(go, references, setups, placementOnly)?.Detail;
        }

        internal static void QueueCulling(TrackCurveMeshBuilder builder) => CullingAccess.QueueUpdate(CrossingAccess.CullingToken(builder));

        internal IPadBindingPreview Preview(object target) => new PadDragPreview(Builder(target));

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var pads = new CrossingPadWorld { KnownReferrers = context.KnownReferrers };
            ((ModObjectWorld)context.Capabilities.ModObjectWorld).PadWorld = pads;
            return new CrossingPadScene(pads, Capability.Unchecked, context.GroundMasks);
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            details.Dependencies.Add(HierarchyDependencies.GeneratedPad);
            details.OriginalPadMarkerId = TargetKeyCache.Known(go)?.MarkerId;
            ObserveMarkerRefusal(go, context, details, "Crossing pad editing is unavailable", CommandBand.PadOperations,
                (g, refs, setups) => PadRefusal(g, refs, setups));
        }

        public override void ObserveAfterSharedPath(
            GameObject target, string structure, Action<Action> read, FamilyObservationDetails details) {
            if (structure != Structure) return;
            read(() => {
                var builder = target.GetComponent<TrackCurveMeshBuilder>();
                if (builder == null) return;
                var length = CrossingAccess.Width(builder);
                if (length > 0 && !Single.IsInfinity(length)) details.PadLength = length;
            });
        }

        public override string PatternProblem(object target) {
            var references = CurrentReferrers();
            return PadProblem(target as GameObject, references, StarterSetupReader.LoadedHolders());
        }

        public override string PlacementProblem(object target) => PadProblem(target as GameObject, null, null, true);

        // TrackCurveMeshBuilder walks width / 2 to each side of the marker location.
        public double PadLength(object target) => CrossingAccess.Width(Builder(target));

        public void SetPadLength(object target, double length) => CrossingAccess.SetWidth(Builder(target), (float)length);

        public void CheckPadLength(TrackLocation at, double length) {
            var graph = Graph();
            var segment = graph.GetSegment(at.Segment);
            var end = at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            var location = new Location(segment, (float)at.Distance, end).Clamped();
            // Native traversal treats landing on a dead end as crossing it.
            const float endTolerance = 0.001f;
            var half = Math.Max(0, (float)length / 2 - endTolerance);
            try {
                // Clamped traversal keeps the pad from drifting off dead-end track.
                graph.Current.LocationByMoving(location, -half);
                graph.Current.LocationByMoving(location, half);
            } catch (EndOfTrack) {
                throw new InvalidPatchDefinitionException("The pad would extend past the end of the track. Enter a shorter length.");
            }
        }

        public PadGeometry Geometry(object target) {
            var builder = Builder(target);
            var signature = signatures.Of(builder);
            Record record = null;
            if (signature != null && records.TryGetValue(builder, out var known) && known.Signature == signature) record = known;
            var aligned = CullingAligned(builder);
            return new PadGeometry(
                signature, record?.Source, record?.Origin, aligned, record?.Curves, record?.CurveToken, record?.Length);
        }

        // GetCurves logs an error on unresolved locations; only call when resolvable.
        public string SourceCurves(object target) {
            var location = ResolvedLocation(target);
            if (!location.HasValue || location.Value.segment == null) return null;
            var builder = Builder(target);
            var result = PadCurveText.Curves(CrossingAccess.GetCurves(builder));
            // Refresh CurveToken when curves remain unchanged under a token bump so rebuilds are skipped.
            if (records.TryGetValue(builder, out var record) && record.Curves == result) record.CurveToken = CurveToken(target);
            return result;
        }

        // Hashes cached segment curves and node connections within half-pad + 1 m without building curves.
        public string CurveToken(object target) {
            var location = ResolvedLocation(target);
            if (!location.HasValue) return null;
            var start = location.Value.segment;
            if (start == null) return null;
            var builder = Builder(target);
            var reach = CrossingAccess.Width(builder) / 2 + 1f;
            var length = start.GetLength();
            var distance = location.Value.distance;
            var fromA = location.Value.end == TrackSegment.End.A ? distance : length - distance;
            var graph = Graph();
            return PadCurveText.Neighbourhood(graph, start, reach - fromA, reach - (length - fromA));
        }

        public void Generate(object target) {
            var builder = Builder(target);
            try {
                builder.Generate();
            } catch (ArgumentException inner) when (inner.Message.Contains(ShortTrack)) {
                throw CannotBuild(target, inner);
            }
            var signature = signatures.Of(builder);
            records.Remove(builder);
            if (signature != null) records.Add(builder, NewRecord(target, signature));
            QueueCulling(builder);
        }

        protected override bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() != null;

        static Refusal CountRefusal(int count, string none, string several) {
            return new Refusal(RefusalCode.Structure, count == 0 ? none : several);
        }

        static bool ColocatedMarkerReference(GameObject go, object owner, string field) {
            if (!(owner is Component c) || c.gameObject != go || field != "_marker") return false;
            return c is TrackRelativePosition || c is TrackCurveMeshBuilder;
        }

        // Disabled pads hold no culling registration to align.
        static bool CullingAligned(TrackCurveMeshBuilder builder) {
            var current = CrossingAccess.CullingToken(builder);
            if (current == null || current.IsRemoved) return true;
            var index = current.Index;
            var all = CullingAccess.Spheres(current.Manager);
            if (all == null || index < 0 || index >= all.Length) return false;
            var expected = builder.transform.position + CrossingAccess.BoundsCenterLocal(builder);
            var placed = (all[index].position - expected).magnitude <= 0.01f;
            return placed && Math.Abs(all[index].radius - CrossingAccess.BoundsRadius(builder)) <= 0.01f;
        }

        static TrackCurveMeshBuilder Builder(object target) {
            var builder = ((GameObject)target).GetComponent<TrackCurveMeshBuilder>();
            return builder ?? throw new InvalidOperationException("The object no longer has a crossing-pad builder");
        }

        // Translate native short-segment ArgumentException into an actionable window error.
        Exception CannotBuild(object target, ArgumentException inner) {
            var location = Location(target);
            if (location == null) {
                return new InvalidOperationException("The game can't build the pad at this track location. Move it along the track", inner);
            }
            var length = PadLength(target);
            return new InvalidOperationException(PadDistance.CannotBuild(location, length), inner);
        }

        Record NewRecord(object target, string signature) {
            return new Record {
                Signature = signature,
                Source = Location(target),
                Origin = Position(target),
                Curves = SourceCurves(target),
                CurveToken = CurveToken(target),
                Length = PadLength(target),
            };
        }
    }
}
