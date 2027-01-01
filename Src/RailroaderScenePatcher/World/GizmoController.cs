// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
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
    Piece[] pieces = Array.Empty<Piece>();
    WorldPoint? turnMiddle;
    Placement? shown,
        live;

    sealed class Piece(
        TargetIdentity identity,
        InspectedTarget inspected,
        object target,
        Placement root,
        ObjectMarkingGroupPiece? group
    )
    {
        internal TargetIdentity Identity => identity;
        internal InspectedTarget Inspected => inspected;
        internal ObjectMarkingGroupPiece? Group => group;
        internal Placement Shown => ShownFrom(root);
        internal object Target =>
            target is UnityEngine.Object native && native == null
                ? throw new InvalidOperationException("The gizmo has no object")
                : target;

        internal bool Is(SceneObservation row) =>
            ReferenceEquals(target, row.Handle) && TargetIdentity.SameObject(identity, row.Identity);

        internal Placement ShownFrom(Placement placement) =>
            group == null ? placement : GizmoDrag.AtMiddle(placement, group.Center);

        internal double GroundHeight =>
            Shown.Position[1] - (group == null ? 0 : GizmoDrag.HeightAboveGround(Shown, group));
    }

    sealed class Binding
    {
        internal Binding(
            PatchEngine engine,
            SceneTargetHandler scene,
            TrackPlacedObjects trackPlaced,
            Func<bool> inputBlocked,
            (Action Begin, Action Moved) edit,
            Action<Outcome?, (FeedbackText Text, StatusTone Tone)?> finished,
            DragFault dragFault
        )
        {
            Engine = engine;
            Scene = scene;
            TrackPlaced = trackPlaced;
            InputBlocked = inputBlocked;
            Edit = edit;
            Finished = finished;
            DragFault = dragFault;
        }

        internal PatchEngine Engine { get; }
        internal SceneTargetHandler Scene { get; }
        internal TrackPlacedObjects TrackPlaced { get; }
        internal Func<bool> InputBlocked { get; }
        internal (Action Begin, Action Moved) Edit { get; }
        internal Action<Outcome?, (FeedbackText Text, StatusTone Tone)?> Finished { get; }
        internal DragFault DragFault { get; }
    }

    Binding Bound => binding ?? throw new InvalidOperationException("The gizmo has not been initialized");
    bool Several => pieces.Length > 1;

    internal override bool Active => !stopping && gesture?.Active == true;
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
            var visual = Visual;
            return visual != null
                ? new PlacementGizmos(visual, PatcherGizmo.Placement)
                : new PlacementGizmos(PadDistanceGizmo.Visual, PatcherGizmo.Pad);
        }
    }

    internal static ObjectMarkingGroupPiece? GroupPieceFor(SceneObservation? row)
    {
        var gizmo = current;
        return gizmo != null && gizmo.Shown && row != null
            ? gizmo.pieces.FirstOrDefault(piece => piece.Is(row))?.Group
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
            pieces = pieces.Select(piece => Read(piece.Identity, piece.Inspected, piece.Target)).ToArray();
            Pose();
        }
        catch
        {
            shown = null;
        }
    }

    internal void Rebind(IReadOnlyList<(TargetIdentity Target, InspectedTarget Inspected)> objects)
    {
        if (!Shown || Active)
            throw new EditRefusalException("The gizmo is hidden or already being dragged");
        Read(objects);
        Pose();
        holding = false;
    }

    internal bool TryPlacement(out Vector3 map, out Quaternion rotation)
    {
        map = default;
        rotation = Quaternion.identity;
        var placement = live ?? (Several ? null : shown);
        if (placement?.Position == null || placement.Rotation == null)
            return false;
        map = new Vector3((float)placement.Position[0], (float)placement.Position[1], (float)placement.Position[2]);
        rotation = Rotation(placement);
        return true;
    }

    void Read(IReadOnlyList<(TargetIdentity Target, InspectedTarget Inspected)> objects) =>
        pieces = objects
            .Select(item => Read(item.Target, item.Inspected, Checked(item.Target, item.Inspected)))
            .ToArray();

    object Checked(TargetIdentity target, InspectedTarget inspection) =>
        EditRefusalException.Check(() =>
        {
            var scene = Bound.Scene;
            var matches = scene.Matching(target);
            if (PatchEngine.InspectedUnresolvedRefusal(target, matches) is { } unresolved)
                throw unresolved;
            inspection.Validate(scene, target, matches[0]);
            scene.Preflight(matches[0]);
            return matches[0];
        });

    Piece Read(TargetIdentity target, InspectedTarget inspection, object at)
    {
        var bound = Bound;
        var recorded = bound.Scene.Read(at).Placement
            ?? throw new InvalidOperationException("The object has no placement");
        return new Piece(
            target,
            inspection,
            at,
            bound.Scene.InMap(at, recorded),
            GroupMarkingGeometry.Read(at as GameObject, target, bound.TrackPlaced)
        );
    }

    static readonly double[] Level = { 0, 0, 0, 1 };

    static Placement ShownTogether(Placement[] each)
    {
        if (each.Length == 1)
            return each[0];
        var middle = GizmoDrag.Middle(each);
        return new Placement(new[] { middle.X, middle.Y, middle.Z }, (double[])Level.Clone());
    }

    internal void Initialize(
        PatchEngine engine,
        SceneTargetHandler scene,
        MapEditorAttachment attachment,
        IReadOnlyList<(TargetIdentity Target, InspectedTarget Inspected)> objects,
        TransformGizmoMode mode,
        TrackPlacedObjects trackPlaced,
        Func<bool> inputBlocked,
        (Action Begin, Action Moved) edit,
        Action<Outcome?, (FeedbackText Text, StatusTone Tone)?> finished
    )
    {
        this.attachment = attachment;
        identity = objects[0].Target;
        binding = new Binding(
            engine,
            scene,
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
            Read(objects);
            var placement = shown = ShownTogether(pieces.Select(piece => piece.Shown).ToArray());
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
        shown is { } placement && (Several || pieces[0].Group != null)
            ? (float)(placement.Position[1] - pieces.Min(piece => piece.GroundHeight))
            : 0;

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
                pieces.Select(piece => (piece.Identity, piece.Inspected)).ToArray()
            );
            gesture = started;
            var each = started.Starts.Select((start, i) => pieces[i].ShownFrom(start)).ToArray();
            live = Several ? null : each[0];
            if (Several || pieces[0].Group != null)
                turnMiddle = GizmoDrag.Middle(each);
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
        Bound.Edit.Moved();
        var translation = new double[] { delta.TotalTranslation.x, delta.TotalTranslation.y, delta.TotalTranslation.z };
        var rotation = new double[]
        {
            delta.TotalRotation.x,
            delta.TotalRotation.y,
            delta.TotalRotation.z,
            delta.TotalRotation.w,
        };
        Placement Changed(Placement start) =>
            delta.Kind == GizmoTransformKind.Move
                ? GizmoDrag.Moved(start, translation)
                : GizmoDrag.Turned(start, rotation, turnMiddle);
        var result = drag.Preview(Changed);
        if (!result.Applied)
            Fail(result.Error ?? "", result);
        else
            live = Several ? new Placement(translation, rotation) : pieces[0].ShownFrom(Changed(drag.Starts[0]));
    }

    protected override void PreviewFailed(Exception problem)
    {
        Bound.DragFault.Fail(
            EditingFailure.GizmoPreview,
            PatcherLog.Cause(problem, useBaseException: true),
            identity?.Path ?? ""
        );
        Fail(problem.Message);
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

    void Fail(string message, Outcome? refused = null)
    {
        var result = gesture?.Cancel();
        Stop(false);
        binding?.Finished(
            refused,
            (
                FeedbackText.PlaceName.Then("refused: " + message + (result?.Error == null ? "" : "; " + result.Error)),
                StatusTone.Bad
            )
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

    protected override void Pose()
    {
        var placement = shown = ShownTogether(pieces.Select(piece => piece.Shown).ToArray());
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
