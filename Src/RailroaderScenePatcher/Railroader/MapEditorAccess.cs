// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Cameras;
using Core;
using Game;
using Game.MapEditor;
using Game.State;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using Track.Data;
using UI;
using UI.Common;
using UI.Gizmos;
using UnityEngine;
using EditorMode = UI.CarEditor.DefinitionEditorModeController;
using GameManager = UI.Menu.GlobalGameManager;

namespace RailroaderScenePatcher.Railroader;

internal static class MapEditorAccess
{
    const BindingFlags Flags = HarmonyHost.AllFlags;

    static readonly bool hasUndoStacks =
        MemberCheck.Field<UndoManager>("_undoStack", typeof(IEnumerable))
        && MemberCheck.Field<UndoManager>("_redoStack", typeof(IEnumerable))
        && MemberCheck.Property(
            typeof(UndoManager).GetNestedType("UndoGroup", BindingFlags.Public | BindingFlags.NonPublic),
            "Actions",
            typeof(IEnumerable<Action>)
        );
    static readonly bool hasCurrentUndoGroup = MemberCheck.Field<UndoManager>(
        "_currentGroup",
        typeof(UndoManager).GetNestedType("UndoGroup", BindingFlags.Public | BindingFlags.NonPublic)
    );
    static readonly bool hasSessionAlerts =
        MemberCheck.Field<ModalAlertController>("_sessionAlerts", typeof(List<ModalAlert>))
        && MemberCheck.Method<ModalAlert>("Dismiss", typeof(void));
    static readonly bool hasMapEditorDirtyFields =
        MemberCheck.Field<MapEditor>("_cleanChangeCount", typeof(int))
        && MemberCheck.Field<MapEditor>("_upgradedOnLoad", typeof(bool));
    static readonly bool hasControllerPicker =
        MemberCheck.Method(MemberCheck.FieldType<MapEditorController>("_picker"), "PickBest", null, typeof(Vector2))
        && MemberCheck.Method<MapEditorController>("PickHandle", null, typeof(Vector2))
        && MemberCheck.Method<MapEditorController>("PickSegment", null, typeof(Vector2));
    static readonly bool hasGizmoFields =
        MemberCheck.Field<MapEditorTransformGizmo>("_gizmo", typeof(TransformGizmo))
        && MemberCheck.Field<TransformGizmo>("_controller", typeof(TransformGizmoController));
    static readonly bool hasBoxSelect = CheckBoxSelect();
    static readonly bool hasWorldTools = CheckWorldTools();
    static readonly Type? editorInput = typeof(MapEditorController).Assembly.GetType("UI.EditorInput", false);
    static readonly bool hasKeyboardBlocks =
        hasBoxSelect
        && MemberCheck.Method(editorInput, "IsTextFieldFocused", typeof(bool))
        && MemberCheck.Property(
            MemberCheck.FieldType<MapEditorController>("_terrainPaintTool"),
            "IsStroking",
            typeof(bool)
        );
    static readonly bool hasDeselectKey =
        hasKeyboardBlocks && MemberCheck.Property(editorInput, "DeselectPressed", typeof(bool));
    static readonly bool hasRestoreState = CheckRestoreState();
    static readonly bool hasEnablePriority = MemberCheck.Property<GameBehaviour>("EnablePriority", typeof(int));
    static readonly bool hasWindowField = MemberCheck.Field<MapEditorController>("_window", typeof(MapEditorWindow));
    static readonly bool hasRefreshWindowSelection = MemberCheck.Method<MapEditorController>(
        "RefreshWindowSelection",
        typeof(void)
    );
    static readonly bool hasCurrentCamera = MemberCheck.Field<CameraSelector>(
        "_currentCamera",
        typeof(ICameraSelectable)
    );
    static readonly bool hasCameraBusyFields =
        MemberCheck.Field<CameraSelector>("_initializationScope", typeof(ProgressScope))
        && MemberCheck.Field<CameraSelector>("_pendingJump", typeof((JumpTarget, CameraSelector.CameraIdentifier?)?));
    static readonly bool hasTrackSnapRadius = MemberCheck.Field(
        typeof(MapEditorController).Assembly.GetType("Game.MapEditor.TrackClickPicker", false),
        "SnapRadius",
        typeof(float)
    );

