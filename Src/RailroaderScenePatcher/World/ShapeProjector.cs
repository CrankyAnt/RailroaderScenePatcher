// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // One candidate as a pass projected it.
    internal readonly struct ProjectedCandidate {
        internal ProjectedCandidate(MarkingShape shape, ObjectMarkingFrame frame, bool moves, bool waits) {
            Shape = shape;
            Frame = frame;
            Moves = moves;
            Waits = waits;
        }

        // Null when nothing of the candidate is on the screen.
        internal MarkingShape Shape { get; }
        // The frame measured for an object; null for a track, a group and an object that was not measured.
        internal ObjectMarkingFrame Frame { get; }
        // A part of the object moves while the game runs, so every pass projects it again.
        internal bool Moves { get; }
        // A reading was postponed, so a later pass has to project the candidate again.
        internal bool Waits { get; }
    }

    // Projects one candidate to its shape on the screen: the frame or marker of an object, the ribbon of a track.
    internal sealed class ShapeProjector {
        // Beyond this distance an object shows as a marker at its position, unless its geometry is already measured.
        const float MeasureRange = 500f;
        const float TrackMinimumRadius = 10f;
        const double PathMinimumRadius = 2;

        readonly ReadPacing pacing;
        readonly GroundSurface ground;
        readonly ObjectMeasurer measurer;
        readonly HelperColliders colliders;
        readonly PlacementPieces placements;
        readonly InventoryGroups groups;
        readonly CrossingFrames crossings;
        float trackRadius;

        // What one projection carries between its steps.
        sealed class Projection {
            internal SpatialCandidate Candidate;
            internal PassView View;
            internal double FrameDistance;
            // Measures the object anew and keeps nothing: the gizmo is moving it.
            internal bool Fresh;
            // Set for a frame check, which measures anew and records every decision.
            internal FrameCheckNotes Notes;
            // Frames show at any distance.
            internal bool Details;
            // Readings may be postponed to a later pass.
            internal bool Budgeted;
            internal bool Far;
            // Where the square marker goes on the screen.
            internal Vector3 Anchor;
            internal ObjectMarkingFrame Frame;
            internal bool Moves;
            internal bool Waits;

            internal ProjectedCandidate Result(MarkingShape shape) => new ProjectedCandidate(shape, Frame, Moves, Waits);

            // Near the camera, and wherever frames show at any distance, an object without a frame gets one around its marker.
            internal bool FramesMarker =>
                FrameDistance > ObjectMarkingGeometry.FrameDistance || ObjectMarkingGeometry.FramesMarker(View.DistanceTo(Candidate));
        }

        internal ShapeProjector(
            ReadPacing pacing, GroundSurface ground, ObjectMeasurer measurer, HelperColliders colliders, PlacementPieces placements,
            InventoryGroups groups, CrossingFrames crossings) {
            this.pacing = pacing;
            this.ground = ground;
            this.measurer = measurer;
            this.colliders = colliders;
            this.placements = placements;
            this.groups = groups;
            this.crossings = crossings;
        }

        // An unlimited frame distance frames the object however far it is, and reads without postponing.
        internal ProjectedCandidate Project(
            SpatialCandidate candidate, PassView view, double frameDistance = ObjectMarkingGeometry.FrameDistance, bool fresh = false) =>
            Project(candidate, view, frameDistance, fresh, null);

        // Projects the object with new measurements and returns what was decided on the way.
        internal FrameCheckNotes Check(SpatialCandidate candidate, PassView view, double frameDistance) {
            var notes = new FrameCheckNotes();
            Project(candidate, view, frameDistance, false, notes);
            return notes;
        }

        // The marker and frame of a group; null when the group is behind the camera or off the screen.
        internal MarkingShape GroupShape(GroupMarking marking, PassView view, bool showDetails = false) {
            var shape = new MarkingShape { Group = true };
            var anchor = view.ScreenAt(WorldSpace.Vector(marking.Marker));
            if (marking.Frame.HasValue) {
                anchor = ApplyVisibleFrame(shape, marking.Frame.Value, marking.Outline, view, marking.Marker);
            } else if (!view.InFront(anchor)) {
                return null;
            } else if (showDetails || marking.Shows == GroupShows.MarkerAndFrame) {
                ApplyMarkerFrame(shape, anchor);
            }
            return shape.WithMarkerAt(anchor);
        }

        ProjectedCandidate Project(SpatialCandidate candidate, PassView view, double frameDistance, bool fresh, FrameCheckNotes notes) {
            var unlimited = Double.IsPositiveInfinity(frameDistance);
            var quick = !fresh && notes == null && !unlimited;
            var projection = new Projection {
                Candidate = candidate,
                View = view,
                FrameDistance = frameDistance,
                Fresh = fresh,
                Notes = notes,
                Details = fresh || unlimited,
                Budgeted = pacing.Budgeted && quick
            };
            if (candidate.Points.Length == 0) return projection.Result(null);
            ground.FollowOrigin(view.Origin);
            projection.Far = quick && view.IsBeyond(view.SceneOf(candidate), MeasureRange);
            projection.Anchor = view.ScreenAtMap(candidate.Position);
            return projection.Result(ShapeOf(projection));
        }

        MarkingShape ShapeOf(Projection projection) {
            var candidate = projection.Candidate;
            var view = projection.View;
            var hasTrack = candidate.ControlPoints != null || HasPath(candidate);
            if (projection.Far && !hasTrack) {
                if (!view.InFront(projection.Anchor) || PassView.FarOffScreen(projection.Anchor)) return null;
            }
            var go = candidate.Choice.Handle as GameObject;
            if (go != null && TryProjectWhole(projection, go, out var whole)) return whole;
            var shape = new MarkingShape { Candidate = candidate };
            if (candidate.Observation != null && go != null && FrameObject(projection, go, shape, out var ended)) return ended;
            if (hasTrack) ProjectTrack(projection, shape);
            if (!view.InFront(projection.Anchor)) {
                if (!shape.HasRibbon) return null;
                projection.Anchor = RibbonStart(shape.Track, view.Camera.nearClipPlane);
            }
            return shape.WithMarkerAt(projection.Anchor);
        }

        static bool HasPath(SpatialCandidate candidate) => candidate.Path != null && candidate.Path.Length >= 2;

        // True when the object is placed as a whole group. Its shape is then the group's, or null while that is out of view.
        bool TryProjectWhole(Projection projection, GameObject root, out MarkingShape shape) {
            var candidate = projection.Candidate;
            var view = projection.View;
            shape = null;
            if (!placements.TryOf(candidate.Observation, projection.Budgeted, out var piece)) {
                shape = Postpone(projection, new MarkingShape { Candidate = candidate });
                return true;
            }
            if (piece == null) return false;
            if (projection.Far && !view.InFront(projection.Anchor)) return true;
            ObjectMarkingGroupPiece crossing = null;
            if (groups.TryCrossingOf(root, out var group)) {
                var eye = projection.Details ? (Vector3?)null : view.At;
                crossing = crossings.PieceOf(group, view.Origin, eye, projection.Budgeted);
            }
            var inScene = crossing ?? GroupPlacement.InScene(piece, root.transform, view.Origin);
            // A crossing's box keeps its whole footprint: its pads lie in the ballast.
            var cut = crossing != null ? null : (Func<double, double, double?>)ground.At;
            var marking = ObjectMarkingGeometry.GroupFrame(inScene, view.Eye, cut, view.Projection, view.View, projection.Details);
            shape = GroupShape(marking, view, projection.Details);
            if (shape != null) shape.Candidate = candidate;
            return true;
        }

        // Gives the shape the frame of its object. True when the projection ends here, with ended as its shape.
        bool FrameObject(Projection projection, GameObject go, MarkingShape shape, out MarkingShape ended) {
            var candidate = projection.Candidate;
            var view = projection.View;
            ended = null;
            ObjectGeometry geometry = null;
            var measuresAnew = projection.Fresh || projection.Notes != null;
            var holds = !measuresAnew && measurer.TryKept(candidate, go, view.Origin, out geometry);
            if (projection.Far) {
                if (!view.InFront(projection.Anchor) || shape.WithMarkerAt(projection.Anchor) == null) return true;
                if (!holds) {
                    // A far object that is not measured shows an icon only where its family is always invisible.
                    shape.Icon = HelperIcons.ForFamily(candidate.Observation.Family);
                    ended = shape;
                    return true;
                }
            }
            if (!holds) {
                if (projection.Budgeted && pacing.Exhausted) {
                    ended = Postpone(projection, shape);
                    return true;
                }
                // The geometry does not depend on the camera, so it is measured once and projected for each camera.
                geometry = projection.Fresh
                    ? measurer.Measure(candidate, go, view.Origin)
                    : measurer.MeasureAndKeep(candidate, go, view.Origin, projection.Notes);
            }
            if (geometry.Waits) pacing.Incomplete = true;
            projection.Waits = geometry.Waits;
            projection.Moves = geometry.Moves;
            var frame = ObjectMarkingGeometry.Frame(
                geometry.Piece, view.Eye, view.Projection, view.View, projection.Notes?.Decisions, projection.FrameDistance);
            projection.Frame = frame;
            if (projection.Notes != null) projection.Notes.Frame = frame;
            if (HelperMarkers.Shows(frame, geometry.Waits, geometry.Unseen)) {
                PlaceHelperMarker(projection, go, shape);
            } else {
                PlaceFrame(projection, shape, frame);
            }
            return false;
        }

        // The reading waits for a later pass; until then the candidate shows as a marker at its position.
        MarkingShape Postpone(Projection projection, MarkingShape shape) {
            pacing.Incomplete = true;
            projection.Waits = true;
            return projection.View.InFront(projection.Anchor) ? shape.WithMarkerAt(projection.Anchor) : null;
        }

        // An object with nothing visible to frame gets a helper marker: an icon at its pivot, framed by its colliders.
        void PlaceHelperMarker(Projection projection, GameObject go, MarkingShape shape) {
            var view = projection.View;
            if (projection.Budgeted && pacing.Exhausted && !colliders.Knows(go)) {
                pacing.Incomplete = true;
                projection.Waits = true;
                return;
            }
            var pivot = go.transform.position;
            var framing = colliders.Of(go);
            var helper = HelperMarkers.Mark(
                WorldSpace.Point(pivot), view.Eye, framing.Boxes(), view.Projection, view.View, projection.FrameDistance,
                WorldSpace.Basis(go.transform));
            shape.Icon = framing.Icon(projection.Candidate.Observation.Family);
            projection.Anchor = view.ScreenAt(pivot);
            if (!helper.Frame.HasValue) return;
            // The outline of the colliders is not clipped to the screen.
            var marker = WorldSpace.Point(pivot);
            projection.Anchor = ApplyVisibleFrame(shape, helper.Frame.Value, helper.Outline, view, marker, clipOutline: false);
        }

        static void PlaceFrame(Projection projection, MarkingShape shape, ObjectMarkingFrame frame) {
            var view = projection.View;
            if (frame.Frame.HasValue) {
                projection.Anchor = ApplyVisibleFrame(shape, frame.Frame.Value, frame.Outline, view, frame.Marker);
                return;
            }
            if (frame.Marker.HasValue) {
                var marker = view.ScreenAt(WorldSpace.Vector(frame.Marker.Value));
                if (view.InFront(marker)) {
                    projection.Anchor = marker;
                    if (projection.FramesMarker) ApplyMarkerFrame(shape, marker);
                    return;
                }
            }
            if (view.InFront(projection.Anchor) && projection.FramesMarker) ApplyMarkerFrame(shape, projection.Anchor);
        }

        void ProjectTrack(Projection projection, MarkingShape shape) {
            var candidate = projection.Candidate;
            var view = projection.View;
            ClipPoint Clip(WorldPoint mapPoint) => view.Projection(WorldSpace.Point(SceneCoordinates.ToScene(mapPoint, view.Origin)));
            if (candidate.ControlPoints != null) {
                var controls = candidate.ControlPoints
                    .Select(WorldSpace.Point)
                    .ToArray();
                shape.Track = WorldRibbonGeometry.ProjectCurve(controls, TrackRadius(), Clip, view.View, TrackMinimumRadius);
            }
            if (HasPath(candidate)) {
                var path = candidate.Path
                    .Select(WorldSpace.Point)
                    .ToArray();
                shape.Track = WorldRibbonGeometry.ProjectPath(path, StarterCutRule.CarHalfWidth, Clip, view.View, PathMinimumRadius);
            }
        }

        // The radius within which the game snaps a click to a track, read once.
        float TrackRadius() {
            if (trackRadius != 0) return trackRadius;
            trackRadius = MapEditorAccess.TrackClickSnapRadius();
            if (Single.IsNaN(trackRadius) || Single.IsInfinity(trackRadius) || trackRadius <= 0) {
                var message = $"The game returned an invalid track selection radius. Include the Player log. {PatcherLog.ReportToAuthor}";
                throw new InvalidOperationException(message);
            }
            return trackRadius;
        }

        // A track whose position is out of view is marked where its ribbon starts on the screen.
        static Vector3 RibbonStart(ProjectedWorldRibbon track, float depth) {
            var triangle = track.Ribbon[0];
            var x = (triangle.A.X + triangle.B.X + triangle.C.X) / 3;
            var y = (triangle.A.Y + triangle.B.Y + triangle.C.Y) / 3;
            return new Vector3((float)x, (float)y, depth);
        }

        // Frames the shape and returns where its marker goes.
        static Vector3 ApplyVisibleFrame(
            MarkingShape shape, ScreenRect frame, IReadOnlyList<ScreenPoint> outline, PassView view, WorldPoint? marker,
            bool clipOutline = true) {
            var rect = WorldSpace.ToUnityRect(ObjectMarkingGeometry.VisibleFrame(frame));
            shape.Objects.Add(rect);
            shape.Outline = clipOutline ? ObjectMarkingGeometry.VisibleOutline(outline) : outline;
            return MarkerOn(view, marker, rect);
        }

        // The marker lies at its projected point while that is in front of the camera, and otherwise in the middle of the frame.
        static Vector3 MarkerOn(PassView view, WorldPoint? marker, Rect rect) {
            var point = marker.HasValue ? view.ScreenAt(WorldSpace.Vector(marker.Value)) : Vector3.zero;
            var inFront = marker.HasValue && view.InFront(point);
            var at = ObjectMarkingGeometry.MarkerScreen(inFront, point.x, point.y, WorldSpace.ToScreenRect(rect));
            return new Vector3((float)at.X, (float)at.Y, inFront ? point.z : view.Camera.nearClipPlane);
        }

        // An object without a frame gets a frame around its marker.
        static void ApplyMarkerFrame(MarkingShape shape, Vector3 anchor) {
            shape.Outline = ObjectMarkingGeometry.MarkerOutline(anchor.x, anchor.y);
            var half = (float)(ObjectMarkingGeometry.MarkerSize / 2 + ObjectMarkingGeometry.MarkerMargin);
            shape.Objects.Add(new Rect(anchor.x - half, anchor.y - half, 2 * half, 2 * half));
        }
    }
}
