// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine.Rendering;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The distance-based detail group that draws a renderer, and the renderer's level in it.
    internal readonly struct LodLevel {
        internal LodLevel(LODGroup group, int level) {
            Group = group;
            Level = level;
        }

        internal LODGroup Group { get; }
        internal int Level { get; }
    }

    // What kind of box each renderer gives its object's frame. Kept per renderer, because a renderer's components,
    // shadow mode and detail level never change while the game runs.
    internal sealed class RendererKinds {
        readonly ReadPacing pacing;
        readonly Dictionary<Renderer, ObjectMarkingBoxKind> kinds = new Dictionary<Renderer, ObjectMarkingBoxKind>();
        readonly Dictionary<GameObject, Dictionary<Renderer, LodLevel>> lodsOf =
            new Dictionary<GameObject, Dictionary<Renderer, LodLevel>>();

        internal RendererKinds(ReadPacing pacing) {
            this.pacing = pacing;
        }

        // False when the kind is not known yet and the pass postpones reading it.
        internal bool TryRead(Renderer renderer, GameObject go, out ObjectMarkingBoxKind kind) {
            if (kinds.TryGetValue(renderer, out kind)) return true;
            if (pacing.Postpones) return false;
            kind = pacing.Read(() => Read(renderer, go));
            kinds[renderer] = kind;
            return true;
        }

        // The detail level of each renderer under the object that a detail group draws.
        internal Dictionary<Renderer, LodLevel> LodsOf(GameObject go) {
            if (!lodsOf.TryGetValue(go, out var lods)) {
                lods = Lods(go);
                lodsOf[go] = lods;
            }
            return lods;
        }

        internal void ForgetLods() => lodsOf.Clear();
        internal void Clear() => kinds.Clear();

        internal void Prune() {
            ObjectCaches.PruneDestroyed(kinds);
            ObjectCaches.PruneDestroyed(lodsOf);
        }

        ObjectMarkingBoxKind Read(Renderer renderer, GameObject go) {
            var components = new List<string>();
            foreach (var behaviour in renderer.GetComponents<MonoBehaviour>()) {
                var type = behaviour == null ? null : behaviour.GetType();
                for (; type != null && type != typeof(MonoBehaviour); type = type.BaseType) {
                    components.Add(type.FullName);
                }
            }
            var shadowsOnly = renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
            var level = LodsOf(go).TryGetValue(renderer, out var lod) ? lod.Level : 0;
            return ObjectMarkingGeometry.KindOf(renderer.GetType().FullName, components, shadowsOnly, level);
        }

        static Dictionary<Renderer, LodLevel> Lods(GameObject go) {
            var lods = new Dictionary<Renderer, LodLevel>();
            foreach (var group in go.GetComponentsInChildren<LODGroup>(true)) {
                var levels = group.GetLODs();
                for (var level = 0; level < levels.Length; level++) {
                    foreach (var renderer in levels[level].renderers) {
                        if (renderer != null && !lods.ContainsKey(renderer)) lods.Add(renderer, new LodLevel(group, level));
                    }
                }
            }
            return lods;
        }
    }
}
