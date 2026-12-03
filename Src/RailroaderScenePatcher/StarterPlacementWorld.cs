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
    // The starter placement pattern: a scene object whose Generic track marker an active new-game setup's car placement
    // holds. CompanyModeSetup.Setup reads the marker's Location for each placement when a new company game starts and
    // calls TrainController.PlaceTrain there, whose HandlePlaceTrain checks the whole cut with CanPlaceAt and throws
    // when it fails; the setup catches that around all its placements and stops. This adapter writes the marker location
    // with its registration, as the Generic-marker adapter does, and walks the track for the placement rule with the
    // graph's own LocationByMoving, the segments' Available flag and the cars' lengths from ConsistLength.
    internal sealed class StarterPlacementWorld : TrackMarkerWorld, IStarterPlacementWorld {
        internal StarterPlacementWorld() { }
        static Graph Graph() => Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        // The setups of the loaded scenes, read once per frame: every check of a frame sees the same placements.
        StarterSetups setups; int setupsFrame = -1;
        public StarterSetups Setups() {
            if (InMarkerCheck) return ReadStarterSetups(VisibleForCheck);
            if (setupsFrame == Time.frameCount && setups != null) return setups;
            try { setups = StarterSetups(); }
            catch (Exception e) { setups = Core.StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true)); }
            setupsFrame = Time.frameCount;
            return setups;
        }
        // The starter placement capability owns a marker that an active setup's car placement holds; the Generic-marker
        // capability refuses it for that reason. Crossing pads stay with their own capability.
        protected override bool Belongs(GameObject g) {
            if (g.GetComponent<TrackCurveMeshBuilder>() != null) return false;
            var m = g.GetComponent<TrackMarker>();
            return m != null && Setups().Use(m) == StarterUse.Used;
        }
        public object Marker(object target) => MarkerOf(target);
        // Writes CarPlacement.wreck, which CompanyModeSetup reads when it places the cut at a new company game: a wreck's
        // cars are placed derailed. The next check reads the setups again, so it sees the new setting.
        public void SetWreck(StarterCarPlacement placement, bool value) {
            var handle = placement?.Handle ?? throw new InvalidOperationException("The game's car placement is unavailable");
            if (!(handle is SetupDescriptor.CarPlacement carPlacement)) throw new InvalidOperationException("The car placement is no " + typeof(SetupDescriptor.CarPlacement).FullName);
            setupsFrame = -1;
            carPlacement.wreck = value;
        }
        public TrackLocation PlacementLocation(object marker) => marker is Component c && c != null ? Location(c.gameObject) : null;
        // The marker's own shape and consumers: a Generic marker with an ID and no other consumer of its location than the
        // setups. Its object's activity does not matter to the setup, which reads the location either way.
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
            return CurrentReferrers().Refusal(m, (owner, field) => owner is TrackRelativePosition c && c.gameObject == go && field == "_marker", o => o is Component c && c != null ? c.GetType().FullName + " on " + SceneHierarchy.PathOf(c.transform) : Convert.ToString(o));
        }
        // The cut the game builds: StateManager.DescriptorsForIdentifiers adds each steam locomotive's tender, and
        // ConsistLength.OfDescriptors adds the drawbar gaps.
        public double CutLength(IReadOnlyList<string> cars) {
            var built = StateManager.DescriptorsForIdentifiers(cars.ToArray());
            return ConsistLength.OfDescriptors(built);
        }
        // Every native step of the track walk: a failure inside the game is unwrapped and becomes a refusal with its reason,
        // the game's own for the end of the track and a switch lined against the movement.
        T Walk<T>(Func<T> step) {
            try { return step(); }
            catch (StarterTrackException) { throw; }
            catch (EndOfTrack) { throw new StarterTrackException("Not enough track."); }
            catch (SwitchAgainstMovement) { throw new StarterTrackException("Switch lined against."); }
            catch (Exception e) { throw new StarterTrackException("The track could not be walked: " + e.Message); }
        }
        TrackSegment Segment(string id) => Walk(() => Graph().GetSegment(id));
        Location NativeLocation(TrackLocation at) {
            var segment = Segment(at.Segment) ?? throw new StarterTrackException("No track there.");
            return Walk(() => new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B));
        }
        TrackLocation Of(Location native) => Walk(() => {
            var segment = native.segment ?? throw new StarterTrackException("No track there.");
            return new TrackLocation(segment.id, native.end == TrackSegment.End.A ? "a" : "b", native.distance);
        });
        public TrackLocation Move(TrackLocation from, double distance) {
            var start = NativeLocation(from);
            return Of(Walk(() => Graph().LocationByMoving(start, (float)distance, true, false)));
        }
        // A new company game is no sandbox, so the game refuses unavailable track there.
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
