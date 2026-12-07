// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The pieces of the groups that are placed as a whole, each in the space of its root. A piece is kept for one
    // inventory snapshot, and until a prop of the group loads or unloads its model.
    internal sealed class PlacementPieces {
        readonly ReadPacing pacing;
        readonly InventorySource inventory;
        readonly Dictionary<SceneObservation, GroupPlacement.KeptPiece> kept = new Dictionary<SceneObservation, GroupPlacement.KeptPiece>();
        object keptFrom;

        internal PlacementPieces(ReadPacing pacing, InventorySource inventory) {
            this.pacing = pacing;
            this.inventory = inventory;
        }

        // The piece is null for an object that is not placed as a whole group. False when the piece has to be read and
        // a budgeted reading has no time left; the piece is then the outdated one, if there is one, and the caller
        // asks again in a later pass.
        internal bool TryOf(SceneObservation observation, bool budgeted, out ObjectMarkingGroupPiece piece) {
            piece = null;
            if (observation == null || !GroupPlacement.Supports(observation.Identity)) return true;
            var live = GizmoController.GroupPieceFor(observation);
            if (live != null) {
                piece = live;
                return true;
            }
            var snapshot = inventory.Snapshot();
            if (!ReferenceEquals(snapshot, keptFrom)) {
                keptFrom = snapshot;
                kept.Clear();
            }
            if (kept.TryGetValue(observation, out var known)) {
                piece = known.Piece;
                if (known.Current) return true;
            }
            if (budgeted && pacing.Exhausted) return false;
            var read = budgeted ? pacing.Read(() => Read(observation)) : Read(observation);
            kept[observation] = read;
            piece = read.Piece;
            return true;
        }

        // The inspector read a new piece for this object; the next pass asks for it again.
        internal void Forget(object handle) {
            var stale = kept.Keys
                .Where(key => ReferenceEquals(key.Handle, handle))
                .ToArray();
            foreach (var key in stale) {
                kept.Remove(key);
            }
        }

        internal void Clear() {
            kept.Clear();
            keptFrom = null;
        }

        GroupPlacement.KeptPiece Read(SceneObservation observation) =>
            new GroupPlacement.KeptPiece(observation.Handle as GameObject, () => inventory.GroupPiece(observation));
    }
}
