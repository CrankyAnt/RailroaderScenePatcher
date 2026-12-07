// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Every candidate and group as one pass projected them. Draw paints these shapes and Pick tests the pointer against
    // them, so a click lands on what the player sees.
    internal sealed class ProjectedScene {
        static readonly PickTarget NoTarget = new PickTarget(0, 0, false, false);

        internal ProjectedScene(SpatialCandidate[] candidates) {
            Candidates = candidates;
            Shapes = new MarkingShape[candidates.Length];
            Frames = new ObjectMarkingFrame[candidates.Length];
        }

        internal SpatialCandidate[] Candidates { get; }
        // The shape of each candidate; null for a candidate that is out of view or only offered through its group.
        internal MarkingShape[] Shapes { get; }
        internal ObjectMarkingFrame[] Frames { get; }
        internal GroupLayout Groups;
        // Candidates with moving parts, which every pass that reuses the scene projects again.
        internal readonly List<int> Moving = new List<int>();
        // Candidates with a postponed reading, which later passes project again until the reading is made.
        internal readonly List<int> Waiting = new List<int>();

        // Whether a square marker that the scene shows lies under the pointer.
        internal bool ShowsMarkerAt(Vector2 pointer, PassView view) {
            for (var i = 0; i < Shapes.Length; i++) {
                var shape = Shapes[i];
                var shown = shape != null && !Groups.Hidden[i] && shape.IsMarked(view);
                if (shown && shape.Marker.Contains(pointer)) return true;
            }
            return Groups.Shown.Any(group => group.Shape != null && group.Shape.Marker.Contains(pointer));
        }

        // The candidates and groups under the pointer.
        internal WorldPickResult Under(Vector2 pointer, PassView view) {
            var targets = new PickTarget[Shapes.Length];
            for (var i = 0; i < Shapes.Length; i++) {
                // An object that stands for a nearby group takes no clicks, so only its parts do.
                var shape = Groups.Absent[i] ? null : Shapes[i];
                targets[i] = shape == null ? NoTarget : Target(shape, shape.IsMarked(view), pointer);
            }
            var groups = Groups.Shown
                .Select(group => new PickGroup(GroupTarget(group, pointer), group.Members, group.Own, group.Kind, group.ChoiceRoot))
                .ToArray();
            return WorldPick.Resolve(pointer.x, pointer.y, targets, groups);
        }

        static PickTarget GroupTarget(ShownGroup group, Vector2 pointer) =>
            group.Shape == null ? NoTarget : Target(group.Shape, true, pointer);

        static PickTarget Target(MarkingShape shape, bool marked, Vector2 pointer) {
            var centre = shape.Marker.center;
            return new PickTarget(centre.x, centre.y, marked, shape.InArea(pointer));
        }
    }

    // Projects all candidates of a pass and lays out their groups. Draw reuses the result while the camera and what is
    // offered stay the same; a reused scene only catches up on moving parts and postponed readings.
    internal sealed class SceneProjector {
        const int ReuseFrames = 30;
        // A scene with postponed readings is reused for fewer frames, so the readings are made soon.
        const int IncompleteFrames = 4;

        readonly ReadPacing pacing;
        readonly InventorySource inventory;
        readonly InventoryGroups groups;
        readonly PlacementPieces placements;
        readonly ShapeProjector projector;
        readonly GroupLayouts layouts;
        readonly MarkingReuse reuse = new MarkingReuse(ReuseFrames, IncompleteFrames);
        readonly double[] viewKey = new double[33];
        readonly object[] inputs = new object[4];
        ProjectedScene kept;
        SpatialCandidate keptInspected;

        internal SceneProjector(
            ReadPacing pacing, InventorySource inventory, InventoryGroups groups, PlacementPieces placements, ShapeProjector projector,
            GroupLayouts layouts) {
            this.pacing = pacing;
            this.inventory = inventory;
            this.groups = groups;
            this.placements = placements;
            this.projector = projector;
            this.layouts = layouts;
        }

        // The camera numbers of the pass Current was last asked for.
        internal IReadOnlyList<double> ViewKey => viewKey;

        // The scene for a drawn pass: the kept one while it still holds, a new one otherwise.
        internal ProjectedScene Current(
            SpatialCandidate[] candidates, PassView view, SelectionCandidate chosen, SpatialCandidate inspected) {
            var snapshot = inventory.Snapshot();
            FillViewKey(view, snapshot?.Count ?? -1);
            // The inspected object gets a new candidate with each observation; the one kept stands for it while it is
            // the same object, so the scene is reused while the camera rests.
            var sameInspected = inspected != null && keptInspected != null && inspected.Choice.Matches(keptInspected.Choice);
            if (!sameInspected) keptInspected = inspected;
            inputs[0] = candidates;
            inputs[1] = chosen;
            inputs[2] = keptInspected;
            inputs[3] = snapshot;
            if (kept != null && reuse.Reuses(viewKey, inputs, Time.frameCount)) {
                CatchUp(kept, view);
                return kept;
            }
            pacing.Incomplete = false;
            kept = Project(candidates, view, chosen, inspected);
            reuse.Keep(viewKey, inputs, Time.frameCount, !pacing.Incomplete && !pacing.ReadsOverBudget);
            return kept;
        }

        internal ProjectedScene Project(
            SpatialCandidate[] candidates, PassView view, SelectionCandidate chosen, SpatialCandidate inspected) {
            var scene = new ProjectedScene(candidates);
            // A crossing's own frame reads its group, so the groups are built before any candidate is projected.
            groups.Of(candidates);
            for (var i = 0; i < candidates.Length; i++) {
                if (NativeSceneObjects.OfferedOnlyByGroup(candidates[i].Observation) && !candidates[i].Is(chosen)) continue;
                var projected = Reproject(scene, view, i);
                if (projected.Moves) scene.Moving.Add(i);
                if (projected.Waits) scene.Waiting.Add(i);
            }
            scene.Groups = layouts.Build(candidates, scene.Shapes, scene.Frames, view, chosen, inspected);
            ProjectOwnFrames(scene, view);
            return scene;
        }

        internal void Forget() {
            kept = null;
            reuse.Forget();
        }

        ProjectedCandidate Reproject(ProjectedScene scene, PassView view, int candidate) {
            var projected = projector.Project(scene.Candidates[candidate], view);
            scene.Shapes[candidate] = projected.Shape;
            scene.Frames[candidate] = projected.Frame;
            return projected;
        }

        void CatchUp(ProjectedScene scene, PassView view) {
            var layout = scene.Groups;
            var ownChanged = false;
            // The frames of the groups of moving parts catch up with the next new scene.
            foreach (var i in scene.Moving) {
                if (scene.Shapes[i] == null) continue;
                Reproject(scene, view, i);
                ownChanged |= layout.OwnAtGroupDistance.Contains(i);
            }
            var hadWaiting = scene.Waiting.Count != 0 || layout.WaitingPieces.Count != 0 || layout.PostponedParts;
            for (var w = scene.Waiting.Count - 1; w >= 0 && !pacing.Exhausted; w--) {
                var i = scene.Waiting[w];
                var stillWaits = Reproject(scene, view, i).Waits;
                ownChanged |= layout.OwnAtGroupDistance.Contains(i);
                if (!stillWaits) scene.Waiting.RemoveAt(w);
            }
            for (var w = layout.WaitingPieces.Count - 1; w >= 0 && !pacing.Exhausted; w--) {
                if (placements.TryOf(layout.WaitingPieces[w], true, out _)) layout.WaitingPieces.RemoveAt(w);
            }
            // Once every postponed reading is made, the next pass projects a new scene that uses them.
            if (hadWaiting && scene.Waiting.Count == 0 && layout.WaitingPieces.Count == 0) {
                layout.PostponedParts = false;
                reuse.Forget();
            }
            if (ownChanged) ProjectOwnFrames(scene, view);
        }

        // A chosen or inspected member of a group that shows from far keeps its own frame at that distance, where an
        // object by itself would show only its marker.
        void ProjectOwnFrames(ProjectedScene scene, PassView view) {
            foreach (var m in scene.Groups.OwnAtGroupDistance) {
                var frame = scene.Frames[m];
                if (frame == null || frame.Frame.HasValue) continue;
                var candidate = scene.Candidates[m];
                var distance = frame.Distance;
                if (Double.IsNaN(distance)) distance = (view.At - WorldSpace.LivePosition(candidate, view.Origin)).magnitude;
                if (!(distance > ObjectMarkingGeometry.FrameDistance)) continue;
                scene.Shapes[m] = projector.Project(candidate, view, Double.PositiveInfinity).Shape;
            }
        }

        void FillViewKey(PassView view, int inventoryCount) {
            var camera = view.Camera;
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            var projection = camera.projectionMatrix;
            var pixels = camera.pixelRect;
            var k = 0;
            void Add(double number) => viewKey[k++] = number;
            Add(position.x);
            Add(position.y);
            Add(position.z);
            Add(rotation.x);
            Add(rotation.y);
            Add(rotation.z);
            Add(rotation.w);
            for (var i = 0; i < 16; i++) {
                Add(projection[i]);
            }
            Add(pixels.x);
            Add(pixels.y);
            Add(pixels.width);
            Add(pixels.height);
            Add(Screen.width);
            Add(Screen.height);
            Add(view.Origin.x);
            Add(view.Origin.y);
            Add(view.Origin.z);
            Add(inventoryCount);
        }
    }
}
