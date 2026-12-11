// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Mow;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    internal static class ConstructionSegmentNative {
        internal static Refusal RefusalDetail => !SceneryAccess.HasConstructionWrite
            ? new Refusal(RefusalCode.Members, "The patcher can't set construction segments in this game build.") : null;
        internal static string Problem => RefusalDetail?.Detail;
        static readonly Dictionary<TrackConstructionScenery, string[]> native = new Dictionary<TrackConstructionScenery, string[]>();

        internal static TrackConstructionScenery On(GameObject go) => go == null ? null : go.GetComponent<TrackConstructionScenery>();
        internal static string[]? Segments(Component? c) => c == null ? null : ((c as TrackConstructionScenery)?.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable."));

        internal static string[]? NativeOf(TrackConstructionScenery? c) {
            if (c == null) return null;
            foreach (var gone in native.Keys.Where(k => k == null).ToList()) native.Remove(gone);
            if (!native.TryGetValue(c, out var found)) native[c] = found = (Segments(c) ?? Array.Empty<string>()).ToArray();
            return found;
        }

        internal static int Matches(string id) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable.");
            return shared.GetSegment(id) != null ? 1 : 0;
        }

        internal static bool DefersRestore(Component controller, RestoreTargets loaded) {
            var go = controller.gameObject;
            if (!go.scene.IsValid()) return false;
            var settings = loaded.ConstructionSegments(go.scene.name, SceneHierarchy.PathOf(go.transform), new[] { SceneObjects.ComponentType, ConstructionSceneryScene.ComponentType });
            if (settings.Count == 0) return false;
            var graph = Graph.Shared;
            if (graph == null) return false;
            var saved = Segments(controller);
            if (saved == null) return false;
            return DeferredRestoreRule.DeferConstruction(settings, saved, id => graph.GetSegment(id) != null);
        }

        internal static void Write(TrackConstructionScenery? c, IReadOnlyList<string> values) {
            if (Problem != null) throw new InvalidOperationException(Problem);
            if (c == null) throw new InvalidOperationException("The construction controller no longer exists.");
            NativeOf(c);
            c.segmentIds = values.ToArray();
            var refresh = c.isActiveAndEnabled && values.All(id => Matches(id) == 1);
            try { SceneryAccess.ResetAndRefreshConstruction(c, refresh); }
            catch (Exception e) { throw new InvalidOperationException("The construction controller couldn't update which parts appear for its construction segments: " + PatcherLog.Reason(e, useBaseException: true), e); }
        }
    }

    // Handles standalone construction controllers (e.g. Ela Bridge Scenery); shares dependency line with BridgeFamily.
    internal sealed class BridgeConstructionFamily : UnityTargetWorld<ObjectState>, IConstructionSegmentWorld {
        public override FamilyId FamilyId => FamilyId.BridgeConstruction;
        public override bool MovesGroundMasks => false;
        protected override bool SyncPhysics => false;
        protected override string DependencyText => BridgeFamily.BridgeDependency;
        protected override string OperationsText => ObjectOperations.ConstructionSceneryOperations;
        protected override string ExpectedComponent => ConstructionSceneryScene.ComponentType;
        protected override string MissingTargetMessage => "The construction controller no longer exists.";

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            if (ConstructionSegmentNative.Problem != null) throw new InvalidOperationException(ConstructionSegmentNative.Problem);
            return new ConstructionSceneryScene(new BridgeConstructionFamily());
        }

        protected override bool MatchesTarget(GameObject go) => NativeSceneObjects.ConstructionSceneryForBridge(go);

        protected override Refusal ObserveRefusal(GameObject target, FamilyObservationContext context) =>
            ConstructionSegmentNative.RefusalDetail;

        protected override Refusal CheckTarget(GameObject go) =>
            !Loaded(go) ? new Refusal(RefusalCode.Scene, "The controller's scene isn't loaded.")
            : !NativeSceneObjects.ConstructionSceneryForBridge(go) ? new Refusal(RefusalCode.OnGroup, "This controller doesn't switch parts of a separate bridge on or off. If it belongs to a bridge group, set construction segments on that group.")
            : null;

        protected override ObjectState ObserveObject(GameObject go) => ReadRootState(go);

        public override void SetActive(object target, bool active) => throw new NotSupportedException(ConstructionSceneryScene.NoActivity);

        static TrackConstructionScenery Controller(object target) => ConstructionSegmentNative.On(target as GameObject);
        public IReadOnlyList<string> ConstructionSegments(object target) => ConstructionSegmentNative.Segments(Controller(target));
        public IReadOnlyList<string> NativeConstructionSegments(object target) => ConstructionSegmentNative.NativeOf(Controller(target));
        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);
        public void SetConstructionSegments(object target, IReadOnlyList<string> ids) => ConstructionSegmentNative.Write(Controller(target), ids);
    }
}