    static bool CheckBoxSelect()
    {
        var type = MemberCheck.FieldType<MapEditorController>("_boxSelectTool");
        return MemberCheck.Property(type, "IsDragging", typeof(bool))
            && MemberCheck.Property(type, "Armed", typeof(bool))
            && MemberCheck.Method(type, "Cancel");
    }

    static bool CheckWorldTools()
    {
        var paint = MemberCheck.FieldType<MapEditorController>("_terrainPaintTool");
        var tile = MemberCheck.FieldType<MapEditorController>("_terrainTileTool");
        var placement = MemberCheck.FieldType<MapEditorController>("_builtinPlacementTool");
        var anchor = MemberCheck.FieldType<MapEditorController>("_builtinAnchorTool");
        var span = MemberCheck.FieldType<MapEditorController>("_spanEndpointTool");
        return MemberCheck.Property(paint, "OwnsPointer")
            && MemberCheck.Property(paint, "Armed")
            && MemberCheck.Property(tile, "OwnsPointer")
            && MemberCheck.Property(tile, "Armed")
            && MemberCheck.Property(placement, "OwnsPointer")
            && MemberCheck.Property(anchor, "Target")
            && MemberCheck.Property(span, "OwnsPointer")
            && MemberCheck.Property(span, "EndpointAssign");
    }

