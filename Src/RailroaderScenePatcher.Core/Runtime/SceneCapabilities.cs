// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Composites independent capabilities per target; an incompatible capability only fails its own structure.
    public sealed class SceneCapabilities : SceneTargetHandler, IInspectionScene, IDisposable {
        public IModObjectScene ModObjectWorld { get; set; }
        internal override IModObjectScene ModObjectBuilder => ModObjectWorld;
        public ISpawnPointPriorities SpawnPriorities { get; set; }
        // Release owner capability state before removing the mod object from the world.
        internal void RemoveModObject(object modObject) {
            Release(modObject);
            ModObjectWorld?.Remove(modObject);
        }
        public Func<IEnumerable<string>> MapPatches { get; set; }
        public override IEnumerable<string> MapPatchIds => MapPatches?.Invoke() ?? Enumerable.Empty<string>();
        public override Placement FramePlacement(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler framed ? framed.FramePlacement(target) : null;
        internal override object MarkerGroup(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler handler ? handler.MarkerGroup(target) : null;
        public override Placement Recorded(object target, Placement inMap) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler recorded ? recorded.Recorded(target, inMap) : inMap;
        public override Placement InMap(object target, Placement recorded) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler placed ? placed.InMap(target, recorded) : recorded;
        public bool CanObserveSingle => true;
        // Falls back to full discovery when the inspection source lacks single-object observation.
        public SceneObservation Observe(object handle, TargetIdentity identity) =>
            inspection == null ? null
            : inspection.CanObserveSingle ? inspection.Observe(handle, identity)
            : inspection.Discover().FirstOrDefault(o => ReferenceEquals(o.Handle, handle) && o.Identity.Component == identity.Component);
        public IEnumerable<SceneObservation> DiscoverInSteps() => inspection == null ? Enumerable.Empty<SceneObservation>() : inspection.DiscoverInSteps();
        public bool CanObserveRelated => inspection?.CanObserveRelated == true;
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) => inspection?.ObserveRelated(handle, identity);
        public bool Present(object handle) => inspection?.Present(handle) == true;
        public IEnumerable<string> CheckedObjects() => inspection?.CheckedObjects() ?? Array.Empty<string>();
        public bool SupportsHolders => inspection?.SupportsHolders == true;
        public object HolderOf(object handle) => inspection?.HolderOf(handle);
        public Func<object, TargetIdentity, bool> Live { get; set; }
        public override bool HasLiveness => true;
        public override bool IsLive(object target, TargetIdentity identity) { return Live != null && target != null && Live(target, identity); }
        public Func<object, TargetKey> Keys { get; set; }
        public override bool SupportsTargetKeys => true;
        // Unavailable placeholders match any key so keyed targets fail with the missing-capability reason.
        public override TargetKey KeyOf(object target) => target is Unavailable ? TargetKey.Any : Keys == null || target == null ? null : Keys(target);
        public Action<object> Resolved { get; set; }
        sealed class Unavailable {
            internal string Structure, Reason;
        }
        readonly Func<IEnumerable<string>> mapIds;
        readonly IInspectionScene inspection;
        readonly List<IScene> capabilities = new List<IScene>();
        readonly Dictionary<string, Unavailable> unavailable = new Dictionary<string, Unavailable>(StringComparer.Ordinal);
        readonly Dictionary<object, IScene> owners = new Dictionary<object, IScene>(ByIdentity.Instance);
        public SceneCapabilities(Func<IEnumerable<string>> mapIds, IInspectionScene inspection = null) {
            this.mapIds = mapIds ?? throw new ArgumentNullException(nameof(mapIds)); this.inspection = inspection;
        }
        public ITrackPoseScene Tracks { get; set; }
        public void Add(IScene capability) { capabilities.Add(capability ?? throw new ArgumentNullException(nameof(capability))); }
        internal SceneTargetHandler MastCapability => capabilities.OfType<SceneTargetHandler>().FirstOrDefault(capability => capability.HandlesMasts);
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
        // PadMarkerId targets resolve only through capabilities that accept them, avoiding plain-path matches.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            var found = new List<object>();
            foreach (var capability in capabilities) {
                if (identity.PadMarkerId != null && !(capability is SceneTargetHandler pad && pad.AcceptsPadMarkerId)) continue;
                foreach (var item in capability.Resolve(identity) ?? Array.Empty<object>()) {
                    // Claiming the same object in two capabilities intentionally leaves it ambiguous.
                    if (item != null) { owners[item] = capability; Resolved?.Invoke(item); }
                    found.Add(item);
                }
            }
            if (identity.Structure != null && unavailable.TryGetValue(identity.Structure, out var missing)) found.Add(missing);
            return found;
        }
        // Only rejects if every PadMarkerId-capable adapter refuses the target.
        public override string PadMarkerRefusal(TargetIdentity identity) {
            if (identity?.PadMarkerId == null) return null;
            var accepting = capabilities.OfType<SceneTargetHandler>().Where(c => c.AcceptsPadMarkerId).ToArray();
            if (accepting.Length == 0) return TargetIdentity.PadMarkerNotAccepted;
            var refusals = accepting.Select(c => c.PadMarkerRefusal(identity)).ToArray();
            return refusals.Any(r => r == null) ? null : refusals.FirstOrDefault(r => r != TargetIdentity.PadMarkerNotAccepted) ?? TargetIdentity.PadMarkerNotAccepted;
        }
        // Converts Unavailable placeholders and incompatible capabilities into build-mismatch exceptions.
        IScene Owner(object target) {
            if (target is Unavailable missing) throw new InvalidOperationException("The patcher cannot edit this object on this game build. Details: " + missing.Reason?.TrimEnd('.') + ". " + PatcherLog.ReportToAuthor);
            if (target == null || !owners.TryGetValue(target, out var owner)) throw new InvalidOperationException("The patcher could not find this object");
            if (owner.Capability == Capability.Incompatible) throw new InvalidOperationException("The patcher cannot edit this object on this game build. " + PatcherLog.ReportToAuthor);
            return owner;
        }
        public override void Preflight(object target) { Owner(target).Preflight(target); }
        internal override bool IsCrossingPad(object target) => owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler handler && handler.IsCrossingPad(target);
        public override void Release(object target) {
            if (target == null || !owners.TryGetValue(target, out var owner)) return;
            (owner as SceneTargetHandler)?.Release(target);
            owners.Remove(target);
        }
        // Disposes stateful capabilities (e.g. owned crossing spans) when the patcher state ends.
        public void Dispose() {
            foreach (var capability in capabilities.OfType<IDisposable>().ToArray()) { try { capability.Dispose(); } catch { } }
            owners.Clear();
        }
        public override bool Unsettled(object target) => target != null && owners.TryGetValue(target, out var owner) && owner is SceneTargetHandler retained && retained.Unsettled(target);
        // Throws the missing-capability build error when target is an Unavailable placeholder.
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
        // Missing-original fallbacks have no owner yet; any marker-ID capability reads scene IDs alike.
        SceneTargetHandler NewMarkerIdScene(object source) =>
            source != null && owners.TryGetValue(source, out var owner) ? owner as SceneTargetHandler : capabilities.OfType<SceneTargetHandler>().FirstOrDefault(h => h.SupportsMarkerId);
        public override string NewMarkerIdRefusal(object source, string id) => ReplacementMarkerIds.CheckNewUse(NewMarkerIdScene(source), source, id, out _);
        internal override string NewMarkerIdRefusal(object source, string id, out string windowReason) =>
            ReplacementMarkerIds.CheckNewUse(NewMarkerIdScene(source), source, id, out windowReason);
        public override void Apply(object target, ObjectState state) { Owner(target).Apply(target, state); }
        public override bool Restore(object target, object snapshot) => Owner(target).Restore(target, snapshot);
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
        // Only the resolving adapter confirms identity; unresolved or incompatible targets return false.
        public override bool StillIdentifies(object target, TargetIdentity identity) =>
            target != null && owners.TryGetValue(target, out var owner) && owner.Capability != Capability.Incompatible && owner is SceneTargetHandler confirmation && confirmation.StillIdentifies(target, identity);
        public override void ApplyFollowUpdate(object target, ObjectState state) { var owner = Owner(target); if (owner is SceneTargetHandler follow) follow.ApplyFollowUpdate(target, state); else owner.Apply(target, state); }
        public override void PreflightPlacement(object target) { var owner = Owner(target); if (owner is SceneTargetHandler placement) placement.PreflightPlacement(target); else owner.Preflight(target); }
        public override string DerivedProblem(object target, ObjectState desired) => Owner(target) is SceneTargetHandler derived ? derived.DerivedProblem(target, desired) : null;
        public override DependentOutput Output(object target) {
            if (target == null || target is Unavailable || !owners.TryGetValue(target, out var owner) || !(owner is SceneTargetHandler dependent)) return DependentOutput.None;
            return dependent.Output(target) ?? DependentOutput.None;
        }
        public override void RetryOutput(object target) { if (Owner(target) is SceneTargetHandler dependent) dependent.RetryOutput(target); }
        // Dispatches per-owner desired states only to adapters whose UsesPlannedState is set.
        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            foreach (var adapter in capabilities.OfType<SceneTargetHandler>().Where(h => h.UsesPlannedState))
                adapter.Plan(desired?.Where(pair => pair.Key != null && owners.TryGetValue(pair.Key, out var owner) && ReferenceEquals(owner, adapter)).ToDictionary(pair => pair.Key, pair => pair.Value, ByIdentity.Instance));
        }
        public override TrackLocation StoredBinding(object target, TrackLocation location) =>
            Owner(target) is SceneTargetHandler handler ? handler.StoredBinding(target, location) : location;
        public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) =>
            Owner(target) is SceneTargetHandler handler ? handler.StarterCut(target, location) : Array.Empty<double[]>();
        // Returns the highest required version across all adapters for the target.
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
