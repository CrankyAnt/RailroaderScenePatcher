// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;

namespace RailroaderScenePatcher.World {
    // A group that shows its own marker in this pass.
    internal sealed class ShownGroup {
        // Candidate indices of the offered objects of the group.
        internal int[] Members;
        // The members that keep their own marker and frame, because they are chosen or inspected.
        internal int[] Own;
        // Candidate index of the object a choice from the group starts at; -1 without one.
        internal int ChoiceRoot;
        internal GroupShows Shows;
        internal MarkingShape Shape;
        internal ComplexKind Kind;
        internal string Text;
    }

    // Which candidates a pass shows by themselves and which behind the marker of their group.
    internal sealed class GroupLayout {
        internal GroupLayout(int candidates) {
            Hidden = new bool[candidates];
            Absent = new bool[candidates];
        }

        internal ShownGroup[] Shown = new ShownGroup[0];
        // The candidate shows no marker or frame of its own; a hovered row of the choice list still reveals it.
        internal readonly bool[] Hidden;
        // The candidate takes no clicks either; only its group or its parts do.
        internal readonly bool[] Absent;
        // Chosen and inspected members of a group that shows beyond the frame distance of a single object.
        internal readonly List<int> OwnAtGroupDistance = new List<int>();
        // Groups left out of this layout because their placement piece was not read in time.
        internal readonly List<SceneObservation> WaitingPieces = new List<SceneObservation>();
        // A group was left out because the frames of its parts were not read in time.
        internal bool PostponedParts;

        internal void Remove(int candidate) {
            Hidden[candidate] = true;
            Absent[candidate] = true;
        }
    }

    // Lays out the groups for one pass, from the camera distance of each group. A chosen or inspected candidate always
    // keeps its own marker and frame.
    internal sealed class GroupLayouts {
        // A group farther than this that has nothing on the screen is not laid out.
        const float OutOfSightRange = 750f;

        readonly ReadPacing pacing;
        readonly GroundSurface ground;
        readonly PlacementPieces placements;
        readonly InventoryGroups groups;
        readonly CrossingFrames crossings;
        readonly ShapeProjector projector;

        // What one layout is made from.
        sealed class Pass {
            internal SpatialCandidate[] Candidates;
            internal MarkingShape[] Shapes;
            internal ObjectMarkingFrame[] Frames;
            internal PassView View;
            internal SelectionCandidate Chosen;
            internal SpatialCandidate Inspected;
            internal GroupLayout Layout;
            internal readonly List<ShownGroup> Shown = new List<ShownGroup>();

            internal bool IsChosen(int candidate) => Candidates[candidate].Is(Chosen);
            internal bool IsInspected(int candidate) => Inspected != null && Candidates[candidate].Is(Inspected.Choice);
            internal bool KeepsOwn(int candidate) => IsChosen(candidate) || IsInspected(candidate);

            internal bool ShowsOwn(GroupShows group, int candidate, bool standsForGroup) =>
                ComplexDisplay.ShowsOwn(group, IsChosen(candidate), IsInspected(candidate), standsForGroup);
        }

        internal GroupLayouts(
            ReadPacing pacing, GroundSurface ground, PlacementPieces placements, InventoryGroups groups, CrossingFrames crossings,
            ShapeProjector projector) {
            this.pacing = pacing;
            this.ground = ground;
            this.placements = placements;
            this.groups = groups;
            this.crossings = crossings;
            this.projector = projector;
        }

        // shapes and frames hold what the pass projected for each candidate.
        internal GroupLayout Build(
            SpatialCandidate[] candidates, MarkingShape[] shapes, ObjectMarkingFrame[] frames, PassView view, SelectionCandidate chosen,
            SpatialCandidate inspected) {
            var layout = new GroupLayout(candidates.Length);
            for (var i = 0; i < candidates.Length; i++) {
                if (NativeSceneObjects.OfferedOnlyByGroup(candidates[i].Observation) && !candidates[i].Is(chosen)) layout.Remove(i);
            }
            var built = groups.Of(candidates);
            if (built.Length == 0) return layout;
            var map = groups.MappedTo(candidates);
            var pass = new Pass {
                Candidates = candidates,
                Shapes = shapes,
                Frames = frames,
                View = view,
                Chosen = chosen,
                Inspected = inspected,
                Layout = layout
            };
            for (var g = 0; g < built.Length; g++) {
                Place(pass, built[g], map[g]);
            }
            layout.Shown = pass.Shown.ToArray();
            return layout;
        }

        // indices holds, for each object of the group, its index among the candidates; -1 when it is not offered.
        void Place(Pass pass, InventoryGroup group, int[] indices) {
            if (!OffersListedObject(group, indices)) return;
            var members = Offered(indices);
            var keepsOwn = Array.Exists(members, pass.KeepsOwn);
            if (!keepsOwn && OutOfSight(pass, group, members)) return;
            if (!TryPieceOf(pass, group, indices, out var piece, out var isCrossingBox)) return;
            var view = pass.View;
            // A crossing's box keeps its whole footprint: its pads lie in the ballast, where a cut at the ground would
            // take pieces out of it.
            var cut = isCrossingBox ? null : (Func<double, double, double?>)ground.At;
            var marking = GroupMarkingGeometry.GroupFrame(piece, view.Eye, cut, view.Projection, view.View);
            // Objects that lie spread out, such as trackside signs, stay ungrouped.
            if (marking.Spread) return;
            var stands = StandsFor(group, indices, members);
            if (marking.Shows == GroupShows.Objects) {
                // Within group distance the object that stands for the group makes way for its parts.
                if (stands >= 0 && !pass.ShowsOwn(marking.Shows, stands, true)) pass.Layout.Remove(stands);
                return;
            }
            var own = keepsOwn ? Array.FindAll(members, pass.KeepsOwn) : Array.Empty<int>();
            foreach (var m in members) {
                pass.Layout.Hidden[m] = !pass.ShowsOwn(marking.Shows, m, m == stands);
            }
            var framesOwnBeyondObjects = ComplexDisplay.OwnFrameDistance(marking.Shows) > ObjectMarkingGeometry.FrameDistance;
            if (own.Length != 0 && framesOwnBeyondObjects) pass.Layout.OwnAtGroupDistance.AddRange(own);
            pass.Shown.Add(new ShownGroup {
                Members = members,
                Own = own,
                ChoiceRoot = group.ChoiceRoot < 0 ? -1 : indices[group.ChoiceRoot],
                Shows = marking.Shows,
                Shape = projector.GroupShape(marking, view),
                Kind = group.Kind,
                Text = MarkerText(group)
            });
        }

