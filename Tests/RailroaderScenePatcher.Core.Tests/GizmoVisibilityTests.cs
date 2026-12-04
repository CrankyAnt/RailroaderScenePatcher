// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

static class GizmoVisibilityTests {
    public static void Run() {
        var v = new GizmoVisibility();
        v.PlacementAction();
        Assert(v.Shown(GizmoPair.Both, false, 31, 10) == GizmoPair.Both && v.Shown(GizmoPair.Both, false, 29, 10) == GizmoPair.Placement,
            "Idle placement gizmo shares view at distance and takes priority nearby");

        v.NativeAction();
        var cases = new[] {
            (Available: GizmoPair.Both, Editing: false, Distance: 29, Expected: GizmoPair.Native),
            (Available: GizmoPair.Both, Editing: false, Distance: 31, Expected: GizmoPair.Both),
            (Available: GizmoPair.Both, Editing: true, Distance: 29, Expected: GizmoPair.Placement),
            (Available: GizmoPair.Native, Editing: true, Distance: 31, Expected: GizmoPair.None),
            (Available: GizmoPair.Both, Editing: false, Distance: 29, Expected: GizmoPair.Native),
        };
        foreach (var c in cases)
            Assert(v.Shown(c.Available, c.Editing, c.Distance, 10) == c.Expected, "Native priority and edit hiding match");

        v.NativeAction(cleared: true);
        Assert(v.Shown(GizmoPair.Placement, false, 0, 10) == GizmoPair.Placement && v.Shown(GizmoPair.Both, false, 29, 10) == GizmoPair.Placement,
            "Clear restores priority to placement gizmo");
    }
}
