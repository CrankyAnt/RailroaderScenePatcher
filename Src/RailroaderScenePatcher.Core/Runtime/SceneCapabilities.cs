// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class SceneCapabilities : SceneTargetHandler, IInspectionScene, IDisposable
{
    sealed class Unavailable
    {
        internal string Reason = "";
    }

    readonly Func<IEnumerable<string>> mapIds;
    readonly IInspectionScene? inspection;
    readonly List<SceneTargetHandler> capabilities = new();
    readonly Dictionary<string, Unavailable> unavailable = new(StringComparer.Ordinal);
    readonly Dictionary<object, SceneTargetHandler> owners = new(ByIdentity.Instance);

    public SceneCapabilities(Func<IEnumerable<string>> mapIds, IInspectionScene? inspection = null)
    {
        this.mapIds = mapIds ?? throw new ArgumentNullException(nameof(mapIds));
        this.inspection = inspection;
    }

    public IModObjectScene? ModObjectWorld { get; set; }
    internal override IModObjectScene? ModObjectBuilder => ModObjectWorld;
    public ISpawnPointPriorities? SpawnPriorities { get; set; }
    public ITrackPoseScene? Tracks { get; set; }
    public INativeObjectScene? NativeObjects { get; set; }
    public IMilestoneScene? Milestones { get; set; }
    public Func<IEnumerable<string>>? MapPatches { get; set; }
    public Func<object, TargetIdentity, bool>? Live { get; set; }
    public Func<object, TargetKey?>? Keys { get; set; }
    public Action<object>? Resolved { get; set; }

    public override IEnumerable<string> MapIds => mapIds();
    public override IEnumerable<string> MapPatchIds => MapPatches?.Invoke() ?? Enumerable.Empty<string>();
    public override bool HasLiveness => true;
    public override bool SupportsTargetKeys => true;
    public override bool AcceptsPadMarkerId => true;
    public override bool HasPlacementPreflight => true;
    public override bool SupportsMarkerId => true;
    public override bool SupportsCrossingBellChoice => true;
    internal override bool UsesPlannedState => capabilities.Any(h => h.UsesPlannedState);
    internal SceneTargetHandler? MastCapability => capabilities.FirstOrDefault(capability => capability.HandlesMasts);

    public override Capability Capability
    {
        get
        {
            var available = capabilities.Where(c => c.Capability != Capability.Incompatible).ToList();
            return available.Count == 0 ? Capability.Incompatible
                : available.All(c => c.Capability == Capability.Checked) ? Capability.Checked
                : Capability.Unchecked;
        }
    }

    public void Add(SceneTargetHandler capability) =>
        capabilities.Add(capability ?? throw new ArgumentNullException(nameof(capability)));

    public void AddUnavailable(string structure, string reason) =>
        unavailable[structure] = new Unavailable { Reason = reason };

    bool TryOwner(object? target, [NotNullWhen(true)] out SceneTargetHandler? owner)
    {
        owner = null;
        return target != null && owners.TryGetValue(target, out owner);
    }

    SceneTargetHandler Owner(object? target)
    {
        if (target is Unavailable missing)
            throw new ReportedException(
                "The patcher can't edit this object in this game build. Details: " + missing.Reason?.TrimEnd('.') + ".",
                ReportTo.PatcherAuthor
            );
        if (!TryOwner(target, out var owner))
            throw new InvalidOperationException("The patcher couldn't find this object");
        if (owner.Capability == Capability.Incompatible)
            throw new ReportedException(
                "The patcher can't edit this object in this game build.",
                ReportTo.PatcherAuthor
            );
        return owner;
    }

    internal void RemoveModObject(object modObject)
    {
        Release(modObject);
        ModObjectWorld?.Remove(modObject);
    }

    internal void CheckAvailable(object target)
    {
        if (target is Unavailable)
            Owner(target);
    }

    public IEnumerable<SceneObservation> Discover() => inspection?.Discover() ?? Enumerable.Empty<SceneObservation>();

    public IEnumerable<SceneObservation?> DiscoverInSteps() =>
        inspection?.DiscoverInSteps() ?? Enumerable.Empty<SceneObservation?>();

    public SceneObservation? Observe(object handle, TargetIdentity identity) => inspection?.Observe(handle, identity);

    public IEnumerable<SceneObservation?>? ObserveRelated(object handle, TargetIdentity identity) =>
        inspection?.ObserveRelated(handle, identity);

    public bool Present(object handle) => inspection?.Present(handle) == true;

    public IEnumerable<UnlistedRule?> CheckedObjects() => inspection?.CheckedObjects() ?? Array.Empty<UnlistedRule?>();

    public object? HolderOf(object handle) => inspection?.HolderOf(handle);

    public IReadOnlyList<FamilyId>? FamiliesBelow(object handle) => inspection?.FamiliesBelow(handle);

    public override bool IsLive(object target, TargetIdentity identity) =>
        Live != null && target != null && Live(target, identity);

    public override TargetKey? KeyOf(object target) =>
        target is Unavailable ? TargetKey.Any
        : Keys == null || target == null ? null
        : Keys(target);

    public override Placement? FramePlacement(object target) =>
        TryOwner(target, out var owner) ? owner.FramePlacement(target) : null;

    internal override object? MarkerGroup(object target) =>
        TryOwner(target, out var owner) ? owner.MarkerGroup(target) : null;

    internal override object? HomeGroup(object target) =>
        TryOwner(target, out var owner) ? owner.HomeGroup(target) : null;

    public override Placement Recorded(object target, Placement inMap) =>
        TryOwner(target, out var owner) ? owner.Recorded(target, inMap) : inMap;

    public override Placement InMap(object target, Placement recorded) =>
        TryOwner(target, out var owner) ? owner.InMap(target, recorded) : recorded;

    internal override bool IsCrossingPad(object target) =>
        TryOwner(target, out var owner) && owner.IsCrossingPad(target);

    internal override Refusal? ActivityRefusal(object target) =>
        TryOwner(target, out var owner) ? owner.ActivityRefusal(target) : null;

    internal override bool FollowsTrackGroup(object target) =>
        TryOwner(target, out var owner) && owner.FollowsTrackGroup(target);

    public override bool Unsettled(object target) => TryOwner(target, out var owner) && owner.Unsettled(target);

    public override bool StillIdentifies(object target, TargetIdentity identity) =>
        TryOwner(target, out var owner)
        && owner.Capability != Capability.Incompatible
        && owner.StillIdentifies(target, identity);

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        var found = new List<object>();
        foreach (var capability in capabilities)
        {
            if (identity.PadMarkerId != null && !capability.AcceptsPadMarkerId)
                continue;
            foreach (var item in capability.Resolve(identity) ?? Array.Empty<object>())
            {
                found.Add(item);
                if (item != null)
                {
                    owners[item] = capability;
                    Resolved?.Invoke(item);
                }
            }
        }
        if (identity.Structure != null && unavailable.TryGetValue(identity.Structure, out var missing))
            found.Add(missing);
        return found;
    }

    public override PadMarkerProblem? PadMarkerRefusal(TargetIdentity identity)
    {
        if (identity?.PadMarkerId == null)
            return null;
        var accepting = capabilities.Where(c => c.AcceptsPadMarkerId).ToArray();
        if (accepting.Length == 0)
            return PadMarkerProblem.NotAccepted;
        var refusals = accepting.Select(c => c.PadMarkerRefusal(identity)).ToArray();
        return refusals.Contains(null) ? null
            : refusals.Contains(PadMarkerProblem.Unshared) ? PadMarkerProblem.Unshared
            : PadMarkerProblem.NotAccepted;
    }

    public override void Release(object target)
    {
        if (TryOwner(target, out var owner))
        {
            owner.Release(target);
            owners.Remove(target);
        }
    }

    public void Dispose()
    {
        foreach (var capability in capabilities.OfType<IDisposable>().ToArray())
            try
            {
                capability.Dispose();
            }
            catch { }
        owners.Clear();
    }

    public override void Preflight(object target) => Owner(target).Preflight(target);

    public override object Capture(object target) => Owner(target).Capture(target);

    public override ObjectState Read(object target) => Owner(target).Read(target);

    public override void Apply(object target, ObjectState state) => Owner(target).Apply(target, state);

    public override bool Restore(object target, object snapshot) => Owner(target).Restore(target, snapshot);

    internal override void ValidateRelationships(object target, ObjectState state) =>
        Owner(target).ValidateRelationships(target, state);

    internal override void CheckNewCoverage(object target, CircuitKey circuit, CircuitCoverage? coverage) =>
        Owner(target).CheckNewCoverage(target, circuit, coverage);

    internal override void CheckLoadedCoverage(object target, CrossingCoverage coverage) =>
        Owner(target).CheckLoadedCoverage(target, coverage);

    internal override void KeepLostCircuits(object target, CrossingCoverage coverage) =>
        Owner(target).KeepLostCircuits(target, coverage);

    internal override void CheckEarlyRelationships(
        object target,
        ObjectState state,
        IReadOnlyDictionary<object, string> priorRenames
    ) => Owner(target).CheckEarlyRelationships(target, state, priorRenames);

    public override void ApplyFollowUpdate(object target, ObjectState state) =>
        Owner(target).ApplyFollowUpdate(target, state);

    public override void PreflightPlacement(object target) => Owner(target).PreflightPlacement(target);

    public override string? DerivedProblem(object target, ObjectState desired) =>
        Owner(target).DerivedProblem(target, desired);

    public override void RetryOutput(object target) => Owner(target).RetryOutput(target);

    public override TrackLocation StoredBinding(object target, TrackLocation location) =>
        Owner(target).StoredBinding(target, location);

    internal override IReadOnlyCollection<object> WaitingForTrack =>
        capabilities.SelectMany(capability => capability.WaitingForTrack).ToArray();

    internal override TrackLocation? AwaitedTrack(object target) => Owner(target).AwaitedTrack(target);

    internal override bool WaitsForOtherHolder(object target) => Owner(target).WaitsForOtherHolder(target);

    internal override void NoteTrack(object target) => Owner(target).NoteTrack(target);

    internal override void CheckMarkerId(object target, ObjectState state) =>
        Owner(target).CheckMarkerId(target, state);

    internal override bool LostSegments(object target, ConstructionSegments segments) =>
        Owner(target).LostSegments(target, segments);

    internal override bool LostCircuits(object target, CrossingCoverage coverage) =>
        Owner(target).LostCircuits(target, coverage);

    internal override void StopWaiting(object target)
    {
        if (TryOwner(target, out var owner))
            owner.StopWaiting(target);
    }

    internal override string? StarterCutProblem(object target, TrackLocation location) =>
        Owner(target).StarterCutProblem(target, location);

    internal override IReadOnlyList<double>? SegmentLengths(object target, string segment) =>
        Owner(target).SegmentLengths(target, segment);

    public StarterCutCheck CheckStarterCut(object target) =>
        capabilities.OfType<StarterPlacementScene>().FirstOrDefault()?.CheckCut(target) ?? default;

    public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) =>
        Owner(target).StarterCut(target, location);

    internal override void PreflightMarkerId(object target, string id) => Owner(target).PreflightMarkerId(target, id);

    public override MarkerIdProblem? MarkerIdRefusal(object target, string id) =>
        ReplacementMarkerIds.CheckUse(Owner(target), target, id);

    public override IReadOnlyList<MarkerIdUser> MarkerIdUsers(object target, string id) =>
        Owner(target) is { SupportsMarkerId: true } owner
            ? owner.MarkerIdUsers(target, id)
            : Array.Empty<MarkerIdUser>();

    public override bool RewritesRegistration(object target, ObjectState state) =>
        Owner(target) is { SupportsMarkerId: true } owner && owner.RewritesRegistration(target, state);

    public override MarkerIdProblem? NewMarkerIdRefusal(object source, string id) =>
        ReplacementMarkerIds.CheckNewUse(
            TryOwner(source, out var owner) ? owner : capabilities.FirstOrDefault(h => h.SupportsMarkerId),
            source,
            id
        );

    public override IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
        Owner(target) is { SupportsCrossingBellChoice: true } owner
            ? owner.BellOptions(target)
            : Array.Empty<CrossingBellOption>();

    public override DependentOutput Output(object target) =>
        target is Unavailable || !TryOwner(target, out var owner)
            ? DependentOutput.None
            : owner.Output(target) ?? DependentOutput.None;

    public override void Plan(IReadOnlyDictionary<object, ObjectState>? desired)
    {
        foreach (var adapter in capabilities.Where(h => h.UsesPlannedState))
            adapter.Plan(
                desired
                    ?.Where(pair => TryOwner(pair.Key, out var owner) && ReferenceEquals(owner, adapter))
                    .ToDictionary(pair => pair.Key, pair => pair.Value, ByIdentity.Instance)
            );
    }

    public override string? MinimumPatcherVersion(TargetIdentity target)
    {
        string? minimum = null;
        foreach (var versioned in capabilities)
        {
            var required = versioned.MinimumPatcherVersion(target);
            if (
                required != null
                && (minimum == null || DependencyMetadata.Number(required) > DependencyMetadata.Number(minimum))
            )
                minimum = required;
        }
        return minimum;
    }
}
