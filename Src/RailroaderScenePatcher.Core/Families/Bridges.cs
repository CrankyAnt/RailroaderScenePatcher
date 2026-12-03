// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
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
    public sealed class BridgeScene : PlacementTargetHandler<BridgeObservation> {
        public const string Structure = "bridge-colliders-v1";
        // The collider layout first observed for each bridge in this load: the invariant every application keeps.
        readonly Dictionary<object, BridgeObservation> reference = new Dictionary<object, BridgeObservation>();

        public BridgeScene(ITargetWorld<BridgeObservation> world, Capability capability, GroundMasks masks = null)
            : base(world, capability, masks) { }

        protected override string ComponentType => CullerTypes.RendererCuller;
        protected override string StructureId => Structure;
        protected override ObjectState RootOf(BridgeObservation observation) => observation.Root;

        BridgeObservation Reference(object bridge) {
            if (!reference.TryGetValue(bridge, out var value)) reference.Add(bridge, value = World.Observe(bridge));
            return value;
        }

        protected override void PreflightObserved(object target, BridgeObservation current) {
            if (current.Colliders.Count == 0)
                throw new RefusalException(RefusalCode.Structure, "The bridge has no colliders; this is not the supported bridge pattern");
            var difference = Layout(Reference(target), current);
            if (difference != null)
                throw new InvalidOperationException("The bridge's collider state differs from its first observation in this load: " + difference + ". " + WindowGuidance.ReloadBeforeEditing);
        }

        public override object Capture(object target) { Reference(target); return base.Capture(target); }
        protected override void BeforeApply(object target) => Reference(target);

        protected override void VerifyAfterApply(object target, BridgeObservation before, Placement expectedPlacement, bool expectedActive, BridgeObservation after) {
            if (VerifyRoot(after.Root, expectedPlacement, expectedActive) != null)
                throw new InvalidOperationException("Applied bridge placement or activity did not verify");
            var difference = VerifyExtra(target, before, after, restoring: false);
            if (difference != null) throw new InvalidOperationException("Bridge collider state did not verify: " + difference);
        }

        protected override string VerifyExtra(object target, BridgeObservation before, BridgeObservation after, bool restoring) {
            if (restoring && after.ActiveInHierarchy != before.ActiveInHierarchy) return "bridge hierarchy activity did not restore";
            return Layout(Reference(target), after)
                ?? Activity(before, after)
                ?? (after.SeparateScenery == before.SeparateScenery ? null : "separate track-owned scenery changed");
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
