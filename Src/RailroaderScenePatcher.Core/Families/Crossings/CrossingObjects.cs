// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public interface ICrossingObjectWorld {
        IEnumerable<string> MapIds { get; }
        // Several unprotected crossings can share one hierarchy path (e.g. Old River Rd).
        IReadOnlyList<object> Find(string scene, string path);
        IReadOnlyList<string> PadMarkerIds(object crossing);
        double[] Position(object crossing);
        double[] Rotation(object crossing);
        bool Active(object crossing);
    }
    // Unprotected crossing object: WholeMove moves crossbucks together while pads stay track-bound.
    public sealed class CrossingObjectScene : SceneTargetHandler {
        public const string Structure = "crossing-object-v1", ComponentType = "UnityEngine.Transform", RequiredVersion = "0.5.0";
        public const string Family = "Crossing without signals";
        public const string NoEdits = "You can't edit this crossing as a whole. Edit its crossbucks and crossing pads separately.";
        public const string NoActivity = "You can't enable or disable this crossing as a whole. Enable or disable its crossbucks separately.";
        public const string NoFollowing = "A crossing without signals uses fixed placement. Track-following placement does not apply to it.";
        readonly ICrossingObjectWorld world;
        readonly WholeMove crossing;
        public CrossingObjectScene(ICrossingObjectWorld world, Capability capability, WholeMove crossing = null) { this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability; this.crossing = crossing; }
        public bool MovesCrossing => crossing != null;
        public override DependentOutput Output(object target) => crossing?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => crossing?.RetryOutput(target);
        public static TargetIdentity Identity(string scene, string path, string padMarkerId = null) => new TargetIdentity(scene, path, ComponentType, Structure, String.IsNullOrEmpty(padMarkerId) ? null : padMarkerId);
        // Counts crossing objects by grouping directly-contained pads via holderOf (or non-empty mod objects without pads).
        public static int Observed(IEnumerable<SceneObservation> entries, TargetIdentity target, Func<object, object> holderOf = null) {
            if (entries == null || target == null || target.Component != ComponentType || target.Structure != Structure) return 0;
            var below = ModObjects.Canonical(target.Path) + "/";
            var members = entries.Where(e => e.Identity.Scene == target.Scene && ModObjects.Canonical(e.Identity.Path) is string path
                && path.StartsWith(below, StringComparison.Ordinal) && path.IndexOf('/', below.Length) < 0).ToArray();
            var crossings = new Dictionary<object, List<string>>();
            foreach (var pad in members.Where(e => e.Family == SceneFamilies.CrossingPad)) {
                var holder = holderOf == null ? below : holderOf(pad.Handle);
                if (holder == null) continue;
                if (!crossings.TryGetValue(holder, out var ids)) crossings[holder] = ids = new List<string>();
                var id = pad.OriginalPadMarkerId ?? pad.MarkerId;
                if (!String.IsNullOrEmpty(id)) ids.Add(id);
            }
            if (crossings.Count == 0 && ModObjects.IsPath(target.Path) && members.Length != 0) crossings[below] = new List<string>();
            return target.PadMarkerId == null ? crossings.Count : crossings.Values.Count(ids => ids.Contains(target.PadMarkerId, StringComparer.Ordinal));
        }
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override bool AcceptsPadMarkerId => true;
        // Require explicit structure because Transform alone matches every scene object.
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != ComponentType || identity.Structure != Structure) return Array.Empty<object>();
            var found = world.Find(identity.Scene, identity.Path) ?? Array.Empty<object>();
            return identity.PadMarkerId == null ? found : found.Where(crossing => (world.PadMarkerIds(crossing) ?? Array.Empty<string>()).Contains(identity.PadMarkerId, StringComparer.Ordinal)).ToArray();
        }
        public override string PadMarkerRefusal(TargetIdentity identity) =>
            identity.PadMarkerId == null || (identity.Component == ComponentType && identity.Structure == Structure) ? null : TargetIdentity.PadMarkerNotAccepted;
        public override string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, null, RequiredVersion);
        public override void Preflight(object target) { }
        Placement Placed(object target) => new Placement(world.Position(target), world.Rotation(target));
        public override void CheckRelationships(object target, ObjectState state) {
            if (state == null) return;
            if (state.Marker != null || state.Coverage != null || state.Starter != null || state.Segments != null || state.MarkerId != null) throw new InvalidPatchDefinitionException(NoEdits);
            if (crossing == null) {
                if (state.Active != null) throw new InvalidPatchDefinitionException(NoEdits);
                if (state.Placement != null && (state.Placement.Following != null || !Placements.Same(state.Placement, Placed(target)))) throw new InvalidPatchDefinitionException(NoEdits);
                return;
            }
            if (state.Active != null) throw new InvalidPatchDefinitionException(NoActivity, refusalCode: RefusalCode.CrossingNoActivity);
            if (state.Placement?.Following != null) throw new InvalidPatchDefinitionException(NoFollowing, refusalCode: RefusalCode.Fixed);
            var refusal = state.Placement == null ? null : crossing.Refusal(target);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
        public override object Capture(object target) => crossing?.Capture(target);
        public override ObjectState Read(object target) => new ObjectState(Placed(target), world.Active(target), null, null);
        public override void Apply(object target, ObjectState state) {
            if (state?.Active != null && state.Active.Value != world.Active(target)) throw new InvalidOperationException(crossing == null ? NoEdits : NoActivity);
            if (state?.Placement == null) return;
            if (crossing == null) { if (!Placements.Same(state.Placement, Placed(target))) throw new InvalidOperationException(NoEdits); return; }
            if (!crossing.At(target, state.Placement)) crossing.Move(target, state.Placement);
        }
        // Without WholeMove Apply is a no-op, so Restore succeeds immediately.
        public override bool Restore(object target, object snapshot) => crossing == null || snapshot == null || crossing.Restore(target, snapshot);
    }
}
