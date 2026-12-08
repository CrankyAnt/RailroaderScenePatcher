// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Effects;
using Game.Mow;
using Game.Progression;
using Game;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using Track.Crossings;
using Track;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RailroaderScenePatcher.World {
    // Makes a fresh copy stand alone while it is still inactive: it resets the runtime state the copy inherits from its
    // source and strips what would tie it to the source's track graph, bell or progression state.
    internal static class ModObjectPreparation {
        const string OriginTargetType = "Helpers.WorldTransformerTarget";
        // Scene pads owned by the crossing (excludes pads from mod-added parts).
        internal static List<TrackMarker> Pads(GameObject crossing) =>
            crossing.GetComponentsInChildren<TrackMarker>(true).Where(m => m != null && m.gameObject != crossing && IsPad(m)).ToList();
        internal static bool IsPad(TrackMarker marker) => marker.GetComponent<TrackCurveMeshBuilder>() != null;
        internal static void ClearPadMesh(TrackMarker marker) {
            var container = CrossingAccess.MeshContainer(marker.GetComponent<TrackCurveMeshBuilder>());
            if (container != null) DestroyChildren(container);
        }
        static void DestroyChildren(Transform parent) {
            for (var child = parent.childCount - 1; child >= 0; child--) Object.DestroyImmediate(parent.GetChild(child).gameObject);
        }
        // Children a crossing clone drops (whistle signs, mod-added parts, and optionally generated pad meshes).
        internal static List<GameObject> NotHeld(GameObject root, bool includePadMeshes = false) {
            var left = new List<GameObject>();
            if (root == null) return left;
            var markers = root.GetComponentsInChildren<TrackMarker>(true).Where(m => m != null).ToArray();
            var pads = markers.Where(IsPad).ToArray();
            if (root.GetComponent<GradeCrossingController>() == null && pads.Length == 0) return left;
            foreach (var marker in markers) if (marker.gameObject != root && !IsPad(marker)) left.Add(marker.gameObject);
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
                if (node != root.transform && ModObjects.IsPath(node.name)) left.Add(node.gameObject);
            if (includePadMeshes) return left;
            foreach (var pad in pads) {
                var container = CrossingAccess.MeshContainer(pad.GetComponent<TrackCurveMeshBuilder>());
                if (container == null) continue;
                for (var child = 0; child < container.childCount; child++) left.Add(container.GetChild(child).gameObject);
            }
            return left;
        }
        // Find the cloned GradeCrossingController's runtime bell player before Prepare alters children; the copy creates
        // its own on start.
        internal static GameObject SourceBell(GameObject from, GameObject made) {
            var controller = from.GetComponent<GradeCrossingController>();
            if (controller == null) return null;
            var player = CrossingAccess.BellPlayer(controller);
            if (player == null || !player.transform.IsChildOf(from.transform) || player.transform == from.transform) return null;
            var twin = TwinOf(from.transform, player.transform, made.transform);
            return twin == null || twin.name != player.name ? null : twin.gameObject;
        }
        static Transform TwinOf(Transform root, Transform item, Transform copy) {
            var steps = new List<int>();
            for (var t = item; t != root; t = t.parent) {
                if (t == null) return null;
                steps.Add(t.GetSiblingIndex());
            }
            var at = copy;
            for (var i = steps.Count - 1; i >= 0; i--) {
                if (steps[i] >= at.childCount) return null;
                at = at.GetChild(steps[i]);
            }
            return at;
        }
        // Strip source circuits, TrackSpans, whistle signs, bell players, and pad meshes so the copy does not hijack
        // source graph/bell state. Assign copy pad marker IDs and clear locations so detection starts empty until configured.
        internal static void StandAlone(GameObject made, GameObject sourceBell, IReadOnlyList<string> partMarkerIds) {
            var controller = made.GetComponent<GradeCrossingController>();
            // Unprotected crossings lack a GradeCrossingController and hold their pads directly.
            if (controller == null && Pads(made).Count == 0) {
                if (partMarkerIds.Count != 0) throw new InvalidOperationException(ModObjects.PartMarkerIdCount(0, partMarkerIds.Count));
                return;
            }
            if (controller != null) controller.circuitSets = new List<GradeCrossingController.CircuitSet>();
            var leaving = new List<GameObject>();
            foreach (var span in made.GetComponentsInChildren<TrackSpan>(true)) {
                // Keep TrackSpan components sharing the root or multi-component objects; destroy dedicated span GameObjects.
                var go = span.gameObject;
                var dedicated = go != made && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2;
                if (dedicated) leaving.Add(go);
                else Object.DestroyImmediate(span);
            }
            leaving.AddRange(NotHeld(made));
            if (sourceBell != null) leaving.Add(sourceBell);
            foreach (var go in leaving) if (go != null) Object.DestroyImmediate(go);
            // Prune destroyed children from GameObjectCuller lists.
            foreach (var culler in made.GetComponentsInChildren<GameObjectCuller>(true)) {
                culler.gameObjects?.RemoveAll(item => item == null);
            }
            var pads = Pads(made);
            if (pads.Count != partMarkerIds.Count) {
                throw new InvalidOperationException(ModObjects.PartMarkerIdCount(pads.Count, partMarkerIds.Count));
            }
            for (var i = 0; i < pads.Count; i++) {
                pads[i].id = partMarkerIds[i];
                pads[i].Location = null;
                ClearPadMesh(pads[i]);
            }
        }
        // Reset runtime mutations inherited from the source (cullers, night lights, origin targets, loaded props, switches).
        internal static void Prepare(GameObject from, GameObject made) {
            var sources = from.GetComponentsInChildren<Component>(true);
            var copies = made.GetComponentsInChildren<Component>(true);
            // Match source and copy components by hierarchy order when counts and types align.
            var paired = sources.Length == copies.Length;
            for (var i = 0; paired && i < sources.Length; i++) {
                paired = (sources[i] == null) == (copies[i] == null) && (sources[i] == null || sources[i].GetType() == copies[i].GetType());
            }
            Component Twin(Component source) {
                var at = paired && source != null ? Array.IndexOf(sources, source) : -1;
                return at < 0 ? null : copies[at];
            }
            // RendererCuller captures enabled renderers on start; re-enable renderers hidden by the source's cullers.
            Step("renderer cullers", () => {
                void Restore(RendererCuller culler) {
                    foreach (var renderer in CullingAccess.Renderers(culler) ?? Array.Empty<Renderer>()) {
                        if (Twin(renderer) is Renderer twin) twin.enabled = true;
                    }
                }
                for (var i = 0; i < copies.Length; i++) {
                    if (!(copies[i] is RendererCuller)) continue;
                    if (paired) Restore((RendererCuller)sources[i]);
                    else foreach (var renderer in copies[i].GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
                }
                // Restore renderers culled by ancestor RendererCullers when cloning a child part.
                for (var parent = from.transform.parent; paired && parent != null; parent = parent.parent) {
                    foreach (var culler in parent.GetComponents<RendererCuller>()) Restore(culler);
                }
            });
            // Re-enable objects hidden by source cullers so the copy's own cullers decide visibility.
            Step("object cullers", () => {
                foreach (var culler in copies) {
                    var switched = (culler as GameObjectCuller)?.gameObjects ?? Enumerable.Empty<GameObject>();
                    foreach (var go in switched) if (go != null && go.transform.IsChildOf(made.transform)) go.SetActive(true);
                    if (culler is SimpleCuller) culler.gameObject.SetActive(true);
                }
            });
            // NightLightController records initial light intensity on start as full intensity.
            Step("night lights", () => {
                for (var i = 0; paired && i < copies.Length; i++) {
                    if (!(copies[i] is NightLightController copyLight) || !(sources[i] is NightLightController sourceLight)) continue;
                    if (copyLight.light == null || !SceneryAccess.TryLightIntensityMultiplier(sourceLight, out var full)) continue;
                    copyLight.light.intensity = full;
                }
            });
            // Prevent copies from inheriting unique game roles (e.g. milepost origin prefix).
            Step("game roles", () => { foreach (var copy in copies) SceneryAccess.ClearNotCopiedRoleFlags(copy); });
            // The parent already shifts with the floating origin.
            Step("origin targets", () => {
                foreach (var target in copies) {
                    if (target != null && target.GetType().FullName == OriginTargetType) Object.DestroyImmediate(target);
                }
            });
            // PropInstance loads its own model on start; strip the cloned model but keep styles.
            Step("prop instances", () => {
                for (var i = 0; i < copies.Length; i++) {
                    if (!(copies[i] is PropInstance copyProp)) continue;
                    if (paired && sources[i] is PropInstance sourceProp) copyProp.PlacementStyles = sourceProp.PlacementStyles;
                    DestroyChildren(copyProp.transform);
                }
            });
            // Fail the build if game switches cannot be stripped; otherwise the copy is not standalone.
            StandBuilt(from, made, source => {
                var at = paired ? Array.IndexOf(sources, source.transform) : -1;
                return at < 0 ? null : ((Transform)copies[at]).gameObject;
            });
        }
        static void Step(string what, Action run) {
            try {
                run();
            } catch (Exception e) {
                PatcherLog.Debug($"The patcher couldn't prepare this mod object ({what}): {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }
        // Apply all-complete/unlocked/enabled visibility to objects referenced by game progression switches, then strip
        // internal switches. External switches keep referencing the source.
        static void StandBuilt(GameObject from, GameObject made, Func<GameObject, GameObject> twin) {
            GameObject Copied(GameObject target, bool inside) {
                if (target == null) return null;
                if (inside) return target.transform.IsChildOf(made.transform) ? target : null;
                if (!target.transform.IsChildOf(from.transform)) return null;
                return twin(target) ?? throw new InvalidOperationException($"Couldn't find a match for {target.name} in the mod object.");
            }
            void Set(IEnumerable<GameObject> list, bool inside, bool active) {
                foreach (var item in list ?? Enumerable.Empty<GameObject>()) Copied(item, inside)?.SetActive(active);
            }
            IEnumerable<T> Switches<T>(bool inside) where T : Component =>
                inside ? made.GetComponentsInChildren<T>(true) : Resources.FindObjectsOfTypeAll<T>().Where(c =>
                    c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded && !c.transform.IsChildOf(made.transform));
            foreach (var inside in new[] { false, true }) {
                foreach (var controller in Switches<TrackConstructionScenery>(inside)) {
                    if (controller.entries == null) continue;
                    foreach (var entry in controller.entries) {
                        Set(entry.targets, inside,
                            ConstructionSegmentRule.ShownWhenComplete(entry.condition.ToString(), (int)entry.trackConstructionState));
                    }
                }
                foreach (var feature in Switches<MapFeature>(inside)) Set(feature.gameObjectsEnableOnUnlock, inside, true);
                foreach (var controller in Switches<ProgressionEntityObjectController>(inside)) {
                    if (!SceneryAccess.HasProgressionLists) {
                        throw new MissingFieldException(typeof(ProgressionEntityObjectController).FullName, "activeOnProgressionEnabled");
                    }
                    Set(SceneryAccess.ActiveOnProgressionEnabled(controller), inside, true);
                    Set(SceneryAccess.InactiveOnProgressionEnabled(controller), inside, false);
                }
            }
            foreach (var own in Switches<TrackConstructionScenery>(true)) Object.DestroyImmediate(own);
            foreach (var own in Switches<MapFeature>(true)) Object.DestroyImmediate(own);
            foreach (var own in Switches<ProgressionEntityObjectController>(true)) Object.DestroyImmediate(own);
            foreach (var own in Switches<MapObjectActivation>(true)) Object.DestroyImmediate(own);
            // Root copy always starts active regardless of switch state on its source.
            if (!made.activeSelf) made.SetActive(true);
        }
    }
}
