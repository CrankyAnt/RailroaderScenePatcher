// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class WorldChoice(Func<NativeTrackPoses?> poses, Action snapCleared) {
    int gizmoEnded = -10;
    string? gizmoArmKey;
    object? gizmoHandle;

    internal SpatialSelection? Selection { get; private set; }
    internal SnapController? Snap { get; private set; }
    internal SnapRequest? PreparedSnap { get; set; }
    internal bool ChoosingSnap { get; set; }
    internal GizmoController? Gizmo { get; private set; }
    internal TrackLocation? PickedTrackLocation { get; private set; }
    internal ConfirmedSelection? PickedTrackSelection { get; private set; }

    internal bool HasPickedBinding => PickedTrackSelection != null && ReferenceEquals(PickedTrackSelection, Selection?.Confirmed);
    internal bool GizmoJustEnded => Time.frameCount <= gizmoEnded + 1;
    internal bool TrackGraph => poses() != null;

    internal void Start(SpatialSelection selection) => Selection = selection;

    internal void Release() { Selection?.Release(); Selection = null; }

    internal void Attach(SnapController snap) => Snap = snap;

    internal void Detach() {
        ClearPickedTrack();
        ClearSnap(); Snap = null;
        CloseGizmo();
    }

    internal void ResetSnap() { PreparedSnap = null; ChoosingSnap = false; }

    internal void ClearSnap() { ResetSnap(); snapCleared(); }

    internal void PickTrack(ConfirmedSelection? picked) => PickedTrackSelection = picked;

    internal void PlaceTrack(TrackLocation? at) => PickedTrackLocation = at;

    internal void ClearPickedTrack() { PickedTrackLocation = null; PickedTrackSelection = null; }

    internal (TrackLocation? At, bool Found) Locate(SpatialCandidate candidate, string segment) {
        var point = Selection!.ClickedPoint(candidate);
        return point == null ? (null, false) : (poses()!.Nearest(segment, SceneCoordinates.ToScene(point.Value)), true);
    }

    internal GizmoController OpenGizmo(GameObject root) => Gizmo = root.AddComponent<GizmoController>();

    internal void DropGizmo() => Gizmo = null;

    internal void CloseGizmo() { var pending = Gizmo; Gizmo = null; pending?.Close(); }

    internal void EndGizmo() { Gizmo = null; gizmoEnded = Time.frameCount; gizmoArmKey = null; }

    internal void MarkGizmoEnded() => gizmoEnded = Time.frameCount;

    internal bool Arm(Func<bool> wanted, Func<string> key, Func<object> handle, Func<bool> pending, Func<bool> busy) {
        if (Gizmo != null && Gizmo.Closed) Gizmo = null;
        if (!wanted()) { if (Gizmo != null && !Gizmo.Active) CloseGizmo(); gizmoArmKey = null; return false; }
        var armKey = key();
        if (Gizmo != null) {
            if (Gizmo.Active) return false;
            if (armKey == gizmoArmKey) { if (Gizmo.Holding && !pending()) CloseGizmo(); return false; }
            if (ReferenceEquals(gizmoHandle, handle())) Gizmo.Hold(); else CloseGizmo();
        } else if (armKey == gizmoArmKey) return false;
        if (busy()) return false;
        gizmoArmKey = armKey; gizmoHandle = handle();
        return true;
    }
}
