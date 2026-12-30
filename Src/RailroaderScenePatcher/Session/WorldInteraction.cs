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
    (Func<object?> Target, Func<string> Key, Func<bool> Pending, Func<bool> Busy) gizmoReads
)
{
    int gizmoEnded = -10;
    string? gizmoArmKey,
        gizmoHeldKey;
    object? gizmoHandle;

    internal SpatialSelection? Selection { get; private set; }
    internal SnapController? Snap { get; private set; }
    internal GizmoController? Gizmo { get; private set; }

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
    internal bool GizmoJustEnded => Time.frameCount <= gizmoEnded + 1;
    internal NativeTrackPoses? Poses => poses();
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
        Snap = null;
        CloseGizmo();
    }

    internal TrackLocation? Locate(PickedTrack picked, Action<(string Reason, bool ClickAgain)> refuse)
    {
        TrackLocation? Refuse(string reason, bool clickAgain = true)
        {
            refuse((reason, clickAgain));
            return null;
        }
        if (poses() is not { } graph)
            return Refuse(
                "the patcher can't locate your click on the track because it can't access the track graph in this game build",
                clickAgain: false
            );
        if (picked.Identity.Identifier is not { } segment)
            return Refuse("the clicked track has no segment ID");
        if (picked.ClickedPoint is not { } point)
            return Refuse("the patcher couldn't find the point you clicked on the track segment");
        try
        {
            var clicked = new Vector3((float)point[0], (float)point[1], (float)point[2]);
            return graph.Nearest(segment, SceneCoordinates.ToScene(clicked));
        }
        catch (Exception e)
        {
            return Refuse(PatcherLog.Reason(e, useBaseException: true).TrimEnd('.'));
        }
    }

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

    internal void HoldGizmo()
    {
        var gizmo = Gizmo;
        if (gizmo != null)
            gizmo.Hold();
        gizmoHeldKey = null;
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

    internal void RearmGizmo() => gizmoArmKey = null;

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
            {
                if (!Gizmo.Holding || gizmoHeldKey != armKey)
                    Gizmo.Hold();
                gizmoHeldKey = armKey;
            }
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
