// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Game.Mow;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;
using Trestle = AutoTrestle.AutoTrestle;

namespace RailroaderScenePatcher.Families {
    // Renderer-culler bridge roots; generated trestles and external construction controllers stay in place on move.
    internal sealed class BridgeFamily : UnityTargetWorld<BridgeObservation> {
        const string SceneryType = "Game.Mow.TrackConstructionScenery";
        internal const string BridgeDependency = "Colliders and culling. Separate construction scenery has its own placement.";
        const string BridgeOperations = "Move, rotate, enable, or disable the bridge. Track scenery stays in place.";

        // Pin initial trestle set per bridge so moves compare the same control points.
        readonly Dictionary<GameObject, Trestle[]> trestles = new Dictionary<GameObject, Trestle[]>();

        public override FamilyId FamilyId => FamilyId.Bridge;
        protected override string DependencyText => BridgeDependency;
        protected override string OperationsText => BridgeOperations;
        protected override bool KeepStructureWhenRefused => true;
        protected override string ExpectedComponent => CullerTypes.RendererCuller;
        protected override bool FloatingOriginOnly => true;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            if (!SceneCoordinates.Available) throw new InvalidOperationException("Bridge prerequisites unavailable");
            SceneCoordinates.CheckHooks();
            SceneryAccess.RequireTrestleMembers();
            return new BridgeScene(new BridgeFamily(), Capability.Unchecked, context.GroundMasks);
        }

        protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.IsBridge(go);
        protected override void AfterPreflight(GameObject go) => SceneCoordinates.CheckedMap(go.transform.position);

        protected override Refusal CheckTarget(GameObject bridge) {
            if (bridge == null || !Loaded(bridge) || !NativeSceneObjects.IsBridge(bridge))
                return new Refusal(RefusalCode.Structure, "This object isn't a supported bridge in the loaded map");
            // Parents and root culler must be active even if the bridge root is explicitly disabled.
            var parent = bridge.transform.parent;
            if (parent == null || !parent.gameObject.activeInHierarchy)
                return new Refusal(RefusalCode.ParentInactive, "The objects above the bridge must be active");
            var rootCuller = bridge.GetComponent<RendererCuller>();
            if (rootCuller == null || !rootCuller.enabled)
                return new Refusal(RefusalCode.Structure, "The bridge root's renderer culler must be enabled");
            var components = bridge.GetComponentsInChildren<Component>(true);
            var common = CheckStaticComponents(components,
                "Missing script in the bridge hierarchy",
                "The bridge contains a rigidbody. The patcher only supports static bridge colliders");
            if (common != null) return common;
            var owned = components.FirstOrDefault(IsTrackOwned);
            if (owned != null) {
                var detail = $"Unexpected track-owned component {owned.GetType().FullName} in the bridge hierarchy";
                return new Refusal(RefusalCode.Structure, detail);
            }
            if (!components.Any(c => c is Collider)) return new Refusal(RefusalCode.Structure, "The bridge has no colliders");
            return ConstructionControlRefusal(bridge);
        }

        static bool IsTrackOwned(Component c) {
            var type = c.GetType().FullName ?? "";
            var trackType = type.StartsWith("Track.", StringComparison.Ordinal);
            var trestleType = type.StartsWith("AutoTrestle.", StringComparison.Ordinal);
            return trackType || trestleType || type == SceneryType;
        }

        // Native construction control may switch parts, never an explicitly disabled root.
        static Refusal ConstructionControlRefusal(GameObject bridge) {
            foreach (var controller in LoadedControllers()) {
                if (controller.entries == null) return new Refusal(RefusalCode.Members, "Construction scenery entries unavailable");
                foreach (var entry in controller.entries) {
                    if (entry.targets == null) return new Refusal(RefusalCode.Members, "Construction scenery targets unavailable");
                    if (entry.targets.Any(t => t != null && bridge.transform.IsChildOf(t.transform)))
                        return new Refusal(RefusalCode.Structure, "Construction scenery controls the bridge root's activity");
                }
            }
            return null;
        }

        internal static IEnumerable<TrackConstructionScenery> LoadedControllers() =>
            Resources.FindObjectsOfTypeAll<TrackConstructionScenery>().Where(c => c != null && Loaded(c.gameObject));

        protected override BridgeObservation ObserveObject(GameObject bridge) {
            Physics.SyncTransforms();
            var root = bridge.transform;
            var colliders = bridge.GetComponentsInChildren<Collider>(true)
                .Select(c => BridgeFingerprint.ColliderStateOf(root, c, c.enabled))
                .ToList();
            return new BridgeObservation(ReadRootState(bridge), bridge.activeInHierarchy, colliders, SeparateScenery(bridge));
        }

        protected override void AfterSetPlacement(GameObject bridge) {
            // Inactive cullers hold no sphere and register on enable.
            var cullers = bridge.GetComponentsInChildren<RendererCuller>(true)
                .Where(c => c != null && c.enabled && c.gameObject.activeInHierarchy);
            foreach (var culler in cullers) culler.RequestUpdateCullingPosition();
        }

        string SeparateScenery(GameObject bridge) {
            if (!trestles.TryGetValue(bridge, out var selected)) {
                selected = BridgeFingerprint.TrestlesNear(bridge.transform.position);
                trestles.Add(bridge, selected);
            }
            var text = new StringBuilder(BridgeFingerprint.DescribeTrestles(selected));
            var controllers = LoadedControllers().OrderBy(c => c.GetInstanceID());
            foreach (var controller in controllers) BridgeFingerprint.AppendController(text, controller, bridge);
            return text.ToString();
        }
    }
}
