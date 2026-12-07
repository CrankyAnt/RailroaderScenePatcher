// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // An object's marking for one camera: distance, bounds, marker anchor and, when shown, its frame.
    public sealed class ObjectMarkingFrame {
        readonly IReadOnlyList<ObjectMarkingBox> piece;

        internal ObjectMarkingFrame(ScreenRect? frame, double distance, IReadOnlyList<ScreenPoint> outline = null,
            WorldBox? bounds = null, IReadOnlyList<ObjectMarkingBox> piece = null, WorldPoint? marker = null,
            IReadOnlyList<WorldPoint> box = null, int boxes = 0) {
            Frame = frame;
            Distance = distance;
            Outline = outline;
            Bounds = bounds;
            this.piece = piece;
            Marker = marker;
            Box = box;
            Boxes = boxes;
        }

        // Uncut box and source count for debug output.
        public IReadOnlyList<WorldPoint> Box { get; }
        public int Boxes { get; }
        // Anchor on the object's 3D box (uncut beyond FrameDistance) so the marker never wanders with screen clipping.
        public WorldPoint? Marker { get; }
        public WorldBox? Bounds { get; }
        public ScreenRect? Frame { get; }
        public IReadOnlyList<ScreenPoint> Outline { get; }
        public double Distance { get; }

        // Kept piece list shared across cameras while cached.
        internal IReadOnlyList<ObjectMarkingBox> Lent => piece;

        // The piece list the frame at index k lends, or null when there is no such frame or its list is empty.
        internal static IReadOnlyList<ObjectMarkingBox> LentAt(IReadOnlyList<ObjectMarkingFrame> frames, int k) {
            var lent = frames != null && k < frames.Count ? frames[k]?.Lent : null;
            return lent != null && lent.Count != 0 ? lent : null;
        }

        internal IEnumerable<IReadOnlyList<WorldPoint>> PieceBoxes() {
            if (piece == null) return Enumerable.Empty<IReadOnlyList<WorldPoint>>();
            return piece.Select(MarkingBoxes.CornersOf);
        }
    }
}
