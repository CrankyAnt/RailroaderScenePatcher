// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher.World;

[DefaultExecutionOrder(-10000)]
public sealed class PadDistanceGizmo : SceneGizmoBase
{
    const string HookId = "CrankyAnt.ScenePatcher.PadDistanceGizmo";
    static PadDistanceGizmo? current;
    Binding? binding;
    bool dragging;
    Vector3 anchor;
    TrackLocation? start,
        live,
        dragStart;
    PadBindingGesture? gesture;

    sealed class Binding
    {
        internal Binding(
            NativeTrackPoses track,
            Func<TrackLocation, PadBindingGesture> beginGesture,
            Action<TrackLocation> moved,
            Action<TrackLocation, TrackLocation?> released,
            Action<Exception?> cancelled,
            Func<bool> inputBlocked
        )
        {
            Track = track;
            BeginGesture = beginGesture;
            Moved = moved;
            Released = released;
            Cancelled = cancelled;
            InputBlocked = inputBlocked;
        }

        internal NativeTrackPoses Track { get; }
        internal Func<TrackLocation, PadBindingGesture> BeginGesture { get; }
        internal Action<TrackLocation> Moved { get; }
        internal Action<TrackLocation, TrackLocation?> Released { get; }
        internal Action<Exception?> Cancelled { get; }
        internal Func<bool> InputBlocked { get; }
    }

    Binding Bound => binding ?? throw new InvalidOperationException("The pad distance gizmo has not been initialized");
    TrackLocation Start => start ?? throw new InvalidOperationException("The pad distance gizmo has no track location");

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
    internal static bool IsDragging
    {
        get
        {
            var gizmo = current;
            return gizmo != null && gizmo.Active;
        }
    }
    internal static bool Blocking { get; set; }
    internal bool HandleUnderPointer
    {
        get
        {
            var shown = visual;
            var editor = controller;
            return !stopping
                && shown != null
                && shown.IsInteracting
                && WorldInputHooks.PlacementVisible
                && (editor == null || !NativeGizmoInput.BoxOwnsPointer(editor));
        }
    }
    internal override bool Active => Shown && dragging;
    internal string? Segment => start?.Segment;
    internal TrackLocation? Location => live ?? start;

    internal void Initialize(
        MapEditorAttachment attachment,
        NativeTrackPoses track,
        TargetIdentity identity,
        TrackLocation start,
        Func<TrackLocation, PadBindingGesture> beginGesture,
        Action<TrackLocation> moved,
        Action<TrackLocation, TrackLocation?> released,
        Action<Exception?> cancelled,
        Func<bool> inputBlocked
    )
    {
        this.attachment = attachment;
        this.identity = identity;
        this.start = start;
        binding = new Binding(track, beginGesture, moved, released, cancelled, inputBlocked);
        try
        {
            if (current != null || GizmoController.IsShown)
                throw new EditRefusalException("Close the other Scene Patcher gizmo first");
            var editor = RequireController();
            RequireIdleNativeGizmo(editor);
            var pose = Pose(start);
            AttachVisual(HookId, TransformGizmoMode.Move, pose.Key, pose.Value, constraint =>
                constraint == GizmoConstraint.AxisZ || constraint == GizmoConstraint.PlaneXZ
            );
        }
        catch
        {
            Stop();
            throw;
        }
    }

    protected override bool CanDrag() => !Bound.InputBlocked() && CanStartDragBase();

    protected override void RegisterCurrent()
    {
        current = this;
    }

    protected override void UnregisterCurrent()
    {
        if (ReferenceEquals(current, this))
        {
            current = null;
            Blocking = false;
        }
    }

    internal void Retarget(TrackLocation location)
    {
        var shown = visual;
        if (!Shown || dragging || shown == null)
            return;
        var pose = Pose(location);
        start = location;
        live = null;
        shown.SetPose(pose.Key, pose.Value);
    }

