// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The piles and log ponds of an object. The game draws them without a renderer, so their box comes from their dimensions.
    internal sealed class ObjectPiles {
        sealed class Listing {
            internal BulkScenery[] Piles;
            internal int Until;
        }

        readonly Dictionary<GameObject, Listing> listed = new Dictionary<GameObject, Listing>();

        // The piles that count for the object's frame now.
        internal IEnumerable<BulkScenery> Of(GameObject go) {
            if (!listed.TryGetValue(go, out var kept) || Time.frameCount >= kept.Until) {
                kept = new Listing { Piles = List(go), Until = ObjectCaches.RefreshFrame(go) };
                listed[go] = kept;
            }
            return kept.Piles.Where(Outlines);
        }

        // The corners of a pile or log pond in the scene; null when the game does not give its dimensions.
        internal static WorldPoint[] Box(Component component) {
            switch (component) {
                case LogPond pond: return PondBox(pond);
                case Pile pile: return PileBox(pile);
                default: return null;
            }
        }

        internal void Clear() => listed.Clear();
        internal void Prune() => ObjectCaches.PruneDestroyed(listed);

        static BulkScenery[] List(GameObject go) {
            var piles = go.GetComponentsInChildren<Pile>(true).Cast<BulkScenery>();
            return piles
                .Concat(go.GetComponentsInChildren<LogPond>(true))
                .ToArray();
        }

        static bool Outlines(BulkScenery pile) {
            if (pile == null) return false;
            try {
                return ObjectMarkingGeometry.Outlines(pile.enabled, false, MarkingLinks.AncestorChain(pile.transform));
            } catch {
                return pile.gameObject.activeInHierarchy;
            }
        }

        static WorldPoint[] PileBox(Pile pile) {
            try {
                var profile = CullingAccess.BulkProfile(pile);
                if (profile == null || !CullingAccess.HasPileDimensions) return null;
                var d = CullingAccess.PileDimensions(pile);
                var centre = new Vector3(0, d.MaxHeight / 2 + profile.EffectiveRadius, 0);
                var half = new Vector3(d.Width / 2, d.MaxHeight / 2, profile.EffectiveLength / 2);
                return WorldSpace.TransformBoxCorners(pile.transform.localToWorldMatrix, centre, half);
            } catch {
                return null;
            }
        }

        static WorldPoint[] PondBox(LogPond pond) {
            try {
                var profile = CullingAccess.BulkProfile(pond);
                if (profile == null || !CullingAccess.HasLogPondDimensions) return null;
                var d = CullingAccess.LogPondDimensions(pond);
                var box = SceneObjectRules.LogPondBox(d.Width, d.Length, profile.EffectiveRadius);
                var centre = new Vector3((float)box.Item1[0], (float)box.Item1[1], (float)box.Item1[2]);
                var half = new Vector3((float)box.Item2[0], (float)box.Item2[1], (float)box.Item2[2]);
                return WorldSpace.TransformBoxCorners(pond.transform.localToWorldMatrix, centre, half);
            } catch {
                return null;
            }
        }
    }
}
