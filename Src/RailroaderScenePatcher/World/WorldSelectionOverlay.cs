// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What a frame marks of the inspected object besides the candidates. Source is the inspected object;
    // IsSelectionSource says it is the source of the pending selection. The relations belong to the inspected object.
    internal sealed class InspectedMarks {
        internal InspectedMarks(
            SpatialCandidate source, bool isSelectionSource, SpatialCandidate trackPoint, IReadOnlyList<SpatialCandidate> ends,
            SpatialCandidate confirmed, SpatialCandidate followed, IReadOnlyList<SpatialCandidate> bound, bool quietBound,
            SpatialCandidate entered, CoverageRoutes routes) {
            Source = source;
            IsSelectionSource = isSelectionSource;
            TrackPoint = trackPoint;
            Ends = ends;
            Confirmed = confirmed;
            Followed = followed;
            Bound = bound;
            QuietBound = quietBound;
            Entered = entered;
            Routes = routes;
        }
        internal SpatialCandidate Source { get; }
        internal bool IsSelectionSource { get; }
        internal SpatialCandidate TrackPoint { get; }
        internal IReadOnlyList<SpatialCandidate> Ends { get; }
        internal SpatialCandidate Confirmed { get; }
        internal SpatialCandidate Followed { get; }
        internal IReadOnlyList<SpatialCandidate> Bound { get; }
        // Bound relations show their labels only under the pointer.
        internal bool QuietBound { get; }
        internal SpatialCandidate Entered { get; }
        internal CoverageRoutes Routes { get; }
    }

    internal readonly struct OverlayPick {
        internal OverlayPick(SelectionCandidate[] choices, bool listRow = false, bool isCrossingSetup = false) {
            Choices = choices;
            ListRow = listRow;
            IsCrossingSetup = isCrossingSetup;
        }
        internal SelectionCandidate[] Choices { get; }
        // The click took a row of the open choice list.
        internal bool ListRow { get; }
        internal bool IsCrossingSetup { get; }
    }

    // Marks in the world what can be selected and what the inspected object relates to. Draw paints the screen shapes
    // of a pass on the overlay canvas and Pick tests a click against the same shapes, labels and track ribbons included.
    internal sealed class WorldSelectionOverlay {
        const int PruneFrames = 600;
        static readonly SelectionCandidate[] Nothing = new SelectionCandidate[0];
        static readonly OverlayLayerId[] Layers = {
            OverlayLayerId.Ribbons, OverlayLayerId.Frames, OverlayLayerId.HelperIcons, OverlayLayerId.Markers, OverlayLayerId.Labels,
            OverlayLayerId.ChoiceList
        };

        readonly ReadPacing pacing = new ReadPacing();
        readonly GroundSurface ground;
        readonly ObjectRenderers renderers;
        readonly ObjectPiles piles = new ObjectPiles();
        readonly HelperColliders colliders = new HelperColliders();
        readonly RendererKinds kinds;
        readonly ObjectMeasurer measurer;
        readonly PlacementPieces placements;
        readonly InventoryGroups groups;
        readonly CrossingFrames crossings;
        readonly ShapeProjector projector;
        readonly SceneProjector scenes;
        readonly FrameChecks frameChecks;
        readonly MarkingPainter painter = new MarkingPainter();
        // The shapes whose labels the last frame placed. The pointer is tested against them.
        readonly List<MarkingShape> labels = new List<MarkingShape>();
        // The object the last frame showed as inspected. Pick lays the groups out as that frame did, so the inspected
        // object keeps its own marker inside a collapsed group.
        SpatialCandidate inspected;
        int prunedAt;

        internal WorldSelectionOverlay(
            Func<IReadOnlyList<SceneObservation>> inventorySnapshot, Func<SceneObservation, ObjectMarkingGroupPiece> groupPiece,
            Func<GameObject, bool> isInventoryObject) {
            var inventory = new InventorySource(inventorySnapshot, groupPiece, isInventoryObject);
            ground = new GroundSurface(pacing, inventory);
            renderers = new ObjectRenderers(pacing, inventory);
            kinds = new RendererKinds(pacing);
            measurer = new ObjectMeasurer(pacing, renderers, piles, kinds, ground);
            placements = new PlacementPieces(pacing, inventory);
            groups = new InventoryGroups(inventory);
            crossings = new CrossingFrames(pacing, measurer);
            projector = new ShapeProjector(pacing, ground, measurer, colliders, placements, groups, crossings);
            var layouts = new GroupLayouts(pacing, ground, placements, groups, crossings, projector);
            scenes = new SceneProjector(pacing, inventory, groups, placements, projector, layouts);
            frameChecks = new FrameChecks(projector, kinds);
        }

        internal ChoiceListPlacement ChoiceList { get; } = new ChoiceListPlacement();

        internal static void Hide(OverlayCanvas canvas) {
            foreach (var id in Layers) {
                canvas.Layer(id).Hide();
            }
        }

        internal void Draw(
            SpatialCandidate[] candidates, PendingSelection pending, InspectedMarks marked, PassView view, IReadOnlyList<Rect> uiBounds,
            OverlayCanvas canvas) {
            var source = marked.Source;
            inspected = source;
            Prune();
            pacing.Begin(budgeted: true);
            // The hover is read from the labels of the frame before, which this frame then places anew.
            var hover = HoverOf(pending, uiBounds);
            labels.Clear();
            var scene = scenes.Current(candidates, view, pending?.Candidate, source);
            Unmark(scene);
            var pointed = pending == null || hover.BlocksWorld ? null : scene.Under(hover.Pointer, view);
            var under = pointed?.HoveredObjects ?? Array.Empty<int>();

            var marks = new FrameMarks(projector, view, hover);
            marks.AddCandidates(scene, pending, under);
            marks.AddGroups(scene, pending, pointed?.Groups);
            marks.AddInspected(source, marked.IsSelectionSource);
            marks.AddTrackPoint(marked.TrackPoint);
            marks.AddEnds(marked.Ends);
            marks.AddRelation(marked.Confirmed, "Confirmed choice: ");
            if (CommandBand.ShowsCurrentRelations(marked.Confirmed != null)) {
                marks.AddRelation(marked.Followed, "Follows: ");
                foreach (var relation in marked.Bound ?? Array.Empty<SpatialCandidate>()) {
                    marks.AddRelation(relation, "Bound: ", marked.QuietBound);
                }
            }
            marks.AddRelation(marked.Entered, "Entered segment: ");

            var shapes = marks.Shapes;
            var zones = LabelPlacement.VisibleWorld(uiBounds);
            var listed = shapes
                .Where(shape => shape.Listed)
                .OrderBy(shape => pending.Number(shape.Candidate.Choice))
                .ToArray();
            PlaceLabels(shapes, uiBounds, zones, canvas);
            painter.Paint(shapes, labels, canvas, marked.Routes, view);
            ChoiceList.Show(listed, zones, canvas, view, hover.Pointer, hovering: !hover.OverUi);
            frameChecks.Run(candidates, under, pending, source, scenes.ViewKey, view);
        }

        // The candidates a click at the pointer selects. uiBounds are read at the click, because native windows can move
        // between a repaint and the click.
        internal OverlayPick Pick(
            SpatialCandidate[] candidates, PassView view, Vector2 pointer, IReadOnlyList<Rect> uiBounds,
            SelectionCandidate chosen = null, bool choiceListOpen = false) {
            pacing.Begin(budgeted: false);
            if (uiBounds.Any(covered => covered.Contains(pointer))) return new OverlayPick(Nothing);
            if (choiceListOpen && ChoiceList.Bounds.Contains(pointer)) {
                var row = ChoiceList.RowAt(pointer);
                return row == null ? new OverlayPick(Nothing) : new OverlayPick(ChoicesOf(candidates, new[] { row }), listRow: true);
            }
            var labelHits = labels
                .Where(label => label.Candidate != null && label.Label.Contains(pointer))
                .ToArray();
            var scene = scenes.Project(candidates, view, chosen, inspected);
            // A square marker that shows takes the click before the label of another object.
            var onLabel = labelHits.Length != 0 && !CommandBand.MarkerBeforeLabel(scene.ShowsMarkerAt(pointer, view));
            if (onLabel) return new OverlayPick(ChoicesOf(candidates, labelHits));
            var result = scene.Under(pointer, view);
            var choices = result.Objects
                .Select(index => candidates[index].Choice)
                .ToArray();
            return new OverlayPick(choices, isCrossingSetup: result.IsCrossingSetup);
        }

        // The middle of what the gold frame encloses, in the scene; null when the object has no measured geometry.
        // Focus uses it, because a pivot can lie hundreds of metres from what the object draws.
        // This runs outside a pass, so a reading is made or postponed as the last pass left the pacing.
        internal Vector3? FrameMiddle(SpatialCandidate candidate, Vector3 origin) {
            if (candidate?.Observation == null || candidate.Points.Length == 0) return null;
            if (!(candidate.Choice.Handle is GameObject go) || go == null) return null;
            if (!placements.TryOf(candidate.Observation, false, out var groupPiece)) return null;
            if (groupPiece != null) {
                var crossing = groups.TryCrossingOf(go, out var group) ? crossings.PieceOf(group, origin, null, false) : null;
                var inScene = crossing ?? GroupPlacement.InScene(groupPiece, go.transform, origin);
                return inScene?.Box == null ? (Vector3?)null : WorldSpace.Vector(inScene.Center);
            }
            var geometry = measurer.Measure(candidate, go, origin);
            if (geometry.Waits || geometry.Piece.Boxes == null) return null;
            var middle = geometry.Piece.Uncut();
            return middle.HasValue ? WorldSpace.Vector(middle.Value) : (Vector3?)null;
        }

        // The inspector read a new piece for the group of this object.
        internal void ForgetGroupPiece(object handle) {
            placements.Forget(handle);
            scenes.Forget();
        }

        // The scene or the terrain changed: what was read from them no longer holds.
        internal void ClearSurface() {
            ground.Clear();
            renderers.Clear();
            colliders.Clear();
            piles.Clear();
            groups.Forget();
            ForgetGeometry();
        }

        internal void Release() {
            frameChecks.Clear();
            measurer.Release();
            ClearInteraction();
            kinds.Clear();
            ground.Clear();
            renderers.Clear();
            colliders.Clear();
            ForgetGeometry();
        }

        internal void ClearInteraction() {
            inspected = null;
            labels.Clear();
            ChoiceList.Reset();
        }

        void ForgetGeometry() {
            measurer.Forget();
            kinds.ForgetLods();
            placements.Clear();
            scenes.Forget();
        }

        // Drops what the caches keep for destroyed objects, once every PruneFrames frames.
        void Prune() {
            if (prunedAt == 0) {
                prunedAt = Time.frameCount;
                return;
            }
            if (Time.frameCount - prunedAt < PruneFrames) return;
            prunedAt = Time.frameCount;
            renderers.Prune();
            colliders.Prune();
            piles.Prune();
            kinds.Prune();
            measurer.Prune();
        }

        PointerHover HoverOf(PendingSelection pending, IReadOnlyList<Rect> uiBounds) {
            // The pointer in the screen coordinates of a click in the world.
            var mouse = Input.mousePosition;
            var pointer = new Vector2(mouse.x, Screen.height - mouse.y);
            var overUi = uiBounds.Any(covered => covered.Contains(pointer));
            var overChoiceList = pending?.ListOpen == true && ChoiceList.Bounds.Contains(pointer);
            return new PointerHover(pointer, overUi, overChoiceList, LabelAt(pointer, overUi, overChoiceList));
        }

        MarkingShape LabelAt(Vector2 pointer, bool overUi, bool overChoiceList) {
            if (overUi) return null;
            if (overChoiceList) return ChoiceList.RowAt(pointer);
            // The label of a group marker has no candidate; the pointer over it still hovers the group.
            return labels.FirstOrDefault(label => label.Candidate != null && label.Label.Contains(pointer));
        }

        static void Unmark(ProjectedScene scene) {
            foreach (var shape in scene.Shapes) {
                shape?.Unmark();
            }
            foreach (var group in scene.Groups.Shown) {
                group.Shape?.Unmark();
            }
        }

        void PlaceLabels(List<MarkingShape> shapes, IReadOnlyList<Rect> uiBounds, List<Rect> zones, OverlayCanvas canvas) {
            foreach (var shape in shapes.Where(s => s.Text != null && !s.Listed)) {
                shape.Label = LabelPlacement.Place(shape, shapes, labels, uiBounds, zones, canvas);
                if (shape.Label.width > 0) labels.Add(shape);
            }
        }

        static SelectionCandidate[] ChoicesOf(SpatialCandidate[] candidates, MarkingShape[] shapes) =>
            candidates
                .Where(candidate => shapes.Any(shape => shape.Candidate.Choice.Matches(candidate.Choice)))
                .Select(candidate => candidate.Choice)
                .ToArray();
    }
}
