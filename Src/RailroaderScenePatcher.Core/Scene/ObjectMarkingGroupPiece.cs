// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // The camera-independent part of a group frame, with what it was built from so a cache can tell when it is stale.
    public sealed class ObjectMarkingGroupPiece {
        // Per member: its kept piece list, or its anchor when it has no boxes; null for a piece that never goes stale.
        readonly object[] sources;
        readonly WorldBasis? orientation;
        readonly bool[] listed;

        internal ObjectMarkingGroupPiece(WorldPoint[] box, WorldPoint center, bool spread, object[] sources,
            WorldBasis? orientation, bool[] listed) {
            Box = box;
            Center = center;
            Spread = spread;
            this.sources = sources;
            this.orientation = orientation;
            this.listed = listed;
        }

        public WorldPoint Center { get; }
        internal WorldPoint[] Box { get; }
        internal bool Spread { get; }
        internal bool HasFixedMiddle => sources == null;

        public ObjectMarkingGroupPiece InWorld(Func<WorldPoint, WorldPoint> toWorld) {
            var box = Box?.Select(toWorld).ToArray();
            return new ObjectMarkingGroupPiece(box, toWorld(Center), Spread, sources, orientation, listed);
        }

        // Validates that kept member boxes, boxless anchors, anchor orientation, and listed flags still match.
        public bool Holds(IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames, WorldBasis? currentOrientation,
            IReadOnlyList<bool> currentListed) {
            var sameMembers = sources != null && anchors != null && anchors.Count == sources.Length;
            if (!sameMembers || !SameBasis(orientation, currentOrientation)) return false;
            if (!SameListed(currentListed)) return false;
            for (var k = 0; k < sources.Length; k++) {
                if (!SourceHolds(k, anchors, frames)) return false;
            }
            return true;
        }

        bool SameListed(IReadOnlyList<bool> currentListed) {
            if ((listed == null) != (currentListed == null)) return false;
            if (listed == null) return true;
            if (listed.Length != currentListed.Count) return false;
            for (var i = 0; i < listed.Length; i++) {
                if (listed[i] != currentListed[i]) return false;
            }
            return true;
        }

        // A member with kept boxes holds while it lends the same list; a boxless member while its anchor stays put.
        bool SourceHolds(int k, IReadOnlyList<WorldPoint> anchors, IReadOnlyList<ObjectMarkingFrame> frames) {
            var lent = ObjectMarkingFrame.LentAt(frames, k);
            if (lent != null) return ReferenceEquals(lent, sources[k]);
            return sources[k] is WorldPoint kept && Same(anchors[k], kept);
        }

        static bool Same(WorldPoint a, WorldPoint b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z);

        static bool SameBasis(WorldBasis? a, WorldBasis? b) {
            if (a.HasValue != b.HasValue) return false;
            if (!a.HasValue) return true;
            return Same(a.Value.X, b.Value.X) && Same(a.Value.Y, b.Value.Y) && Same(a.Value.Z, b.Value.Z);
        }
    }
}
