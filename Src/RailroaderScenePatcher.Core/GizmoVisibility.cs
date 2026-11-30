// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core {
    [Flags]
    public enum GizmoPair { None = 0, Native = 1, Placement = 2, Both = Native | Placement }

    public sealed class GizmoVisibility {
        GizmoPair lastAction = GizmoPair.Placement;

        public void PlacementAction() => lastAction = GizmoPair.Placement;
        public void NativeAction(bool cleared = false) => lastAction = cleared ? GizmoPair.Placement : GizmoPair.Native;
        public GizmoPair Shown(GizmoPair available, bool editing, double distance, double handleLength) {
            if (editing) return available & GizmoPair.Placement;
            return available == GizmoPair.Both && distance <= 3 * handleLength ? lastAction : available;
        }
    }
}
