// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Families.Crossings {
    public static class CrossingMastBell {
        const double Distance = 25;

        public static bool HasLocation(double distanceSquared) => distanceSquared > Distance * Distance;

        public static (TClip Clip, float Volume, double Start)? Playback<TClip>(TClip clip, float volume, double start)
            where TClip : class => clip != null && volume > 0 ? (clip, volume, start) : null;
    }
}
