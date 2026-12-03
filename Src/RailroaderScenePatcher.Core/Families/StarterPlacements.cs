// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // One new-game car placement of a loaded setup: the setup's identifier and whether it is active, the placement's
    // place among the setup's placements, the marker it holds, the cars of its cut and its wreck setting.
    public sealed class StarterCarPlacement {
        public string Setup { get; }
        public bool SetupActive { get; }
        public int Index { get; }
        public int Count { get; }
        public object Marker { get; }
        public IReadOnlyList<string> Cars { get; }
        public bool Wreck => currentWreck != null ? currentWreck() : wreck;
        readonly bool wreck;
        readonly Func<bool> currentWreck;
        public object Handle { get; }

        public StarterCarPlacement(string setup, bool setupActive, int index, int count, object marker, IEnumerable<string> cars, bool wreck, object handle = null, Func<bool> currentWreck = null) {
            Setup = setup; SetupActive = setupActive; Index = index; Count = count; Marker = marker;
            Cars = (cars ?? Enumerable.Empty<string>()).ToArray(); this.wreck = wreck; Handle = handle; this.currentWreck = currentWreck;
        }
    }

    public enum StarterUse { None, Used, Unused }

    // The car placements of every loaded setup, as one discovery read them.
    public sealed class StarterSetups {
        readonly StarterCarPlacement[] placements;
        public StarterSetups(IEnumerable<StarterCarPlacement> placements) {
            this.placements = (placements ?? Enumerable.Empty<StarterCarPlacement>()).Where(p => p != null && p.Marker != null).ToArray();
        }
        public static StarterSetups Unreadable(string error) => new StarterSetups(null) { Error = String.IsNullOrEmpty(error) ? "unknown error" : error };
        public string Error { get; private set; }
        public IEnumerable<object> Markers => placements.Select(placement => placement.Marker);
        public StarterReading Reading(object marker, string markerType, bool crossingPad) =>
            new StarterReading(BindingRules.Need(markerType, crossingPad, Use(marker) == StarterUse.Used), Readers(marker), Error == null ? null : StarterPlacements.Unreadable(Error));
        public StarterUse Use(object marker) {
            if (marker == null) return StarterUse.None;
            var holding = placements.Where(p => ReferenceEquals(p.Marker, marker)).ToArray();
            return holding.Length == 0 ? StarterUse.None : holding.Any(p => p.SetupActive) ? StarterUse.Used : StarterUse.Unused;
        }
        public string Family(object marker, string otherwise, bool sharesSetupHolder = false) {
            switch (Use(marker)) {
                case StarterUse.Used: return StarterPlacements.Family;
                case StarterUse.Unused: return null;
                default: return sharesSetupHolder && Error == null ? null : otherwise;
            }
        }
        public IReadOnlyList<string> Readers(object marker) => Reading(marker).Select(StarterPlacements.Reader).ToArray();
        public IReadOnlyList<StarterCarPlacement> Reading(object marker) =>
            marker == null ? Array.Empty<StarterCarPlacement>() : placements.Where(p => p.SetupActive && ReferenceEquals(p.Marker, marker)).ToArray();
        public IReadOnlyList<StarterCarPlacement> Placements(string setup) =>
            placements.Where(p => p.SetupActive && p.Setup == setup).OrderBy(p => p.Index).ToArray();
        public StarterCarPlacement ReaderRefusal(object marker, out Refusal refusal) {
            refusal = null;
            if (Error != null) { refusal = new Refusal(RefusalCode.Setups, StarterPlacements.Unreadable(Error)); return null; }
            var readers = Reading(marker);
            if (readers.Count == 1) return readers[0];
            refusal = readers.Count == 0
                ? new Refusal(RefusalCode.NoReader, StarterPlacements.NoReader)
                : new Refusal(RefusalCode.SeveralReaders, StarterPlacements.SeveralReaders(readers.Select(StarterPlacements.Place).ToArray()));
            return null;
        }
        public StarterCarPlacement Reader(object marker, out string refusal) {
            var found = ReaderRefusal(marker, out var detail);
            refusal = detail?.Detail;
            return found;
        }
    }

    public sealed class StarterSetting {
        public StarterSetting(string setup, MarkerBinding track) : this(setup, track, null) { }
        public StarterSetting(string setup, MarkerBinding track, bool? wreck) { Setup = setup; Track = track; Wreck = wreck; }
        public string Setup { get; }
        public MarkerBinding Track { get; }
        public bool? Wreck { get; }
        internal static StarterSetting Overlay(StarterSetting under, StarterSetting mod) =>
            mod == null ? under : under == null ? mod : new StarterSetting(mod.Setup ?? under.Setup, mod.Track ?? under.Track, mod.Wreck ?? under.Wreck);
        internal static bool Same(StarterSetting a, StarterSetting b) => a == null ? b == null : b != null && MarkerBinding.Same(a.Track, b.Track) && a.Wreck == b.Wreck;
    }

    public sealed class StarterTrackException : Exception {
        public StarterTrackException(string reason, string windowReason = null) : base(reason) { WindowReason = windowReason; }
        internal string WindowReason { get; }
    }

    public sealed class StarterCut {
        public StarterCut(StarterCarPlacement placement, TrackLocation front, double length) { Placement = placement; Front = front; Length = length; }
        public StarterCarPlacement Placement { get; }
        public TrackLocation Front { get; }
        public double Length { get; }
    }

    // The game's placement rule for a new-game car cut (TrainController.CanPlaceAt).
    public static class StarterCutRule {
        public const double Step = 1.5, CarRadius = 0.75, CarHalfWidth = 1.0, MaxVerticalSeparation = 4.0, BodyStep = 0.5;

        public static IReadOnlyList<TrackLocation> Checked(IStarterPlacementWorld track, TrackLocation front, double length) {
            var found = new List<TrackLocation>();
            var at = front;
            var distance = (float)length;
            var rest = distance - (float)Math.Floor(distance / 1.5f) * 1.5f;
            for (var done = 0f; done < distance; done += 1.5f) {
                found.Add(at);
                if (done + 1.5f < distance) at = track.Move(at, -1.5f);
            }
            found.Add(track.Move(at, -rest));
            return found;
        }

        public static IReadOnlyList<double[]> Body(IStarterPlacementWorld track, TrackLocation front, double length, out string error) =>
            Body(track, front, length, out error, out _);

        static IReadOnlyList<double[]> Body(IStarterPlacementWorld track, TrackLocation front, double length, out string error, out string windowError) {
            var points = new List<double[]>();
            error = null;
            windowError = null;
            if (front == null) { error = "the marker's track location does not resolve to a track point."; return points; }
            try {
                var at = front;
                points.Add(track.Position(at));
                for (var done = 0.0; done < length; done += BodyStep) {
                    at = track.Move(at, -Math.Min(BodyStep, length - done));
                    points.Add(track.Position(at));
                }
            } catch (StarterTrackException e) { error = PatcherLog.Reason(e); windowError = e.WindowReason; }
            return points;
        }

        public static IReadOnlyList<double[]> Body(IStarterPlacementWorld track, TrackLocation front, double length) => Body(track, front, length, out _);

        static bool Blocks(IReadOnlyList<double[]> body, double[] point) {
            for (var i = 0; i < body.Count; i++) {
                var a = body[i];
                if (Math.Abs(point[1] - a[1]) > MaxVerticalSeparation) continue;
                if (Horizontal(point, a) <= CarRadius) return true;
                if (i + 1 == body.Count) continue;
                var b = body[i + 1];
                double dx = b[0] - a[0], dz = b[2] - a[2], length = dx * dx + dz * dz;
                if (length <= 0) continue;
                var t = ((point[0] - a[0]) * dx + (point[2] - a[2]) * dz) / length;
                if (t < 0 || t > 1) continue;
                double px = a[0] + t * dx - point[0], pz = a[2] + t * dz - point[2];
                if (Math.Sqrt(px * px + pz * pz) <= CarHalfWidth + CarRadius) return true;
            }
            return false;
        }

        static double Horizontal(double[] a, double[] b) { double dx = a[0] - b[0], dz = a[2] - b[2]; return Math.Sqrt(dx * dx + dz * dz); }

        static string Failure(IStarterPlacementWorld track, StarterCut cut, IReadOnlyList<KeyValuePair<StarterCut, IReadOnlyList<double[]>>> placed, out StarterCut blocker, out string windowError) {
            blocker = null;
            windowError = null;
            if (cut.Front == null) return "the marker's track location does not resolve to a track point.";
            try {
                foreach (var at in Checked(track, cut.Front, cut.Length)) {
                    var unplaceable = track.Unplaceable(at);
                    if (unplaceable != null) return unplaceable;
                    var point = track.Position(at);
                    foreach (var other in placed)
                        if (Blocks(other.Value, point)) { blocker = other.Key; return "Blocked by the cut of " + StarterPlacements.Place(other.Key.Placement) + "."; }
                }
            } catch (StarterTrackException e) { windowError = e.WindowReason; return PatcherLog.Reason(e); }
            return null;
        }

        public static string Problem(IStarterPlacementWorld track, IReadOnlyList<StarterCut> cuts, object marker) => Problem(track, cuts, marker, out _);

        internal static string Problem(IStarterPlacementWorld track, IReadOnlyList<StarterCut> cuts, object marker, out string windowReason) {
            windowReason = null;
            var placed = new List<KeyValuePair<StarterCut, IReadOnlyList<double[]>>>();
            foreach (var cut in cuts) {
                var failure = Failure(track, cut, placed, out var blocker, out var windowError);
                if (failure == null) {
                    var body = Body(track, cut.Front, cut.Length, out var unwalked, out var windowUnwalked);
                    if (unwalked == null) { placed.Add(new KeyValuePair<StarterCut, IReadOnlyList<double[]>>(cut, body)); continue; }
                    failure = "the track under the cut cannot be followed: " + unwalked;
                    if (windowUnwalked != null) windowError = "the track under the cut cannot be followed: " + windowUnwalked;
                }
                var ownCut = ReferenceEquals(cut.Placement.Marker, marker);
                if (!ownCut && (blocker == null || !ReferenceEquals(blocker.Placement.Marker, marker))) continue;
                var carCut = StarterPlacements.Place(cut.Placement) + " (" + Cars(cut) + ")";
                var prefix = ownCut ? "The car cut of " + carCut + " does not fit with its front at "
                    : "This car cut blocks the cut of " + carCut + ", which the setup places after it with its front at ";
                windowReason = prefix + ReferenceReadout.Location(cut.Front, ownCut ? ReferenceStatus.Observed : ReferenceStatus.Unverified)
                    + ". " + (windowError ?? failure);
                return prefix + cut.Front?.Display + ": " + failure;
            }
            return null;
        }

        static string Cars(StarterCut cut) => (cut.Placement.Cars.Count == 0 ? "no cars" : String.Join(", ", cut.Placement.Cars)) + ", " + ShownNumber.Text(cut.Length) + " m";
    }

    public sealed class StarterReading {
        public BindingNeed Need { get; }
        public IReadOnlyList<string> Readers { get; }
        public string Note { get; }
        public StarterReading(BindingNeed need, IReadOnlyList<string> readers, string note) { Need = need; Readers = readers ?? Array.Empty<string>(); Note = note; }
    }

    public static class StarterPlacements {
        public const string Family = "Starter placement marker";
        public static string Unreadable(string error) => "Inspection unavailable: " + UnreadableReason(error);
        public static string UnreadableReason(string error) => "the new-game setups could not be read, so starter placement markers cannot be identified: " + error;
        public const string ReaderPrefix = "Read by setup ";
        public const string NoTrackPoint = "the marker's track location does not resolve to a track point";
        public const string Operations = "Track location: place the marker on the track under Connections. Once the whole car cut passes the game's placement rule, the new-game setup places its front there. Start derailed: choose under Connections whether the cut starts derailed as a wreck. The object's placement and activity do not change where its cars start.";
        public const string ObjectSettings = "A new-game car placement reads only this marker's track location, so the object's placement and activity do not change where its cars start; place the marker on the track under Connections";
        public const string OtherRelationships = "A starter placement marker's track location is set through starterPlacement, not through relationships";
        public const string NothingSet = "Invalid starter placement: starterPlacement contains neither track nor wreck. " + WindowGuidance.SetStarterFields;
        public const string NoDetach = "The track location of a starter placement marker cannot be detached: the new-game car placement reads it to place its cars, and a missing location stops the whole setup";
        public const string MarkerCapabilityRefusal = "This is a starter placement marker: a new-game car placement reads its track location, which belongs to the starter placement workflow";
        public static string Place(StarterCarPlacement placement) => "setup " + placement.Setup + ", car placement " + (placement.Index + 1) + " of " + placement.Count;
        public const string NoReader = "No new-game car placement in an active setup reads this marker, so it is not a starter placement marker";
        public static string SeveralReaders(IReadOnlyList<string> places) =>
            places.Count + " new-game car placements read this marker (" + String.Join("; ", places) + "); a starter placement can change only one car placement, so it cannot be used for this marker";
        public static string PlaceOf(string readerLine) {
            if (readerLine == null || !readerLine.StartsWith(ReaderPrefix, StringComparison.Ordinal)) return readerLine;
            var rest = readerLine.Substring("Read by ".Length);
            var colon = rest.IndexOf(':');
            return colon < 0 ? rest : rest.Substring(0, colon);
        }
        public const string NotAStarter = "This object is no starter placement marker; a starter placement applies to a marker that a new-game car placement reads";
        public static string Reader(StarterCarPlacement placement) =>
            ReaderPrefix + placement.Setup + ", car placement " + (placement.Index + 1) + " of " + placement.Count + ": cars "
            + (placement.Cars.Count == 0 ? "none" : String.Join(", ", placement.Cars)) + "; wreck: " + (placement.Wreck ? "yes" : "no");
    }

    // The game-facing operations of the starter placement capability.
    public interface IStarterPlacementWorld : ITrackMarkerWorld {
        TrackLocation Move(TrackLocation from, double distance);
        string Unplaceable(TrackLocation at);
        double[] Position(TrackLocation at);
        StarterSetups Setups();
        object Marker(object target);
        TrackLocation PlacementLocation(object marker);
        double CutLength(IReadOnlyList<string> cars);
        void SetWreck(StarterCarPlacement placement, bool wreck);
    }

    // Places a starter placement marker on the track and sets the wreck setting of the car placement that reads it.
    public sealed class StarterPlacementScene : MarkerTargetHandler {
        public const string Structure = "starter-placement-v1", RequiredVersion = "0.5.0";
        readonly IStarterPlacementWorld starterWorld;
        Dictionary<object, TrackLocation> planned = new Dictionary<object, TrackLocation>();

        public StarterPlacementScene(IStarterPlacementWorld world, Capability capability)
            : base(world, Structure, null, capability) {
            starterWorld = world;
        }

        protected override string StructureId => Structure;
        protected override string MinimumVersion => RequiredVersion;
        public override bool HasPlacementPreflight => false;
        internal override bool UsesPlannedState => true;
        public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) => CutPath(target, location);
        public override bool RewritesRegistration(object target, ObjectState state) => base.RewritesRegistration(target, state) || state?.Starter?.Track != null;

        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            var next = new Dictionary<object, TrackLocation>();
            if (desired != null)
                foreach (var pair in desired) {
                    var location = pair.Value?.Starter?.Track?.Location;
                    if (location == null) continue;
                    try { next[starterWorld.Marker(pair.Key)] = location; } catch (Exception) { }
                }
            planned = next;
        }

        // Only an identity that names this capability's structure: a starter placement marker is also a track marker.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => identity.Structure == Structure ? Relationship.Resolve(identity) : Array.Empty<object>();
        public override bool StillIdentifies(object target, TargetIdentity identity) => identity.Structure == Structure && Relationship.StillIdentifies(target, identity);
        public override string MinimumPatcherVersion(TargetIdentity target) => target.Structure == Structure ? RequiredVersion : null;

        sealed class Snapshot { internal object Marker; internal bool? Wreck; }

        public override object Capture(object target) {
            bool? wreck = null;
            try { wreck = starterWorld.Setups().Reader(starterWorld.Marker(target), out _)?.Wreck; } catch (Exception) { }
            return new Snapshot { Marker = Relationship.Capture(target), Wreck = wreck };
        }

        public override bool Restore(object target, object snapshot) {
            var captured = (Snapshot)snapshot;
            var wreck = true;
            if (captured.Wreck != null) {
                try {
                    var reader = starterWorld.Setups().Reader(starterWorld.Marker(target), out _);
                    if (reader != null && reader.Wreck != captured.Wreck.Value) starterWorld.SetWreck(reader, captured.Wreck.Value);
                    wreck = starterWorld.Setups().Reader(starterWorld.Marker(target), out _)?.Wreck == captured.Wreck.Value;
                } catch (Exception) { wreck = false; }
            }
            var marker = Relationship.Restore(target, captured.Marker);
            return wreck && marker;
        }

        public override ObjectState Read(object target) {
            var setups = starterWorld.Setups();
            var reader = setups.Reader(starterWorld.Marker(target), out _);
            return new ObjectState(new Placement(starterWorld.Position(target), starterWorld.Rotation(target)), starterWorld.Active(target), null, null,
                new StarterSetting(reader?.Setup, MarkerBinding.Of(starterWorld.Location(target)), reader?.Wreck)).WithMarkerId(Relationship.MarkerId(target));
        }

        public override void Apply(object target, ObjectState state) {
            var starter = state?.Starter;
            var track = starter?.Track;
            if (track != null && track.IsDetached) throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
            if (starter == null || track != null || state?.MarkerId != null)
                Relationship.Apply(target, new ObjectState(null, null, track).WithMarkerId(state?.MarkerId));
            if (starter?.Wreck != null) {
                var reader = starterWorld.Setups().ReaderRefusal(starterWorld.Marker(target), out var refusal) ?? throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
                if (reader.Wreck != starter.Wreck.Value) starterWorld.SetWreck(reader, starter.Wreck.Value);
            }
        }

        public override void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.Placement != null || state.Active != null) throw new InvalidPatchDefinitionException(StarterPlacements.ObjectSettings, refusalCode: RefusalCode.Starter);
            if (state.Marker != null || state.Coverage != null) throw new InvalidPatchDefinitionException(StarterPlacements.OtherRelationships);
            var starter = state.Starter;
            if (starter == null) {
                Relationship.CheckRelationships(target, new ObjectState(null, null).WithMarkerId(state.MarkerId));
                return;
            }
            var setups = starterWorld.Setups();
            var marker = starterWorld.Marker(target);
            var reader = setups.ReaderRefusal(marker, out var refusal);
            if (reader == null) throw new InvalidPatchDefinitionException(refusal.Detail, refusalCode: refusal.Code);
            if (starter.Setup != reader.Setup)
                throw new InvalidPatchDefinitionException("The starter placement names setup " + starter.Setup + ", but the car placement that reads this marker is " + StarterPlacements.Place(reader));
            var track = starter.Track;
            if (track == null) {
                if (state.MarkerId != null) Relationship.CheckRelationships(target, new ObjectState(null, null).WithMarkerId(state.MarkerId));
                return;
            }
            if (track.IsDetached) throw new InvalidPatchDefinitionException(StarterPlacements.NoDetach);
            var unresolved = Unresolved(track.Location, out var readout);
            if (unresolved != null) throw new InvalidPatchDefinitionException(unresolved, readout);
            var problem = CutProblem(setups, reader, marker, track.Location, out var windowReason);
            if (problem != null) throw new InvalidPatchDefinitionException(problem, windowReason);
            Relationship.CheckRelationships(target, new ObjectState(null, null, track).WithMarkerId(state.MarkerId));
        }

        string Unresolved(TrackLocation location, out string readout) {
            readout = null;
            if (location.End != "a" && location.End != "b") return "The track location's end must be \"a\" or \"b\"";
            var lengths = starterWorld.SegmentLengths(location.Segment) ?? Array.Empty<double>();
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

        string CutProblem(StarterSetups setups, StarterCarPlacement reader, object marker, TrackLocation location, out string windowReason) {
            windowReason = null;
            var cuts = new List<StarterCut>();
            foreach (var placement in setups.Placements(reader.Setup)) {
                var own = ReferenceEquals(placement.Marker, marker);
                double length;
                try { length = starterWorld.CutLength(placement.Cars); }
                catch (Exception e) {
                    if (own) return "The whole car cut cannot be checked: the length of " + StarterPlacements.Place(placement) + " is unavailable: " + PatcherLog.Reason(e, useBaseException: true);
                    continue;
                }
                TrackLocation front;
                try { front = own ? location : planned.TryGetValue(placement.Marker, out var set) ? set : starterWorld.PlacementLocation(placement.Marker); }
                catch (Exception) { front = null; }
                cuts.Add(new StarterCut(placement, front, length));
            }
            return StarterCutRule.Problem(starterWorld, cuts, marker, out windowReason);
        }

        public IReadOnlyList<double[]> CutPath(object target, TrackLocation location) {
            if (location == null) return Array.Empty<double[]>();
            var reader = starterWorld.Setups().Reader(starterWorld.Marker(target), out _);
            if (reader == null) return Array.Empty<double[]>();
            return StarterCutRule.Body(starterWorld, location, starterWorld.CutLength(reader.Cars));
        }
    }
}
