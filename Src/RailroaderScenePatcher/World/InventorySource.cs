// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The inventory as the owner of the overlay reads it. A selection without an inventory has no snapshot and no group pieces.
    internal sealed class InventorySource {
        readonly Func<IReadOnlyList<SceneObservation>> snapshot;
        readonly Func<SceneObservation, ObjectMarkingGroupPiece> groupPiece;
        readonly Func<GameObject, bool> isObject;

        internal InventorySource(
            Func<IReadOnlyList<SceneObservation>> snapshot, Func<SceneObservation, ObjectMarkingGroupPiece> groupPiece,
            Func<GameObject, bool> isObject) {
            this.snapshot = snapshot;
            this.groupPiece = groupPiece;
            this.isObject = isObject ?? throw new ArgumentNullException(nameof(isObject));
        }

        // One snapshot builds the groups for selecting in the world and for choosing a file version alike.
        internal IReadOnlyList<SceneObservation> Snapshot() => snapshot?.Invoke();

        internal ObjectMarkingGroupPiece GroupPiece(SceneObservation observation) => groupPiece?.Invoke(observation);

        // Whether the part is an inventory object or lies under one.
        internal bool Owns(Transform part) {
            for (var t = part; t != null; t = t.parent) {
                if (isObject(t.gameObject)) return true;
            }
            return false;
        }
    }
}
