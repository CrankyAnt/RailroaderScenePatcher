// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

internal abstract class MarkerConsumer
{
    public abstract object Capture(object target);
    public abstract void Refresh(object target, bool resolvable, bool following, bool explicitApply);
    public abstract ConsumerProblem? Problem(object target, bool resolvable, bool following, bool explicitApply);
    public abstract string? Restored(object target, object captured);
}

internal sealed class ConsumerProblem(string text, bool curvesChanged = false)
{
    internal string Text => text;
    internal bool CurvesChanged => curvesChanged;
}

internal sealed class MarkerStateEditor
{
    sealed class Snapshot
    {
        internal Snapshot(
            TrackLocation? location,
            double[] position,
            double[] rotation,
            bool active,
            bool held,
            object? consumer,
            string id
        )
        {
            Location = location;
            Position = position;
            Rotation = rotation;
            Active = active;
            Held = held;
            Consumer = consumer;
            Id = id;
        }

        internal TrackLocation? Location { get; }
        internal double[] Position { get; }
        internal double[] Rotation { get; }
        internal bool Active { get; }
        internal bool Held { get; }
        internal object? Consumer { get; }
        internal string Id { get; }
    }

    readonly ITrackMarkerWorld world;
    readonly string structure;
    readonly MarkerConsumer? consumer;
    readonly HashSet<object> waiting = new HashSet<object>(ByIdentity.Instance);

