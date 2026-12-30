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

namespace RailroaderScenePatcher.World;

[DefaultExecutionOrder(-10000)]
public sealed class GizmoController : SceneGizmoBase
{
    const string HookId = "CrankyAnt.ScenePatcher.Gizmo";
    static GizmoController? current;
    Binding? binding;
    PlacementGesture? gesture;
    bool holding;
    object? target;
    ObjectMarkingGroupPiece? groupPiece;
    WorldPoint? turnMiddle;
    Placement? shown,
        live;

    sealed class Binding
    {
        internal Binding(
            PatchEngine engine,
            SceneTargetHandler scene,
            InspectedTarget inspected,
            TrackPlacedObjects trackPlaced,
            Func<bool> inputBlocked,
            (Action Begin, Action Moved) edit,
            Action<Outcome?, (string Text, StatusTone Tone)?> finished,
            DragFault dragFault
        )
        {
            Engine = engine;
            Scene = scene;
            Inspected = inspected;
            TrackPlaced = trackPlaced;
            InputBlocked = inputBlocked;
            Edit = edit;
            Finished = finished;
            DragFault = dragFault;
        }

        internal PatchEngine Engine { get; }
        internal SceneTargetHandler Scene { get; }
        internal InspectedTarget Inspected { get; set; }
        internal TrackPlacedObjects TrackPlaced { get; }
        internal Func<bool> InputBlocked { get; }
        internal (Action Begin, Action Moved) Edit { get; }
        internal Action<Outcome?, (string Text, StatusTone Tone)?> Finished { get; }
        internal DragFault DragFault { get; }
    }

    Binding Bound => binding ?? throw new InvalidOperationException("The gizmo has not been initialized");
    object Target
    {
        get
        {
            var held = target;
            if (held == null || held is UnityEngine.Object native && native == null)
                throw new InvalidOperationException("The gizmo has no object");
            return held;
        }
    }

    internal override bool Active => !stopping && gesture?.Active == true;
    internal static bool IsDragging
    {
        get
        {
            var gizmo = current;
            return gizmo != null && gizmo.Active;
        }
    }
    internal static bool IsShown
    {
        get
        {
            var gizmo = current;
            return gizmo != null && gizmo.Shown;
        }
    }
    internal static TransformGizmo? Visual
    {
        get
        {
            var gizmo = current;
            return gizmo != null && gizmo.Shown ? gizmo.visual : null;
        }
    }
    internal static PlacementGizmos InputState
    {
        get
        {
            var gizmo = current;
            var visual = Visual;
            return new PlacementGizmos(
                visual != null ? visual : PadDistanceGizmo.Visual,
                gizmo != null && gizmo.Shown ? gizmo.controller : null,
                IsShown,
                IsDragging,
                PadDistanceGizmo.IsDragging,
                PadDistanceGizmo.Blocking
            );
        }
    }

    internal static ObjectMarkingGroupPiece? GroupPieceFor(SceneObservation? row)
    {
        var gizmo = current;
        return
            gizmo != null
            && gizmo.Shown
            && row != null
            && ReferenceEquals(gizmo.target, row.Handle)
            && TargetIdentity.SameObject(gizmo.identity, row.Identity)
            ? gizmo.groupPiece
            : null;
    }

    internal const string DraggingState = "Dragging. Release to apply. Press Escape to cancel.";
    internal string State =>
        Active ? DraggingState
        : holding ? "Checking the object. Wait before dragging."
        : "Drag a gizmo handle in the world.";
    internal bool Holding => holding && Shown;

    internal void Hold()
    {
        if (!Shown || Active)
            return;
        holding = true;
        try
        {
            shown = ShownPlacement(Target);
            Pose();
        }
        catch
        {
            shown = null;
        }
    }

    internal void Rebind(InspectedTarget inspection)
    {
        if (!Shown || Active)
            throw new EditRefusalException("The gizmo is hidden or already being dragged");
        var bound = Bound;
        target = Checked(bound.Scene, inspection);
        bound.Inspected = inspection;
        shown = ShownPlacement(Target);
        Pose();
        holding = false;
    }

