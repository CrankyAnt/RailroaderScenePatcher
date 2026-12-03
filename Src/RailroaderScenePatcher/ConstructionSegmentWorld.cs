// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Mow;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The construction segments of a rail bridge's construction controller (Game.Mow.TrackConstructionScenery, Railroader
    // 0.6.3): segmentIds names the track segments; the controller caches them in _cachedSegments at its first use and
    // reads their construction state in UpdateVisibility to switch the objects of its entries. The decompiled game code
    // shows UpdateVisibility dereferencing each segment before it switches anything, so a missing segment stops it there;
    // Railroader logs that at world load as an error during DidRestore. DeferredRestores holds that restore-time call back
    // until the world-load apply has written the repair.
    internal static class ConstructionSegmentNative {
        // Why the construction segments cannot be read or set on this game build, or null.
        internal static Refusal RefusalDetail => !SceneryAccess.HasConstructionWrite
            ? new Refusal(RefusalCode.Members, "The game's track construction members are unavailable, so you can't set construction segments.") : null;
        internal static string Problem => RefusalDetail?.Detail;
        // The segment ids each controller named when the patcher first read it in this load, by controller.
        static readonly Dictionary<TrackConstructionScenery, string[]> native = new Dictionary<TrackConstructionScenery, string[]>();
        // The construction controller on the object itself, or null.
        internal static TrackConstructionScenery On(GameObject go) => go == null ? null : go.GetComponent<TrackConstructionScenery>();
        internal static string[] Segments(Component c) => c == null ? null : ((c as TrackConstructionScenery)?.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable."));
        internal static string[] NativeOf(TrackConstructionScenery c) {
            if (c == null) return null;
            foreach (var gone in native.Keys.Where(k => k == null).ToList()) native.Remove(gone);
            if (!native.TryGetValue(c, out var found)) native[c] = found = (Segments(c) ?? Array.Empty<string>()).ToArray();
            return found;
        }
        // A loaded segment is unique by its id: segment ids are the keys of the graph's segment lookup.
        internal static int Matches(string id) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable.");
            return shared.GetSegment(id) != null ? 1 : 0;
        }
        // Writes the ids, drops the cached segments so the controller reads the new ones, and lets an enabled controller
        // show the construction by their state, as it does when it is enabled. With a missing segment it does not run
        // the controller and leaves the parts as they are.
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
    // A construction controller on a separate object from the bridge whose parts it switches.
    internal sealed class ConstructionSceneryWorld : IConstructionSceneryWorld {
        internal ConstructionSceneryWorld() { if (ConstructionSegmentNative.Problem != null) throw new InvalidOperationException(ConstructionSegmentNative.Problem); }
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        static bool Loaded(GameObject g) => g != null && g.scene.IsValid() && g.scene.isLoaded;
        static bool OwnObject(GameObject g) => NativeSceneObjects.ConstructionSceneryForBridge(g);
        public IReadOnlyList<object> Find(string scene, string path) => BoardScene.LoadedAt(scene, path).Where(g => Loaded(g) && OwnObject(g)).Cast<object>().ToArray();
        internal static Refusal RefusalDetail(object target) => !(target is GameObject g) || !Loaded(g) ? new Refusal(RefusalCode.Scene, "The controller's scene isn't loaded.") : !OwnObject(g) ? new Refusal(RefusalCode.OnGroup, "This controller doesn't turn parts of a separate bridge on or off. If it's part of the bridge, set the construction segments on its group.") : null;
        public string Refusal(object target) => RefusalDetail(target)?.Detail;
        static TrackConstructionScenery Controller(object target) => ConstructionSegmentNative.On(target as GameObject);
        public Placement Placement(object target) {
            var t = ((GameObject)target).transform; var position = NativeInventory.MapPosition(t); var rotation = t.rotation;
            return new Placement(new double[] { position.x, position.y, position.z }, new double[] { rotation.x, rotation.y, rotation.z, rotation.w });
        }
        public bool Active(object target) => ((GameObject)target).activeSelf;
        public IReadOnlyList<string> ConstructionSegments(object target) => ConstructionSegmentNative.Segments(Controller(target));
        public IReadOnlyList<string> NativeConstructionSegments(object target) => ConstructionSegmentNative.NativeOf(Controller(target));
        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);
        public void SetConstructionSegments(object target, IReadOnlyList<string> ids) => ConstructionSegmentNative.Write(Controller(target), ids);
    }
}
