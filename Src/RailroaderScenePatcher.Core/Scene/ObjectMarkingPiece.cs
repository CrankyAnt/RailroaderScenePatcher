// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The camera-independent part of an object frame: which boxes frame the object and why the others do not.
    public sealed class ObjectMarkingPiece {
        bool uncutKnown;
        WorldPoint? uncut;

        internal ObjectMarkingPiece(IReadOnlyList<BoxNote> kindNotes, IReadOnlyList<ObjectMarkingBox> counted,
            IReadOnlyList<BoxNote> pieceNotes = null, IReadOnlyList<ObjectMarkingBox> boxes = null, WorldBox? bounds = null,
            bool spread = false, WorldBasis axes = default, WorldBox? reach = null) {
            KindNotes = kindNotes;
            Counted = counted;
            PieceNotes = pieceNotes ?? Array.Empty<BoxNote>();
            Boxes = boxes;
            Bounds = bounds;
            Spread = spread;
            Axes = axes;
            Reach = reach;
        }

        public WorldBox? Bounds { get; }
        internal IReadOnlyList<BoxNote> KindNotes { get; }
        internal IReadOnlyList<BoxNote> PieceNotes { get; }
        internal IReadOnlyList<ObjectMarkingBox> Counted { get; }
        internal IReadOnlyList<ObjectMarkingBox> Boxes { get; }
        internal bool Spread { get; }
        internal WorldBasis Axes { get; }
        // Conservative world AABB for fast frustum rejection before ground sampling.
        internal WorldBox? Reach { get; }

        // Cached center of the uncut box for unframed marker placement.
        internal WorldPoint? Uncut() {
            if (uncutKnown) return uncut;
            var box = UncutBox();
            uncut = box == null ? null : MarkingBoxes.CenterOf(box);
            uncutKnown = true;
            return uncut;
        }

        IReadOnlyList<WorldPoint> UncutBox() {
            if (Boxes.Count == 1) return MarkingBoxes.CornersOf(Boxes[0]);
            return BoxFitting.BoxAlongPieces(Boxes.Select(MarkingBoxes.CornersOf), Axes);
        }
    }

    // Why a box is left out of its object's frame, for the frame decisions.
    internal readonly struct BoxNote {
        internal BoxNote(ObjectMarkingBox box, string reason) {
            Box = box;
            Reason = reason;
        }

        internal ObjectMarkingBox Box { get; }
        internal string Reason { get; }
    }
}
