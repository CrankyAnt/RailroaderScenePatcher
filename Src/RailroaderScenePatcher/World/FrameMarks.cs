// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What the pointer is over in one frame, apart from the world itself. Read from the marks of the frame before,
    // before the new frame marks its shapes again.
    internal sealed class PointerHover {
        internal PointerHover(Vector2 pointer, bool overUi, bool overChoiceList, MarkingShape label) {
            Pointer = pointer;
            OverUi = overUi;
            OverChoiceList = overChoiceList;
            OverLabel = label != null;
            LabelChoice = label?.Candidate.Choice;
            IsListRow = label != null && label.Listed;
        }

        internal Vector2 Pointer { get; }
        // Native UI covers the world under the pointer.
        internal bool OverUi { get; }
        // The pointer is inside the open choice list.
        internal bool OverChoiceList { get; }
        // The pointer is over a label, or over a row of the choice list.
        internal bool OverLabel { get; }
        internal SelectionCandidate LabelChoice { get; }
        internal bool IsListRow { get; }
        // Something lies between the pointer and the world.
        internal bool BlocksWorld => OverUi || OverChoiceList || OverLabel;
    }

    // Collects the shapes one frame shows and decides how each shows: its colour, its label text and its emphasis.
    // The world palette comes from CommandBand: gold for what is inspected, blue for candidates, green for relations.
    internal sealed class FrameMarks {
        static readonly Color Gold = Tone(CommandBand.WorldMark.Inspected);

        readonly ShapeProjector projector;
        readonly PassView view;
        readonly PointerHover hover;

        internal FrameMarks(ShapeProjector projector, PassView view, PointerHover hover) {
            this.projector = projector;
            this.view = view;
            this.hover = hover;
        }

        internal List<MarkingShape> Shapes { get; } = new List<MarkingShape>();

        // under holds the candidates the pointer is over in the world.
        internal void AddCandidates(ProjectedScene scene, PendingSelection pending, IReadOnlyList<int> under) {
            var listOpen = pending?.ListOpen == true;
            var offerLabels = listOpen ? OfferLabels(pending) : null;
            for (var index = 0; index < scene.Candidates.Length; index++) {
                var candidate = scene.Candidates[index];
                var choice = candidate.Choice;
                var inOffers = pending != null && pending.Offers.Contains(choice);
                var chosen = pending != null && ReferenceEquals(choice, pending.Candidate);
                var listed = inOffers && listOpen;
                var rowHovered = inOffers && IsRowHovered(pending, choice, chosen, listOpen);
                var shape = scene.Shapes[index];
                if (scene.Groups.Hidden[index]) {
                    if (!listed) continue;
                    // Hovering a row of the choice list reveals the own frame of a member its group hides.
                    shape = rowHovered ? projector.Project(candidate, view, Double.PositiveInfinity).Shape : null;
                }
                // A row of the open choice list stays, even when the camera pans its marker off the screen.
                if (shape == null && listed) shape = new MarkingShape { Candidate = candidate };
                if (shape == null) continue;
                var hovered = under.Contains(index) || rowHovered;
                shape.Color = Tone(CommandBand.CandidateMark(chosen, hovered));
                shape.Detailed = chosen || hovered;
                shape.Listed = listed;
                shape.Strong = rowHovered;
                if (listed) {
                    shape.Text = $"{pending.Number(choice)}  {RowText(candidate, offerLabels)}";
                } else if (inOffers && chosen) {
                    shape.Text = $"Candidate: {NameAndKind(candidate)}";
                }
                // A scene object always shows its marker; a track only within range, or when hovered or listed.
                if (shape.Listed || shape.Detailed || shape.IsMarked(view)) Shapes.Add(shape);
            }
        }

        // The marker of a collapsed group turns blue under the pointer, and stays plain blue while its choice list is open.
        internal void AddGroups(ProjectedScene scene, PendingSelection pending, IReadOnlyList<int> hoveredGroups) {
            var layout = scene.Groups;
            var listOpen = pending?.ListOpen == true;
            for (var index = 0; index < layout.Shown.Length; index++) {
                var group = layout.Shown[index];
                if (group.Shape == null) continue;
                bool IsOfferedFromGroup(int member) => layout.Hidden[member] && pending.Offers.Contains(scene.Candidates[member].Choice);
                var hovered = hoveredGroups != null && hoveredGroups.Contains(index);
                var open = listOpen && group.Members.Any(IsOfferedFromGroup);
                group.Shape.Color = Tone(CommandBand.CandidateMark(open && !hovered, hovered));
                group.Shape.Detailed = open || hovered;
                group.Shape.Text = hovered && !open ? group.Text : null;
                Shapes.Add(group.Shape);
            }
        }

        // The inspected object keeps its frame at any distance and whatever is culled. It gets no label of its own, so
        // no label covers the gizmo; the panel shows its name. Only the source of a selection is named, on the label it
        // has as a candidate.
        internal void AddInspected(SpatialCandidate inspected, bool isSelectionSource) {
            if (inspected == null || inspected.Points.Length == 0) return;
            var labelled = LabelledFor(inspected);
            // While the gizmo shows, the object is measured anew in each frame, so its frame follows the drag.
            var shape = projector.Project(inspected, view, Double.PositiveInfinity, fresh: GizmoController.IsShown).Shape;
            if (labelled != null) {
                if (isSelectionSource) labelled.Text = $"Inspected: {NameOf(inspected)}";
                return;
            }
            AddGold(shape, null);
        }

        // The track point of the inspected object, or the front of its car cut when the point comes with a path.
        internal void AddTrackPoint(SpatialCandidate trackPoint) {
            if (trackPoint == null) return;
            var isCut = trackPoint.Path != null;
            var shape = projector.Project(trackPoint, view).Shape;
            if (shape != null) shape.LabelClearsTrack = isCut;
            var prefix = isCut ? "Front of the car cut: " : "Track point: ";
            AddGold(shape, prefix + Short(trackPoint.Choice.Label));
        }

        internal void AddEnds(IReadOnlyList<SpatialCandidate> ends) {
            if (ends == null) return;
            foreach (var end in ends) {
                AddGold(projector.Project(end, view, Double.PositiveInfinity).Shape, end.Choice.Label);
            }
        }

        // An object the inspected one relates to. A quiet relation shows its label only under the pointer.
        internal void AddRelation(SpatialCandidate relation, string prefix, bool quiet = false) {
            if (relation == null || relation.Points.Length == 0 || LabelledFor(relation) != null) return;
            var shape = projector.Project(relation, view).Shape;
            if (shape == null) return;
            var hovered = shape.Contains(hover.Pointer);
            shape.Color = Tone(CommandBand.RelationMark(hovered));
            shape.Detailed = true;
            shape.Text = !quiet || hovered ? prefix + NameOf(relation) : null;
            Shapes.Add(shape);
        }

        bool IsRowHovered(PendingSelection pending, SelectionCandidate choice, bool chosen, bool listOpen) {
            var highlightedInPanel = hover.OverUi && ReferenceEquals(choice, pending.Highlight);
            var underPointer = ReferenceEquals(choice, hover.LabelChoice) && (chosen || (listOpen && hover.IsListRow));
            return highlightedInPanel || underPointer;
        }

        // The shape that already carries a label for the same object.
        MarkingShape LabelledFor(SpatialCandidate candidate) {
            bool IsFor(MarkingShape shape) => shape.Candidate != null && shape.Candidate.Choice.Matches(candidate.Choice);
            return Shapes.FirstOrDefault(shape => shape.Text != null && IsFor(shape));
        }

        void AddGold(MarkingShape shape, string text) {
            if (shape == null) return;
            shape.Color = Gold;
            shape.Detailed = true;
            if (text != null) shape.Text = text;
            Shapes.Add(shape);
        }

        static Color Tone(CommandBand.WorldMark mark) {
            var c = CommandBand.WorldColor(mark);
            return new Color(c[0], c[1], c[2]);
        }

        static string[] OfferLabels(PendingSelection pending) =>
            pending.Offers
                .Select(offer => offer.Label)
                .ToArray();

        static string RowText(SpatialCandidate candidate, IEnumerable<string> offerLabels) =>
            CommandBand.ChoiceLabel(candidate.Choice.Label, offerLabels, length: null, observation: candidate.Observation);

        static string NameOf(SpatialCandidate candidate) => Short(candidate.Observation?.DisplayName ?? candidate.Choice.Label);

        // The name with the object's kind in the inspector's words, so a candidate reads as what it is before Confirm.
        static string NameAndKind(SpatialCandidate candidate) {
            var observation = candidate.Observation;
            return observation == null ? NameOf(candidate) : $"{NameOf(candidate)} ({CommandBand.ShownFamily(observation)})";
        }

        // The last part of a label: without the text up to its first colon and without the path before its last slash.
        static string Short(string label) {
            var text = label ?? "";
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            if (colon >= 0) text = text.Substring(colon + 2);
            var slash = text.LastIndexOf('/');
            return slash >= 0 ? text.Substring(slash + 1) : text;
        }
    }
}
