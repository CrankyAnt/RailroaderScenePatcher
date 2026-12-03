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
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Shared native construction-segment access for rail bridge construction controllers (Game.Mow.TrackConstructionScenery),
    // used by both BridgeConstructionFamily and GroupWorld.
    internal static class ConstructionSegmentNative {
        internal static Refusal RefusalDetail => !SceneryAccess.HasConstructionWrite
            ? new Refusal(RefusalCode.Members, "The game's track construction members are unavailable, so you can't set construction segments.") : null;
        internal static string Problem => RefusalDetail?.Detail;
        static readonly Dictionary<TrackConstructionScenery, string[]> native = new Dictionary<TrackConstructionScenery, string[]>();

        internal static TrackConstructionScenery On(GameObject go) => go == null ? null : go.GetComponent<TrackConstructionScenery>();
        internal static string[] Segments(Component c) => c == null ? null : ((c as TrackConstructionScenery)?.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable."));

        internal static string[] NativeOf(TrackConstructionScenery c) {
            if (c == null) return null;
            foreach (var gone in native.Keys.Where(k => k == null).ToList()) native.Remove(gone);
            if (!native.TryGetValue(c, out var found)) native[c] = found = (Segments(c) ?? Array.Empty<string>()).ToArray();
            return found;
        }

        internal static int Matches(string id) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable.");
            return shared.GetSegment(id) != null ? 1 : 0;
        }

        internal static void Write(TrackConstructionScenery c, IReadOnlyList<string> values) {
            if (Problem != null) throw new InvalidOperationException(Problem);
            if (c == null) throw new InvalidOperationException("The construction controller no longer exists.");
            NativeOf(c);
            c.segmentIds = values.ToArray();
            var refresh = c.isActiveAndEnabled && values.All(id => Matches(id) == 1);
            try { SceneryAccess.ResetAndRefreshConstruction(c, refresh); }
            catch (Exception e) { throw new InvalidOperationException("The construction controller couldn't show the construction based on its segments: " + PatcherLog.Reason(e, useBaseException: true), e); }
        }
    }

    // Native operations and inventory registration for a construction controller on an object of its own
    // (such as Ela Bridge Scenery), which shares a dependency line with BridgeFamily.
    internal sealed class BridgeConstructionFamily : UnityTargetWorld<ObjectState>, IConstructionSegmentWorld {
        public override FamilyId FamilyId => FamilyId.BridgeConstruction;
        public override string Structure => ConstructionSceneryScene.Structure;
        public override bool MovesGroundMasks => false;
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

        protected override Refusal CheckTarget(GameObject go) =>
            !Loaded(go) ? new Refusal(RefusalCode.Scene, "The controller's scene isn't loaded.")
            : !NativeSceneObjects.ConstructionSceneryForBridge(go) ? new Refusal(RefusalCode.OnGroup, "This controller doesn't turn parts of a separate bridge on or off. If it's part of the bridge, set the construction segments on its group.")
            : null;

        protected override ObjectState ObserveObject(GameObject go) => ReadRootState(go);

        public override void SetPlacement(object target, Placement placement) => throw new NotSupportedException(ConstructionSceneryScene.NoPlacement);
        public override void SetActive(object target, bool active) => throw new NotSupportedException(ConstructionSceneryScene.NoActivity);

        static TrackConstructionScenery Controller(object target) => ConstructionSegmentNative.On(target as GameObject);
        public IReadOnlyList<string> ConstructionSegments(object target) => ConstructionSegmentNative.Segments(Controller(target));
        public IReadOnlyList<string> NativeConstructionSegments(object target) => ConstructionSegmentNative.NativeOf(Controller(target));
        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);
        public void SetConstructionSegments(object target, IReadOnlyList<string> ids) => ConstructionSegmentNative.Write(Controller(target), ids);
    }
}
