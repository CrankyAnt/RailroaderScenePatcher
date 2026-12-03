// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // One collider in a bridge hierarchy, observed with copied values.
    public sealed class ColliderState {
        public ColliderState(string id, string shape, bool enabled, bool chainActive, bool activeInHierarchy,
            IEnumerable<double> rootPosition, IEnumerable<double> rootRotation, bool boundsFollow) {
            Id = id ?? throw new ArgumentNullException(nameof(id)); Shape = shape ?? ""; Enabled = enabled; ChainActive = chainActive;
            ActiveInHierarchy = activeInHierarchy; RootPosition = rootPosition.ToArray(); RootRotation = rootRotation.ToArray(); BoundsFollow = boundsFollow;
        }
        // Stable for the loaded object: hierarchy path below the bridge root, collider type and instance.
        public string Id { get; }
        // Type and shape properties that a placement or activity change must not alter.
        public string Shape { get; }
        public bool Enabled { get; }
        // Every object from the collider up to, but excluding, the bridge root is active.
        public bool ChainActive { get; }
        public bool ActiveInHierarchy { get; }
        // Placement relative to the bridge root.
        public IReadOnlyList<double> RootPosition { get; }
        public IReadOnlyList<double> RootRotation { get; }
        // The physics shape agrees with the collider's transform after synchronisation.
        public bool BoundsFollow { get; }
    }

    // A bridge root, its colliders and a description of the separate track-owned scenery beside it.
    public sealed class BridgeObservation {
        public BridgeObservation(ObjectState root, bool activeInHierarchy, IEnumerable<ColliderState> colliders, string separateScenery) {
            Root = root ?? throw new ArgumentNullException(nameof(root)); ActiveInHierarchy = activeInHierarchy;
            Colliders = colliders.ToArray(); SeparateScenery = separateScenery ?? "";
        }
        public ObjectState Root { get; }
        public bool ActiveInHierarchy { get; }
        public IReadOnlyList<ColliderState> Colliders { get; }
        public string SeparateScenery { get; }
    }

    // Places and enables or disables a bridge root together with its colliders. Separate track-owned
    // scenery, such as generated trestles, is never part of the moved hierarchy and must stay unchanged.
    public sealed class BridgeScene : SceneTargetHandler {
        public const string Structure = "bridge-colliders-v1";
        readonly ITargetWorld<BridgeObservation> world;
        // The collider layout first observed for each bridge in this load: the invariant every application keeps.
        readonly Dictionary<object, BridgeObservation> reference = new Dictionary<object, BridgeObservation>();
        public BridgeScene(ITargetWorld<BridgeObservation> world, Capability capability, GroundMasks masks = null) : base(masks) {
            this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability;
        }
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity == null || identity.Component != CullerTypes.RendererCuller || (identity.Structure != null && identity.Structure != Structure)) return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }
        BridgeObservation Reference(object bridge) {
            if (!reference.TryGetValue(bridge, out var value)) reference.Add(bridge, value = world.Observe(bridge));
            return value;
        }
        public override void Preflight(object target) {
            world.Preflight(target);
            var current = world.Observe(target);
            if (current.Colliders.Count == 0) throw new RefusalException(RefusalCode.Structure, "The bridge has no colliders; this is not the supported bridge pattern");
            var difference = Layout(Reference(target), current);
            if (difference != null) throw new InvalidOperationException("The bridge's collider state differs from its first observation in this load: " + difference + ". " + WindowGuidance.ReloadBeforeEditing);
        }
        public override object Capture(object target) { Reference(target); return world.Observe(target); }
        public override ObjectState Read(object target) => world.Observe(target).Root;
        public override void Apply(object target, ObjectState state) => Masks.Write(target, () => Change(target, state));
        void Change(object target, ObjectState state) {
            var expected = Reference(target);
            var before = world.Observe(target);
            var active = state.Active ?? before.Root.Active ?? true;
            if (active && before.Root.Active != true) world.SetActive(target, true);
            if (state.Placement != null) world.SetPlacement(target, state.Placement);
            if (!active && before.Root.Active != false) world.SetActive(target, false);
            var after = world.Observe(target);
            var desired = new ObjectState(state.Placement ?? before.Root.Placement, active);
            if (!PlacementMath.SamePlacement(after.Root, desired) || after.Root.Active != active) throw new InvalidOperationException("Applied bridge placement or activity did not verify");
            var difference = Layout(expected, after) ?? Activity(before, after) ?? (after.SeparateScenery == before.SeparateScenery ? null : "separate track-owned scenery changed");
            if (difference != null) throw new InvalidOperationException("Bridge collider state did not verify: " + difference);
        }
        public override bool Restore(object target, object snapshot) => Masks.Restore(target, () => Restored(target, snapshot));
        bool Restored(object target, object snapshot) {
            var captured = (BridgeObservation)snapshot;
            try {
                var expected = Reference(target);
                var root = captured.Root;
                if (root.Active == true) world.SetActive(target, true);
                if (root.Placement != null) world.SetPlacement(target, root.Placement);
                if (root.Active == false) world.SetActive(target, false);
                var current = world.Observe(target);
                return PlacementMath.SamePlacement(current.Root, root) && current.Root.Active == root.Active && current.ActiveInHierarchy == captured.ActiveInHierarchy
                    && Layout(expected, current) == null && Activity(captured, current) == null && current.SeparateScenery == captured.SeparateScenery;
            } catch { return false; }
        }
        // Collider identities, shapes, enabled flags, root-relative placements and physics agreement.
        static string Layout(BridgeObservation expected, BridgeObservation current) {
            if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id))) return "collider identities changed";
            for (var i = 0; i < expected.Colliders.Count; i++) {
                var a = expected.Colliders[i]; var b = current.Colliders[i];
                if (a.Shape != b.Shape) return "shape of " + b.Id + " changed";
                if (a.Enabled != b.Enabled) return "enabled state of " + b.Id + " changed";
                if (!PlacementMath.Near(a.RootPosition, b.RootPosition) || !PlacementMath.SameRotation(a.RootRotation, b.RootRotation)) return b.Id + " no longer follows the bridge root";
                if (!b.BoundsFollow) return "physics shape of " + b.Id + " does not follow its transform";
            }
            return null;
        }
        // Collider activity follows the root; the activity below the root belongs to native construction control.
        static string Activity(BridgeObservation before, BridgeObservation after) {
            for (var i = 0; i < after.Colliders.Count && i < before.Colliders.Count; i++) {
                var a = before.Colliders[i]; var b = after.Colliders[i];
                if (a.ChainActive != b.ChainActive) return "activity below the bridge root changed for " + b.Id;
                if (b.ActiveInHierarchy != (after.ActiveInHierarchy && b.ChainActive)) return "activity of " + b.Id + " does not follow the bridge root";
            }
            return null;
        }
    }
}
