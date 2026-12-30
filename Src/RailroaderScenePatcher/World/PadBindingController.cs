// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class BindingEnds(string segment, double[] a, double[] b, int read)
{
    internal string Segment { get; } = segment;
    internal double[] A { get; } = a;
    internal double[] B { get; } = b;
    internal int Read { get; } = read;
}

internal sealed class PadBindingController(
    WorldInteraction world,
    Func<MapEditorAttachment?> attachment,
    Func<SceneCapabilities?> capabilities,
    Func<SceneObservation?> selected,
    string[] fields,
    EditFeedback feedback,
    Transform parent,
    (
        Func<bool> ConnectionsOpen,
        Func<string?> EditBlock,
        Func<bool> Busy,
        Func<bool> Refreshing,
        Func<string?> ChangeStamp,
        Func<bool> FieldEdited
    ) reads,
    (Action ApplyBinding, Action FieldsShown, Action RequestRefresh, Action<Exception> GizmoUnavailable) acts
)
{
    PadDistanceGizmo? padGizmo;
    string? padGizmoKey;
    object? failureShownFor;
    string[]? padDragFields;
    int endsFrame = -1;
    BindingEnds? ends;

    internal bool Shown
    {
        get
        {
            var gizmo = padGizmo;
            return gizmo != null && gizmo.Shown;
        }
    }
    internal bool Dragging
    {
        get
        {
            var gizmo = padGizmo;
            return gizmo != null && gizmo.Active;
        }
    }
    bool IsPad => selected()?.Identity.Structure == CrossingPadScene.Structure;

    internal void Arm()
    {
        var standing = padGizmo;
        if (standing != null && standing.Closed)
            padGizmo = null;
        if (Dragging)
            return;
        if (!reads.ConnectionsOpen() || !ReferenceEquals(failureShownFor, selected()?.Handle))
            failureShownFor = null;
        if (
            !PadBindingWindow.ShowsPadGizmo(
                IsPad,
                reads.ConnectionsOpen(),
                reads.EditBlock() == null,
                world.Selection?.Pending != null
            )
            || attachment() is not { } map
            || world.Poses is not { } poses
            || reads.Busy()
        )
        {
            Cancel();
            padGizmoKey = null;
            return;
        }
        if (reads.Refreshing())
            return;
        TrackLocation? start;
        try
        {
            start = PadDistance.Start(poses, fields[0], EnteredEditValues.TrackLocation(fields));
        }
        catch (Exception e)
        {
            Cancel();
            ShowFailure(e);
            return;
        }
        if (start == null)
        {
            Cancel();
            padGizmoKey = null;
            return;
        }
        var key =
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(selected())
            + "|"
            + reads.ChangeStamp()
            + "|"
            + start.Segment;
        if (key == padGizmoKey)
        {
            var shown = padGizmo;
            if (shown != null && !PadDistance.Same(shown.Location, start))
                try
                {
                    shown.Retarget(start);
                }
                catch
                {
                    Cancel();
                }
            return;
        }
        Cancel();
        padGizmoKey = key;
        GameObject? root = null;
        try
        {
            root = new GameObject("CrankyAnt Scene Patcher pad distance gizmo");
            root.transform.SetParent(parent, false);
            padGizmo = root.AddComponent<PadDistanceGizmo>();
            padGizmo.Initialize(
                map,
                poses,
                (selected() ?? throw new InvalidOperationException("No object is open in the inspector")).Identity,
                start,
                BeginDrag,
                Moved,
                Released,
                Cancelled,
                () => world.ComplexMarkerTakesClick
            );
            feedback.ClearPlace(EditFeedback.GizmoStartPlace);
            failureShownFor = null;
        }
        catch (Exception e)
        {
            padGizmo = null;
            if (root != null)
                UnityEngine.Object.Destroy(root);
            ShowFailure(e);
        }
    }

    void ShowFailure(Exception problem)
    {
        if (failureShownFor != null || selected() is not { } pad)
            return;
        failureShownFor = pad.Handle;
        acts.GizmoUnavailable(problem);
    }

    internal void Cancel()
    {
        var standing = padGizmo;
        padGizmo = null;
        padGizmoKey = null;
        if (standing != null)
            standing.Close();
    }

    internal void CancelDrag()
    {
        var gizmo = padGizmo;
        if (gizmo != null)
            gizmo.Cancel();
    }

    PadBindingGesture BeginDrag(TrackLocation start)
    {
        var inspected = selected();
        var padWorld = capabilities()?.ModObjectWorld is ModObjectWorld mods ? mods.PadWorld : null;
        return new PadBindingGesture(start, () =>
        {
            var target = inspected ?? throw new InvalidOperationException("No object is open in the inspector");
            var map = attachment() ?? throw new EditRefusalException(CrossingPadWorld.EditingUnavailable);
            var guard = map.Session.GuardOutcome(target.Identity);
            if (guard != null)
                throw new EditRefusalException(guard.Error);
            var scene = capabilities() ?? throw new EditRefusalException(CrossingPadWorld.EditingUnavailable);
            var observed = scene.Observe(target.Handle, target.Identity);
            if (!target.Matches(observed))
                throw new EditRefusalException(InspectedTarget.Changed(target, observed));
            if (padWorld == null)
                throw new EditRefusalException(CrossingPadWorld.EditingUnavailable);
            return padWorld.Preview(target.Handle);
        });
    }

    void Moved(TrackLocation location)
    {
        world.StopSelecting();
        padDragFields ??= (string[])fields.Clone();
        if (!EnteredEditValues.FillTrackLocation(fields, location))
            return;
        acts.FieldsShown();
    }

    void Released(TrackLocation start, TrackLocation? location)
    {
        var before = padDragFields;
        padDragFields = null;
        padGizmoKey = null;
        world.MarkGizmoEnded();
        PadBindingWindow.ReleasePad(fields, before, start, location, acts.ApplyBinding);
        acts.FieldsShown();
        acts.RequestRefresh();
    }

    internal bool EditBlocks() =>
        PadBindingWindow.PadGizmoBlocks(
            HandleUnderPointer(),
            Dragging,
            IsPad && reads.ConnectionsOpen() && reads.FieldEdited()
        );

    bool HandleUnderPointer()
    {
        var gizmo = padGizmo;
        return gizmo != null && gizmo.HandleUnderPointer;
    }

    void Cancelled(Exception? problem)
    {
        if (padDragFields != null)
        {
            Array.Copy(padDragFields, fields, fields.Length);
            padDragFields = null;
            acts.FieldsShown();
        }
        padGizmoKey = null;
        world.MarkGizmoEnded();
        if (problem != null)
            feedback.Refuse(PatcherBehaviour.BindingPlace, "Track binding", problem.Message);
        acts.RequestRefresh();
    }

    internal TrackLocation StoredBinding(TrackLocation entered)
    {
        double? length = null;
        try
        {
            if (IsPad && world.Poses is { } poses)
                length = PadDistance.Length(poses, entered.Segment);
        }
        catch
        {
            length = null;
        }
        return PadBindingWindow.StoredBinding(entered, IsPad, length);
    }

    internal void UseFields()
    {
        if (PadBindingWindow.DefaultEnd(fields))
            acts.FieldsShown();
    }

    internal string? SegmentLengthNow() => PadBindingWindow.SegmentLength(fields[0], EnteredSegmentLength());

    internal string PadEndNoteNow() => PadBindingWindow.PadEndNote(fields, EnteredSegmentLength());

    double? EnteredSegmentLength()
    {
        try
        {
            return world.Poses is { } poses ? PadDistance.Length(poses, fields[0]) : null;
        }
        catch
        {
            return null;
        }
    }

    internal BindingEnds? MarkedEnds()
    {
        if (endsFrame == Time.frameCount)
            return ends;
        endsFrame = Time.frameCount;
        var segment =
            IsPad && reads.ConnectionsOpen()
                ? PadBindingWindow.MarkedEnds(reads.FieldEdited(), Dragging, fields[0])
                : null;
        if (segment == null || world.Poses is not { } poses)
            return ends = null;
        if (ends != null && ends.Segment == segment && Time.frameCount < ends.Read + 20)
            return ends;
        try
        {
            if (PadDistance.Length(poses, segment) == null)
                return ends = null;
            ends = new BindingEnds(
                segment,
                poses.TrackPose(FollowAnchor.At(new TrackLocation(segment, "a", 0))).Position,
                poses.TrackPose(FollowAnchor.At(new TrackLocation(segment, "b", 0))).Position,
                Time.frameCount
            );
        }
        catch
        {
            ends = null;
        }
        return ends;
    }
}
