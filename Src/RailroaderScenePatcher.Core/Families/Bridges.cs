// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    public sealed class ColliderState {
        public ColliderState(string id, string shape, bool enabled, bool chainActive, bool activeInHierarchy,
            IEnumerable<double> rootPosition, IEnumerable<double> rootRotation, bool boundsFollow) {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Shape = shape ?? "";
            Enabled = enabled;
            ChainActive = chainActive;
            ActiveInHierarchy = activeInHierarchy;
            RootPosition = rootPosition.ToArray();
            RootRotation = rootRotation.ToArray();
            BoundsFollow = boundsFollow;
        }
        public string Id { get; }
        public string Shape { get; }
        public bool Enabled { get; }
        // True when every object from the collider up to (excluding) the bridge root is active.
        public bool ChainActive { get; }
        public bool ActiveInHierarchy { get; }
        public IReadOnlyList<double> RootPosition { get; }
        public IReadOnlyList<double> RootRotation { get; }
        public bool BoundsFollow { get; }
    }

    public sealed class BridgeObservation {
        public BridgeObservation(ObjectState root, bool activeInHierarchy, IEnumerable<ColliderState> colliders, string separateScenery) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            ActiveInHierarchy = activeInHierarchy;
            Colliders = colliders.ToArray();
            SeparateScenery = separateScenery ?? "";
        }
        public ObjectState Root { get; }
        public bool ActiveInHierarchy { get; }
        public IReadOnlyList<ColliderState> Colliders { get; }
        public string SeparateScenery { get; }
    }

    // Moves/toggles bridge root and colliders while verifying separate track-owned scenery (trestles) stays untouched.
    public sealed class BridgeScene : PlacementTargetHandler<BridgeObservation> {
        public const string Structure = "bridge-colliders-v1";
        // First-observed collider layout in this load; every edit must preserve it.
        readonly Dictionary<object, BridgeObservation> reference = new Dictionary<object, BridgeObservation>();

        public BridgeScene(ITargetWorld<BridgeObservation> world, Capability capability, GroundMasks masks = null)
            : base(world, capability, masks) { }

        public override FamilyId FamilyId => FamilyId.Bridge;
        protected override ObjectState RootOf(BridgeObservation observation) => observation.Root;

        BridgeObservation Reference(object bridge) {
            if (!reference.TryGetValue(bridge, out var value)) reference.Add(bridge, value = World.Observe(bridge));
            return value;
        }

        protected override void PreflightObserved(object target, BridgeObservation current) {
            if (current.Colliders.Count == 0)
                throw new RefusalException(RefusalCode.Structure, "The patcher can't edit this bridge because it has no colliders");
            var difference = Layout(Reference(target), current);
            if (difference != null) {
                throw new InvalidOperationException("The bridge's collider state changed since the patcher first checked it on this load: "
                    + $"{difference}. {WindowGuidance.ReloadBeforeEditing}");
            }
        }

        public override object Capture(object target) {
            Reference(target);
            return base.Capture(target);
        }
        protected override void BeforeApply(object target) => Reference(target);

        protected override void VerifyAfterApply(
            object target, BridgeObservation before, Placement expectedPlacement, bool expectedActive, BridgeObservation after) {
            if (VerifyRoot(after.Root, expectedPlacement, expectedActive) != null)
                throw new InvalidOperationException("The bridge's placement or activity didn't match the edit");
            var difference = VerifyExtra(target, before, after, restoring: false);
            if (difference != null) throw new InvalidOperationException("Bridge collider state did not verify: " + difference);
        }

        protected override string VerifyExtra(object target, BridgeObservation before, BridgeObservation after, bool restoring) {
            if (restoring && after.ActiveInHierarchy != before.ActiveInHierarchy)
                return "the activity of the bridge and its parts didn't return to its previous state";
            return Layout(Reference(target), after)
                ?? Activity(before, after)
                ?? (after.SeparateScenery == before.SeparateScenery ? null : "separate track-owned scenery changed");
        }

        static string Layout(BridgeObservation expected, BridgeObservation current) {
            if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id)))
                return "collider identities changed";
            for (var i = 0; i < expected.Colliders.Count; i++) {
                var a = expected.Colliders[i];
                var b = current.Colliders[i];
                if (a.Shape != b.Shape) return "shape of " + b.Id + " changed";
                if (a.Enabled != b.Enabled) return "enabled state of " + b.Id + " changed";
                if (!PlacementMath.Near(a.RootPosition, b.RootPosition) || !PlacementMath.SameRotation(a.RootRotation, b.RootRotation))
                    return b.Id + " no longer follows the bridge root";
                if (!b.BoundsFollow) return "physics shape of " + b.Id + " does not follow its transform";
            }
            return null;
        }

        // Sub-root ChainActive belongs to native construction control and must not change.
        static string Activity(BridgeObservation before, BridgeObservation after) {
            for (var i = 0; i < after.Colliders.Count && i < before.Colliders.Count; i++) {
                var a = before.Colliders[i];
                var b = after.Colliders[i];
                if (a.ChainActive != b.ChainActive) return "activity below the bridge root changed for " + b.Id;
                if (b.ActiveInHierarchy != (after.ActiveInHierarchy && b.ChainActive))
                    return "activity of " + b.Id + " does not follow the bridge root";
            }
            return null;
        }
    }
}
