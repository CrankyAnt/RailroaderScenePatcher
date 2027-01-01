// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Game.Events;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Gizmos;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RailroaderScenePatcher.World;

[DefaultExecutionOrder(-10000)]
public abstract class SceneGizmoBase : MonoBehaviour
{
    private protected TransformGizmo? visual;
    private protected MapEditorController? controller;
    private protected MapEditorAttachment? attachment;
    private protected TargetIdentity? identity;
    IDisposable? hooks;
    private protected bool stopping;
    bool worldHooks;
    float activated;
    (HandlePress Handle, Vector3 CameraPosition, Quaternion CameraRotation)? press;

    internal bool Shown => !stopping && visual != null;
    internal bool Closed => stopping;
    internal abstract bool Active { get; }
    internal abstract void Cancel();
    internal abstract void Close();

    protected abstract void RegisterCurrent();
    protected abstract void UnregisterCurrent();
    protected abstract void Begin();
    protected abstract void Pose();
    protected abstract void Preview(TransformGizmoDelta delta);
    protected abstract void PreviewFailed(Exception problem);
    protected abstract void Complete();

    private protected MapEditorAttachment RequiredAttachment =>
        attachment ?? throw new InvalidOperationException("The gizmo has no Map Editor attachment");
    private protected TargetIdentity RequiredIdentity =>
        identity ?? throw new InvalidOperationException("The gizmo has no target");

    private protected MapEditorController RequireController()
    {
        var shared = MapEditorController.Shared;
        controller = shared;
        if (shared == null || !ReferenceEquals(shared.MapEditor, RequiredAttachment.MapEditor))
            throw new EditRefusalException("The Map Editor changed");
        return shared;
    }

    private protected static void RequireIdleNativeGizmo(MapEditorController editor)
    {
        var native = MapEditorAccess.NativeVisual(editor.TransformGizmo);
        if (native == null)
            throw new InvalidOperationException("The Map Editor gizmo is unavailable");
        if (native.IsDragging)
            throw new EditRefusalException("Release the Map Editor gizmo before opening a Scene Patcher gizmo.");
    }

    protected TransformGizmo AttachVisual(
        string hookId,
        TransformGizmoMode mode,
        Vector3 position,
        Quaternion rotation,
        Func<GizmoConstraint, bool>? constraintFilter = null
    )
    {
        hooks = NativeGizmoInput.InstallDragCancellation(
            hookId,
            () => Active,
            RequiredAttachment.MapEditor,
            RequiredAttachment.Manager,
            Cancel
        );
        WorldInputHooks.Acquire();
        worldHooks = true;
        RegisterCurrent();
        var shown = gameObject.AddComponent<TransformGizmo>();
        visual = shown;
        var camera = Camera.main;
        shown.Camera = camera;
        if (camera == null)
            throw new InvalidOperationException("The Map Editor camera is unavailable");
        shown.Space = TransformGizmoSpace.Local;
        shown.Mode = mode;
        shown.Visible = true;
        if (constraintFilter != null)
            shown.ConstraintFilter = constraintFilter;
        shown.SetPose(position, rotation);
        activated = Time.unscaledTime;
        shown.CanStartDrag = CanDrag;
        shown.DragStarted += Press;
        shown.DragUpdated += Follow;
        shown.DragEnded += Complete;
        EventBus.Subscribe<WorldDidMoveEvent>(this, OriginChanged);
        return shown;
    }

    void Press()
    {
        var camera = CameraPose();
        press = (new HandlePress(Pointer()), camera.Position, camera.Rotation);
        Begin();
    }

    void Follow(TransformGizmoDelta delta)
    {
        if (!Active || press is not { } held)
            return;
        try
        {
            var camera = CameraPose();
            var cameraMoved =
                (camera.Position - held.CameraPosition).magnitude > PlacementMath.PositionTolerance
                || camera.Rotation != held.CameraRotation;
            if (held.Handle.Drags(Pointer(), cameraMoved))
                Preview(delta);
            else
                Pose();
        }
        catch (Exception e)
        {
            PreviewFailed(e);
        }
    }

    static ScreenPoint Pointer()
    {
        var pointer = Mouse.current.position.ReadValue();
        return new ScreenPoint(pointer.x, pointer.y);
    }

    (Vector3 Position, Quaternion Rotation) CameraPose()
    {
        var shown = visual;
        if (shown == null)
            throw new InvalidOperationException("The gizmo is hidden");
        var camera = shown.Camera.transform;
        return (SceneCoordinates.ToMap(camera.position), camera.rotation);
    }

    protected virtual bool CanDrag() => CanStartDragBase();

    protected bool CanStartDragBase()
    {
        if (!Shown || Time.unscaledTime - activated < 0.2f || RequiredAttachment.Session.Blocked != null)
            return false;
        var editor = controller;
        return editor != null && NativeGizmoInput.CanStartDrag(editor) && !WorldInputHooks.NativeHandleTakesPress();
    }

    protected List<string> ReleaseHost()
    {
        var cleanup = new List<string>();
        try
        {
            EventBus.Unsubscribe(this);
        }
        catch (Exception e)
        {
            cleanup.Add(PatcherLog.Reason(e, useBaseException: true) ?? "");
        }
        var shown = visual;
        if (shown != null)
        {
            shown.DragStarted -= Press;
            shown.DragUpdated -= Follow;
            shown.DragEnded -= Complete;
            shown.enabled = false;
            shown.Visible = false;
            Destroy(shown);
            visual = null;
        }
        UnregisterCurrent();
        if (worldHooks)
        {
            worldHooks = false;
            try
            {
                WorldInputHooks.Release();
            }
            catch (Exception e)
            {
                cleanup.Add(PatcherLog.Reason(e, useBaseException: true) ?? "");
            }
        }
        try
        {
            hooks?.Dispose();
        }
        catch (Exception e)
        {
            cleanup.Add(PatcherLog.Reason(e, useBaseException: true) ?? "");
        }
        hooks = null;
        return cleanup;
    }

    void OriginChanged(WorldDidMoveEvent change)
    {
        var shown = visual;
        if (!stopping && shown != null)
            shown.ShiftOrigin(change.Offset);
    }

    void Update()
    {
        if (!Shown)
            return;
        var editor = controller;
        if (
            editor == null
            || !editor.isActiveAndEnabled
            || !ReferenceEquals(editor.MapEditor, RequiredAttachment.MapEditor)
            || Camera.main == null
            || Mouse.current == null
        )
        {
            Close();
            return;
        }
        if (Active && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            Cancel();
    }

    void OnApplicationFocus(bool focused)
    {
        if (!focused && Active)
            Cancel();
    }

    void OnDisable()
    {
        if (!stopping)
            Close();
    }

    void OnDestroy()
    {
        if (!stopping)
            Close();
    }
}
