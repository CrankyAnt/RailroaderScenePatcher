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

namespace RailroaderScenePatcher.World {
    // The distance gizmo of a crossing pad: the native move gizmo, standing on the pad's track location, that moves along
    // the entered segment. Only its move handles along the track and in the ground plane take a drag.
    [DefaultExecutionOrder(-10000)]
    public sealed class PadDistanceGizmo : SceneGizmoBase {
        const string HookId = "CrankyAnt.ScenePatcher.PadDistanceGizmo";
        static PadDistanceGizmo current;
        NativeTrackPoses track;
        bool dragging;
        Vector3 anchor;
        TrackLocation start, live, dragStart;
        PadBindingGesture gesture;
        Func<TrackLocation, PadBindingGesture> beginGesture;
        Action<TrackLocation> moved;
        Action<TrackLocation, TrackLocation> released;
        Action<Exception> cancelled;

        internal static bool IsShown => current?.Shown == true;
        internal static TransformGizmo Visual => IsShown ? current.visual : null;
        internal static bool IsDragging => current?.Active == true;
        internal static bool Blocking { get; set; }
        internal bool HandleUnderPointer => Shown && visual.IsInteracting && WorldInputHooks.PlacementVisible && !NativeGizmoInput.BoxOwnsPointer(controller);
        internal override bool Active => Shown && dragging;
        internal string Segment => start?.Segment;
        internal TrackLocation Location => live ?? start;

        internal void Initialize(MapEditorAttachment attachment, NativeTrackPoses track, TargetIdentity identity, TrackLocation start,
            Func<TrackLocation, PadBindingGesture> beginGesture, Action<TrackLocation> moved, Action<TrackLocation, TrackLocation> released, Action<Exception> cancelled) {
            this.attachment = attachment; this.track = track; this.identity = identity; this.start = start;
            this.beginGesture = beginGesture; this.moved = moved; this.released = released; this.cancelled = cancelled;
            try {
                if (current != null || GizmoController.IsShown) throw new EditRefusal("Another scene-patch gizmo is shown");
                RequireController();
                RequireIdleNativeGizmo();
                var pose = Pose(start);
                AttachVisual(HookId, TransformGizmoMode.Move, pose.Key, pose.Value,
                    constraint => constraint == GizmoConstraint.AxisZ || constraint == GizmoConstraint.PlaneXZ);
            } catch { Stop(); throw; }
        }

        protected override void RegisterCurrent() { current = this; }
        protected override void UnregisterCurrent() { if (ReferenceEquals(current, this)) { current = null; Blocking = false; } }

        internal void Retarget(TrackLocation location) {
            if (!Shown || dragging) return;
            var pose = Pose(location);
            start = location; live = null;
            visual.SetPose(pose.Key, pose.Value);
        }

        protected override void Begin() {
            WorldInputHooks.PlacementAction();
            dragging = true; live = null;
            try {
                var length = PadDistance.Length(track, start.Segment) ?? throw new InvalidOperationException("The pad's track segment is unavailable");
                dragStart = PadDistance.FromEndA(start, length);
                anchor = Map(dragStart);
                gesture = beginGesture(dragStart);
            } catch (Exception e) { Finish(false, e); }
        }

        protected override void Preview(TransformGizmoDelta delta) {
            if (!Active || delta.Kind != GizmoTransformKind.Move) return;
            try {
                var dragged = anchor + delta.TotalTranslation;
                var location = delta.TotalTranslation.sqrMagnitude == 0
                    ? dragStart : PadDistance.At(track, start.Segment, new double[] { dragged.x, dragged.y, dragged.z });
                var pose = Pose(location);
                visual.SetPose(pose.Key, pose.Value);
                if (!PadDistance.Same(live ?? dragStart, location)) {
                    live = location;
                    gesture.Move(location);
                    moved?.Invoke(location);
                }
            } catch (Exception e) { Finish(false, e); }
        }

        void LateUpdate() {
            if (!Active) return;
            try { gesture.PreviewFrame(Time.frameCount); }
            catch (Exception e) { Finish(false, e); }
        }

        protected override void Complete() { if (Active) Finish(true); }

        void Finish(bool commit, Exception problem = null) {
            dragging = false;
            TrackLocation final = null;
            try {
                if (commit) final = gesture.Complete();
                else gesture?.Cancel();
            } catch (Exception e) {
                attachment.Fault.Fail(EditingFailure.GizmoRestore, e.Message, identity.Path);
                problem = e;
            } finally {
                gesture = null;
                Stop();
            }
            if (commit && problem == null) released?.Invoke(dragStart, final);
            else cancelled?.Invoke(problem);
        }

        internal override void Cancel() {
            if (dragging) Finish(false);
            else Stop();
        }
        internal override void Close() => Cancel();

        void Stop() {
            if (stopping) return;
            stopping = true;
            var cleanup = ReleaseHost();
            if (cleanup.Count != 0) attachment?.Fault.Fail(EditingFailure.GizmoCleanup, String.Join("; ", cleanup), null);
            if (gameObject != null) Destroy(gameObject);
        }

        System.Collections.Generic.KeyValuePair<Vector3, Quaternion> Pose(TrackLocation location) {
            var length = PadDistance.Length(track, location.Segment) ?? throw new ReferenceCheckException("Segment " + location.Segment + " is missing",
                ReferenceReadout.Location(location, ReferenceStatus.Missing));
            var fromA = location.End == "a" ? location.Distance : length - location.Distance;
            var pose = track.TrackPose(TrackAnchor.At(new TrackLocation(location.Segment, "a", Math.Max(0, Math.Min(length, fromA)))));
            var map = new Vector3((float)pose.Position[0], (float)pose.Position[1], (float)pose.Position[2]);
            return new System.Collections.Generic.KeyValuePair<Vector3, Quaternion>(NativeInventory.MarkPosition(map), new Quaternion((float)pose.Rotation[0], (float)pose.Rotation[1], (float)pose.Rotation[2], (float)pose.Rotation[3]));
        }

        Vector3 Map(TrackLocation location) {
            var pose = track.TrackPose(TrackAnchor.At(location));
            return new Vector3((float)pose.Position[0], (float)pose.Position[1], (float)pose.Position[2]);
        }
    }
}