    internal MarkerStateEditor(ITrackMarkerWorld world, string structure, MarkerConsumer? consumer)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.structure = structure;
        this.consumer = consumer;
    }

    internal MarkerIdProblem? NewMarkerIdRefusal(object source, string id)
    {
        var problem = ReplacementMarkerIds.Problem(id);
        if (problem != null)
            return new MarkerIdProblem(MarkerIdProblemKind.Unusable, problem);
        if (id != world.MarkerId(source))
            return Unavailable(source, id);
        var user = world.IdHolders(source)?.Holders.FirstOrDefault(h => ReferenceEquals(h.Handle, source))?.Name;
        return ReplacementMarkerIds.UsedBy(id, new MarkerIdUser(user));
    }

    static string Refused(MarkerIdHolders holders, object target) =>
        holders.Refusal(target) + " " + ReplacementMarkerIds.Offer;

    static InvalidOperationException Mismatched(MarkerIdHolders holders, object target, string difference) =>
        new InvalidOperationException(holders.Mismatch(target, difference) + " " + ReplacementMarkerIds.Offer);

    internal IReadOnlyList<MarkerIdUser> IdUsers(object target, string id) =>
        world.IdUsers(id, target) ?? Array.Empty<MarkerIdUser>();

    internal bool RewritesRegistration(object target, ObjectState state) =>
        state != null
        && (state.Active.HasValue || state.Marker != null || state.Follows || world.DependentProblem(target) != null);

    internal MarkerIdProblem? MarkerIdRefusal(object target, string id) => Unavailable(target, id);

    MarkerIdProblem? Unavailable(object target, string id)
    {
        var problem = ReplacementMarkerIds.Problem(id);
        if (problem != null)
            return new MarkerIdProblem(MarkerIdProblemKind.Unusable, problem);
        var users = world.IdUsers(id, target);
        if (users.Count != 0)
            return ReplacementMarkerIds.UsedBy(id, users[0]);
        var mapObjects = world.MapObjectIds;
        if (mapObjects == null)
            return ReplacementMarkerIds.MapObjectsUnknown(id);
        return mapObjects.Contains(id, StringComparer.Ordinal) ? ReplacementMarkerIds.UsedByMapObject(id) : null;
    }

    void Rename(object target, string id)
    {
        world.UnregisterOwn(target);
        world.SetMarkerId(target, id);
        var location = world.Location(target);
        if (world.Registers(target) && Resolvable(location) && !PeerOwnsBucket(target, location))
            world.Register(target);
        NoteTrack(target);
    }

    internal void NoteTrack(object target)
    {
        if (
            world.Location(target) is { } location
            && (!Resolvable(location) || waiting.Contains(target) && PeerOwnsBucket(target, location))
        )
            waiting.Add(target);
        else
            waiting.Remove(target);
    }

    internal void StopWaiting(object target) => waiting.Remove(target);

    internal IReadOnlyCollection<object> WaitingForTrack => waiting;

    internal TrackLocation? AwaitedTrack(object target) =>
        (world.Registrations(target) ?? Array.Empty<MarkerRegistration>()).Any(entry => entry.HoldsMarker)
            ? null
            : world.Location(target);

    internal bool WaitsForOtherHolder(object target) =>
        waiting.Contains(target)
        && world.Location(target) is { } location
        && PeerOwnsBucket(target, location)
        && GroupProblem(target) == null;

    bool PeerOwnsBucket(object target, TrackLocation location) =>
        (world.Registrations(target) ?? Array.Empty<MarkerRegistration>()).Any(entry =>
            !entry.HoldsMarker && entry.Bucket == location.Segment
        );

    internal IEnumerable<string> MapIds => world.MapIds;

    internal IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (identity.Structure != null && identity.Structure != structure)
            return Array.Empty<object>();
        return world.Resolve(identity) ?? Array.Empty<object>();
    }

    internal bool StillIdentifies(object target, TargetIdentity identity) =>
        (identity.Structure == null || identity.Structure == structure) && world.StillIdentifies(target, identity);

    internal void PreflightPlacement(object target)
    {
        var problem = world.PlacementProblem(target);
        if (problem != null)
            throw new InvalidOperationException(problem);
        CheckCoherence(target);
    }

    internal void Preflight(object target, string? replacementId = null)
    {
        var problem = world.PatternProblem(target);
        if (problem != null)
            throw new InvalidOperationException(problem);
        if (
            replacementId != null
            && replacementId != world.MarkerId(target)
            && IdUsers(target, world.MarkerId(target)).Count != 0
        )
            return;
        CheckCoherence(target);
    }

    void CheckCoherence(object target)
    {
        var difference = Coherence(target, true);
        if (difference == null)
            return;
        var holders = Holders(target);
        if (holders?.Duplicate == true)
            throw Mismatched(holders, target, difference);
        throw new RefusalKindException(
            RefusalKind.ReloadRequired,
            "The game's track information for this marker is out of sync. "
                + difference.TrimEnd('.')
                + ". "
                + WindowGuidance.ReloadMapEditorBeforeEditing
        );
    }

    internal void CheckRelationships(
        object target,
        ObjectState state,
        IReadOnlyDictionary<object, string>? priorRenames = null
    )
    {
        if (state.Coverage != null)
            throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
        if (state.Starter != null)
            throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
        CheckMarkerId(target, state, priorRenames);
        if (state.Active == false && world.DisableRefusal(target) is { } refusal)
            throw new RefusalException(refusal);
        var group = world.GroupActivity(target);
        if (group != null && state.Active == true)
            throw new InvalidPatchDefinitionException(
                "The game enables or disables this object with the track group "
                    + (String.IsNullOrEmpty(group.LocationGroup) ? "of its bound segment" : group.LocationGroup)
                    + ". You can disable the object. Omit active to let the track group control it.",
                refusalCode: RefusalCode.GroupEnable
            );
        var location = state.Marker?.Location;
        if (location == null)
            return;
        var problem = Unresolved(location);
        if (problem != null)
            throw new InvalidPatchDefinitionException(problem);
    }

    internal void CheckMarkerId(
        object target,
        ObjectState state,
        IReadOnlyDictionary<object, string>? priorRenames = null
    )
    {
        var renames = false;
        if (state.MarkerId != null)
        {
            var unavailable = MarkerIdRefusal(target, state.MarkerId);
            if (unavailable != null)
                throw new InvalidPatchDefinitionException(unavailable.Text, kind: RefusalKind.InvalidId);
            renames = state.MarkerId != world.MarkerId(target);
        }
        var dependent = renames || Changes(target, state) ? null : world.DependentProblem(target);
        if (!renames && (Changes(target, state) || dependent != null))
        {
            var holders = Holders(target);
            if (
                holders != null
                && holders.Duplicate
                && (
                    priorRenames == null
                    || holders.Holders.Any(holder =>
                        !ReferenceEquals(holder.Handle, target)
                        && (!priorRenames.TryGetValue(holder.Handle, out var newId) || newId == holders.Id)
                    )
                )
            )
            {
                if (dependent != null)
                    throw Mismatched(holders, target, dependent);
                throw new InvalidPatchDefinitionException(Refused(holders, target));
            }
        }
    }

    internal string? Unresolved(TrackLocation location) =>
        TrackLocationRule.Problem(location, world.SegmentLengths(location.Segment));

    bool Resolvable([NotNullWhen(true)] TrackLocation? location) =>
        location != null
        && TrackLocationRule.Fault(location, world.SegmentLengths(location.Segment), TrackMargin.Game)
            == TrackLocationFault.None;

    MarkerIdHolders? Holders(object target) => world.IdHolders(target)?.With(world.Registrations(target));

    bool Changes(object target, ObjectState state)
    {
        if (state == null)
            return false;
        if (state.Follows)
            return true;
        if (state.Marker != null && !MarkerBinding.Same(state.Marker, MarkerBinding.Of(world.Location(target))))
            return true;
        return state.Active.HasValue && ActivityChanges(target, state.Active, world.GroupActivity(target));
    }

    bool ActivityChanges(object target, bool? active, GroupActivity? group)
    {
        if (group == null)
            return active.HasValue && active.Value != world.Active(target);
        return active == false ? !group.Held || world.Active(target) : group.Held;
    }

    internal object Capture(object target) =>
        new Snapshot(
            world.Location(target),
            world.Position(target),
            world.Rotation(target),
            world.Active(target),
            world.GroupActivity(target)?.Held == true,
            consumer?.Capture(target),
            world.MarkerId(target)
        );

    internal string MarkerId(object target) => world.MarkerId(target);

    internal ObjectState Read(object target) =>
        new ObjectState(
            new Placement(world.Position(target), world.Rotation(target)),
            ReadActive(target),
            MarkerBinding.Of(world.Location(target))
        ).WithMarkerId(MarkerId(target));

    bool? ReadActive(object target)
    {
        var group = world.GroupActivity(target);
        return group == null || group.Held ? world.Active(target) : (bool?)null;
    }

    internal void Apply(object target, ObjectState state, bool followUpdate = false)
    {
        var before = world.Location(target);
        var location = state.Marker == null ? before : state.Marker.Location;
        var follower = world.GroupActivity(target) != null;
        if (follower && state.Active == true)
            CheckRelationships(target, state);
        var disabled =
            state.Active == false
            || (follower && state.Active == null && state.LeavesActivity && world.GroupActivity(target)?.Held == true);
        var active = follower ? (disabled ? false : (bool?)null) : state.Active ?? world.Active(target);
        var following = state.Placement?.Following != null;
        var activeBefore = world.Active(target);
        var heldBefore = world.GroupActivity(target)?.Held;
        var idBefore = world.MarkerId(target);
        var relationshipWritten = Write(
            target,
            location,
            state.Placement,
            active,
            !TrackLocation.Same(before, location) || (Resolvable(location) && !Resolvable(before)),
            following,
            true,
            state.MarkerId
        );
        var difference = Verify(target, location, state.Placement, active, following, true, state.MarkerId);
        if (difference != null)
            throw new InvalidOperationException("The marker's state didn't match the edit: " + difference);
        var unchangedBrokenBinding =
            !followUpdate
            && state.Placement != null
            && !following
            && SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore);
        if (!unchangedBrokenBinding && (!followUpdate || relationshipWritten || world.Active(target) != activeBefore))
            world.AfterVerifiedState(target);
    }

    bool SameBrokenBinding(
        object target,
        TrackLocation? before,
        string idBefore,
        bool activeBefore,
        bool? heldBefore
    ) =>
        TrackLocation.Same(before, world.Location(target))
        && idBefore == world.MarkerId(target)
        && world.Active(target) == activeBefore
        && heldBefore == world.GroupActivity(target)?.Held
        && !Resolvable(before);

    internal ConsumerProblem? DerivedProblem(object target, ObjectState desired) =>
        consumer?.Problem(target, Resolvable(world.Location(target)), desired.Placement?.Following != null, true);

    internal bool Restore(object target, object snapshot)
    {
        var captured = (Snapshot)snapshot;
        try
        {
            var before = world.Location(target);
            var idBefore = world.MarkerId(target);
            var activeBefore = world.Active(target);
            var heldBefore = world.GroupActivity(target)?.Held;
            var active = !heldBefore.HasValue ? captured.Active : (captured.Held ? false : (bool?)null);
            var placement = new Placement(captured.Position, captured.Rotation);
            Write(
                target,
                captured.Location,
                placement,
                active,
                !TrackLocation.Same(before, captured.Location),
                false,
                false,
                captured.Id
            );
            var verified =
                Verify(target, captured.Location, placement, active, false, false, captured.Id) == null
                && (
                    consumer == null
                    || captured.Consumer is { } consumerState && consumer.Restored(target, consumerState) == null
                );
            if (verified && !SameBrokenBinding(target, before, idBefore, activeBefore, heldBefore))
                world.AfterVerifiedState(target);
            return verified;
        }
        catch
        {
            return false;
        }
    }

    bool Write(
        object target,
        TrackLocation? location,
        Placement? placement,
        bool? active,
        bool rebind,
        bool following,
        bool explicitApply,
        string? markerId
    )
    {
        var renameTo = markerId != null && markerId != world.MarkerId(target) ? markerId : null;
        var renamed = false;
        if (renameTo != null && IdUsers(target, world.MarkerId(target)).Count != 0)
        {
            Rename(target, renameTo);
            renameTo = null;
            renamed = true;
        }
        var group = world.GroupActivity(target);
        var changes = rebind || ActivityChanges(target, active, group);
        var keepsOthers = false;
        if (changes || Coherence(target) != null || world.DependentProblem(target) != null)
        {
            var holders = Holders(target);
            if (holders?.Duplicate == true)
            {
                if (changes || !waiting.Contains(target))
                    throw new InvalidOperationException(Refused(holders, target));
                keepsOthers = true;
            }
        }
        if (group != null && active == false)
        {
            if (!group.Held)
                world.HoldDisabled(target, true);
            if (world.Active(target))
                world.SetActive(target, false);
        }
        var written = rebind || Coherence(target) != null || world.DependentProblem(target) != null;
        if (written)
        {
            if (keepsOthers)
                world.UnregisterOwn(target);
            else
                world.Unregister(target);
            world.SetLocation(target, location);
            if (world.Registers(target) && Resolvable(location) && !(keepsOthers && PeerOwnsBucket(target, location)))
                world.Register(target);
            world.RefreshDependents(target);
        }
        NoteTrack(target);
        if (group != null)
        {
            var release = active != false && world.GroupActivity(target)?.Held == true;
            if (release)
                world.HoldDisabled(target, false);
            if (rebind || release || GroupProblem(target) != null)
                world.ObserveGroup(target);
        }
        else if (active == true && !world.Active(target))
            world.SetActive(target, true);
        if (placement != null)
            world.SetPlacement(target, placement.Position, placement.Rotation);
        if (group == null && active == false && world.Active(target))
            world.SetActive(target, false);
        if (renameTo != null)
        {
            Rename(target, renameTo);
            renamed = true;
        }
        consumer?.Refresh(target, Resolvable(world.Location(target)), following, explicitApply);
        return written || renamed;
    }

    string? Verify(
        object target,
        TrackLocation? location,
        Placement? placement,
        bool? active,
        bool following,
        bool explicitApply,
        string? markerId
    )
    {
        if (markerId != null)
        {
            var currentId = world.MarkerId(target);
            if (currentId != markerId)
                return "marker ID is " + currentId + ", expected " + markerId;
        }
        var current = world.Location(target);
        if (!TrackLocation.Same(current, location))
            return "stored binding is "
                + (current?.Display ?? "detached")
                + ", expected "
                + (location?.Display ?? "detached");
        var group = world.GroupActivity(target);
        if (group == null ? world.Active(target) != active : group.Held != (active == false))
            return "the marker's activity differs from what the edit requires";
        if (
            placement != null
            && (
                !PlacementMath.Near(world.Position(target), placement.Position)
                || !PlacementMath.SameRotation(world.Rotation(target), placement.Rotation)
            )
        )
            return "the marker's placement differs from what the edit requires";
        return Coherence(target, false, acceptPeerBucket: markerId != null || waiting.Contains(target))
            ?? world.DependentProblem(target)
            ?? GroupProblem(target)
            ?? consumer?.Problem(target, Resolvable(location), following, explicitApply)?.Text;
    }

    string? GroupProblem(object target)
    {
        var group = world.GroupActivity(target);
        if (group == null)
            return null;
        if (!group.LocationResolves)
            return group.Observing || group.Subscriptions != 0
                ? "the marker still follows a track group even though its track location is unresolved"
                : null;
        var expected = String.IsNullOrEmpty(group.LocationGroup) ? 0 : 1;
        if (
            !group.Observing
            || (group.ObservedGroup ?? "") != (group.LocationGroup ?? "")
            || group.Subscriptions != expected
        )
            return "observes track group "
                + (group.Observing ? group.ObservedGroup ?? "none" : "none")
                + " ("
                + group.Subscriptions
                + " subscriptions) instead of "
                + (group.LocationGroup ?? "none")
                + " ("
                + expected
                + ")";
        if (group.Held ? world.Active(target) : world.Active(target) != group.GroupEnabled)
            return group.Held
                ? "explicitly disabled object is active"
                : "activity differs from track group " + group.LocationGroup;
        return null;
    }

    string? Coherence(object target, bool leftBehind = false, bool acceptPeerBucket = false)
    {
        var location = world.Location(target);
        var entries = (world.Registrations(target) ?? Array.Empty<MarkerRegistration>())
            .Where(e => e.Owner == null || ReferenceEquals(e.Owner, target))
            .Where(e =>
                !(
                    leftBehind
                    && e.HoldsMarker
                    && ((world.SegmentLengths(e.Bucket) ?? Array.Empty<double>()).Count == 0 || !Resolvable(e.Location))
                )
            )
            .ToList();
        if (!world.Registers(target) || !Resolvable(location))
            return entries.Count == 0
                ? null
                : "game still lists " + entries.Count + " track location(s) for this marker";
        if (acceptPeerBucket && entries.Count == 0 && PeerOwnsBucket(target, location))
            return null;
        if (leftBehind && entries.Count == 0 && waiting.Contains(target))
            return null;
        if (entries.Count != 1)
            return "game lists " + entries.Count + " track location(s) for this marker (expected 1)";
        var entry = entries[0];
        if (!entry.HoldsMarker)
            return "marker ID points to another object";
        if (entry.Bucket != location.Segment || !TrackLocation.Same(entry.Location, location))
            return "game lists " + entry.ObservedLocation.Display + ", expected " + location.Display;
        return null;
    }

    internal static bool Near(IReadOnlyList<double>? a, IReadOnlyList<double> b) => PlacementMath.Near(a, b);
}

