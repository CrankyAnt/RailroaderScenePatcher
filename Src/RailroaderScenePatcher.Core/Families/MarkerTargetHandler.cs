// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // State that a marker's consumer derives from the marker's location and the object's placement, such as generated geometry.
    internal abstract class MarkerConsumer {
        public abstract object Capture(object target);
        public abstract void Refresh(object target, bool resolvable, bool following, bool explicitApply);
        public abstract string Problem(object target, bool resolvable, bool following, bool explicitApply);
        public abstract string Restored(object target, object captured);
    }

    // The shared relationship of a track-marker object: the serialized location, its graph registration, the object's
    // placement and activity, marker ID replacement, and an optional consumer of the location.
    internal sealed class MarkerRelationship {
        sealed class Snapshot { internal TrackLocation Location; internal double[] Position, Rotation; internal bool Active, Held; internal object Consumer; internal string Id; }
        readonly ITrackMarkerWorld world;
        readonly string structure;
        readonly MarkerConsumer consumer;

        internal MarkerRelationship(ITrackMarkerWorld world, string structure, MarkerConsumer consumer) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.structure = structure;
            this.consumer = consumer;
        }

        // Why a new scene marker made from the source cannot hold the id, or null.
        internal string NewMarkerIdRefusal(object source, string id, out string windowReason) {
            windowReason = null;
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) return problem;
            if (id != world.MarkerId(source)) return Unavailable(source, id, out windowReason);
            var user = world.IdHolders(source)?.Holders.FirstOrDefault(h => ReferenceEquals(h.Handle, source))?.Name ?? ReplacementMarkerIds.ForeignOwner;
            windowReason = ReplacementMarkerIds.WindowUsedBy(id, user);
            return ReplacementMarkerIds.UsedBy(id, user);
        }

        static string Refused(MarkerIdHolders holders, object target) => holders.Refusal(target) + " " + ReplacementMarkerIds.Offer;

        static ReferenceCheckException Mismatched(MarkerIdHolders holders, object target, string difference, string windowDifference) {
            var diagnostic = holders.Mismatch(target, difference) + " " + ReplacementMarkerIds.Offer;
            var window = "The marker's state does not match its location and activity (" + windowDifference + "). " + holders.WindowRefusal(target, offer: true);
            return new ReferenceCheckException(diagnostic, window);
        }

        internal IReadOnlyList<string> IdUsers(object target, string id) => world.IdUsers(id, target) ?? Array.Empty<string>();

        internal bool RewritesRegistration(object target, ObjectState state) =>
            state != null && (state.Active.HasValue || state.Marker != null || state.Placement?.Following != null || DependentProblem(target) != null);

        internal string MarkerIdRefusal(object target, string id, out string windowReason) => Unavailable(target, id, out windowReason);

        string Unavailable(object target, string id, out string windowReason) {
            windowReason = null;
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) return problem;
            var user = world.IdUsers(id, target).FirstOrDefault();
            if (user != null) {
                windowReason = ReplacementMarkerIds.WindowUsedBy(id, user);
                return ReplacementMarkerIds.UsedBy(id, user);
            }
            var mapObjects = world.MapObjectIds;
            if (mapObjects == null) {
                windowReason = ReplacementMarkerIds.WindowMapObjectsUnknown(id);
                return ReplacementMarkerIds.MapObjectsUnknown(id);
            }
            if (!mapObjects.Contains(id, StringComparer.Ordinal)) return null;
            windowReason = ReplacementMarkerIds.WindowUsedByMapObject(id);
            return ReplacementMarkerIds.UsedByMapObject(id);
        }

        void Rename(object target, string id) {
            world.UnregisterOwn(target);
            world.SetMarkerId(target, id);
            var location = world.Location(target);
            if (world.Registers(target) && Resolvable(location) && !PeerOwnsBucket(target, location)) world.Register(target);
        }

        bool PeerOwnsBucket(object target, TrackLocation location) =>
            (world.Registrations(target) ?? Array.Empty<MarkerRegistration>()).Any(entry => !entry.HoldsMarker && entry.Bucket == location.Segment);

        internal IEnumerable<string> MapIds => world.MapIds;

        internal IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Structure != null && identity.Structure != structure) return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }

        internal bool StillIdentifies(object target, TargetIdentity identity) =>
            (identity.Structure == null || identity.Structure == structure) && world.StillIdentifies(target, identity);

        internal void PreflightPlacement(object target) {
            var problem = world.PlacementProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            CheckCoherence(target);
        }

        internal void Preflight(object target, string replacementId = null) {
            var problem = world.PatternProblem(target);
            if (problem != null) throw new InvalidOperationException(problem);
            // A rename can recover a registration that a peer displaced. The relationship check validates the new ID.
            if (replacementId != null && replacementId != world.MarkerId(target)
                && IdUsers(target, world.MarkerId(target)).Count != 0) return;
            CheckCoherence(target);
        }

        void CheckCoherence(object target) {
            var difference = Coherence(target, true, out var mismatched);
            if (difference == null) return;
            var windowDifference = RegistrationReadout(difference, mismatched);
            var holders = Holders(target);
            if (holders?.Duplicate == true) throw Mismatched(holders, target, difference, windowDifference);
            const string prefix = "The game's track information for this marker is out of sync. ";
            throw new ReferenceCheckException(prefix + difference.TrimEnd('.') + ". " + WindowGuidance.ReloadMapEditorBeforeEditing,
                prefix + windowDifference.TrimEnd('.') + ". " + WindowGuidance.ReloadMapEditorBeforeEditing);
        }

        string LocationReadout(TrackLocation location) {
            int? count = null;
            try { if (!String.IsNullOrEmpty(location?.Segment)) count = world.SegmentLengths(location.Segment)?.Count; } catch { }
            var status = !count.HasValue ? ReferenceStatus.Unverified : count == 0 ? ReferenceStatus.Missing : count > 1 ? ReferenceStatus.Ambiguous : ReferenceStatus.Observed;
            return ReferenceReadout.Location(location, status);
        }

        string RegistrationReadout(string difference, (TrackLocation Listed, TrackLocation Expected)? registration) =>
            registration.HasValue ? RegistrationDifference(
                LocationReadout(registration.Value.Listed), ReferenceReadout.Location(registration.Value.Expected, ReferenceStatus.Observed)) : difference;

        string DependentProblem(object target) => world.DependentProblem(target, out _);

        internal void CheckRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames = null) {
            if (state?.Coverage != null) throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            var renames = false;
            if (state?.MarkerId != null) {
                var unavailable = MarkerIdRefusal(target, state.MarkerId, out var windowReason);
                if (unavailable != null) throw new InvalidPatchDefinitionException(unavailable, windowReason);
                renames = state.MarkerId != world.MarkerId(target);
            }
            string dependentReadout = null;
            var dependent = renames || Changes(target, state) ? null : world.DependentProblem(target, out dependentReadout);
            if (!renames && (Changes(target, state) || dependent != null)) {
                var holders = Holders(target);
                if (holders != null && holders.Duplicate && (priorRenames == null ||
                    holders.Holders.Any(holder => !ReferenceEquals(holder.Handle, target) &&
                        (!priorRenames.TryGetValue(holder.Handle, out var newId) || newId == holders.Id)))) {
                    if (dependent != null) throw Mismatched(holders, target, dependent, dependentReadout ?? dependent);
                    throw new InvalidPatchDefinitionException(Refused(holders, target), holders.WindowRefusal(target, offer: true));
                }
            }
            if (state?.Active == false && world.DisableRefusal(target) is string reason) throw new InvalidOperationException(reason);
            var group = world.GroupActivity(target);
            if (group != null && state?.Active == true)
                throw new InvalidPatchDefinitionException("The object's activity follows track group " + (String.IsNullOrEmpty(group.LocationGroup) ? "of its bound segment" : group.LocationGroup) + "; only an explicit disable is supported. " + WindowGuidance.OmitActive, refusalCode: RefusalCode.GroupEnable);
            var location = state?.Marker?.Location;
            if (location == null) return;
            var problem = Unresolved(location, out var readout);
            if (problem != null) throw new InvalidPatchDefinitionException(problem, readout);
        }

        internal string Unresolved(TrackLocation location, out string readout, bool starterPhrasing = false) {
            readout = null;
            if (location.End != "a" && location.End != "b")
                return starterPhrasing ? "The track location's end must be \"a\" or \"b\"" : "Relationship end must be \"a\" or \"b\"";
            var lengths = world.SegmentLengths(location.Segment) ?? Array.Empty<double>();
            if (lengths.Count == 0) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Missing);
                return starterPhrasing ? "The track location's segment " + location.Segment + " is missing from the loaded track; no other segment is used"
                    : "Relationship target segment " + location.Segment + " is missing";
            }
            if (lengths.Count > 1) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Ambiguous);
                return starterPhrasing ? "The track location's segment " + location.Segment + " is ambiguous on the loaded track; no other segment is used"
                    : "Relationship target segment " + location.Segment + " is ambiguous";
            }
            if (Double.IsNaN(location.Distance) || location.Distance < 0 || location.Distance > lengths[0] + TrackLocation.DistanceTolerance) {
                readout = ReferenceReadout.Location(location, ReferenceStatus.Observed) + " is outside the segment, which is " + ReferenceReadout.Metres(lengths[0]) + " long";
                return (starterPhrasing ? "The track location's distance " : "Distance ") + ShownNumber.Text(location.Distance) + " m lies outside segment " + location.Segment + ", which is " + ShownNumber.Text(lengths[0]) + " m long";
            }
            return null;
        }

        bool Resolvable(TrackLocation location) => location != null && Unresolved(location, out _) == null;

        MarkerIdHolders Holders(object target) => world.IdHolders(target)?.With(world.Registrations(target));

        bool Changes(object target, ObjectState state) {
            if (state == null) return false;
            if (state.Placement?.Following != null) return true;
            if (state.Marker != null && !MarkerBinding.Same(state.Marker, MarkerBinding.Of(world.Location(target)))) return true;
            return state.Active.HasValue && ActivityChanges(target, state.Active, world.GroupActivity(target));
        }

        bool ActivityChanges(object target, bool? active, GroupActivity group) {
            if (group == null) return active.HasValue && active.Value != world.Active(target);
            return active == false ? !group.Held || world.Active(target) : group.Held;
        }

        internal object Capture(object target) => new Snapshot {
            Location = world.Location(target), Position = world.Position(target), Rotation = world.Rotation(target),
            Active = world.Active(target), Held = world.GroupActivity(target)?.Held == true,
            Consumer = consumer?.Capture(target), Id = world.MarkerId(target)
        };

        internal string MarkerId(object target) => world.MarkerId(target);

        internal ObjectState Read(object target) =>
            new ObjectState(new Placement(world.Position(target), world.Rotation(target)), ReadActive(target), MarkerBinding.Of(world.Location(target))).WithMarkerId(MarkerId(target));

        bool? ReadActive(object target) {
            var group = world.GroupActivity(target);
            return group == null || group.Held ? world.Active(target) : (bool?)null;
        }

        internal void Apply(object target, ObjectState state, bool followUpdate = false) {
            var before = world.Location(target);
            var location = state.Marker == null ? before : state.Marker.Location;
            var follower = world.GroupActivity(target) != null;
            if (follower && state.Active == true) CheckRelationships(target, state);
            var disabled = state.Active == false || (follower && state.Active == null && state.LeavesActivity && world.GroupActivity(target).Held);
            var active = follower ? (disabled ? false : (bool?)null) : state.Active ?? world.Active(target);
            var following = state.Placement?.Following != null;
            var activeBefore = world.Active(target);
            var heldBefore = world.GroupActivity(target)?.Held;
            var idBefore = world.MarkerId(target);
            var relationshipWritten = Write(target, location, state.Placement?.Position, state.Placement?.Rotation, active, !TrackLocation.Same(before, location), following, true, state.MarkerId);
            var difference = Verify(target, location, state.Placement, active, following, true, state.MarkerId, out var windowReason);
            if (difference != null) throw new ReferenceCheckException("Applied marker state did not verify: " + difference,
                "Applied marker state did not verify: " + (windowReason ?? difference));
            var unchangedBrokenBinding = !followUpdate && state.Placement != null && !following && SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore);
            if (!unchangedBrokenBinding && (!followUpdate || relationshipWritten || world.Active(target) != activeBefore)) world.AfterVerifiedState(target);
        }

        bool SameBrokenBinding(object target, TrackLocation before, string idBefore, bool activeBefore, bool? heldBefore) =>
            TrackLocation.Same(before, world.Location(target)) && idBefore == world.MarkerId(target)
            && world.Active(target) == activeBefore && heldBefore == world.GroupActivity(target)?.Held && !Resolvable(before);

        internal string DerivedProblem(object target, ObjectState desired) =>
            consumer?.Problem(target, Resolvable(world.Location(target)), desired?.Placement?.Following != null, true);

        internal bool Restore(object target, object snapshot) {
            var captured = (Snapshot)snapshot;
            try {
                var before = world.Location(target);
                var idBefore = world.MarkerId(target);
                var activeBefore = world.Active(target);
                var heldBefore = world.GroupActivity(target)?.Held;
                var active = !heldBefore.HasValue ? captured.Active : (captured.Held ? false : (bool?)null);
                Write(target, captured.Location, captured.Position, captured.Rotation, active, !TrackLocation.Same(before, captured.Location), false, false, captured.Id);
                var verified = Verify(target, captured.Location, new Placement(captured.Position, captured.Rotation), active, false, false, captured.Id, out _) == null
                    && (consumer == null || consumer.Restored(target, captured.Consumer) == null);
                if (verified && !SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore)) world.AfterVerifiedState(target);
                return verified;
            } catch { return false; }
        }

        bool Write(object target, TrackLocation location, double[] position, double[] rotation, bool? active, bool rebind, bool following, bool explicitApply, string markerId = null) {
            var renaming = markerId != null && markerId != world.MarkerId(target);
            var renamed = false;
            if (renaming && IdUsers(target, world.MarkerId(target)).Count != 0) { Rename(target, markerId); renaming = false; renamed = true; }
            var group = world.GroupActivity(target);
            if (rebind || ActivityChanges(target, active, group) || Coherence(target) != null || DependentProblem(target) != null) {
                var holders = Holders(target);
                if (holders?.Duplicate == true) throw new ReferenceCheckException(Refused(holders, target), holders.WindowRefusal(target, offer: true));
            }
            if (group != null && active == false) {
                if (!group.Held) world.HoldDisabled(target, true);
                if (world.Active(target)) world.SetActive(target, false);
            }
            var written = rebind || Coherence(target) != null || DependentProblem(target) != null;
            if (written) {
                world.Unregister(target);
                world.SetLocation(target, location);
                if (world.Registers(target) && Resolvable(location)) world.Register(target);
                world.RefreshDependents(target);
            }
            if (group != null) {
                var release = active != false && world.GroupActivity(target).Held;
                if (release) world.HoldDisabled(target, false);
                if (rebind || release || GroupProblem(target) != null) world.ObserveGroup(target);
            } else if (active == true && !world.Active(target)) world.SetActive(target, true);
            if (position != null) world.SetPlacement(target, position, rotation);
            if (group == null && active == false && world.Active(target)) world.SetActive(target, false);
            if (renaming) { Rename(target, markerId); renamed = true; }
            consumer?.Refresh(target, Resolvable(world.Location(target)), following, explicitApply);
            return written || renamed;
        }

        string Verify(object target, TrackLocation location, Placement placement, bool? active, bool following, bool explicitApply, string markerId, out string windowReason) {
            windowReason = null;
            if (markerId != null) {
                var currentId = world.MarkerId(target);
                if (currentId != markerId) {
                    windowReason = "The object has " + ReferenceReadout.Id(ReferenceKind.Marker, currentId, ReferenceStatus.Observed)
                        + ". It should have " + ReferenceReadout.Id(ReferenceKind.Marker, markerId, ReferenceStatus.Unverified) + ".";
                    return "the marker ID is " + currentId + ", expected " + markerId;
                }
            }
            var current = world.Location(target);
            if (!TrackLocation.Same(current, location)) {
                windowReason = "The stored track binding is " + (current == null ? ReferenceReadout.Binding(MarkerBinding.Detached, ReferenceStatus.Observed) : LocationReadout(current))
                    + ". It should be " + (location == null ? ReferenceReadout.Binding(MarkerBinding.Detached, ReferenceStatus.Observed) : LocationReadout(location)) + ".";
                return "the serialized location is " + (current?.ToString() ?? "detached") + ", expected " + (location?.ToString() ?? "detached");
            }
            var group = world.GroupActivity(target);
            if (group == null ? world.Active(target) != active : group.Held != (active == false)) return "activity differs";
            if (placement != null && (!PlacementMath.Near(world.Position(target), placement.Position) || !PlacementMath.SameRotation(world.Rotation(target), placement.Rotation))) return "placement differs";
            var difference = Coherence(target, false, out var registration, acceptPeerBucket: markerId != null);
            if (difference != null) {
                windowReason = RegistrationReadout(difference, registration);
                return difference;
            }
            return world.DependentProblem(target, out windowReason) ?? GroupProblem(target) ?? consumer?.Problem(target, Resolvable(location), following, explicitApply);
        }

        string GroupProblem(object target) {
            var group = world.GroupActivity(target);
            if (group == null) return null;
            if (!group.LocationResolves) return group.Observing || group.Subscriptions != 0 ? "the track-group subscription remains for a location that does not resolve" : null;
            var expected = String.IsNullOrEmpty(group.LocationGroup) ? 0 : 1;
            if (!group.Observing || (group.ObservedGroup ?? "") != (group.LocationGroup ?? "") || group.Subscriptions != expected)
                return "the object observes track group " + (group.Observing ? group.ObservedGroup ?? "none" : "none") + " with " + group.Subscriptions + " subscriptions instead of " + (group.LocationGroup ?? "none") + " with " + expected;
            if (group.Held ? world.Active(target) : world.Active(target) != group.GroupEnabled)
                return group.Held ? "the explicitly disabled object is active" : "the object's activity differs from its track group " + group.LocationGroup;
            return null;
        }

        static string RegistrationDifference(string listed, string expected) =>
            "The game lists " + listed + " as the track location for this marker. The marker uses " + expected + ".";

        string Coherence(object target) => Coherence(target, false, out _);

        string Coherence(object target, bool leftBehind, out (TrackLocation Listed, TrackLocation Expected)? mismatched, bool acceptPeerBucket = false) {
            mismatched = null;
            var location = world.Location(target);
            var entries = (world.Registrations(target) ?? Array.Empty<MarkerRegistration>()).Where(e => e.Owner == null || ReferenceEquals(e.Owner, target))
                .Where(e => !(leftBehind && e.HoldsMarker && (world.SegmentLengths(e.Bucket) ?? Array.Empty<double>()).Count == 0)).ToList();
            var expected = world.Registers(target) && Resolvable(location);
            if (!expected) return entries.Count == 0 ? null : entries.Count == 1 ? "The game still lists a track location for this marker." : "The game still lists " + entries.Count + " track locations for this marker.";
            if (acceptPeerBucket && entries.Count == 0 && PeerOwnsBucket(target, location)) return null;
            if (entries.Count != 1) return "The game lists " + entries.Count + " track locations for this marker. It should list one.";
            var entry = entries[0];
            if (!entry.HoldsMarker) return "This marker ID points to another object.";
            if (entry.Bucket != location.Segment || !TrackLocation.Same(entry.Location, location)) {
                mismatched = (entry.Location, location);
                return RegistrationDifference(entry.Location?.ToString(), location.ToString());
            }
            return null;
        }

        internal static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b) => PlacementMath.Near(a, b);
    }

    /// <summary>
    /// Shared lifecycle, preflight, verification, and marker-ID handler base for track-marker families.
    /// </summary>
    public abstract class MarkerTargetHandler : SceneTargetHandler {
        internal readonly MarkerRelationship Relationship;
        protected readonly ITrackMarkerWorld World;

        internal MarkerTargetHandler(ITrackMarkerWorld world, string structure, MarkerConsumer consumer, Capability capability, GroundMasks masks = null)
            : base(masks) {
            World = world ?? throw new ArgumentNullException(nameof(world));
            Relationship = new MarkerRelationship(world, structure, consumer);
            Capability = capability;
        }

        protected virtual string ComponentType => null;
        protected abstract string StructureId { get; }
        protected abstract string MinimumVersion { get; }

        public override bool SupportsMarkerId => true;
        public override bool HasPlacementPreflight => true;
        public override IEnumerable<string> MapIds => Relationship.MapIds;
        public override Capability Capability { get; }

        public override IReadOnlyList<string> MarkerIdUsers(object target, string id) => Relationship.IdUsers(target, id);
        public override bool RewritesRegistration(object target, ObjectState state) => Relationship.RewritesRegistration(target, state);
        public override string MarkerIdRefusal(object target, string id) => Relationship.MarkerIdRefusal(target, id, out _);
        public override string NewMarkerIdRefusal(object source, string id) => Relationship.NewMarkerIdRefusal(source, id, out _);
        internal override void PreflightMarkerId(object target, string id) => Relationship.Preflight(target, id);
        internal override string MarkerIdRefusal(object target, string id, out string windowReason) => Relationship.MarkerIdRefusal(target, id, out windowReason);
        internal override string NewMarkerIdRefusal(object source, string id, out string windowReason) => Relationship.NewMarkerIdRefusal(source, id, out windowReason);

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
            ComponentType != null && identity.Component != ComponentType ? Array.Empty<object>() : Relationship.Resolve(identity);
        public override bool StillIdentifies(object target, TargetIdentity identity) =>
            (ComponentType == null || identity.Component == ComponentType) && Relationship.StillIdentifies(target, identity);
        public override string MinimumPatcherVersion(TargetIdentity target) =>
            VersionRequirement.For(target, StructureId, ComponentType, MinimumVersion);

        public override void Preflight(object target) => Relationship.Preflight(target);
        public override void PreflightPlacement(object target) => Relationship.PreflightPlacement(target);
        public override void CheckRelationships(object target, ObjectState state) => Relationship.CheckRelationships(target, state);
        public override object Capture(object target) => Relationship.Capture(target);
        public override ObjectState Read(object target) => Relationship.Read(target);
        public override void Apply(object target, ObjectState state) => Masks.Write(target, () => Relationship.Apply(target, state));
        public override void ApplyFollowUpdate(object target, ObjectState state) => Masks.Write(target, () => Relationship.Apply(target, state, true));
        public override bool Restore(object target, object snapshot) => Masks.Restore(target, () => Relationship.Restore(target, snapshot));
        public override string DerivedProblem(object target, ObjectState desired) => Relationship.DerivedProblem(target, desired);
    }
}
