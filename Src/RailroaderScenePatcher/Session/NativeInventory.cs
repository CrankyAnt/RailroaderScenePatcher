// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The loaded scene as the inventory reads it: a discovery walks every candidate object and observes it, and
    // later reads observe one object or the objects related to it again. It reads serialized bindings and direct
    // references, never runtime getters or TryApply.
    internal sealed class NativeInventory : IInspectionScene {
        const string Crossing = "Track.Crossings.GradeCrossingController";

        // Observes one object with what the last complete discovery learned about referrers, track segments and
        // starter setups; null before any discovery.
        static Func<Component, string, SceneObservation> observer;

        readonly Func<bool> locationSignAvailable;

        internal NativeInventory(Func<bool> locationSignAvailable = null) {
            this.locationSignAvailable = locationSignAvailable;
        }

        // Marker referrer scan from the last discovery whose field walk completed.
        internal static ReferenceScan LastReferrers { get; private set; }

        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

        // Swallow failures here so the window keeps its list on maps with unreadable scene checks.
        public IEnumerable<string> CheckedObjects() {
            try {
                return ClassificationReport.Checks();
            } catch (Exception e) when (!(e is OutOfMemoryException)) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The patcher couldn't read the scene object checks for the inventory: {reason}");
                return Array.Empty<string>();
            }
        }

        // Live-reads the object now; returns null before any discovery or if the object/component is gone.
        public SceneObservation Observe(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null || identity == null) return null;
            var component = target
                .GetComponents<Component>()
                .FirstOrDefault(c => c != null && SceneObservationRead.TypeName(c) == identity.Component);
            var family = component == null ? null : NativeSceneObjects.FamilyOf(component);
            return family == null ? null : observer(component, family);
        }

        public object HolderOf(object handle) {
            var parent = handle is GameObject go && go != null ? go.transform.parent : null;
            return parent != null ? parent.gameObject : null;
        }

        public bool Present(object handle) => handle is GameObject target && SceneHierarchy.Loaded(target);

        // Includes child components (crossing lights/gates/bells) and patcher-owned crossing spans.
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null) return null;
            // Crossing edits may have added or removed detection spans this frame.
            CrossingSpanHolders.Invalidate();
            // Part placement changes group/sibling membership and activity.
            var root = GroupMembership.RootOf(target) ?? target;
            var roots = new List<GameObject> { root };
            var found = new List<SceneObservation>();
            foreach (var (transform, family) in NativeSceneObjects.RelatedTransforms(root)) {
                found.Add(observer(transform, family));
            }
            if (SceneHierarchy.Get(target, Crossing) != null && CoverageSpanRoots.OwnedRoot(target.scene) is GameObject coverage) {
                roots.Add(coverage);
            }
            foreach (var hierarchy in roots) {
                foreach (var component in hierarchy.GetComponentsInChildren<MonoBehaviour>(true)) {
                    if (!SceneHierarchy.Loaded(component)) continue;
                    var family = NativeSceneObjects.FamilyOf(component);
                    if (family != null) found.Add(observer(component, family));
                }
            }
            return found;
        }

        // Transforms registered as WorldTransformerTarget move with the floating origin; when none are registered, assume all move.
        internal static bool MovesWithOrigin(Transform transform) {
            var targets = Helpers.WorldTransformerTargetList.Targets;
            if (targets == null || targets.Count == 0) return true;
            for (var t = transform; t != null; t = t.parent) {
                if (targets.Contains(t)) return true;
            }
            return false;
        }

        internal static Vector3 MapPosition(Transform transform) => MapPosition(transform.position, MovesWithOrigin(transform));
        internal static Vector3 MapPosition(Vector3 scene, bool movesWithOrigin) => SceneCoordinates.ToMap(scene, movesWithOrigin);
        internal static Vector3 ScenePosition(Vector3 map, bool movesWithOrigin) => SceneCoordinates.ToScene(map, movesWithOrigin);
        internal static Vector3 MarkPosition(Vector3 map) => SceneCoordinates.ToScene(map);

        internal static Component Parent(Component c, string type) {
            for (var t = c.transform; t != null; t = t.parent) {
                var found = SceneHierarchy.Get(t.gameObject, type);
                if (found != null) return found;
            }
            return null;
        }

        // A discovery in steps pauses across frames and skips components destroyed while it paused. A whole discovery
        // runs in one pass. A stepped pass whose walk aborts leaves LastReferrers as it was.
        public IEnumerable<SceneObservation> Discover() => Steps(locationSignAvailable, true).Where(observation => observation != null);
        public IEnumerable<SceneObservation> DiscoverInSteps() => Steps(locationSignAvailable, false);

        static IEnumerable<SceneObservation> Steps(Func<bool> locationSignAvailable, bool whole) {
            if (whole) {
                // Stepped discovery reuses top-object verdicts while hierarchy holds.
                NativeSceneObjects.Invalidate();
                // Track node changes clear cached detection routes independently.
                CrossingDetectionTrack.Invalidate();
            }
            CrossingSpanHolders.Invalidate();
            BulkSceneryStorage.Invalidate();
            SpawnPointFamily.InvalidateSetups();
            var evidence = new DiscoveryEvidence(locationSignAvailable);
            NativeSceneObjects.RefreshPhotoMarkers();
            NativeSceneObjects.RefreshSeparateConstruction();
            var steps = DiscoveryWalk.Steps<Component>(
                DiscoveryEvidence.Candidates,
                SceneHierarchy.Loaded,
                evidence.ReadOwner,
                () => {
                    evidence.FinishWalk();
                    // Refresh starter setups before classifying markers.
                    NativeSceneObjects.ReadStarters();
                    LastReferrers = evidence.ReferrerError == null ? evidence.MarkerReferrers : null;
                    evidence.ReadSetups();
                },
                NativeSceneObjects.FamilyOf,
                () => {
                    evidence.ReadSegmentIds();
                    var complete = evidence.ReferrerError == null && evidence.ScanErrors == 0;
                    if (!whole && observer != null && !complete) return;
                    observer = (component, family) => SceneObservationRead.Observe(component, family, evidence, inPass: false);
                },
                (component, family) => SceneObservationRead.Observe(component, family, evidence, inPass: true));
            if (!whole) {
                // The first stepped scan after an invalidation reads the classification evidence and classifies the scene in steps
                // of their own, so the frame that finds the components doesn't also read the track and classify every object.
                foreach (var step in SceneVerdicts.PrepareEvidence()) yield return null;
                if (!SceneVerdicts.VerdictsRead) {
                    SceneVerdicts.Verdicts();
                    yield return null;
                }
            }
            foreach (var step in steps) yield return step;
        }
    }
}
