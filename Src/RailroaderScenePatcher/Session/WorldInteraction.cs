// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class WorldInteraction(
    Func<NativeTrackPoses?> poses,
    Action snapCleared,
    (Func<object?> Target, Func<string> Key, Func<bool> Pending, Func<bool> Busy) gizmoReads
)
{
    int gizmoEnded = -10;
    string? gizmoArmKey;
    object? gizmoHandle;

    internal SpatialSelection? Selection { get; private set; }
    internal SnapController? Snap { get; private set; }
    internal SnapRequest? PreparedSnap { get; private set; }
    internal bool ChoosingSnap { get; private set; }
    internal GizmoController? Gizmo { get; private set; }
    internal ConfirmedSelection? PickedTrackSelection { get; private set; }

    internal bool GizmoActive
    {
        get
        {
            var gizmo = Gizmo;
            return gizmo != null && gizmo.Active;
        }
    }
    internal bool GizmoShown
    {
        get
        {
            var gizmo = Gizmo;
            return gizmo != null && gizmo.Shown;
        }
    }
    internal bool GizmoHolding
    {
        get
        {
            var gizmo = Gizmo;
            return gizmo != null && gizmo.Holding;
        }
    }
    internal string? GizmoState
    {
        get
        {
            var gizmo = Gizmo;
            return gizmo != null && gizmo.Shown ? gizmo.State : null;
        }
    }
    internal bool HasPickedBinding =>
        PickedTrackSelection != null && ReferenceEquals(PickedTrackSelection, Selection?.Confirmed);
    internal bool GizmoJustEnded => Time.frameCount <= gizmoEnded + 1;
    internal NativeTrackPoses? Poses => poses();
    internal bool TrackGraph => poses() != null;
    internal bool ComplexMarkerTakesClick
    {
        get
        {
            var pointer = Input.mousePosition;
            return Selection?.TakesComplexMarkerClick(new Vector2(pointer.x, Screen.height - pointer.y)) == true;
        }
    }

    internal void Start(SpatialSelection selection) => Selection = selection;

    internal void Release()
    {
        Selection?.Release();
        Selection = null;
    }

    internal void StopSelecting() => Selection?.StopSelecting();

    internal void Attach(SnapController snap) => Snap = snap;

    internal void Detach()
    {
        ClearPickedTrack();
        ClearSnap();
        Snap = null;
        CloseGizmo();
    }

    internal void ResetSnap()
    {
        PreparedSnap = null;
        ChoosingSnap = false;
    }

    internal void ChooseSnap() => ChoosingSnap = Selection?.Pending != null;

    internal void EndSnapChoice() => ChoosingSnap = false;

    internal void PrepareSnap(
        TargetIdentity identity,
        InspectedTarget pinned,
        ConfirmedSelection? confirmed,
        SelectionCandidate choice
    ) =>
        PreparedSnap = (Snap ?? throw new InvalidOperationException("Snapping is unavailable.")).Prepare(
            identity,
            pinned,
            confirmed,
            choice
        );

    internal bool DiscardSnap()
    {
        var choosing = ChoosingSnap;
        if (choosing)
            Selection?.Cancel();
        Selection?.Consume();
        ResetSnap();
        return choosing;
    }

    internal void ClearSnap()
    {
        ResetSnap();
        snapCleared();
    }

    internal void PickTrack(ConfirmedSelection? picked) => PickedTrackSelection = picked;

    internal void ClearPickedTrack() => PickedTrackSelection = null;

    internal (TrackLocation? At, bool Found) Locate(ConfirmedSelection picked, string segment) =>
        picked.ClickedPoint is { } point && poses() is { } graph
            ? (
                graph.Nearest(
                    segment,
                    SceneCoordinates.ToScene(new Vector3((float)point[0], (float)point[1], (float)point[2]))
                ),
                true
            )
            : (null, false);

    internal GizmoController OpenGizmo(GameObject root) => Gizmo = root.AddComponent<GizmoController>();

    internal void DropGizmo() => Gizmo = null;

    internal void CloseGizmo()
    {
        var pending = Gizmo;
        Gizmo = null;
        if (pending != null)
            pending.Close();
    }

    internal void CancelGizmoDrag()
    {
        var gizmo = Gizmo;
        if (gizmo != null)
            gizmo.Cancel();
    }

    internal void SetGizmoMode(global::UI.Gizmos.TransformGizmoMode mode)
    {
        var gizmo = Gizmo;
        if (gizmo != null)
            gizmo.SetMode(mode);
    }

    internal bool TryGizmoPlacement(out Vector3 map, out Quaternion rotation)
    {
        var gizmo = Gizmo;
        if (gizmo != null)
            return gizmo.TryPlacement(out map, out rotation);
        map = default;
        rotation = default;
        return false;
    }

    internal void EndGizmo()
    {
        Gizmo = null;
        gizmoEnded = Time.frameCount;
        gizmoArmKey = null;
    }

    internal void MarkGizmoEnded() => gizmoEnded = Time.frameCount;

    internal bool Arm()
    {
        if (Gizmo != null && Gizmo.Closed)
            Gizmo = null;
        var target = gizmoReads.Target();
        if (target == null)
        {
            if (Gizmo != null && !Gizmo.Active)
                CloseGizmo();
            gizmoArmKey = null;
            return false;
        }
        var armKey = gizmoReads.Key();
        if (Gizmo != null)
        {
            if (Gizmo.Active)
                return false;
            if (armKey == gizmoArmKey)
            {
                if (Gizmo.Holding && !gizmoReads.Pending())
                    CloseGizmo();
                return false;
            }
            if (ReferenceEquals(gizmoHandle, target))
                Gizmo.Hold();
            else
                CloseGizmo();
        }
        else if (armKey == gizmoArmKey)
            return false;
        if (gizmoReads.Busy())
            return false;
        gizmoArmKey = armKey;
        gizmoHandle = target;
        return true;
    }
}
