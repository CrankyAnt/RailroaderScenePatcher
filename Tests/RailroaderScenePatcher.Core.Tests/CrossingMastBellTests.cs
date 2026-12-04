// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families.Crossings;

static class CrossingMastBellTests {
    public static void Run() {
        Assert(!CrossingMastBell.HasLocation(0) && !CrossingMastBell.HasLocation(625) && CrossingMastBell.HasLocation(625.01), "Bell location applies only beyond 25 m from controller");
        var defaultClip = new object();
        var dependencyClip = new object();
        Assert(CrossingMastBell.Playback(defaultClip, 1f, 100.25) == (defaultClip, 1f, 100.25)
            && CrossingMastBell.Playback(dependencyClip, 0.6f, 101.5) == (dependencyClip, 0.6f, 101.5)
            && CrossingMastBell.Playback(defaultClip, 0f, 102.75) == null, "Mast playback follows controller clip, volume, and start time");
        Console.WriteLine("PASS: duplicated crossing mast bell location and controller playback");
    }
}
