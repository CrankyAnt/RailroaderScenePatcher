// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace RailroaderScenePatcher.Core {
    // The scene of one load, assembled from independent capabilities. Each resolved object is operated on by
    // the capability that resolved it. A capability that is incompatible with the running game build fails
    // only the modifications that name its structure; unrelated supported work stays available.
    // A scene that can tell, without searching, whether an object resolved earlier is still the object of its identity.
    public interface ITargetLiveness {
        bool IsLive(object target, TargetIdentity identity);
    }
    public sealed class SceneCapabilities : SceneTargetHandler, IModObjectPartScene, ITargetKeyScene, IInspectionScene, ITrackPoseScene, ITrackPointLookup, ITargetLiveness, ITargetedInspectionScene, IMapPatchContext, IModObjectScene, IModObjectSources, IModObjectNames, ISpawnPointPriorities, IDisposable {
        // Supplied by the host: what builds and removes mod objects. Without it no mod object is built.
        public IModObjectScene ModObjectWorld { get; set; }
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) =>
            (ModObjectWorld ?? throw new InvalidOperationException(ModObjects.Unavailable)).Build(identity, source, placement, markerId);
        // The scene markers below a source and the build that gives each its own marker ID, from what builds mod objects.
        public IReadOnlyList<object> PartMarkers(object source) => (ModObjectWorld as IModObjectPartScene)?.PartMarkers(source) ?? Array.Empty<object>();
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds) =>
            (ModObjectWorld as IModObjectPartScene ?? throw new InvalidOperationException(ModObjects.Unavailable)).Build(identity, source, placement, markerId, partMarkerIds);
        // The model and build of objects, from what builds mod objects; without it no mod object has a fallback source.
        public string BuildOf(object source) => (ModObjectWorld as IModObjectSources)?.BuildOf(source);
        public IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) =>
            (ModObjectWorld as IModObjectSources)?.Identical(source, build) ?? Array.Empty<SourceInstance>();
        public IReadOnlyList<SourceInstance> Instances(TargetIdentity source) =>
            (ModObjectWorld as IModObjectSources)?.Instances(source) ?? Array.Empty<SourceInstance>();
        public void Name(object modObject, string name) => (ModObjectWorld as IModObjectNames ?? throw new InvalidOperationException(ModObjects.NamesUnavailable)).Name(modObject, name);
        public string NameOf(object modObject) => (ModObjectWorld as IModObjectNames)?.NameOf(modObject);
        // Supplied by the host: the priorities of spawn points. Without it no spawn point is duplicated.
        public ISpawnPointPriorities SpawnPriorities { get; set; }
        ISpawnPointPriorities Priorities => SpawnPriorities ?? throw new InvalidOperationException(SpawnPointCopies.Unavailable);
        public IReadOnlyList<int> MapPriorities(string scene) => Priorities.MapPriorities(scene);
        public int Priority(object spawnPoint) => Priorities.Priority(spawnPoint);
        public void SetPriority(object spawnPoint, int priority) => Priorities.SetPriority(spawnPoint, priority);
        // The capability that resolved the object lets go of it first, so it keeps nothing for an object that is gone.
        public void Remove(object modObject) {
            Release(modObject);
            ModObjectWorld?.Remove(modObject);
        }
        // Supplied by the host: the map patches in the map context, which only the native map editor's context holds.
        public Func<IEnumerable<string>> MapPatches { get; set; }
        public override IEnumerable<string> MapPatchIds => MapPatches?.Invoke() ?? Enumerable.Empty<string>();
        // The frame belongs to the adapter that resolved the object; an adapter without frames reports none.
        public override Placement FramePlacement(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler framed ? framed.FramePlacement(target) : null;
        internal override object MarkerGroup(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler handler ? handler.MarkerGroup(target) : null;
        // An object whose adapter records no own placement records its map placement.
        public override Placement Recorded(object target, Placement inMap) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler recorded ? recorded.Recorded(target, inMap) : inMap;
        public override Placement InMap(object target, Placement recorded) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler placed ? placed.InMap(target, recorded) : recorded;
        // The observation of one object, when the inspection source can make it.
        public SceneObservation Observe(object handle, TargetIdentity identity) {
            return inspection is ITargetedInspectionScene targeted ? targeted.Observe(handle, identity) : inspection?.Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle) && o.Identity.Component == identity.Component);
        }
        // Supplied by the host: whether the object still exists at the identity's scene and path.
        public Func<object, TargetIdentity, bool> Live { get; set; }
        public override bool HasLiveness => true;
        public override bool IsLive(object target, TargetIdentity identity) { return Live != null && target != null && Live(target, identity); }
        // Supplied by the host: an object's key as the game gave it (ITargetKeyScene). Without it no keyed target matches.
        public Func<object, TargetKey> Keys { get; set; }
        public override bool SupportsTargetKeys => true;
        // The placeholder of a capability whose game functions are missing matches any key, so a keyed target of it
        // fails with that reason, as an unkeyed one does.
        public override TargetKey KeyOf(object target) => target is Unavailable ? TargetKey.Any : Keys == null || target == null ? null : Keys(target);
        // Supplied by the host: told of every object a capability resolves, before anything is applied to it.
        public Action<object> Resolved { get; set; }
        sealed class ByReference : IEqualityComparer<object> {
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object value) { return RuntimeHelpers.GetHashCode(value); }
        }
        sealed class Unavailable {
            internal string Structure, Reason;
        }
        readonly Func<IEnumerable<string>> mapIds;
        readonly IInspectionScene inspection;
        readonly List<IScene> capabilities = new List<IScene>();
        readonly Dictionary<string, Unavailable> unavailable = new Dictionary<string, Unavailable>(StringComparer.Ordinal);
        readonly Dictionary<object, IScene> owners = new Dictionary<object, IScene>(new ByReference());
        public SceneCapabilities(Func<IEnumerable<string>> mapIds, IInspectionScene inspection = null) {
            this.mapIds = mapIds ?? throw new ArgumentNullException(nameof(mapIds)); this.inspection = inspection;
        }
        // The native track graph, for track-following placement of any capability's objects. Null leaves the mode unavailable.
        public ITrackPoseScene Tracks { get; set; }
        // The game's lookup from a map position to the track; without one no track is found.
        public ITrackPointLookup TrackLookup { get; set; }
        public TrackLocation TrackAt(double[] position) => TrackLookup?.TrackAt(position);
        public TrackPose TrackPose(TrackAnchor anchor) => (Tracks ?? throw new InvalidOperationException("Track-following placement is unavailable: the track graph is not available")).TrackPose(anchor);
        public void Add(IScene capability) { capabilities.Add(capability ?? throw new ArgumentNullException(nameof(capability))); }
        internal SceneTargetHandler MastCapability => capabilities.OfType<SceneTargetHandler>().FirstOrDefault(capability => capability.HandlesMasts);
        // Records a capability whose required game functions are missing. Targets naming its structure fail with the reason.
        public void AddUnavailable(string structure, string reason) { unavailable[structure] = new Unavailable { Structure = structure, Reason = reason }; }
        public override IEnumerable<string> MapIds => mapIds();
        public override Capability Capability {
            get {
                var available = capabilities.Where(c => c.Capability != Capability.Incompatible).ToList();
                if (available.Count == 0) return Capability.Incompatible;
                return available.All(c => c.Capability == Capability.Checked) ? Capability.Checked : Capability.Unchecked;
            }
        }
        public IEnumerable<SceneObservation> Discover() => inspection == null ? Enumerable.Empty<SceneObservation>() : inspection.Discover();
        public override bool AcceptsPadMarkerId => true;
        public override bool HasPlacementPreflight => true;
        public override bool SupportsMarkerId => true;
        public override bool SupportsCrossingBellChoice => true;
        internal override bool UsesPlannedState => capabilities.OfType<SceneTargetHandler>().Any(h => h.UsesPlannedState);
        // A pad marker ID is resolved only by a capability that accepts it, so no other capability matches the path alone.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            var found = new List<object>();
            foreach (var capability in capabilities) {
                if (identity.PadMarkerId != null && !(capability is SceneTargetHandler pad && pad.AcceptsPadMarkerId)) continue;
                foreach (var item in capability.Resolve(identity) ?? Array.Empty<object>()) {
                    // An object claimed by two capabilities appears twice and stays ambiguous.
                    if (item != null) { owners[item] = capability; Resolved?.Invoke(item); }
                    found.Add(item);
                }
            }
            if (identity.Structure != null && unavailable.TryGetValue(identity.Structure, out var missing)) found.Add(missing);
            return found;
        }
        // The structure picks the capability that judges a pad marker ID; without one, the first that accepts the identity.
        public override string PadMarkerRefusal(TargetIdentity identity) {
            if (identity?.PadMarkerId == null) return null;
            var accepting = capabilities.OfType<SceneTargetHandler>().Where(c => c.AcceptsPadMarkerId).ToArray();
            if (accepting.Length == 0) return TargetIdentity.PadMarkerNotAccepted;
            var refusals = accepting.Select(c => c.PadMarkerRefusal(identity)).ToArray();
            return refusals.Any(r => r == null) ? null : refusals.FirstOrDefault(r => r != TargetIdentity.PadMarkerNotAccepted) ?? TargetIdentity.PadMarkerNotAccepted;
        }
        IScene Owner(object target) {
            if (target is Unavailable missing) throw new InvalidOperationException("The patcher cannot edit this object on this game build. Details: " + missing.Reason?.TrimEnd('.') + ". " + PatcherLog.ReportToAuthor);
            if (target == null || !owners.TryGetValue(target, out var owner)) throw new InvalidOperationException("The patcher could not find this object");
            if (owner.Capability == Capability.Incompatible) throw new InvalidOperationException("The patcher cannot edit this object on this game build. " + PatcherLog.ReportToAuthor);
            return owner;
        }
        public override void Preflight(object target) { Owner(target).Preflight(target); }
        internal override bool IsCrossingPad(object target) => owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler handler && handler.IsCrossingPad(target);
        // The adapter that resolved the object releases its own state for it; the object then has no owner.
        public override void Release(object target) {
            if (target == null || !owners.TryGetValue(target, out var owner)) return;
            (owner as SceneTargetHandler)?.Release(target);
            owners.Remove(target);
        }
        // Ends every capability that holds state over the scene, such as owned crossing spans, when the patcher state ends.
        public void Dispose() {
            foreach (var capability in capabilities.OfType<IDisposable>().ToArray()) { try { capability.Dispose(); } catch { } }
            owners.Clear();
        }
        public override bool Unsettled(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler retained && retained.Unsettled(target);
        // Throws the incompatibility of a capability whose game functions are missing, when the target is its placeholder.
        internal void CheckAvailable(object target) { if (target is Unavailable) Owner(target); }
        public override object Capture(object target) => Owner(target).Capture(target);
        public override ObjectState Read(object target) => Owner(target).Read(target);
        public override IReadOnlyList<string> MarkerIdUsers(object target, string id) => Owner(target) is SceneTargetHandler ids && ids.SupportsMarkerId ? ids.MarkerIdUsers(target, id) : Array.Empty<string>();
        public override bool RewritesRegistration(object target, ObjectState state) => Owner(target) is SceneTargetHandler ids && ids.SupportsMarkerId && ids.RewritesRegistration(target, state);
        public override string MarkerIdRefusal(object target, string id) => Owner(target) is SceneTargetHandler ids && ids.SupportsMarkerId ? ids.MarkerIdRefusal(target, id) : ReplacementMarkerIds.NotSupported;
        internal override void PreflightMarkerId(object target, string id) {
            var owner = Owner(target);
            if (owner is SceneTargetHandler markers) markers.PreflightMarkerId(target, id);
            else owner.Preflight(target);
        }
        internal override string MarkerIdRefusal(object target, string id, out string windowReason) =>
            ReplacementMarkerIds.CheckUse(Owner(target) as SceneTargetHandler, target, id, out windowReason);
        // An identical instance that stands in for a missing original was resolved by no capability: the marker ID
        // capabilities read the ids of every scene marker alike, so the first of them checks it.
        SceneTargetHandler NewMarkerIdScene(object source) =>
            source != null && owners.TryGetValue(source, out var owner) ? owner as SceneTargetHandler : capabilities.OfType<SceneTargetHandler>().FirstOrDefault(h => h.SupportsMarkerId);
        public override string NewMarkerIdRefusal(object source, string id) => ReplacementMarkerIds.CheckNewUse(NewMarkerIdScene(source), source, id, out _);
        internal override string NewMarkerIdRefusal(object source, string id, out string windowReason) =>
            ReplacementMarkerIds.CheckNewUse(NewMarkerIdScene(source), source, id, out windowReason);
        public override void Apply(object target, ObjectState state) { Owner(target).Apply(target, state); }
        public override bool Restore(object target, object snapshot) => Owner(target).Restore(target, snapshot);
        // Relationships belong to the adapter that resolved the object; an adapter without them refuses any relationship.
        internal override void ValidateRelationships(object target, ObjectState state) {
            var owner = Owner(target);
            if (owner is SceneTargetHandler handler) { handler.ValidateRelationships(target, state); return; }
            base.ValidateRelationships(target, state);
        }
        public override void CheckRelationships(object target, ObjectState state) => ValidateRelationships(target, state);
        internal override void CheckEarlyRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) {
            var owner = Owner(target);
            if (owner is SceneTargetHandler handler) { handler.CheckEarlyRelationships(target, state, priorRenames); return; }
            base.ValidateRelationships(target, state);
        }
        public override IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
            Owner(target) is SceneTargetHandler bell && bell.SupportsCrossingBellChoice ? bell.BellOptions(target) : Array.Empty<CrossingBellOption>();
        // Only the adapter that resolved the object can confirm it; an object no adapter resolved is not confirmed.
        public override bool StillIdentifies(object target, TargetIdentity identity) =>
            target != null && owners.TryGetValue(target, out var owner) && owner.Capability != Capability.Incompatible && owner is SceneTargetHandler confirmation && confirmation.StillIdentifies(target, identity);
        // An adapter without a follow update applies the state as an edit.
        public override void ApplyFollowUpdate(object target, ObjectState state) { var owner = Owner(target); if (owner is SceneTargetHandler follow) follow.ApplyFollowUpdate(target, state); else owner.Apply(target, state); }
        // An adapter without a placement preflight takes its full preflight.
        public override void PreflightPlacement(object target) { var owner = Owner(target); if (owner is SceneTargetHandler placement) placement.PreflightPlacement(target); else owner.Preflight(target); }
        // Derived state belongs to the adapter that resolved the object; an adapter without it reports none.
        public override string DerivedProblem(object target, ObjectState desired) => Owner(target) is SceneTargetHandler derived ? derived.DerivedProblem(target, desired) : null;
        // Dependent output belongs to the adapter that resolved the object; an adapter without it reports none.
        public override DependentOutput Output(object target) {
            if (target == null || target is Unavailable || !owners.TryGetValue(target, out var owner) || !(owner is SceneTargetHandler dependent)) return DependentOutput.None;
            return dependent.Output(target) ?? DependentOutput.None;
        }
        public override void RetryOutput(object target) { if (Owner(target) is SceneTargetHandler dependent) dependent.RetryOutput(target); }
        // Every adapter that judges a modification with its scene patch file receives the desired states of the objects it resolved.
        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            foreach (var adapter in capabilities.OfType<SceneTargetHandler>().Where(h => h.UsesPlannedState))
                adapter.Plan(desired?.Where(pair => pair.Key != null && owners.TryGetValue(pair.Key, out var owner) && ReferenceEquals(owner, adapter)).ToDictionary(pair => pair.Key, pair => pair.Value, new ByReference()));
        }
        // A crossing pad's binding from end a, or the original location for any other adapter.
        public override TrackLocation StoredBinding(object target, TrackLocation location) =>
            Owner(target) is SceneTargetHandler handler ? handler.StoredBinding(target, location) : location;
        // The cut the starter placement capability that resolved the object would place at the location; empty for any other object.
        public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) =>
            Owner(target) is SceneTargetHandler handler ? handler.StarterCut(target, location) : Array.Empty<double[]>();
        // The highest version any adapter requires for the target.
        public override string MinimumPatcherVersion(TargetIdentity target) {
            string minimum = null;
            foreach (var versioned in capabilities.OfType<SceneTargetHandler>()) {
                var required = versioned.MinimumPatcherVersion(target);
                if (required != null && (minimum == null || DependencyMetadata.Number(required) > DependencyMetadata.Number(minimum))) minimum = required;
            }
            return minimum;
        }
    }
}
