// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class GizmoVisibilityTests {
    public static void Run() {
        var visibility = new GizmoVisibility();
        visibility.PlacementAction();
        if (visibility.Shown(GizmoPair.Both, false, 31, 10) != GizmoPair.Both ||
            visibility.Shown(GizmoPair.Both, false, 29, 10) != GizmoPair.Placement)
            throw new Exception("An idle placement gizmo shares the view at distance and takes priority nearby");

        visibility.NativeAction();
        if (visibility.Shown(GizmoPair.Both, false, 29, 10) != GizmoPair.Native ||
            visibility.Shown(GizmoPair.Both, false, 31, 10) != GizmoPair.Both)
            throw new Exception("A native action takes priority only at close range");
        if (visibility.Shown(GizmoPair.Both, true, 29, 10) != GizmoPair.Placement ||
            visibility.Shown(GizmoPair.Native, true, 31, 10) != GizmoPair.None ||
            visibility.Shown(GizmoPair.Both, false, 29, 10) != GizmoPair.Native)
            throw new Exception("An edit hides the native gizmo and preserves priority for when the edit ends");

        visibility.NativeAction(cleared: true);
        if (visibility.Shown(GizmoPair.Placement, false, 0, 10) != GizmoPair.Placement ||
            visibility.Shown(GizmoPair.Both, false, 29, 10) != GizmoPair.Placement)
            throw new Exception("Clear restores priority to the placement gizmo");
    }
}
