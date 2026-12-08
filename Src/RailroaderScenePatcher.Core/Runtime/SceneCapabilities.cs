// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Composites independent capabilities per target; an incompatible capability only fails its own structure.
    public sealed class SceneCapabilities : SceneTargetHandler, IInspectionScene, IDisposable {
        sealed class Unavailable {
            internal string Structure, Reason;
        }
        readonly Func<IEnumerable<string>> mapIds;
        readonly IInspectionScene inspection;
        readonly List<SceneTargetHandler> capabilities = new List<SceneTargetHandler>();
        readonly Dictionary<string, Unavailable> unavailable = new Dictionary<string, Unavailable>(StringComparer.Ordinal);
        readonly Dictionary<object, SceneTargetHandler> owners = new Dictionary<object, SceneTargetHandler>(ByIdentity.Instance);
        public SceneCapabilities(Func<IEnumerable<string>> mapIds, IInspectionScene inspection = null) {
            this.mapIds = mapIds ?? throw new ArgumentNullException(nameof(mapIds));
            this.inspection = inspection;
        }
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
        // The capability that resolved the target; null when none did.
        SceneTargetHandler Known(object target) => target != null && owners.TryGetValue(target, out var owner) ? owner : null;
        public override Placement FramePlacement(object target) => Known(target)?.FramePlacement(target);
        internal override object MarkerGroup(object target) => Known(target)?.MarkerGroup(target);
        public override Placement Recorded(object target, Placement inMap) =>
            Known(target) is SceneTargetHandler owner ? owner.Recorded(target, inMap) : inMap;
        public override Placement InMap(object target, Placement recorded) =>
            Known(target) is SceneTargetHandler owner ? owner.InMap(target, recorded) : recorded;
        public SceneObservation Observe(object handle, TargetIdentity identity) => inspection?.Observe(handle, identity);
        public IEnumerable<SceneObservation> DiscoverInSteps() =>
            inspection == null ? Enumerable.Empty<SceneObservation>() : inspection.DiscoverInSteps();
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) =>
            inspection?.ObserveRelated(handle, identity);
        public bool Present(object handle) => inspection?.Present(handle) == true;
        public IEnumerable<string> CheckedObjects() => inspection?.CheckedObjects() ?? Array.Empty<string>();
        public object HolderOf(object handle) => inspection?.HolderOf(handle);
        public Func<object, TargetIdentity, bool> Live { get; set; }
        public override bool HasLiveness => true;
        public override bool IsLive(object target, TargetIdentity identity) => Live != null && target != null && Live(target, identity);
        public Func<object, TargetKey> Keys { get; set; }
        public override bool SupportsTargetKeys => true;
        // Unavailable placeholders match any key so keyed targets fail with the missing-capability reason.
        public override TargetKey KeyOf(object target) =>
            target is Unavailable ? TargetKey.Any : Keys == null || target == null ? null : Keys(target);
        public Action<object> Resolved { get; set; }
        public ITrackPoseScene Tracks { get; set; }
        public void Add(SceneTargetHandler capability) =>
            capabilities.Add(capability ?? throw new ArgumentNullException(nameof(capability)));
        internal SceneTargetHandler MastCapability => capabilities.FirstOrDefault(capability => capability.HandlesMasts);
        public void AddUnavailable(string structure, string reason) =>
            unavailable[structure] = new Unavailable { Structure = structure, Reason = reason };
        public override IEnumerable<string> MapIds => mapIds();
        public override Capability Capability {
            get {
                var available = capabilities.Where(c => c.Capability != Capability.Incompatible).ToList();
                if (available.Count == 0) return Capability.Incompatible;
                return available.All(c => c.Capability == Capability.Checked) ? Capability.Checked : Capability.Unchecked;
            }
        }
        public IEnumerable<SceneObservation> Discover() =>
            inspection == null ? Enumerable.Empty<SceneObservation>() : inspection.Discover();
        public override bool AcceptsPadMarkerId => true;
        public override bool HasPlacementPreflight => true;
        public override bool SupportsMarkerId => true;
        public override bool SupportsCrossingBellChoice => true;
        internal override bool UsesPlannedState => capabilities.Any(h => h.UsesPlannedState);
        // PadMarkerId targets resolve only through capabilities that accept them, avoiding plain-path matches.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            var found = new List<object>();
            foreach (var capability in capabilities) {
                if (identity.PadMarkerId != null && !capability.AcceptsPadMarkerId) continue;
                foreach (var item in capability.Resolve(identity) ?? Array.Empty<object>()) {
                    // Claiming the same object in two capabilities intentionally leaves it ambiguous.
                    if (item != null) {
                        owners[item] = capability;
                        Resolved?.Invoke(item);
                    }
                    found.Add(item);
                }
            }
            if (identity.Structure != null && unavailable.TryGetValue(identity.Structure, out var missing)) found.Add(missing);
            return found;
        }
        // Only rejects if every PadMarkerId-capable adapter refuses the target.
        public override string PadMarkerRefusal(TargetIdentity identity) {
            if (identity?.PadMarkerId == null) return null;
            var accepting = capabilities.Where(c => c.AcceptsPadMarkerId).ToArray();
            if (accepting.Length == 0) return TargetIdentity.PadMarkerNotAccepted;
            var refusals = accepting.Select(c => c.PadMarkerRefusal(identity)).ToArray();
            if (refusals.Any(r => r == null)) return null;
            return refusals.FirstOrDefault(r => r != TargetIdentity.PadMarkerNotAccepted) ?? TargetIdentity.PadMarkerNotAccepted;
        }
        // Converts Unavailable placeholders and incompatible capabilities into build-mismatch exceptions.
        SceneTargetHandler Owner(object target) {
            const string mismatch = "The patcher can't edit this object in this game build.";
            if (target is Unavailable missing)
                throw new InvalidOperationException($"{mismatch} Details: {missing.Reason?.TrimEnd('.')}. {PatcherLog.ReportToAuthor}");
            var owner = Known(target) ?? throw new InvalidOperationException("The patcher couldn't find this object");
            if (owner.Capability == Capability.Incompatible) throw new InvalidOperationException($"{mismatch} {PatcherLog.ReportToAuthor}");
            return owner;
        }
        public override void Preflight(object target) { Owner(target).Preflight(target); }
        internal override bool IsCrossingPad(object target) => owners.TryGetValue(target, out var owner) && owner.IsCrossingPad(target);
        public override void Release(object target) {
            var owner = Known(target);
            if (owner == null) return;
            owner.Release(target);
            owners.Remove(target);
        }
        // Disposes stateful capabilities (e.g. owned crossing spans) when the patcher state ends.
        public void Dispose() {
            foreach (var capability in capabilities.OfType<IDisposable>().ToArray()) {
                try { capability.Dispose(); } catch { }
            }
            owners.Clear();
        }
        public override bool Unsettled(object target) => Known(target)?.Unsettled(target) == true;
        // Throws the missing-capability build error when target is an Unavailable placeholder.
        internal void CheckAvailable(object target) { if (target is Unavailable) Owner(target); }
        public override object Capture(object target) => Owner(target).Capture(target);
        public override ObjectState Read(object target) => Owner(target).Read(target);
        public override IReadOnlyList<string> MarkerIdUsers(object target, string id) {
            var owner = Owner(target);
            return owner.SupportsMarkerId ? owner.MarkerIdUsers(target, id) : Array.Empty<string>();
        }
        public override bool RewritesRegistration(object target, ObjectState state) {
            var owner = Owner(target);
            return owner.SupportsMarkerId && owner.RewritesRegistration(target, state);
        }
        public override string MarkerIdRefusal(object target, string id) => ReplacementMarkerIds.CheckUse(Owner(target), target, id);
        internal override void PreflightMarkerId(object target, string id) => Owner(target).PreflightMarkerId(target, id);
        // Missing-original fallbacks have no owner yet; any marker-ID capability reads scene IDs alike.
        public override string NewMarkerIdRefusal(object source, string id) =>
            ReplacementMarkerIds.CheckNewUse(Known(source) ?? capabilities.FirstOrDefault(h => h.SupportsMarkerId), source, id);
        public override void Apply(object target, ObjectState state) { Owner(target).Apply(target, state); }
        public override bool Restore(object target, object snapshot) => Owner(target).Restore(target, snapshot);
        internal override void ValidateRelationships(object target, ObjectState state) =>
            Owner(target).ValidateRelationships(target, state);
        public override void CheckRelationships(object target, ObjectState state) => ValidateRelationships(target, state);
        internal override void CheckEarlyRelationships(
            object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) =>
            Owner(target).CheckEarlyRelationships(target, state, priorRenames);
        public override IReadOnlyList<CrossingBellOption> BellOptions(object target) {
            var owner = Owner(target);
            return owner.SupportsCrossingBellChoice ? owner.BellOptions(target) : Array.Empty<CrossingBellOption>();
        }
        // Only the resolving adapter confirms identity; unresolved or incompatible targets return false.
        public override bool StillIdentifies(object target, TargetIdentity identity) => Known(target) is SceneTargetHandler owner
            && owner.Capability != Capability.Incompatible && owner.StillIdentifies(target, identity);
        public override void ApplyFollowUpdate(object target, ObjectState state) => Owner(target).ApplyFollowUpdate(target, state);
        public override void PreflightPlacement(object target) => Owner(target).PreflightPlacement(target);
        public override string DerivedProblem(object target, ObjectState desired) => Owner(target).DerivedProblem(target, desired);
        public override DependentOutput Output(object target) => Known(target)?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => Owner(target).RetryOutput(target);
        // Dispatches per-owner desired states only to adapters whose UsesPlannedState is set.
        public override void Plan(IReadOnlyDictionary<object, ObjectState> desired) {
            foreach (var adapter in capabilities.Where(h => h.UsesPlannedState))
                adapter.Plan(desired?
                    .Where(pair => ReferenceEquals(Known(pair.Key), adapter))
                    .ToDictionary(pair => pair.Key, pair => pair.Value, ByIdentity.Instance));
        }
        public override TrackLocation StoredBinding(object target, TrackLocation location) => Owner(target).StoredBinding(target, location);
        public override IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) =>
            Owner(target).StarterCut(target, location);
        // Returns the highest required version across all adapters for the target.
        public override string MinimumPatcherVersion(TargetIdentity target) {
            string minimum = null;
            foreach (var versioned in capabilities) {
                var required = versioned.MinimumPatcherVersion(target);
                if (required == null) continue;
                if (minimum == null || DependencyMetadata.Number(required) > DependencyMetadata.Number(minimum)) minimum = required;
            }
            return minimum;
        }
    }
}
