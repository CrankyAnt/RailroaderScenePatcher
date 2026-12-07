// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What an object without anything visible gives its helper marker: the colliders that frame it and its icon.
    internal sealed class HelperFraming {
        readonly Collider[] colliders;
        readonly IReadOnlyList<int> framing;
        readonly bool hasLight;

        internal HelperFraming(Collider[] colliders, IReadOnlyList<int> framing, bool hasLight, int until) {
            this.colliders = colliders;
            this.framing = framing;
            this.hasLight = hasLight;
            Until = until;
        }

        internal int Until { get; }

        // Read from the colliders each time, so the boxes follow an object that moves.
        internal IReadOnlyList<ObjectMarkingBox> Boxes() => HelperMarkers.ColliderBoxes(framing, CornersOf);

        internal HelperIcon Icon(string family) => HelperIcons.For(family, hasLight, framing.Count != 0);

        IReadOnlyList<WorldPoint> CornersOf(int index) {
            var collider = colliders[index];
            if (collider == null) return null;
            return ObjectPresence
                .Corners(collider)
                .Select(WorldSpace.Point)
                .ToArray();
        }
    }

    // Reads the colliders and lights of each object once per refresh beat.
    internal sealed class HelperColliders {
        const string TerrainColliderType = "UnityEngine.TerrainCollider";
        static readonly HelperCollider Unusable = new HelperCollider(false, false, false, null);

        readonly Dictionary<GameObject, HelperFraming> framings = new Dictionary<GameObject, HelperFraming>();

        // Whether the object was read before; a first reading costs time a budgeted pass may not have.
        internal bool Knows(GameObject go) => framings.ContainsKey(go);

        internal HelperFraming Of(GameObject go) {
            if (framings.TryGetValue(go, out var kept) && Time.frameCount < kept.Until) return kept;
            var colliders = go.GetComponentsInChildren<Collider>(true);
            var facts = colliders
                .Select(Facts)
                .ToArray();
            var hasLight = go.GetComponentInChildren<Light>(true) != null;
            kept = new HelperFraming(colliders, HelperMarkers.Framing(facts), hasLight, ObjectCaches.RefreshFrame(go));
            framings[go] = kept;
            return kept;
        }

        internal void Clear() => framings.Clear();
        internal void Prune() => ObjectCaches.PruneDestroyed(framings);

        static HelperCollider Facts(Collider collider) {
            if (collider == null) return Unusable;
            try {
                var isTerrain = collider.GetType().FullName == TerrainColliderType;
                return new HelperCollider(collider.enabled, collider.isTrigger, isTerrain, MarkingLinks.AncestorChain(collider.transform));
            } catch {
                return Unusable;
            }
        }
    }
}
