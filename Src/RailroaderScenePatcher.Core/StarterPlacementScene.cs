// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // The game-facing operations of the starter placement capability: the marker operations of a track marker, the
    // new-game setups that read markers, the cars' lengths and the track as the game's car placement rule walks it.
    public interface IStarterPlacementWorld : ITrackMarkerWorld {
        // The location reached by moving the distance along the track from a location: a positive distance moves away from
        // the location's end, a negative one towards it and on through the node at that end. A switch lined against the
        // movement or the end of the track throws StarterTrackException with the game's reason.
        TrackLocation Move(TrackLocation from, double distance);
        // Why the game cannot place a car at the location, such as "Track not available.", or null.
        string Unplaceable(TrackLocation at);
        double[] Position(TrackLocation at);
        // The car placements of every loaded setup, read now.
        StarterSetups Setups();
        // The marker a setup's car placement holds for the object.
        object Marker(object target);
        // The serialized track location of a marker a car placement holds, or null when it names no segment.
        TrackLocation PlacementLocation(object marker);
        // The length of the cut the game builds for these car identifiers, tenders included, with the gaps between the
        // cars. Throws when a car is unknown.
        double CutLength(IReadOnlyList<string> cars);
        // Writes the wreck setting of the game's car placement that the placement read; the game reads it when it
        // places the cut at a new company game.
        void SetWreck(StarterCarPlacement placement, bool wreck);
    }
    // Places a starter placement marker on the track: the marker's track location, which a new-game car placement reads
    // as the front of its car cut, together with its graph registration. The object's placement and activity play no
    // part in where the cars start, so a starter placement leaves them alone. A new location must resolve on the loaded
    // track and must let the whole cut, with the cuts of the setup's other placements, pass the game's placement rule.
    // The starter placement also sets the wreck setting of the one car placement that reads the marker.
    public sealed class StarterPlacementScene : SceneTargetHandler {
        public const string Structure = "starter-placement-v1", RequiredVersion = "0.5.0";
        readonly IStarterPlacementWorld world;
        readonly MarkerRelationship relationship;
        public StarterPlacementScene(IStarterPlacementWorld world, Capability capability) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            relationship = new MarkerRelationship(world, Structure, null); Capability = capability;
        }
        public override bool SupportsMarkerId => true;
        internal override bool UsesPlannedState => true;
        public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) => CutPath(target, location);
        public override IReadOnlyList<string> MarkerIdUsers(object target, string id) => relationship.IdUsers(target, id);
        public override bool RewritesRegistration(object target, ObjectState state) => relationship.RewritesRegistration(target, state) || state?.Starter?.Track != null;
        public override string MarkerIdRefusal(object target, string id) => relationship.MarkerIdRefusal(target, id, out _);
        public override string NewMarkerIdRefusal(object source, string id) => relationship.NewMarkerIdRefusal(source, id, out _);
        internal override void PreflightMarkerId(object target, string id) => relationship.Preflight(target, id);
        internal override string MarkerIdRefusal(object target, string id, out string windowReason) => relationship.MarkerIdRefusal(target, id, out windowReason);
        internal override string NewMarkerIdRefusal(object source, string id, out string windowReason) => relationship.NewMarkerIdRefusal(source, id, out windowReason);
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        // The track locations the scene patch file being checked sets for other markers, by the marker a car placement holds. The
        // whole-cut check judges those markers' cuts there, so the result does not depend on which modification runs first.
        Dictionary<object, TrackLocation> planned = new Dictionary<object, TrackLocation>();
        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            var next = new Dictionary<object, TrackLocation>();
            if (desired != null)
                foreach (var pair in desired) {
                    var location = pair.Value?.Starter?.Track?.Location;
                    if (location == null) continue;
                    try { next[world.Marker(pair.Key)] = location; } catch (Exception) { }
                }
            planned = next;
        }
        // Only an identity that names this capability's structure: a starter placement marker is also a track marker.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => identity.Structure == Structure ? relationship.Resolve(identity) : Array.Empty<object>();
        public override bool StillIdentifies(object target, TargetIdentity identity) => identity.Structure == Structure && relationship.StillIdentifies(target, identity);
        public override string MinimumPatcherVersion(TargetIdentity target) => target.Structure == Structure ? RequiredVersion : null;
        public override void Preflight(object target) => relationship.Preflight(target);
        // The marker's own snapshot, with the wreck setting of the car placement that read it, when one did. Setups or a
        // marker that cannot be read leave the wreck setting out, so the marker's capture stands as it did without it.
        sealed class Snapshot { internal object Marker; internal bool? Wreck; }
        public override object Capture(object target) {
            bool? wreck = null;
            try { wreck = world.Setups().Reader(world.Marker(target), out _)?.Wreck; } catch (Exception) { }
            return new Snapshot { Marker = relationship.Capture(target), Wreck = wreck };
        }
        // Returns the captured wreck setting and then the marker's track location; true only when both verify.
        public override bool Restore(object target, object snapshot) {
            var captured = (Snapshot)snapshot;
            var wreck = true;
            if (captured.Wreck != null) {
                try {
                    var reader = world.Setups().Reader(world.Marker(target), out _);
                    if (reader != null && reader.Wreck != captured.Wreck.Value) world.SetWreck(reader, captured.Wreck.Value);
                    wreck = world.Setups().Reader(world.Marker(target), out _)?.Wreck == captured.Wreck.Value;
                } catch (Exception) { wreck = false; }
            }
            var marker = relationship.Restore(target, captured.Marker);
            return wreck && marker;
        }
        public override ObjectState Read(object target) {
            var setups = world.Setups();
            var reader = setups.Reader(world.Marker(target), out _);
            return new ObjectState(new Placement(world.Position(target), world.Rotation(target)), world.Active(target), null, null,
                new StarterSetting(reader?.Setup, MarkerBinding.Of(world.Location(target)), reader?.Wreck)).WithMarkerId(relationship.MarkerId(target));
        }
        // Writes the wreck setting of the car placement that reads the marker, and the track location with its
        // registration; the object keeps its placement and activity. A setting the state leaves out is not written.
        public override void Apply(object target, ObjectState state) {
            var starter = state?.Starter;
            var track = starter?.Track;
            if (track != null && track.IsDetached) throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
            if (starter == null || track != null || state?.MarkerId != null)
                relationship.Apply(target, new ObjectState(null, null, track).WithMarkerId(state?.MarkerId));
            if (starter?.Wreck != null) {
                var reader = world.Setups().ReaderRefusal(world.Marker(target), out var refusal) ?? throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
                if (reader.Wreck != starter.Wreck.Value) world.SetWreck(reader, starter.Wreck.Value);
            }
        }
        public override void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.Placement != null || state.Active != null) throw new InvalidPatchDefinitionException(StarterPlacements.ObjectSettings, refusalCode: RefusalCode.Starter);
            if (state.Marker != null || state.Coverage != null) throw new InvalidPatchDefinitionException(StarterPlacements.OtherRelationships);
            var starter = state.Starter;
            if (starter == null) {
                relationship.CheckRelationships(target, new ObjectState(null, null).WithMarkerId(state.MarkerId));
                return;
            }
            var setups = world.Setups();
            var marker = world.Marker(target);
            var reader = setups.ReaderRefusal(marker, out var refusal);
            if (reader == null) throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
            if (starter.Setup != reader.Setup)
                throw new InvalidPatchDefinitionException("The starter placement names setup " + starter.Setup + ", but the car placement that reads this marker is " + StarterPlacements.Place(reader));
            var track = starter.Track;
            if (track == null) {
                if (state.MarkerId != null) relationship.CheckRelationships(target, new ObjectState(null, null).WithMarkerId(state.MarkerId));
                return;
            }
            if (track.IsDetached) throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
            var unresolved = Unresolved(track.Location, out var readout);
            if (unresolved != null) throw new InvalidPatchDefinitionException(unresolved, readout);
            var problem = CutProblem(setups, reader, marker, track.Location, out var windowReason);
            if (problem != null) throw new InvalidPatchDefinitionException(problem, windowReason);
            // The marker rules before any mutation, such as the refusal for a holder of a duplicate marker ID, whose
            // registration the game removes by marker ID from every holder.
            relationship.CheckRelationships(target, new ObjectState(null, null, track).WithMarkerId(state.MarkerId));
        }
        // Why a track location cannot be the marker's, or null: its segment must exist exactly once and contain the distance.
        // No other segment is ever used instead.
        string Unresolved(TrackLocation location, out string readout) {
            readout = null;
            if (location.End != "a" && location.End != "b") return "The track location's end must be \"a\" or \"b\"";
            var lengths = world.SegmentLengths(location.Segment) ?? Array.Empty<double>();
            if (lengths.Count == 0) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Missing);
                return "The track location's segment " + location.Segment + " is missing from the loaded track; no other segment is used";
            }
            if (lengths.Count > 1) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Ambiguous);
                return "The track location's segment " + location.Segment + " is ambiguous on the loaded track; no other segment is used";
            }
            if (Double.IsNaN(location.Distance) || location.Distance < 0 || location.Distance > lengths[0] + TrackLocation.DistanceTolerance) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Observed) + " is outside the segment, which is " + ReferenceReadout.Metres(lengths[0]) + " long";
                return "The track location's distance " + ShownNumber.Text(location.Distance) + " m lies outside segment " + location.Segment + ", which is "
                    + ShownNumber.Text(lengths[0]) + " m long";
            }
            return null;
        }
        // The whole cut at the new location, with the setup's other cuts at their markers' current locations, under the
        // game's placement rule.
        string CutProblem(StarterSetups setups, StarterCarPlacement reader, object marker, TrackLocation location, out string windowReason) {
            windowReason = null;
            var cuts = new List<StarterCut>();
            foreach (var placement in setups.Placements(reader.Setup)) {
                var own = ReferenceEquals(placement.Marker, marker);
                double length;
                try { length = world.CutLength(placement.Cars); }
                catch (Exception e) {
                    // The game stops the setup at a car it does not know; the cut of another placement then cannot be judged.
                    if (own) return "The whole car cut cannot be checked: the length of " + StarterPlacements.Place(placement) + " is unavailable: " + PatcherLog.Reason(e, useBaseException: true);
                    continue;
                }
                TrackLocation front;
                try { front = own ? location : planned.TryGetValue(placement.Marker, out var set) ? set : world.PlacementLocation(placement.Marker); }
                catch (Exception) { front = null; }
                cuts.Add(new StarterCut(placement, front, length));
            }
            return StarterCutRule.Problem(world, cuts, marker, out windowReason);
        }
        // The positions of the cut that the marker's car placement places at the location, front first, every half
        // metre: what the world shows for the inspected marker. Empty when the cut's length or path is unavailable.
        public IReadOnlyList<double[]> CutPath(object target, TrackLocation location) {
            if (location == null) return Array.Empty<double[]>();
            var reader = world.Setups().Reader(world.Marker(target), out _);
            if (reader == null) return Array.Empty<double[]>();
            return StarterCutRule.Body(world, location, world.CutLength(reader.Cars));
        }
    }
}