    internal static float TrackClickSnapRadius()
    {
        MemberCheck.Require(hasTrackSnapRadius, "Game.MapEditor.TrackClickPicker.SnapRadius is missing");
        return ReadTrackSnapRadius();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float ReadTrackSnapRadius() => TrackClickPicker.SnapRadius;

    internal static void RequireUndoStacks(UndoManager? manager)
    {
        if (!hasUndoStacks || manager == null)
            throw new MissingMemberException("Native undo history members unavailable");
        if (!HasLiveStacks(manager))
            throw new MissingMemberException("Native undo history members unavailable");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool HasLiveStacks(UndoManager manager) => manager._undoStack != null && manager._redoStack != null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IReadOnlyList<object> OldestUndoGroups(UndoManager manager) => Oldest(manager._undoStack);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IReadOnlyList<object> OldestRedoGroups(UndoManager manager) => Oldest(manager._redoStack);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IReadOnlyList<Action> UndoGroupActions(object group)
    {
        if (!(group is UndoManager.UndoGroup typed) || typed.Actions == null)
            throw new InvalidOperationException("Native undo group actions unavailable");
        return typed.Actions.ToArray();
    }

    internal static void UndoGroup(UndoManager manager, string name, Action edit)
    {
        MemberCheck.Require(hasCurrentUndoGroup, typeof(UndoManager), "_currentGroup");
        manager.BeginUndoGrouping();
        try
        {
            manager.SetActionName(name);
            edit();
        }
        catch
        {
            ClearCurrentUndoGroup(manager);
            throw;
        }
        finally
        {
            manager.EndUndoGrouping();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ClearCurrentUndoGroup(UndoManager manager) => manager._currentGroup.Actions.Clear();

    static List<object> Oldest(IEnumerable stack)
    {
        var items = stack.Cast<object>().ToList();
        items.Reverse();
        return items;
    }

    internal static void RequireMapEditorDirtyFields() =>
        MemberCheck.Require(hasMapEditorDirtyFields, typeof(MapEditor), "_cleanChangeCount");

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int CleanChangeCount(MapEditor editor) => editor._cleanChangeCount;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool UpgradedOnLoad(MapEditor editor) => editor._upgradedOnLoad;

    internal static MapEditorWindow? WindowOf(MapEditorController? controller)
    {
        if (controller == null)
            return null;
        MemberCheck.Require(hasWindowField, typeof(MapEditorController), "_window");
        return ReadWindow(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static MapEditorWindow? ReadWindow(MapEditorController controller) => controller._window;

    internal static void RequireWorldInputMembers()
    {
        MemberCheck.Require(hasGizmoFields, typeof(MapEditorTransformGizmo), "_gizmo");
        MemberCheck.Require(hasControllerPicker, typeof(MapEditorController), "_picker");
    }

    internal static TransformGizmo? NativeVisual(MapEditorTransformGizmo? wrapper) =>
        wrapper == null ? null : ReadGizmo(wrapper);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static TransformGizmo? ReadGizmo(MapEditorTransformGizmo wrapper) => wrapper._gizmo;

    internal static TransformGizmoController? ControllerOf(TransformGizmo? visual) =>
        visual == null ? null : ReadGizmoController(visual);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static TransformGizmoController? ReadGizmoController(TransformGizmo visual) => visual._controller;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static ClickTarget TargetAt(MapEditorController controller, Vector2 screenPosition)
    {
        if (controller.PickHandle(screenPosition) != null || controller.PickSegment(screenPosition) != null)
            return ClickTarget.Other;
        return controller._picker?.PickBest(screenPosition) is not GizmoTarget target ? ClickTarget.Nothing
            : target.Selectable?.AsNode != null ? ClickTarget.TrackNode
            : ClickTarget.Other;
    }

    internal static bool BoxOwnsPointer(MapEditorController controller)
    {
        MemberCheck.Require(hasBoxSelect, typeof(MapEditorController), "_boxSelectTool");
        return ReadBoxOwnsPointer(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadBoxOwnsPointer(MapEditorController controller)
    {
        var box = controller._boxSelectTool;
        return box != null && (box.Armed || box.IsDragging);
    }

    internal static bool CancelBoxDrag(MapEditorController? controller)
    {
        if (controller == null)
            return false;
        MemberCheck.Require(hasBoxSelect, typeof(MapEditorController), "_boxSelectTool");
        return RunCancelBoxDrag(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool RunCancelBoxDrag(MapEditorController controller)
    {
        var box = controller._boxSelectTool;
        if (box == null || !box.IsDragging)
            return false;
        box.Cancel();
        return true;
    }

    internal static bool DeselectPressed() =>
        hasDeselectKey && MapEditorController.Shared != null && !IgnoresKeys() && ReadDeselectPressed();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadDeselectPressed() => EditorInput.DeselectPressed;

    internal static bool IgnoresKeys()
    {
        var controller = MapEditorController.Shared;
        return hasKeyboardBlocks && controller != null && ReadIgnoresKeys(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadIgnoresKeys(MapEditorController controller)
    {
        if (EditorInput.IsTextFieldFocused() || DtoFieldEditSession.AnySessionActive)
            return true;
        var gizmo = controller.TransformGizmo;
        return gizmo != null && gizmo.IsGizmoDragging
            || controller._terrainPaintTool is { IsStroking: true }
            || controller._boxSelectTool is { IsDragging: true };
    }

    internal static bool RefreshesWindowSelection => hasRefreshWindowSelection;

    internal static void RefreshWindowSelection(MapEditorController? controller)
    {
        if (controller == null)
            return;
        MemberCheck.Require(hasRefreshWindowSelection, typeof(MapEditorController), "RefreshWindowSelection");
        CallRefreshWindowSelection(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CallRefreshWindowSelection(MapEditorController controller) => controller.RefreshWindowSelection();

    internal static bool WorldToolOwnsPointer(MapEditorController controller)
    {
        MemberCheck.Require(hasWorldTools, typeof(MapEditorController), "_terrainPaintTool");
        return ReadWorldToolOwnsPointer(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadWorldToolOwnsPointer(MapEditorController controller)
    {
        var paint = controller._terrainPaintTool;
        if (paint != null && (paint.OwnsPointer || paint.Armed))
            return true;
        var tile = controller._terrainTileTool;
        if (tile != null && (tile.OwnsPointer || tile.Armed))
            return true;
        var placement = controller._builtinPlacementTool;
        if (placement != null && placement.OwnsPointer)
            return true;
        var anchor = controller._builtinAnchorTool;
        if (anchor != null && anchor.Target != null)
            return true;
        var span = controller._spanEndpointTool;
        return span != null && (span.OwnsPointer || span.EndpointAssign != null);
    }

    internal static bool HasCurrentCamera(CameraSelector? selector)
    {
        if (selector == null)
            return false;
        MemberCheck.Require(hasCurrentCamera, typeof(CameraSelector), "_currentCamera");
        var camera = ReadCurrentCamera(selector);
        return camera is UnityEngine.Object unityCamera ? unityCamera != null : camera != null;
    }

    internal static bool IsCameraBusy(CameraSelector? selector)
    {
        if (selector == null)
            return true;
        MemberCheck.Require(hasCameraBusyFields, typeof(CameraSelector), "_initializationScope/_pendingJump");
        return ReadCameraBusy(selector);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static object? ReadCurrentCamera(CameraSelector selector) => selector._currentCamera;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadCameraBusy(CameraSelector selector) =>
        selector._initializationScope != null || selector._pendingJump != null;

    internal static double[]? StrategyView(CameraSelector selector)
    {
        var camera = selector.strategyCamera;
        if (camera == null || selector.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy)
            return null;
        var state = camera.CaptureState();
        return String.IsNullOrEmpty(state.FollowCarId)
            ? new double[] { state.Distance, state.AngleX, state.AngleY }
            : null;
    }

    internal static void SetStrategyView(CameraSelector selector, IReadOnlyList<double> view)
    {
        var camera = selector.strategyCamera;
        if (camera == null)
            return;
        var place = SceneCoordinates.ToMap(camera.GroundPosition);
        camera.Restore(new StrategyCameraState(place, null, (float)view[0], (float)view[1], (float)view[2]));
    }

    internal static void SetStrategyPlace(CameraSelector selector, Vector3 place)
    {
        var camera = selector.strategyCamera;
        if (camera != null && StrategyView(selector) is { } view)
            camera.Restore(new StrategyCameraState(place, null, (float)view[0], (float)view[1], (float)view[2]));
    }

    internal static void RequireRestoreMembers()
    {
        MemberCheck.Require(hasRestoreState, typeof(RestoreNotifier), "_state");
        MemberCheck.Require(hasEnablePriority, typeof(GameBehaviour), "EnablePriority");
    }

    internal static bool IsRestoreInProgress(RestoreNotifier? notifier) =>
        notifier != null && hasRestoreState && ReadRestoreInProgress(notifier);

    internal static bool IsRestoreComplete(RestoreNotifier? notifier) =>
        notifier == null || (hasRestoreState && ReadRestoreComplete(notifier));

    static bool CheckRestoreState()
    {
        var state = MemberCheck.FieldType<RestoreNotifier>("_state");
        return state is { IsEnum: true }
            && Enum.GetUnderlyingType(state) == typeof(int)
            && Enum.GetName(state, (int)RestoreNotifier.State.InProgress) == nameof(RestoreNotifier.State.InProgress)
            && Enum.GetName(state, (int)RestoreNotifier.State.Complete) == nameof(RestoreNotifier.State.Complete);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadRestoreInProgress(RestoreNotifier notifier) => notifier._state == RestoreNotifier.State.InProgress;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadRestoreComplete(RestoreNotifier notifier) => notifier._state == RestoreNotifier.State.Complete;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int EnablePriorityOf(GameBehaviour behaviour) => behaviour.EnablePriority;

    internal static Type? BoxSelectToolType() => MemberCheck.FieldType<MapEditorController>("_boxSelectTool");

    internal static MethodInfo RelaunchEditorMethod() =>
        HarmonyHost.FindMethod(typeof(StateManager), nameof(StateManager.RelaunchEditorWithMap), typeof(string))
        ?? throw new MissingMethodException("Native Map Editor relaunch unavailable");

    internal static MethodInfo RenameObjectMethod()
    {
        MemberCheck.Require(NativeMapObjects.ReadsNames, typeof(ObjectsEditor), "TryGetKey");
        return HarmonyHost.Method(typeof(ObjectsEditor), "Rename", typeof(MapObjectDTO), typeof(string));
    }

    internal static (
        MethodInfo Save,
        MethodInfo IsDirty,
        MethodInfo Undo,
        MethodInfo Redo,
        MethodInfo Chrome,
        MethodInfo ConfirmExit
    ) EditingHookTargets()
    {
        var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save));
        var dirty = HarmonyHost.FindPropertyGetter(typeof(MapEditor), nameof(MapEditor.IsDirty));
        var undo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Undo));
        var redo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Redo));
        var exit = HarmonyHost.FindMethod(typeof(MapEditorWindow), "ConfirmExitEditor");
        var chrome = HarmonyHost.FindMethod(typeof(MapEditorWindow), nameof(MapEditorWindow.RefreshChrome));
        if (save == null || dirty == null || undo == null || redo == null || exit == null || chrome == null)
            throw new MissingMethodException("Native map editor Save, history or exit functions unavailable");
        return (save, dirty, undo, redo, chrome, exit);
    }

    internal static (
        MethodInfo PauseQuit,
        MethodInfo EditorExit,
        MethodInfo JoinPrompt,
        MethodInfo LoadSave
    ) LeaveHookTargets()
    {
        var quit = HarmonyHost.FindMethod(typeof(PauseMenu), "_Quit", typeof(bool));
        var exit = HarmonyHost.FindMethod(typeof(EditorMode), nameof(EditorMode.ExitEditorMode));
        var join = HarmonyHost.FindMethod(typeof(GameManager), "ConfirmLeaveToJoin", typeof(global::Network.JoinLink));
        var load = HarmonyHost.FindMethod(
            typeof(GameManager),
            nameof(GameManager.TryLoadSave),
            typeof(string),
            typeof(string)
        );
        if (quit == null || exit == null || join == null || load == null)
            throw new MissingMethodException(
                "Native pause menu quit, editor exit, railroad join or save load functions unavailable"
            );
        return (quit, exit, join, load);
    }

    internal static Action AskToExit(string message, Action<bool> answer)
    {
        var buttons = new[] { (0, "Cancel"), (1, "Exit") };
        ModalAlertController.PresentForSession("Exit Map Editor", message, buttons, (int choice) =>
            answer(choice == 1)
        );
        if (!hasSessionAlerts)
            return () => { };
        var alert = LastSessionAlert();
        if (alert == null)
            return () => { };
        return () =>
        {
            if (alert != null)
                DismissAlert(alert);
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ModalAlert? LastSessionAlert() => ModalAlertController.Shared._sessionAlerts.LastOrDefault();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void DismissAlert(ModalAlert alert) => alert.Dismiss();

    internal static void ExitEditor()
    {
        if (EditorMode.IsEditing)
            EditorMode.ExitEditorMode();
    }

    internal static (MethodInfo Method, Func<object?, MapEditor?> ReadMapEditor) FindSaveClickTarget()
    {
        var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save))
            ?? throw new MissingMethodException("Native map editor Save unavailable");
        var candidates = NestedTypes(typeof(MapEditorWindow))
            .SelectMany(t => t.GetMethods(Flags | BindingFlags.DeclaredOnly))
            .Where(m =>
                !m.IsStatic && m.GetParameters().Length == 0 && m.GetMethodBody() != null && CallsMethod(m, save)
            )
            .ToArray();
        if (candidates.Length != 1)
            throw new MissingMethodException("Native Save click could not be identified uniquely");
        var fields = candidates[0]
            .DeclaringType.GetFields(Flags)
            .Where(f => !f.IsStatic && f.FieldType == typeof(MapEditor))
            .ToArray();
        if (fields.Length != 1)
            throw new MissingMemberException("Couldn't identify the Map Editor associated with the native Save click");
        var field = fields[0];
        return (candidates[0], instance => instance == null ? null : field.GetValue(instance) as MapEditor);
    }

    static IEnumerable<Type> NestedTypes(Type type)
    {
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        {
            yield return nested;
            foreach (var child in NestedTypes(nested))
                yield return child;
        }
    }

    static bool CallsMethod(MethodBase method, MethodInfo target)
    {
        try
        {
            return PatchProcessor
                .GetOriginalInstructions(method)
                .Any(i => (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && Equals(i.operand, target));
        }
        catch
        {
            return false;
        }
    }
}