public abstract class MarkerTargetHandler : SceneTargetHandler
{
    internal readonly MarkerStateEditor StateEditor;

    internal MarkerTargetHandler(
        ITrackMarkerWorld world,
        string structure,
        MarkerConsumer? consumer,
        Capability capability,
        GroundMasks? masks = null
    )
        : base(masks)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        StateEditor = new MarkerStateEditor(world, structure, consumer);
        Capability = capability;
    }

    protected ITrackMarkerWorld World { get; }

    protected virtual string? ComponentType
    {
        get
        {
            var descriptor = FamilyDescriptors.ById(FamilyId);
            return descriptor != null && descriptor.MatchesComponentWithoutStructure ? descriptor.Component : null;
        }
    }
    protected string? StructureId => FamilyDescriptors.Of(FamilyId).Structure;

    public override bool SupportsMarkerId => true;
    public override bool HasPlacementPreflight => true;
    public override IEnumerable<string> MapIds => StateEditor.MapIds;
    public override Capability Capability { get; }

    public override IReadOnlyList<MarkerIdUser> MarkerIdUsers(object target, string id) =>
        StateEditor.IdUsers(target, id);

    public override bool RewritesRegistration(object target, ObjectState state) =>
        StateEditor.RewritesRegistration(target, state);

    public override MarkerIdProblem? MarkerIdRefusal(object target, string id) =>
        StateEditor.MarkerIdRefusal(target, id);

    public override MarkerIdProblem? NewMarkerIdRefusal(object source, string id) =>
        StateEditor.NewMarkerIdRefusal(source, id);

    protected virtual bool GenericMarker => false;

    void CheckShape(object target)
    {
        if (GenericMarker && MarkerPattern.RefusalDetail(World.Shape(target)) is { } refusal)
            throw new RefusalException(refusal);
    }

    internal override void PreflightMarkerId(object target, string id)
    {
        CheckShape(target);
        StateEditor.Preflight(target, id);
    }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        ComponentType != null && identity.Component != ComponentType
            ? Array.Empty<object>()
            : StateEditor.Resolve(identity);

    public override bool StillIdentifies(object target, TargetIdentity identity) =>
        (ComponentType == null || identity.Component == ComponentType) && StateEditor.StillIdentifies(target, identity);

    public override void Preflight(object target)
    {
        CheckShape(target);
        StateEditor.Preflight(target);
    }

    internal override IReadOnlyCollection<object> WaitingForTrack => StateEditor.WaitingForTrack;

    internal override TrackLocation? AwaitedTrack(object target) => StateEditor.AwaitedTrack(target);

    internal override bool WaitsForOtherHolder(object target) => StateEditor.WaitsForOtherHolder(target);

    internal override void NoteTrack(object target) => StateEditor.NoteTrack(target);

    internal override void CheckMarkerId(object target, ObjectState state) => StateEditor.CheckMarkerId(target, state);

    internal override void StopWaiting(object target) => StateEditor.StopWaiting(target);

    public override void Release(object target) => StateEditor.StopWaiting(target);

    internal override IReadOnlyList<double>? SegmentLengths(object target, string segment) =>
        World.SegmentLengths(segment);

    public override void PreflightPlacement(object target)
    {
        CheckShape(target);
        StateEditor.PreflightPlacement(target);
    }

    public override void CheckRelationships(object target, ObjectState state) =>
        StateEditor.CheckRelationships(target, state);

    public override object Capture(object target) => StateEditor.Capture(target);

    public override ObjectState Read(object target) => StateEditor.Read(target);

    public override void Apply(object target, ObjectState state) =>
        Masks.Write(target, () => StateEditor.Apply(target, state));

    public override void ApplyFollowUpdate(object target, ObjectState state) =>
        Masks.Write(target, () => StateEditor.Apply(target, state, true));

    public override bool Restore(object target, object snapshot) =>
        Masks.Restore(target, () => StateEditor.Restore(target, snapshot));

    public override string? DerivedProblem(object target, ObjectState desired) =>
        StateEditor.DerivedProblem(target, desired)?.Text;
}
