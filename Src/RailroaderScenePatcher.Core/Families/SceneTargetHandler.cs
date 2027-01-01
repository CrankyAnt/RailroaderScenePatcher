// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public abstract class SceneTargetHandler
{
    protected SceneTargetHandler(GroundMasks? masks = null)
    {
        Masks = new GroundMaskUpdates(masks);
    }

    internal GroundMaskUpdates Masks { get; }

    public void UseMasks(GroundMasks value) => Masks.Use(value);

    public abstract IEnumerable<string> MapIds { get; }
    public abstract Capability Capability { get; }
    public abstract IReadOnlyList<object> Resolve(TargetIdentity identity);
    public abstract void Preflight(object target);
    public abstract object Capture(object target);
    public abstract ObjectState Read(object target);
    public abstract void Apply(object target, ObjectState state);
    public abstract bool Restore(object target, object snapshot);

    internal virtual IModObjectScene? ModObjectBuilder => this as IModObjectScene;

    public virtual IEnumerable<string> MapPatchIds => Enumerable.Empty<string>();
    public virtual bool HasLiveness => false;

    public virtual bool IsLive(object target, TargetIdentity identity) => false;

    public virtual bool SupportsTargetKeys => false;

    public virtual TargetKey? KeyOf(object target) => null;

    public IReadOnlyList<object> Matching(TargetIdentity identity)
    {
        if (!identity.Keyed)
            return Resolve(identity) ?? Array.Empty<object>();
        if (!SupportsTargetKeys)
            return Array.Empty<object>();
        return (Resolve(identity.Unkeyed()) ?? Array.Empty<object>())
            .Where(o => o != null && TargetKeys.Matches(identity, KeyOf(o)))
            .ToArray();
    }

    public virtual DependentOutput Output(object target) => Masks.Output(target);

    public virtual void RetryOutput(object target) => Masks.RetryOutput(target);

    public virtual FamilyId FamilyId => FamilyId.None;

    public virtual string? MinimumPatcherVersion(TargetIdentity target) =>
        FamilyDescriptors.MinimumVersionFor(FamilyId, target);

    public virtual bool StillIdentifies(object target, TargetIdentity identity) => false;

    public virtual bool HasPlacementPreflight => false;

    public virtual void PreflightPlacement(object target) => Preflight(target);

    public virtual void ApplyFollowUpdate(object target, ObjectState state) => Apply(target, state);

    public virtual string? DerivedProblem(object target, ObjectState desired) => null;

    public virtual Placement? FramePlacement(object target) => null;

    public virtual Placement Recorded(object target, Placement inMap) => inMap;

    public virtual Placement InMap(object target, Placement recorded) => recorded;

    public virtual bool Unsettled(object target) => false;

    public virtual void Release(object target) { }

    internal virtual bool UsesPlannedState => false;

    public virtual void Plan(IReadOnlyDictionary<object, ObjectState>? desired) { }

    public virtual bool AcceptsPadMarkerId => false;

    public virtual PadMarkerProblem? PadMarkerRefusal(TargetIdentity identity) =>
        identity?.PadMarkerId == null ? null : PadMarkerProblem.NotAccepted;

    public virtual bool SupportsPadLength => false;

    internal virtual bool IsCrossingPad(object target) => false;

    public virtual TrackLocation StoredBinding(object target, TrackLocation location) => location;

    internal virtual IReadOnlyCollection<object> WaitingForTrack => Array.Empty<object>();

    internal virtual TrackLocation? AwaitedTrack(object target) => null;

    internal virtual bool WaitsForOtherHolder(object target) => false;

    internal virtual void NoteTrack(object target) { }

    internal virtual void StopWaiting(object target) { }

    internal virtual void CheckMarkerId(object target, ObjectState state) { }

    internal virtual bool LostSegments(object target, ConstructionSegments segments) => false;

    internal virtual bool LostCircuits(object target, CrossingCoverage coverage) => false;

    internal virtual IReadOnlyList<double>? SegmentLengths(object target, string segment) => null;

    internal TrackReading Reading(object target, TrackLocation location, TrackMargin margin = TrackMargin.File) =>
        new TrackReading(location, SegmentLengths(target, location.Segment), margin);

    internal virtual string? StarterCutProblem(object target, TrackLocation location) => null;

    public virtual bool SupportsSeparatePart => false;
    public virtual bool SupportsConstructionSegments => false;

    public virtual IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) => Array.Empty<double[]>();

    internal virtual object? MarkerGroup(object target) => null;

    internal virtual object? HomeGroup(object target) => null;

    internal virtual void CheckEarlyRelationships(
        object target,
        ObjectState state,
        IReadOnlyDictionary<object, string> priorRenames
    ) => ValidateRelationships(target, state);

    internal virtual bool HandlesMasts => false;

    internal virtual Refusal? ActivityRefusal(object target) => null;

    internal virtual bool FollowsTrackGroup(object target) => false;

    internal virtual Placement RecordForController(object controller, Placement placement) =>
        throw new InvalidOperationException(ModObjects.Unavailable);

    internal virtual Placement MapForController(object controller, Placement placement) =>
        throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual bool SupportsMarkerId => false;

    public virtual IReadOnlyList<MarkerIdUser> MarkerIdUsers(object target, string id) => Array.Empty<MarkerIdUser>();

    public virtual bool RewritesRegistration(object target, ObjectState state) => false;

    public virtual MarkerIdProblem? MarkerIdRefusal(object target, string id) => ReplacementMarkerIds.Unsupported;

    public virtual MarkerIdProblem? NewMarkerIdRefusal(object source, string id) => ReplacementMarkerIds.Unsupported;

    internal virtual void PreflightMarkerId(object target, string id) => Preflight(target);

    internal virtual void CheckNewCoverage(object target, CircuitKey circuit, CircuitCoverage? coverage) { }

    internal virtual void CheckLoadedCoverage(object target, CrossingCoverage coverage) =>
        CheckRelationships(target, new ObjectState(null, null, null, coverage));

    internal virtual void KeepLostCircuits(object target, CrossingCoverage coverage) { }

    public virtual bool SupportsCrossingBellChoice => false;

    public virtual IReadOnlyList<CrossingBellOption> BellOptions(object target) => Array.Empty<CrossingBellOption>();

    internal virtual void ValidateRelationships(object target, ObjectState state)
    {
        if (state.Placement?.SeparatePart != null && !SupportsSeparatePart)
            throw new InvalidPatchDefinitionException(OwnPlacement.MembershipUnsupported);
        if (state.Segments != null && !SupportsConstructionSegments)
            throw new InvalidPatchDefinitionException(ConstructionSegmentRule.NoRelationship);
        if (state.MarkerId != null && !SupportsMarkerId)
            throw new InvalidPatchDefinitionException(
                ReplacementMarkerIds.NotSupported,
                refusalCode: RefusalCode.Replacement
            );
        if (state.PadLength != null && !SupportsPadLength)
            throw new InvalidPatchDefinitionException(CrossingPadScene.LengthOnlyForPads);
        if (state.CrossingBell != null && !SupportsCrossingBellChoice)
            throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
        CheckRelationships(target, state);
    }

    public virtual void CheckRelationships(object target, ObjectState state)
    {
        if (state.Marker != null)
            throw new InvalidOperationException("This object doesn't support a track-marker relationship");
        if (state.Coverage != null)
            throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
        if (state.Starter != null)
            throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
    }
}
