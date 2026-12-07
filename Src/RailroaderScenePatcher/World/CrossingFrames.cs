// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What the frame of one grade crossing was last built from, so the frame is built again only when a part changes.
    internal sealed class CrossingFrame {
        internal CrossingFrame(int parts) {
            Boxes = new IReadOnlyList<ObjectMarkingBox>[parts];
            Anchors = new Vector3[parts];
        }

        internal ObjectMarkingGroupPiece Piece;
        // For each part its boxes, or its position where it has none.
        internal readonly IReadOnlyList<ObjectMarkingBox>[] Boxes;
        internal readonly Vector3[] Anchors;
        internal bool HasPad;
        internal Vector3 Along;

        // True when the part differs from what the frame was built from.
        internal bool Take(int part, IReadOnlyList<ObjectMarkingBox> boxes, Vector3 anchor) {
            if (ReferenceEquals(boxes, Boxes[part]) && anchor.Equals(Anchors[part])) return false;
            Boxes[part] = boxes;
            Anchors[part] = anchor;
            return true;
        }
    }

    // The frame of a grade crossing holds every part the outliner lists for it, in one box along its crossing pad.
    // The crossing's own frame and the frame of its group are this same box, so both keep one shape at any distance.
    internal sealed class CrossingFrames {
        // A part farther than this from the camera counts by its position alone, unless the crossing is measured in full.
        const float MeasureRange = 500f;

        readonly ReadPacing pacing;
        readonly ObjectMeasurer measurer;

        internal CrossingFrames(ReadPacing pacing, ObjectMeasurer measurer) {
            this.pacing = pacing;
            this.measurer = measurer;
        }

        // Null for a crossing whose parts lie too far apart for one frame, and for one without a part to frame.
        // Without an eye every part is measured, as the inspected crossing needs; with one, far parts count by position.
        internal ObjectMarkingGroupPiece PieceOf(InventoryGroup crossing, Vector3 origin, Vector3? eye, bool budgeted) {
            var objects = crossing.Objects;
            var frame = crossing.CrossingFrame ?? (crossing.CrossingFrame = new CrossingFrame(objects.Length));
            var changed = frame.Piece == null;
            var hasPad = false;
            var along = Vector3.zero;
            for (var k = 0; k < objects.Length; k++) {
                if (!crossing.FramesPart(k)) continue;
                var part = objects[k];
                var boxes = PartBoxes(part, origin, eye, budgeted);
                var anchor = boxes == null ? WorldSpace.LivePosition(part, origin) : Vector3.zero;
                if (frame.Take(k, boxes, anchor)) changed = true;
                if (!hasPad && ObjectMeasurer.IsPad(part.Observation) && part.Choice.Handle is GameObject pad && pad != null) {
                    hasPad = true;
                    along = pad.transform.forward;
                }
            }
            if (changed || hasPad != frame.HasPad || !along.Equals(frame.Along)) {
                frame.HasPad = hasPad;
                frame.Along = along;
                var padDirection = hasPad ? WorldSpace.Point(along) : (WorldPoint?)null;
                frame.Piece = ObjectMarkingGeometry.CrossingPiece(PartsOf(crossing, frame), padDirection);
            }
            var framesAsOne = frame.Piece.Box != null && !frame.Piece.Spread;
            return framesAsOne ? frame.Piece : null;
        }

        static List<IReadOnlyList<WorldPoint>> PartsOf(InventoryGroup crossing, CrossingFrame frame) {
            var parts = new List<IReadOnlyList<WorldPoint>>();
            for (var k = 0; k < crossing.Objects.Length; k++) {
                if (!crossing.FramesPart(k)) continue;
                if (frame.Boxes[k] == null) {
                    parts.Add(new[] { WorldSpace.Point(frame.Anchors[k]) });
                    continue;
                }
                foreach (var box in frame.Boxes[k]) {
                    parts.Add(ObjectMarkingGeometry.CornersOf(box));
                }
            }
            return parts;
        }

        // The boxes the part's own frame is built from; null for a part without any, and while its reading waits.
        IReadOnlyList<ObjectMarkingBox> PartBoxes(SpatialCandidate part, Vector3 origin, Vector3? eye, bool budgeted) {
            if (part.Observation == null || part.Points.Length == 0 || !(part.Choice.Handle is GameObject go) || go == null) return null;
            if (!measurer.TryKept(part, go, origin, out var geometry)) {
                var position = SceneCoordinates.ToScene(part.Position, origin);
                if (eye.HasValue && (eye.Value - position).sqrMagnitude > MeasureRange * MeasureRange) return null;
                if (budgeted && pacing.Exhausted) {
                    pacing.Incomplete = true;
                    return null;
                }
                geometry = measurer.MeasureAndKeep(part, go, origin);
            }
            if (geometry.Waits) {
                pacing.Incomplete = true;
                return null;
            }
            var boxes = geometry.Piece.Boxes;
            return boxes == null || boxes.Count == 0 ? null : boxes;
        }
    }
}