    internal bool TryPlacement(out Vector3 map, out Quaternion rotation)
    {
        map = default;
        rotation = Quaternion.identity;
        var placement = live ?? shown;
        if (placement?.Position == null || placement.Rotation == null)
            return false;
        map = new Vector3((float)placement.Position[0], (float)placement.Position[1], (float)placement.Position[2]);
        rotation = Rotation(placement);
        return true;
    }

    object Checked(SceneTargetHandler scene, InspectedTarget inspection) =>
        EditRefusalException.Check(() =>
        {
            var matches = scene.Matching(RequiredIdentity);
            if (PatchEngine.InspectedUnresolvedRefusal(RequiredIdentity, matches) is { } unresolved)
                throw unresolved;
            inspection.Validate(scene, RequiredIdentity, matches[0]);
            scene.Preflight(matches[0]);
            return matches[0];
        });

    Placement? ShownPlacement(object at)
    {
        var bound = Bound;
        var recorded = bound.Scene.Read(at).Placement;
        if (recorded == null)
            return null;
        var root = bound.Scene.InMap(at, recorded);
        groupPiece = GroupMarkingGeometry.Read(at as GameObject, RequiredIdentity, bound.TrackPlaced);
        return DisplayPlacement(root);
    }

    Placement DisplayPlacement(Placement root) =>
        groupPiece == null ? root : GizmoDrag.AtMiddle(root, groupPiece.Center);

    internal void Initialize(
        PatchEngine engine,
        SceneTargetHandler scene,
        MapEditorAttachment attachment,
        TargetIdentity identity,
        InspectedTarget inspected,
        TransformGizmoMode mode,
        TrackPlacedObjects trackPlaced,
        Func<bool> inputBlocked,
        (Action Begin, Action Moved) edit,
        Action<Outcome?, (string Text, StatusTone Tone)?> finished
    )
    {
        this.attachment = attachment;
        this.identity = identity;
        binding = new Binding(
            engine,
            scene,
            inspected,
            trackPlaced,
            inputBlocked,
            edit,
            finished,
            new DragFault(attachment.Fault)
        );
        try
        {
            if (current != null)
                throw new EditRefusalException("Close the other Scene Patcher gizmo first");
            var editor = RequireController();
            target = Checked(scene, inspected);
            shown = ShownPlacement(Target);
            var placement = shown ?? throw new InvalidOperationException("The object has no placement");
            var position = MapToWorld(placement);
            RequireIdleNativeGizmo(editor);
            if (MapEditorAccess.CancelBoxDrag(editor))
                MapEditorAccess.RefreshWindowSelection(editor);
            var gizmo = AttachVisual(HookId, mode, position, Rotation(placement));
            NativeGizmoInput.SnapToGround(gizmo, HeightAboveGround);
        }
        catch
        {
            Stop(false);
            throw;
        }
    }

    float HeightAboveGround() =>
        groupPiece != null && shown is { } placement ? (float)GizmoDrag.HeightAboveGround(placement, groupPiece) : 0;

    protected override void RegisterCurrent()
    {
        current = this;
    }

    protected override void UnregisterCurrent()
    {
        if (ReferenceEquals(current, this))
            current = null;
    }

    protected override bool CanDrag() => Shown && !holding && !Bound.InputBlocked() && CanStartDragBase();

    internal void SetMode(TransformGizmoMode mode)
    {
        var shownVisual = visual;
        if (Shown && !Active && shownVisual != null)
            shownVisual.Mode = mode;
    }

    protected override void Begin()
    {
        WorldInputHooks.PlacementAction();
        var bound = Bound;
        bound.DragFault.Begin();
        try
        {
            bound.Edit.Begin();
            var started = new PlacementGesture(
                bound.Engine,
                RequiredAttachment.Session,
                RequiredIdentity,
                bound.Inspected
            );
            gesture = started;
            var placement = DisplayPlacement(started.Initial);
            live = placement;
            if (groupPiece != null)
                turnMiddle = new WorldPoint(placement.Position[0], placement.Position[1], placement.Position[2]);
        }
        catch (Exception e)
        {
            Fail(PatcherLog.Reason(e) ?? "");
        }
    }

