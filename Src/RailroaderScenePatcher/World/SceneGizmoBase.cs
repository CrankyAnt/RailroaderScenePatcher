// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Game.Events;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Gizmos;
using UnityEngine.InputSystem;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Shared host lifecycle for scene-patch TransformGizmo controllers: editor validation, drag-cancellation hooks,
    // world-origin shifting, input gating, and teardown on Escape, focus loss, disable, or destroy.
    [DefaultExecutionOrder(-10000)]
    public abstract class SceneGizmoBase : MonoBehaviour {
        protected TransformGizmo visual;
        protected MapEditorController controller;
        internal MapEditorAttachment attachment;
        protected TargetIdentity identity;
        IDisposable hooks;
        protected bool stopping;
        bool worldHooks;
        float activated;

        internal bool Shown => !stopping && visual != null;
        internal bool Closed => stopping;
        internal abstract bool Active { get; }
        internal abstract void Cancel();
        internal abstract void Close();

        protected abstract void RegisterCurrent();
        protected abstract void UnregisterCurrent();
        protected abstract void Begin();
        protected abstract void Preview(TransformGizmoDelta delta);
        protected abstract void Complete();

        protected void RequireController() {
            controller = MapEditorController.Shared;
            if (controller == null || !ReferenceEquals(controller.MapEditor, attachment.MapEditor))
                throw new EditRefusal("The Map Editor changed");
        }

        protected void RequireIdleNativeGizmo() {
            var native = MapEditorAccess.NativeVisual(controller.TransformGizmo);
            if (native == null) throw new InvalidOperationException("The Map Editor gizmo is unavailable");
            if (native.IsDragging) throw new EditRefusal("The Map Editor gizmo is being dragged. " + WindowGuidance.ReleaseNativeGizmo);
        }

        protected void AttachVisual(string hookId, TransformGizmoMode mode, Vector3 position, Quaternion rotation, Func<GizmoConstraint, bool> constraintFilter = null) {
            hooks = NativeGizmoInput.InstallDragCancellation(hookId, () => Active, attachment.MapEditor, attachment.Manager, Cancel);
            WorldInputHooks.Acquire(); worldHooks = true;
            RegisterCurrent();
            visual = gameObject.AddComponent<TransformGizmo>();
            visual.Camera = Camera.main;
            if (visual.Camera == null) throw new InvalidOperationException("The Map Editor camera is unavailable");
            visual.Space = TransformGizmoSpace.Local; visual.Mode = mode; visual.Visible = true;
            if (constraintFilter != null) visual.ConstraintFilter = constraintFilter;
            visual.SetPose(position, rotation);
            activated = Time.unscaledTime;
            visual.CanStartDrag = CanDrag;
            visual.DragStarted += Begin; visual.DragUpdated += Preview; visual.DragEnded += Complete;
            EventBus.Subscribe<WorldDidMoveEvent>(this, OriginChanged);
        }

        protected virtual bool CanDrag() => CanStartDragBase();

        protected bool CanStartDragBase() {
            if (!Shown || Time.unscaledTime - activated < 0.2f || attachment.Session.Blocked != null) return false;
            return NativeGizmoInput.CanStartDrag(controller) && !WorldInputHooks.NativeHandleTakesPress();
        }

        protected List<string> ReleaseHost() {
            var cleanup = new List<string>();
            try { EventBus.Unsubscribe(this); } catch (Exception e) { cleanup.Add(PatcherLog.Reason(e, useBaseException: true)); }
            if (visual != null) {
                visual.DragStarted -= Begin; visual.DragUpdated -= Preview; visual.DragEnded -= Complete;
                visual.enabled = false; visual.Visible = false; Destroy(visual); visual = null;
            }
            UnregisterCurrent();
            if (worldHooks) {
                worldHooks = false;
                try { WorldInputHooks.Release(); } catch (Exception e) { cleanup.Add(PatcherLog.Reason(e, useBaseException: true)); }
            }
            try { hooks?.Dispose(); } catch (Exception e) { cleanup.Add(PatcherLog.Reason(e, useBaseException: true)); }
            hooks = null;
            return cleanup;
        }

        void OriginChanged(WorldDidMoveEvent change) {
            if (Shown) visual.ShiftOrigin(change.Offset);
        }

        void Update() {
            if (!Shown) return;
            if (controller == null || !controller.isActiveAndEnabled || !ReferenceEquals(controller.MapEditor, attachment.MapEditor) || Camera.main == null || Mouse.current == null) { Close(); return; }
            if (Active && Keyboard.current?.escapeKey.wasPressedThisFrame == true) Cancel();
        }

        void OnApplicationFocus(bool focused) { if (!focused && Active) Cancel(); }
        void OnDisable() { if (!stopping) Close(); }
        void OnDestroy() { if (!stopping) Close(); }
    }
}
