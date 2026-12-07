// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using BezierCurveMesh;
using Game.Mow;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The renderers that draw an object. Outlines says for each renderer whether it counts for the object's frame;
    // a renderer the camera distance culled still counts, so the frame keeps its shape at any distance.
    internal sealed class RendererListing {
        internal Renderer[] Renderers;
        internal bool[] Outlines;
        // A part of the object moves while the game runs.
        internal bool Moves;
        internal int Until;

        internal RendererListing Under(IReadOnlyList<GameObject> parts) {
            var renderers = new List<Renderer>();
            var outlines = new List<bool>();
            for (var i = 0; i < Renderers.Length; i++) {
                var renderer = Renderers[i];
                if (renderer == null || !ObjectRenderers.IsUnder(renderer, parts)) continue;
                renderers.Add(renderer);
                outlines.Add(Outlines[i]);
            }
            return new RendererListing { Renderers = renderers.ToArray(), Outlines = outlines.ToArray(), Moves = Moves, Until = Until };
        }
    }

    // Lists the renderers of each object once per refresh beat, which keeps array allocations out of the frames between.
    internal sealed class ObjectRenderers {
        readonly ReadPacing pacing;
        readonly InventorySource inventory;
        readonly Dictionary<GameObject, RendererListing> listed = new Dictionary<GameObject, RendererListing>();
        // The scenery a track construction controller switches, without the targets that are inventory objects:
        // those own their frames.
        readonly Dictionary<GameObject, GameObject[]> controlled = new Dictionary<GameObject, GameObject[]>();
        // The families of each inventory object, rebuilt for each snapshot.
        readonly Dictionary<GameObject, List<string>> families = new Dictionary<GameObject, List<string>>();
        object familiesFrom;

        internal ObjectRenderers(ReadPacing pacing, InventorySource inventory) {
            this.pacing = pacing;
            this.inventory = inventory;
        }

        internal RendererListing Of(GameObject go) {
            if (listed.TryGetValue(go, out var kept) && Time.frameCount < kept.Until) return kept;
            var built = pacing.Read(() => List(go));
            listed[go] = built;
            return built;
        }

        internal static bool IsUnder(Renderer renderer, IReadOnlyList<GameObject> parts) {
            foreach (var part in parts) {
                if (part != null && renderer.transform.IsChildOf(part.transform)) return true;
            }
            return false;
        }

        internal void Clear() {
            listed.Clear();
            controlled.Clear();
        }

        internal void Prune() {
            ObjectCaches.PruneDestroyed(listed);
            ObjectCaches.PruneDestroyed(controlled);
        }

        RendererListing List(GameObject go) {
            var renderers = Drawing(go);
            var outlines = new bool[renderers.Length];
            var moves = false;
            for (var i = 0; i < renderers.Length; i++) {
                outlines[i] = Outlines(renderers[i]);
                moves = moves || (renderers[i] != null && NativeSceneObjects.MovesWhileRunning(renderers[i].transform));
            }
            return new RendererListing { Renderers = renderers, Outlines = outlines, Moves = moves, Until = ObjectCaches.RefreshFrame(go) };
        }

        Renderer[] Drawing(GameObject go) {
            var own = OwnRenderers(go);
            var targets = ControlledBy(go);
            if (targets.Length == 0) return own;
            var all = new List<Renderer>(own);
            foreach (var target in targets) {
                if (target == null || inventory.Owns(target.transform)) continue;
                all.AddRange(target.GetComponentsInChildren<Renderer>(true));
            }
            return all.ToArray();
        }

        Renderer[] OwnRenderers(GameObject go) {
            var own = go.GetComponentsInChildren<Renderer>(true);
            // A crossing controller frames its whole setup, except its whistle signs and detection spans.
            var whole = FamiliesOf(go)?.FirstOrDefault(ObjectMarkingGeometry.FramesWhole);
            if (whole == null) return own;
            return own
                .Where(renderer => renderer != null && ObjectMarkingGeometry.WholeCounts(whole, FamiliesBetween(renderer, go)))
                .ToArray();
        }

        GameObject[] ControlledBy(GameObject go) {
            if (controlled.TryGetValue(go, out var targets)) return targets;
            var found = new List<GameObject>();
            try {
                foreach (var scenery in go.GetComponents<TrackConstructionScenery>()) {
                    if (scenery == null || scenery.entries == null) continue;
                    foreach (var entry in scenery.entries) {
                        if (entry.targets == null) continue;
                        foreach (var target in entry.targets) {
                            // A target under the controller itself is already among the controller's own renderers.
                            var outside = target != null && !target.transform.IsChildOf(go.transform);
                            if (outside && !found.Contains(target)) found.Add(target);
                        }
                    }
                }
            } catch { }
            targets = found.ToArray();
            controlled[go] = targets;
            return targets;
        }

        List<string> FamiliesOf(GameObject go) {
            var snapshot = inventory.Snapshot();
            if (!ReferenceEquals(snapshot, familiesFrom)) {
                familiesFrom = snapshot;
                IndexFamilies(snapshot);
            }
            return families.TryGetValue(go, out var found) ? found : null;
        }

        void IndexFamilies(IReadOnlyList<SceneObservation> snapshot) {
            families.Clear();
            if (snapshot == null) return;
            foreach (var row in snapshot) {
                if (!(row?.Handle is GameObject owner) || owner == null || row.Family == null) continue;
                if (!families.TryGetValue(owner, out var list)) {
                    list = new List<string>();
                    families[owner] = list;
                }
                list.Add(row.Family);
            }
        }

        // The families of the inventory objects between a renderer and the object it is listed for.
        IEnumerable<string> FamiliesBetween(Renderer renderer, GameObject go) {
            for (var t = renderer.transform; t != null && t != go.transform; t = t.parent) {
                var on = FamiliesOf(t.gameObject);
                if (on == null) continue;
                foreach (var family in on) {
                    yield return family;
                }
            }
        }

        static bool Outlines(Renderer renderer) {
            if (renderer == null) return false;
            try {
                var heldByCuller = !renderer.enabled && HeldByCuller(renderer);
                return ObjectMarkingGeometry.Outlines(renderer.enabled, heldByCuller, MarkingLinks.AncestorChain(renderer.transform));
            } catch {
                return renderer.enabled && renderer.gameObject.activeInHierarchy;
            }
        }

        static bool HeldByCuller(Renderer renderer) {
            for (var t = renderer.transform; t != null; t = t.parent) {
                foreach (var behaviour in t.GetComponents<MonoBehaviour>()) {
                    if (behaviour == null) continue;
                    var held = HeldBy(behaviour);
                    if (held != null && Array.IndexOf(held, renderer) >= 0) return true;
                }
            }
            return false;
        }

        static Renderer[] HeldBy(MonoBehaviour behaviour) {
            switch (behaviour) {
                case RendererCuller culler: return CullingAccess.Renderers(culler);
                case CurveMeshBuilderBase builder: return CrossingAccess.Renderers(builder);
                default: return null;
            }
        }
    }
}