    protected override void Preview(TransformGizmoDelta delta)
    {
        if (!Active || gesture is not { } drag)
            return;
        if (delta.Kind != GizmoTransformKind.Move && delta.Kind != GizmoTransformKind.Rotate)
        {
            Fail("The gizmo can only move or rotate objects");
            return;
        }
        if (delta.TotalTranslation != Vector3.zero || delta.TotalRotation != Quaternion.identity)
            Bound.Edit.Moved();
        try
        {
            var start = drag.Initial;
            var placement =
                delta.Kind == GizmoTransformKind.Move
                    ? GizmoDrag.Moved(
                        start,
                        new double[] { delta.TotalTranslation.x, delta.TotalTranslation.y, delta.TotalTranslation.z }
                    )
                    : GizmoDrag.Turned(
                        start,
                        new double[]
                        {
                            delta.TotalRotation.x,
                            delta.TotalRotation.y,
                            delta.TotalRotation.z,
                            delta.TotalRotation.w,
                        },
                        turnMiddle
                    );
            var result = drag.Preview(placement);
            if (!result.Applied)
                Fail(result.Error ?? "");
            else
                live = DisplayPlacement(placement);
        }
        catch (Exception e)
        {
            Bound.DragFault.Fail(
                EditingFailure.GizmoPreview,
                PatcherLog.Reason(e, useBaseException: true) ?? "",
                identity?.Path ?? ""
            );
            Fail(e.Message);
        }
    }

    protected override void Complete()
    {
        if (stopping || gesture == null)
            return;
        var result = gesture.Complete();
        if (result is { Applied: true, Unchanged: true })
        {
            gesture = null;
            live = null;
            turnMiddle = null;
            if (Shown)
                Pose();
            binding?.Finished(result, null);
            return;
        }
        Stop(false);
        if (result != null)
            binding?.Finished(result, null);
    }

    void Fail(string message)
    {
        var result = gesture?.Cancel();
        Stop(false);
        binding?.Finished(
            null,
            ("Gizmo refused: " + message + (result?.Error == null ? "" : "; " + result.Error), StatusTone.Bad)
        );
    }

    internal override void Cancel()
    {
        Stop(true);
    }

    internal override void Close()
    {
        Stop(Active);
    }

    void Stop(bool notify)
    {
        if (stopping)
            return;
        var dragging = gesture?.Active == true;
        stopping = true;
        var result = dragging ? gesture?.Cancel() : null;
        var cleanup = ReleaseHost();
        try
        {
            if (gesture?.CleanupFailure is { } restore)
                binding?.DragFault.Fail(EditingFailure.GizmoRestore, restore, identity?.Path ?? "");
            if (cleanup.Count != 0)
            {
                var detail = String.Join("; ", cleanup);
                var message = EditingFault.Describe(EditingFailure.GizmoCleanup, detail);
                binding?.DragFault.Fail(EditingFailure.GizmoCleanup, detail, identity?.Path ?? "");
                if (notify)
                    binding?.Finished(result, (message, StatusTone.Plain));
            }
            else if (notify)
                binding?.Finished(
                    result,
                    result?.Error == null
                        ? ("Drag canceled. Previous placement restored.", StatusTone.Plain)
                        : ("Couldn't cancel the gizmo drag: " + result.Error, StatusTone.Bad)
                );
        }
        finally
        {
            var self = gameObject;
            if (self != null)
                Destroy(self);
        }
    }

    void Pose()
    {
        var placement = shown ?? throw new InvalidOperationException("The gizmo has no placement");
        var shownVisual = visual;
        if (shownVisual == null)
            throw new InvalidOperationException("The gizmo is hidden");
        shownVisual.SetPose(MapToWorld(placement), Rotation(placement));
    }

    static Quaternion Rotation(Placement placement) =>
        new Quaternion(
            (float)placement.Rotation[0],
            (float)placement.Rotation[1],
            (float)placement.Rotation[2],
            (float)placement.Rotation[3]
        );

    static Vector3 MapToWorld(Placement placement)
    {
        SceneCoordinates.RequireShared();
        var map = new Vector3((float)placement.Position[0], (float)placement.Position[1], (float)placement.Position[2]);
        var world = SceneCoordinates.ToScene(map);
        if ((SceneCoordinates.ToMap(world, true) - map).sqrMagnitude > .0001f)
            throw new InvalidOperationException("The map position changed when converted to a scene position and back");
        return world;
    }
}