    protected override void Begin()
    {
        WorldInputHooks.PlacementAction();
        dragging = true;
        live = null;
        try
        {
            var bound = Bound;
            var from = Start;
            var length = PadDistance.RequiredLength(bound.Track, from.Segment);
            var origin = PadDistance.FromEndA(from, length);
            dragStart = origin;
            anchor = Map(origin);
            gesture = bound.BeginGesture(origin);
        }
        catch (Exception e)
        {
            Finish(false, e);
        }
    }

    protected override void Preview(TransformGizmoDelta delta)
    {
        if (!Active || delta.Kind != GizmoTransformKind.Move)
            return;
        try
        {
            var bound = Bound;
            var origin = dragStart ?? throw new InvalidOperationException("The pad distance drag has not started");
            var dragged = anchor + delta.TotalTranslation;
            var location =
                delta.TotalTranslation.sqrMagnitude == 0
                    ? origin
                    : PadDistance.At(bound.Track, Start.Segment, new double[] { dragged.x, dragged.y, dragged.z });
            var pose = Pose(location);
            var shown = visual;
            if (shown == null)
                throw new InvalidOperationException("The pad distance gizmo is hidden");
            shown.SetPose(pose.Key, pose.Value);
            if (!PadDistance.Same(live ?? origin, location))
            {
                live = location;
                var drag = gesture ?? throw new InvalidOperationException("The pad distance drag has no gesture");
                drag.Move(location);
                bound.Moved(location);
            }
        }
        catch (Exception e)
        {
            Finish(false, e);
        }
    }

    void LateUpdate()
    {
        if (!Active)
            return;
        try
        {
            (gesture ?? throw new InvalidOperationException("The pad distance drag has no gesture")).PreviewFrame(
                Time.frameCount
            );
        }
        catch (Exception e)
        {
            Finish(false, e);
        }
    }

    protected override void Complete()
    {
        if (Active)
            Finish(true);
    }

    void Finish(bool commit, Exception? problem = null)
    {
        dragging = false;
        TrackLocation? final = null;
        try
        {
            if (commit)
                final = (
                    gesture ?? throw new InvalidOperationException("The pad distance drag has no gesture")
                ).Complete();
            else
                gesture?.Cancel();
        }
        catch (Exception e)
        {
            RequiredAttachment.Fault.Fail(EditingFailure.GizmoRestore, e.Message, RequiredIdentity.Path);
            problem = e;
        }
        finally
        {
            gesture = null;
            Stop();
        }
        if (commit && problem == null && dragStart is { } origin)
            binding?.Released(origin, final);
        else
            binding?.Cancelled(problem);
    }

    internal override void Cancel()
    {
        if (dragging)
            Finish(false);
        else
            Stop();
    }

    internal override void Close() => Cancel();

    void Stop()
    {
        if (stopping)
            return;
        stopping = true;
        var cleanup = ReleaseHost();
        if (cleanup.Count != 0)
            attachment?.Fault.Fail(EditingFailure.GizmoCleanup, String.Join("; ", cleanup), null);
        var self = gameObject;
        if (self != null)
            Destroy(self);
    }

    System.Collections.Generic.KeyValuePair<Vector3, Quaternion> Pose(TrackLocation location)
    {
        var track = Bound.Track;
        var length = PadDistance.RequiredLength(track, location.Segment);
        var fromA = location.End == "a" ? location.Distance : length - location.Distance;
        var pose = track.TrackPose(
            FollowAnchor.At(new TrackLocation(location.Segment, "a", Math.Max(0, Math.Min(length, fromA))))
        );
        var map = new Vector3((float)pose.Position[0], (float)pose.Position[1], (float)pose.Position[2]);
        return new System.Collections.Generic.KeyValuePair<Vector3, Quaternion>(
            SceneCoordinates.ToScene(map),
            new Quaternion(
                (float)pose.Rotation[0],
                (float)pose.Rotation[1],
                (float)pose.Rotation[2],
                (float)pose.Rotation[3]
            )
        );
    }

    Vector3 Map(TrackLocation location)
    {
        var pose = Bound.Track.TrackPose(FollowAnchor.At(location));
        return new Vector3((float)pose.Position[0], (float)pose.Position[1], (float)pose.Position[2]);
    }
}