        static bool OffersListedObject(InventoryGroup group, int[] indices) {
            for (var k = 0; k < indices.Length; k++) {
                if (indices[k] >= 0 && group.Listed[k]) return true;
            }
            return false;
        }

        static int[] Offered(int[] indices) => Array.FindAll(indices, index => index >= 0);

        // A distant group whose root is off the screen can't appear, unless one of its members was projected.
        static bool OutOfSight(Pass pass, InventoryGroup group, int[] members) {
            var root = group.Root;
            if (root == null || Array.Exists(members, m => pass.Shapes[m] != null)) return false;
            var view = pass.View;
            var position = root.transform.position;
            if (!view.IsBeyond(position, OutOfSightRange)) return false;
            var onScreen = view.ScreenAt(position);
            return !view.InFront(onScreen) || PassView.FarOffScreen(onScreen);
        }

        // The box the group shows from a distance. False when a reading it needs was postponed: the layout then leaves
        // the group out and a later pass lays it out.
        bool TryPieceOf(Pass pass, InventoryGroup group, int[] indices, out ObjectMarkingGroupPiece piece, out bool isCrossingBox) {
            var view = pass.View;
            piece = group.IsCrossing ? crossings.PieceOf(group, view.Origin, view.At, pacing.Budgeted) : null;
            isCrossingBox = piece != null;
            if (isCrossingBox) return true;
            var root = group.Root;
            if (group.PlacementTarget != null && root != null) {
                if (!placements.TryOf(group.PlacementTarget, pacing.Budgeted, out var placed)) {
                    pacing.Incomplete = true;
                    pass.Layout.WaitingPieces.Add(group.PlacementTarget);
                    return false;
                }
                if (placed != null) {
                    piece = GroupPlacement.InScene(placed, root.transform, view.Origin);
                    return true;
                }
            }
            return TryPartsPiece(pass, group, indices, out piece);
        }

        // A group that is not placed as a whole takes its box from the frames of its listed parts.
        bool TryPartsPiece(Pass pass, InventoryGroup group, int[] indices, out ObjectMarkingGroupPiece piece) {
            piece = group.PartsPiece;
            if (pacing.Postpones && piece == null) {
                pacing.Incomplete = true;
                pass.Layout.PostponedParts = true;
                return false;
            }
            var objects = group.Objects;
            var frames = new ObjectMarkingFrame[objects.Length];
            for (var k = 0; k < objects.Length; k++) {
                frames[k] = PartFrame(pass, group, indices, k);
            }
            var anchors = new WorldPoint[objects.Length];
            for (var k = 0; k < objects.Length; k++) {
                anchors[k] = WorldSpace.Point(WorldSpace.LivePosition(objects[k], pass.View.Origin));
            }
            var root = group.Root;
            var orientation = root != null ? WorldSpace.Basis(root.transform) : (WorldBasis?)null;
            if (piece == null || !piece.Holds(anchors, frames, orientation, group.Listed)) {
                piece = GroupMarkingGeometry.GroupPieceOf(anchors, frames, orientation, group.Listed);
                group.PartsPiece = piece;
            }
            return true;
        }

        // The frame of an offered part is the one the pass projected; a listed part that is not offered is projected here.
        ObjectMarkingFrame PartFrame(Pass pass, InventoryGroup group, int[] indices, int part) {
            if (indices[part] >= 0) return pass.Frames[indices[part]];
            return group.Listed[part] ? projector.Project(group.Objects[part], pass.View).Frame : null;
        }

        // The candidate that stands for the group, which near the group shows only its parts; -1 without one.
        static int StandsFor(InventoryGroup group, int[] indices, int[] members) {
            var stands = group.Stands < 0 ? -1 : indices[group.Stands];
            // A crossing controller stands for its crossing as a top scene object stands for its group.
            var controller = group.IsCrossing ? group.ChoiceRoot : -1;
            if (stands < 0 && controller >= 0 && group.Listed[controller]) stands = indices[controller];
            // An object offered without its parts is an object like any other.
            return ComplexDisplay.RootStands(stands, members) ? stands : -1;
        }

        static string MarkerText(InventoryGroup group) {
            var root = group.Root;
            var top = group.Stands < 0 ? null : group.Objects[group.Stands].Observation;
            var name = top?.DisplayName ?? (root != null ? root.name : null);
            var trackSide = CommandBand.TrackSide(group.Kind, top?.Category, top?.Bridge ?? BridgeKind.None);
            return CommandBand.GroupMarkerText(name, trackSide);
        }
    }
}
