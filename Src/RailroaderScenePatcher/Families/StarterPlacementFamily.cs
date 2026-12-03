// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Progression;
using Game.State;
using Helpers;
using Model;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Native operations and inventory registration for the Starter placement marker family.
    internal sealed class StarterPlacementFamily : TrackMarkerWorld, IStarterPlacementWorld {
        StarterSetups setups;
        int setupsFrame = -1;

        public override FamilyId FamilyId => FamilyId.StarterPlacement;
        public override string Structure => StarterPlacementScene.Structure;
        public override bool RegisterEarly => true;
        public override bool MovesGroundMasks => false;
        protected override bool AllowStarterScope => true;

        StarterPlacementFamily(bool checkPrerequisites) : base(checkPrerequisites) { }

        internal new static StarterPlacementFamily Descriptor() => new StarterPlacementFamily(checkPrerequisites: false);

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new StarterPlacementFamily(checkPrerequisites: true) { KnownReferrers = context.KnownReferrers };
            return new StarterPlacementScene(world, Capability.Unchecked);
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            details.Structure = Structure;
            details.Refusal = new Refusal(RefusalCode.Starter, StarterPlacements.ObjectSettings);
            details.Operations = StarterPlacements.Operations;
        }

        public StarterSetups Setups() {
            if (InMarkerCheck) return ReadStarterSetups(VisibleForCheck);
            if (setupsFrame == Time.frameCount && setups != null) return setups;
            try { setups = StarterSetups(); }
            catch (Exception e) { setups = Core.StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true)); }
            setupsFrame = Time.frameCount;
            return setups;
        }

        protected override bool Belongs(GameObject g) {
            if (g.GetComponent<TrackCurveMeshBuilder>() != null) return false;
            var m = g.GetComponent<TrackMarker>();
            return m != null && Setups().Use(m) == StarterUse.Used;
        }

        public object Marker(object target) => MarkerOf(target);

        public void SetWreck(StarterCarPlacement placement, bool value) {
            var handle = placement?.Handle ?? throw new InvalidOperationException("The game's car placement is unavailable");
            if (!(handle is SetupDescriptor.CarPlacement carPlacement)) throw new InvalidOperationException("The car placement is no " + typeof(SetupDescriptor.CarPlacement).FullName);
            setupsFrame = -1;
            carPlacement.wreck = value;
        }

        public TrackLocation PlacementLocation(object marker) => marker is Component c && c != null ? Location(c.gameObject) : null;

        public override string PatternProblem(object target) {
            var go = target as GameObject;
            if (!VisibleForCheck(go)) return "The starter placement marker's scene isn't loaded";
            var markers = go.GetComponents<TrackMarker>();
            var m = markers.Length == 1 ? markers[0] : null;
            var refusal = MarkerPattern.Refusal(new MarkerShape(markers.Length, go.GetComponents<Component>().Any(c => c == null), go.GetComponent<MilePost>() != null, go.GetComponent<TrackCurveMeshBuilder>() != null,
                m == null ? null : m.type.ToString()));
            if (refusal != null) return refusal;
            if (String.IsNullOrWhiteSpace(m.id)) return "The marker has no ID, so the patcher cannot find its track location";
            if (TrackMarkerAccess.LocationChangedHandlers(m) is Delegate listeners && listeners.GetInvocationList().Length != 0) return "Another component consumes this marker's location changes; its dependent state is not supported";
            var relative = go.GetComponent<TrackRelativePosition>();
            if (relative != null && TrackMarkerAccess.FollowsTrackGroup(relative)) return "The object's activity follows a track group; a starter placement marker with group-driven activity is not supported";
            if (Setups().Use(m) != StarterUse.Used) return StarterPlacements.NoReader;
            return CurrentReferrers().Refusal(m, (owner, field) => owner is TrackRelativePosition c && c.gameObject == go && field == "_marker", Describe);
        }

        public double CutLength(IReadOnlyList<string> cars) {
            var built = StateManager.DescriptorsForIdentifiers(cars.ToArray());
            return ConsistLength.OfDescriptors(built);
        }

        static T Walk<T>(Func<T> step) {
            try { return step(); }
            catch (StarterTrackException) { throw; }
            catch (EndOfTrack) { throw new StarterTrackException("Not enough track."); }
            catch (SwitchAgainstMovement) { throw new StarterTrackException("Switch lined against."); }
            catch (Exception e) { throw new StarterTrackException("The track could not be walked: " + e.Message); }
        }

        static TrackSegment Segment(string id) => Walk(() => Graph().GetSegment(id));

        static Location NativeLocation(TrackLocation at) {
            var segment = Segment(at.Segment) ?? throw new StarterTrackException("No track there.");
            return Walk(() => new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B));
        }

        static TrackLocation Of(Location native) => Walk(() => {
            var segment = native.segment ?? throw new StarterTrackException("No track there.");
            return new TrackLocation(segment.id, native.end == TrackSegment.End.A ? "a" : "b", native.distance);
        });

        public TrackLocation Move(TrackLocation from, double distance) {
            var start = NativeLocation(from);
            return Of(Walk(() => Graph().LocationByMoving(start, (float)distance, true, false)));
        }

        public string Unplaceable(TrackLocation at) {
            var segment = Segment(at.Segment);
            if (segment == null) return "No track there.";
            return Walk(() => segment.Available) ? null : "Track not available.";
        }

        public double[] Position(TrackLocation at) {
            var native = NativeLocation(at);
            var p = Walk(() => Graph().GetPosition(native));
            if (Single.IsNaN(p.x + p.y + p.z) || Single.IsInfinity(p.x + p.y + p.z))
                throw new StarterTrackException("The track has no finite position at " + at.Display + ".",
                    "The track has no usable position at " + ReferenceReadout.Location(at, ReferenceStatus.Observed) + ".");
            return new double[] { p.x, p.y, p.z };
        }
    }
}
