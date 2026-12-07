// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Editing {
    // Tracks markers with a following placement so group moves restore them to their track-driven poses.
    public sealed class TrackPlacedObjects {
        readonly Dictionary<object, ITrackMarkerWorld> held = new Dictionary<object, ITrackMarkerWorld>(ByIdentity.Instance);
        public bool Contains(object target) => target != null && held.ContainsKey(target);
        internal void Set(object target, ITrackMarkerWorld world, bool placedByTrack) {
            if (target == null) return;
            if (placedByTrack && world != null) held[target] = world; else held.Remove(target);
        }
        internal sealed class Kept {
            internal Kept(object target, ITrackMarkerWorld world) {
                Target = target;
                World = world;
                Position = world.Position(target);
                Rotation = world.Rotation(target);
            }
            internal object Target { get; }
            internal ITrackMarkerWorld World { get; }
            internal double[] Position { get; }
            internal double[] Rotation { get; }
        }
        internal IReadOnlyList<Kept> Below(IGroupWorld groups, object group) {
            foreach (var gone in held.Keys.Where(target => !groups.Alive(target)).ToList()) held.Remove(gone);
            return held.Where(pair => groups.Below(pair.Key, group)).Select(pair => new Kept(pair.Key, pair.Value)).ToArray();
        }
        internal static void PutBack(IReadOnlyList<Kept> kept) {
            foreach (var one in kept ?? Array.Empty<Kept>())
                if (PlacementChanged(one))
                    one.World.SetPlacement(one.Target, one.Position, one.Rotation);
        }
        internal static string Moved(IReadOnlyList<Kept> kept) =>
            (kept ?? Array.Empty<Kept>()).Any(PlacementChanged)
                ? "a track marker moved or rotated away from its following placement" : null;
        static bool PlacementChanged(Kept one) =>
            !GroupChecks.Near(one.World.Position(one.Target), one.Position, GroupChecks.PositionTolerance) ||
            !GroupChecks.SameRotation(one.World.Rotation(one.Target), one.Rotation);
    }
}
