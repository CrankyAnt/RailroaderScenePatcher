// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Shows the native gizmo on the inspected object without editing native map DTOs.
    [DefaultExecutionOrder(-10000)]
    public sealed class GizmoController : SceneGizmoBase {
        const string HookId = "CrankyAnt.ScenePatcher.Gizmo";
        static GizmoController current;
        PatchEngine engine;
        InspectedTarget inspected;
        PlacementGesture gesture;
        Action<Outcome, (string Text, StatusTone Tone)?> finished;
        bool holding;
        SceneTargetHandler scene;
        object target;
        ObjectMarkingGroupPiece? groupPiece;
        TrackPlacedObjects trackPlaced;
        WorldPoint? turnMiddle;
        Placement shown, live;
        DragFault dragFault;
        Action beginEdit;
        Func<bool> inputBlocked;

        internal override bool Active => !stopping && gesture?.Active == true;
        internal static bool IsDragging => current?.Active == true;
        internal static bool IsShown => current?.Shown == true;
        internal static TransformGizmo Visual => IsShown ? current.visual : null;
        internal static PlacementGizmos InputState {
            get {
                var visual = Visual;
                return new PlacementGizmos(visual != null ? visual : PadDistanceGizmo.Visual, IsShown ? current.controller : null,
                    IsShown, IsDragging, PadDistanceGizmo.IsDragging, PadDistanceGizmo.Blocking);
            }
        }
        internal static ObjectMarkingGroupPiece GroupPieceFor(SceneObservation row) =>
            IsShown && row != null && ReferenceEquals(current.target, row.Handle) && TargetIdentity.SameObject(current.identity, row.Identity)
                ? current.groupPiece : null;

        internal const string DraggingState = "Dragging. Release to apply. Press Escape to cancel.";
        internal string State => Active ? DraggingState : holding ? "Checking the object. Wait before dragging." : "Drag a gizmo handle in the world.";
        internal bool Holding => holding && Shown;

        internal void Hold() {
            if (!Shown || Active) return;
            holding = true;
            try { shown = ShownPlacement(); Pose(); } catch { }
        }

        internal void Rebind(InspectedTarget inspection) {
            if (!Shown || Active) throw new EditRefusalException("The gizmo is hidden or already being dragged");
            target = Checked(inspection); inspected = inspection;
            shown = ShownPlacement();
            Pose();
            holding = false;
        }

        internal bool TryPlacement(out Vector3 map, out Quaternion rotation) {
            map = default; rotation = Quaternion.identity;
            var placement = live ?? shown;
            if (placement?.Position == null || placement.Rotation == null) return false;
            map = new Vector3((float)placement.Position[0], (float)placement.Position[1], (float)placement.Position[2]);
            rotation = Rotation(placement);
            return true;
        }

        object Checked(InspectedTarget inspection) => EditRefusalException.Check(() => {
            var matches = scene.Matching(identity);
            var unresolved = PatchEngine.InspectedUnresolved(identity, matches);
            if (unresolved != null) throw new InvalidOperationException(unresolved);
            inspection.Validate(scene, identity, matches[0]); scene.Preflight(matches[0]);
            return matches[0];
        });

        Placement ShownPlacement() {
            var root = scene.InMap(target, scene.Read(target).Placement);
            groupPiece = GroupPlacement.Read(target as GameObject, identity, trackPlaced);
            return DisplayPlacement(root);
        }
        Placement DisplayPlacement(Placement root) => groupPiece == null ? root : GizmoDrag.AtMiddle(root, groupPiece.Center);

        internal void Initialize(PatchEngine engine, SceneTargetHandler scene, MapEditorAttachment attachment, TargetIdentity identity, InspectedTarget inspected, TransformGizmoMode mode, TrackPlacedObjects trackPlaced, Func<bool> inputBlocked, Action beginEdit, Action<Outcome, (string Text, StatusTone Tone)?> finished) {
            this.engine = engine; this.scene = scene; this.attachment = attachment; this.identity = identity; this.inspected = inspected; this.finished = finished;
            this.inputBlocked = inputBlocked; this.beginEdit = beginEdit; this.trackPlaced = trackPlaced;
            dragFault = new DragFault(attachment.Fault);
            try {
                if (current != null) throw new EditRefusalException("Close the other Scene Patcher gizmo first");
                RequireController();
                target = Checked(inspected);
                shown = ShownPlacement();
                var position = MapToWorld(shown);
                RequireIdleNativeGizmo();
                if (MapEditorAccess.CancelBoxDrag(controller)) MapEditorAccess.RefreshWindowSelection(controller);
                AttachVisual(HookId, mode, position, Rotation(shown));
            } catch { Stop(false); throw; }
        }

        protected override void RegisterCurrent() { current = this; }
        protected override void UnregisterCurrent() { if (ReferenceEquals(current, this)) current = null; }
        protected override bool CanDrag() => Shown && !holding && !inputBlocked() && CanStartDragBase();
        internal void SetMode(TransformGizmoMode mode) { if (Shown && !Active) visual.Mode = mode; }

        protected override void Begin() {
            WorldInputHooks.PlacementAction();
            dragFault.Begin();
            try {
                beginEdit();
                gesture = new PlacementGesture(engine, attachment.Session, identity, inspected);
                live = DisplayPlacement(gesture.Initial);
                if (groupPiece != null) turnMiddle = new WorldPoint(live.Position[0], live.Position[1], live.Position[2]);
            } catch (Exception e) { Fail(PatcherLog.Reason(e)); }
        }

        protected override void Preview(TransformGizmoDelta delta) {
            if (!Active) return;
            if (delta.Kind != GizmoTransformKind.Move && delta.Kind != GizmoTransformKind.Rotate) { Fail("The gizmo can only move or rotate objects"); return; }
            try {
                var start = gesture.Initial;
                var placement = delta.Kind == GizmoTransformKind.Move
                    ? GizmoDrag.Moved(start, new double[] { delta.TotalTranslation.x, delta.TotalTranslation.y, delta.TotalTranslation.z })
                    : GizmoDrag.Turned(start, new double[] { delta.TotalRotation.x, delta.TotalRotation.y, delta.TotalRotation.z, delta.TotalRotation.w }, turnMiddle);
                var result = gesture.Preview(placement);
                if (!result.Applied) Fail(result.Error); else live = DisplayPlacement(placement);
            } catch (Exception e) {
                dragFault.Fail(EditingFailure.GizmoPreview, PatcherLog.Reason(e, useBaseException: true), identity?.Path);
                Fail(e.Message);
            }
        }

        protected override void Complete() {
            if (stopping || gesture == null) return;
            var result = gesture.Complete();
            Stop(false);
            if (result != null) finished?.Invoke(result, null);
        }

        void Fail(string message) {
            var result = gesture?.Cancel();
            Stop(false);
            finished?.Invoke(null, ("Gizmo refused: " + message + (result?.Error == null ? "" : "; " + result.Error), StatusTone.Bad));
        }

        internal override void Cancel() { Stop(true); }
        internal override void Close() { Stop(Active); }

        void Stop(bool notify) {
            if (stopping) return;
            var dragging = gesture?.Active == true;
            stopping = true;
            var result = dragging ? gesture.Cancel() : null;
            var cleanup = ReleaseHost();
            try {
                if (gesture?.CleanupFailure != null) dragFault?.Fail(EditingFailure.GizmoRestore, gesture.CleanupFailure, identity?.Path);
                if (cleanup.Count != 0) {
                    var detail = String.Join("; ", cleanup);
                    var message = EditingFault.Describe(EditingFailure.GizmoCleanup, detail);
                    dragFault?.Fail(EditingFailure.GizmoCleanup, detail, identity?.Path);
                    if (notify) finished?.Invoke(result, (message, StatusTone.Plain));
                } else if (notify) finished?.Invoke(result, result?.Error == null ? ("Drag cancelled. Previous placement restored.", StatusTone.Plain)
                    : ("Gizmo drag cancellation failed: " + result.Error, StatusTone.Bad));
            } finally { if (gameObject != null) Destroy(gameObject); }
        }

        void Pose() => visual.SetPose(MapToWorld(shown), Rotation(shown));

        static Quaternion Rotation(Placement placement) => new Quaternion((float)placement.Rotation[0], (float)placement.Rotation[1], (float)placement.Rotation[2], (float)placement.Rotation[3]);
        static Vector3 MapToWorld(Placement placement) {
            SceneCoordinates.RequireShared();
            var map = new Vector3((float)placement.Position[0], (float)placement.Position[1], (float)placement.Position[2]);
            var world = NativeInventory.MarkPosition(map);
            if ((NativeInventory.MapPosition(world, true) - map).sqrMagnitude > .0001f) throw new InvalidOperationException("The map position changed when converted to a scene position and back");
            return world;
        }
    }
}
