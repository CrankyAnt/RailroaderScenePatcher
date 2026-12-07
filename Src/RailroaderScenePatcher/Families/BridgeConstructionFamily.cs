// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Game.Mow;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Handles standalone construction controllers (e.g. Ela Bridge Scenery); shares dependency line with BridgeFamily.
    internal sealed class BridgeConstructionFamily : UnityTargetWorld<ObjectState>, IConstructionSegmentWorld {
        const string NotBridgeScenery =
            "This controller doesn't switch parts of a separate bridge on or off. " +
            "If it belongs to a bridge group, set construction segments on that group.";

        public override FamilyId FamilyId => FamilyId.BridgeConstruction;
        public override bool MovesGroundMasks => false;
        protected override bool SyncPhysics => false;
        protected override string DependencyText => BridgeFamily.BridgeDependency;
        protected override string OperationsText => CommandBand.ConstructionSceneryOperations;
        protected override string ExpectedComponent => ConstructionSceneryScene.ComponentType;
        protected override string MissingTargetMessage => "The construction controller no longer exists.";

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            if (ConstructionSegmentNative.Problem != null) throw new InvalidOperationException(ConstructionSegmentNative.Problem);
            return new ConstructionSceneryScene(new BridgeConstructionFamily());
        }

        protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.ConstructionSceneryForBridge(go);

        protected override Refusal ObserveRefusal(GameObject target, FamilyObservationContext context) =>
            ConstructionSegmentNative.RefusalDetail;

        protected override Refusal CheckTarget(GameObject go) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The controller's scene isn't loaded.");
            if (NativeSceneObjects.ConstructionSceneryForBridge(go)) return null;
            return new Refusal(RefusalCode.OnGroup, NotBridgeScenery);
        }

        protected override ObjectState ObserveObject(GameObject go) => ReadRootState(go);

        public override void SetActive(object target, bool active) => throw new NotSupportedException(ConstructionSceneryScene.NoActivity);

        static TrackConstructionScenery Controller(object target) => ConstructionSegmentNative.On(target as GameObject);

        public IReadOnlyList<string> ConstructionSegments(object target) => ConstructionSegmentNative.Segments(Controller(target));
        public IReadOnlyList<string> NativeConstructionSegments(object target) => ConstructionSegmentNative.NativeOf(Controller(target));
        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);
        public void SetConstructionSegments(object target, IReadOnlyList<string> ids) =>
            ConstructionSegmentNative.Write(Controller(target), ids);
    }
}
