// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families.Crossings;

static class CrossingMastBellTests {
    public static void Run() {
        LocationStartsBeyond25Metres();
        PlaybackFollowsTheController();
        Console.WriteLine("PASS: duplicated crossing mast bell location and controller playback");
    }

    static void LocationStartsBeyond25Metres() {
        if (CrossingMastBell.HasLocation(0) || CrossingMastBell.HasLocation(625) || !CrossingMastBell.HasLocation(625.01))
            throw new Exception("A duplicated mast adds a bell location only beyond 25 m from its controller.");
    }

    static void PlaybackFollowsTheController() {
        var defaultClip = new object();
        var dependencyClip = new object();
        if (CrossingMastBell.Playback(defaultClip, 1f, 100.25) != (defaultClip, 1f, 100.25)
            || CrossingMastBell.Playback(dependencyClip, 0.6f, 101.5) != (dependencyClip, 0.6f, 101.5)
            || CrossingMastBell.Playback(defaultClip, 0f, 102.75) != null)
            throw new Exception("The mast uses the controller's clip, volume and start time, and stays quiet when it does.");
    }
}
