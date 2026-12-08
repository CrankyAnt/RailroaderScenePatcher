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
        sealed class Snapshot {
            internal TrackLocation Location;
            internal double[] Position, Rotation;
            internal bool Active, Held;
            internal object Consumer;
            internal string Id;
        }
        readonly ITrackMarkerWorld world;
        readonly string structure;
        readonly MarkerConsumer consumer;

        internal MarkerRelationship(ITrackMarkerWorld world, string structure, MarkerConsumer consumer) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.structure = structure;
            this.consumer = consumer;
        }

        // Why a new scene marker made from the source cannot hold the id, or null.
        internal string NewMarkerIdRefusal(object source, string id) {
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) return problem;
            if (id != world.MarkerId(source)) return MarkerIdRefusal(source, id);
            var holder = world.IdHolders(source)?.Holders.FirstOrDefault(h => ReferenceEquals(h.Handle, source));
            return ReplacementMarkerIds.UsedBy(id, holder?.Name ?? ReplacementMarkerIds.ForeignOwner);
        }

        static string Refused(MarkerIdHolders holders, object target) => $"{holders.Refusal(target)} {ReplacementMarkerIds.Offer}";

        static InvalidOperationException Mismatched(MarkerIdHolders holders, object target, string difference) =>
            new InvalidOperationException($"{holders.Mismatch(target, difference)} {ReplacementMarkerIds.Offer}");

        internal IReadOnlyList<string> IdUsers(object target, string id) => world.IdUsers(id, target) ?? Array.Empty<string>();

        internal bool RewritesRegistration(object target, ObjectState state) =>
            state != null && (state.Active.HasValue || state.Marker != null || state.Placement?.Following != null
                || world.DependentProblem(target) != null);

        internal string MarkerIdRefusal(object target, string id) {
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) return problem;
            var user = world.IdUsers(id, target).FirstOrDefault();
            if (user != null) return ReplacementMarkerIds.UsedBy(id, user);
            var mapObjects = world.MapObjectIds;
            if (mapObjects == null) return ReplacementMarkerIds.MapObjectsUnknown(id);
            return mapObjects.Contains(id, StringComparer.Ordinal) ? ReplacementMarkerIds.UsedByMapObject(id) : null;
        }

        void Rename(object target, string id) {
            world.UnregisterOwn(target);
            world.SetMarkerId(target, id);
            var location = world.Location(target);
            if (world.Registers(target) && Resolvable(location) && !PeerOwnsBucket(target, location)) world.Register(target);
        }

        bool PeerOwnsBucket(object target, TrackLocation location) =>
            Registrations(target).Any(entry => !entry.HoldsMarker && entry.Bucket == location.Segment);

        IReadOnlyList<MarkerRegistration> Registrations(object target) => world.Registrations(target) ?? Array.Empty<MarkerRegistration>();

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
            var difference = Coherence(target, true);
            if (difference == null) return;
            var holders = Holders(target);
            if (holders?.Duplicate == true) throw Mismatched(holders, target, difference);
            var problem = $"The game's track information for this marker is out of sync. {difference.TrimEnd('.')}.";
            throw new InvalidOperationException($"{problem} {WindowGuidance.ReloadMapEditorBeforeEditing}");
        }

        internal void CheckRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames = null) {
            if (state?.Coverage != null) throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            var renames = false;
            if (state?.MarkerId != null) {
                var unavailable = MarkerIdRefusal(target, state.MarkerId);
                if (unavailable != null) throw new InvalidPatchDefinitionException(unavailable);
                renames = state.MarkerId != world.MarkerId(target);
            }
            if (!renames) CheckSharedId(target, state, priorRenames);
            if (state?.Active == false && world.DisableRefusal(target) is string reason) throw new InvalidOperationException(reason);
            var group = world.GroupActivity(target);
            if (group != null && state?.Active == true) {
                var groupName = String.IsNullOrEmpty(group.LocationGroup) ? "of its bound segment" : group.LocationGroup;
                var refusal = $"The game enables or disables this object with track group {groupName}. "
                    + "You can disable the object. Omit active to let the track group control it.";
                throw new InvalidPatchDefinitionException(refusal, refusalCode: RefusalCode.GroupEnable);
            }
            var location = state?.Marker?.Location;
            if (location == null) return;
            var problem = Unresolved(location);
            if (problem != null) throw new InvalidPatchDefinitionException(problem);
        }

        // Refuses a change while another object still holds the marker's ID after the renames earlier in the same patch.
        void CheckSharedId(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) {
            var changes = Changes(target, state);
            var dependent = changes ? null : world.DependentProblem(target);
            if (!changes && dependent == null) return;
            var holders = Holders(target);
            if (holders == null || !holders.Duplicate) return;
            if (priorRenames != null && !holders.Holders.Any(holder => !ReferenceEquals(holder.Handle, target)
                && (!priorRenames.TryGetValue(holder.Handle, out var newId) || newId == holders.Id))) return;
            if (dependent != null) throw Mismatched(holders, target, dependent);
            throw new InvalidPatchDefinitionException(Refused(holders, target));
        }

        internal string Unresolved(TrackLocation location) {
            if (location.End != "a" && location.End != "b") return "Track location end must be \"a\" or \"b\"";
            var lengths = SegmentLengths(location.Segment);
            if (lengths.Count == 0) return $"Track segment {location.Segment} is missing";
            if (lengths.Count > 1) return $"Track segment {location.Segment} is ambiguous";
            var distance = location.Distance;
            if (!Double.IsNaN(distance) && distance >= 0 && distance <= lengths[0] + TrackLocation.DistanceTolerance) return null;
            var shown = ShownNumber.Text(distance);
            return $"Distance {shown} m lies outside segment {location.Segment} ({ShownNumber.Text(lengths[0])} m)";
        }

        bool Resolvable(TrackLocation location) => location != null && Unresolved(location) == null;

        IReadOnlyList<double> SegmentLengths(string segment) => world.SegmentLengths(segment) ?? Array.Empty<double>();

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

        internal ObjectState Read(object target) {
            var placement = new Placement(world.Position(target), world.Rotation(target));
            return new ObjectState(placement, ReadActive(target), MarkerBinding.Of(world.Location(target))).WithMarkerId(MarkerId(target));
        }

        bool? ReadActive(object target) {
            var group = world.GroupActivity(target);
            return group == null || group.Held ? world.Active(target) : (bool?)null;
        }

        internal void Apply(object target, ObjectState state, bool followUpdate = false) {
            var before = world.Location(target);
            var location = state.Marker == null ? before : state.Marker.Location;
            var follower = world.GroupActivity(target) != null;
            if (follower && state.Active == true) CheckRelationships(target, state);
            // A track group's follower is only held disabled or left to its group.
            var disabled = state.Active == false
                || (follower && state.Active == null && state.LeavesActivity && world.GroupActivity(target).Held);
            var active = follower ? (disabled ? false : (bool?)null) : state.Active ?? world.Active(target);
            var following = state.Placement?.Following != null;
            var activeBefore = world.Active(target);
            var heldBefore = world.GroupActivity(target)?.Held;
            var idBefore = world.MarkerId(target);
            var rebind = !TrackLocation.Same(before, location);
            var relationshipWritten = Write(target, location, state.Placement, active, rebind, following, true, state.MarkerId);
            var difference = Verify(target, location, state.Placement, active, following, true, state.MarkerId);
            if (difference != null) throw new InvalidOperationException($"The marker's state didn't match the edit: {difference}");
            var keptBrokenBinding = !followUpdate && state.Placement != null && !following
                && SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore);
            if (keptBrokenBinding) return;
            if (!followUpdate || relationshipWritten || world.Active(target) != activeBefore) world.AfterVerifiedState(target);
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
                var placement = new Placement(captured.Position, captured.Rotation);
                var rebind = !TrackLocation.Same(before, captured.Location);
                Write(target, captured.Location, placement, active, rebind, false, false, captured.Id);
                var verified = Verify(target, captured.Location, placement, active, false, false, captured.Id) == null
                    && (consumer == null || consumer.Restored(target, captured.Consumer) == null);
                if (verified && !SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore)) world.AfterVerifiedState(target);
                return verified;
            } catch { return false; }
        }

        // Returns whether the write changed the marker's registration or its ID.
        bool Write(object target, TrackLocation location, Placement placement, bool? active, bool rebind, bool following,
            bool explicitApply, string markerId) {
            var renaming = markerId != null && markerId != world.MarkerId(target);
            // A rename recovers a registration that a peer displaced, so it goes first while the old ID has other users.
            var renameFirst = renaming && IdUsers(target, world.MarkerId(target)).Count != 0;
            if (renameFirst) Rename(target, markerId);
            var group = world.GroupActivity(target);
            if (rebind || ActivityChanges(target, active, group) || Coherence(target) != null || world.DependentProblem(target) != null) {
                var holders = Holders(target);
                if (holders?.Duplicate == true) throw new InvalidOperationException(Refused(holders, target));
            }
            if (group != null && active == false) {
                if (!group.Held) world.HoldDisabled(target, true);
                if (world.Active(target)) world.SetActive(target, false);
            }
            var written = rebind || Coherence(target) != null || world.DependentProblem(target) != null;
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
            if (placement?.Position != null) world.SetPlacement(target, placement.Position, placement.Rotation);
            if (group == null && active == false && world.Active(target)) world.SetActive(target, false);
            if (renaming && !renameFirst) Rename(target, markerId);
            consumer?.Refresh(target, Resolvable(world.Location(target)), following, explicitApply);
            return written || renaming;
        }

        string Verify(object target, TrackLocation location, Placement placement, bool? active, bool following, bool explicitApply,
            string markerId) {
            if (markerId != null) {
                var currentId = world.MarkerId(target);
                if (currentId != markerId) return $"marker ID is {currentId}, expected {markerId}";
            }
            var current = world.Location(target);
            if (!TrackLocation.Same(current, location))
                return $"stored binding is {current?.Display ?? "detached"}, expected {location?.Display ?? "detached"}";
            var group = world.GroupActivity(target);
            if (group == null ? world.Active(target) != active : group.Held != (active == false))
                return "the marker's activity differs from what the edit requires";
            if (placement != null && (!PlacementMath.Near(world.Position(target), placement.Position)
                || !PlacementMath.SameRotation(world.Rotation(target), placement.Rotation)))
                return "the marker's placement differs from what the edit requires";
            return Coherence(target, false, acceptPeerBucket: markerId != null)
                ?? world.DependentProblem(target)
                ?? GroupProblem(target)
                ?? consumer?.Problem(target, Resolvable(location), following, explicitApply);
        }

        string GroupProblem(object target) {
            var group = world.GroupActivity(target);
            if (group == null) return null;
            if (!group.LocationResolves) {
                if (!group.Observing && group.Subscriptions == 0) return null;
                return "the marker still follows a track group even though its track location is unresolved";
            }
            var expected = String.IsNullOrEmpty(group.LocationGroup) ? 0 : 1;
            if (!group.Observing || (group.ObservedGroup ?? "") != (group.LocationGroup ?? "") || group.Subscriptions != expected) {
                var observed = group.Observing ? group.ObservedGroup ?? "none" : "none";
                var wanted = group.LocationGroup ?? "none";
                return $"observes track group {observed} ({group.Subscriptions} subscriptions) instead of {wanted} ({expected})";
            }
            if (group.Held ? world.Active(target) : world.Active(target) != group.GroupEnabled)
                return group.Held ? "explicitly disabled object is active" : $"activity differs from track group {group.LocationGroup}";
            return null;
        }

        string Coherence(object target, bool leftBehind = false, bool acceptPeerBucket = false) {
            var location = world.Location(target);
            var entries = Registrations(target)
                .Where(e => e.Owner == null || ReferenceEquals(e.Owner, target))
                .Where(e => !(leftBehind && e.HoldsMarker && SegmentLengths(e.Bucket).Count == 0))
                .ToList();
            var expected = world.Registers(target) && Resolvable(location);
            if (!expected) return entries.Count == 0 ? null : $"game still lists {entries.Count} track location(s) for this marker";
            if (acceptPeerBucket && entries.Count == 0 && PeerOwnsBucket(target, location)) return null;
            if (entries.Count != 1) return $"game lists {entries.Count} track location(s) for this marker (expected 1)";
            var entry = entries[0];
            if (!entry.HoldsMarker) return "marker ID points to another object";
            if (entry.Bucket != location.Segment || !TrackLocation.Same(entry.Location, location))
                return $"game lists {entry.Location?.Display ?? entry.Bucket}, expected {location.Display}";
            return null;
        }

        internal static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b) => PlacementMath.Near(a, b);
    }
}
