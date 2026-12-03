// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Core;
using Game;
using Game.MapEditor;
using Game.State;
using HarmonyLib;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public Railroader map-editor, undo-manager, camera, and restore-notifier members (ADR 0004).
    internal static class MapEditorAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasUndoStacks = CheckUndoStacks();
        static readonly bool hasMapEditorDirtyFields = CheckMapEditorDirtyFields();
        static readonly bool hasControllerWindow = CheckField(typeof(MapEditorController), "_window", typeof(MapEditorWindow));
        static readonly bool hasControllerPicker = CheckControllerPicker();
        static readonly bool hasGizmoFields = CheckField(typeof(MapEditorTransformGizmo), "_gizmo", typeof(TransformGizmo))
            && CheckField(typeof(TransformGizmo), "_controller", typeof(TransformGizmoController));
        static readonly bool hasBoxSelect = CheckBoxSelect();
        static readonly bool hasWorldTools = CheckWorldTools();
        static readonly bool hasRefreshWindowSelection = typeof(MapEditorController).GetMethod("RefreshWindowSelection", Flags, null, Type.EmptyTypes, null) != null;
        static readonly bool hasCameraFields = CheckField(typeof(CameraSelector), "_currentCamera", null)
            && CheckField(typeof(CameraSelector), "_initializationScope", null)
            && CheckField(typeof(CameraSelector), "_pendingJump", null);
        static readonly bool hasRestoreState = typeof(RestoreNotifier).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic) != null;
        static readonly bool hasEnablePriority = typeof(GameBehaviour).GetProperty("EnablePriority", BindingFlags.Instance | BindingFlags.NonPublic)?.PropertyType == typeof(int);
        static readonly bool hasTrackSnapRadius = CheckTrackSnapRadius();

        static bool CheckTrackSnapRadius() {
            var type = typeof(MapEditorController).Assembly.GetType("Game.MapEditor.TrackClickPicker", false);
            return type?.GetField("SnapRadius", Flags)?.FieldType == typeof(float);
        }

        internal static float TrackClickSnapRadius() {
            if (!hasTrackSnapRadius) throw new MissingFieldException("Game.MapEditor.TrackClickPicker", "SnapRadius");
            return ReadTrackSnapRadius();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float ReadTrackSnapRadius() => TrackClickPicker.SnapRadius;

        static bool CheckField(Type owner, string name, Type expectedType) {
            var field = owner.GetField(name, Flags);
            return field != null && (expectedType == null || expectedType.IsAssignableFrom(field.FieldType));
        }

        static bool CheckUndoStacks() {
            var undo = typeof(UndoManager).GetField("_undoStack", Flags);
            var redo = typeof(UndoManager).GetField("_redoStack", Flags);
            var groupType = typeof(UndoManager).GetNestedType("UndoGroup", BindingFlags.Public | BindingFlags.NonPublic);
            var actions = groupType?.GetProperty("Actions", BindingFlags.Public | BindingFlags.Instance);
            return undo != null && redo != null
                && typeof(IEnumerable).IsAssignableFrom(undo.FieldType)
                && typeof(IEnumerable).IsAssignableFrom(redo.FieldType)
                && groupType != null && actions != null
                && typeof(IEnumerable<Action>).IsAssignableFrom(actions.PropertyType);
        }

        static bool CheckMapEditorDirtyFields() {
            var clean = typeof(MapEditor).GetField("_cleanChangeCount", Flags);
            var upgraded = typeof(MapEditor).GetField("_upgradedOnLoad", Flags);
            return clean != null && clean.FieldType == typeof(int)
                && upgraded != null && upgraded.FieldType == typeof(bool);
        }

        static bool CheckControllerPicker() {
            var picker = typeof(MapEditorController).GetField("_picker", Flags);
            return picker != null
                && picker.FieldType.GetMethod("PickBest", Flags, null, new[] { typeof(Vector2) }, null) != null
                && typeof(MapEditorController).GetMethod("PickHandle", Flags, null, new[] { typeof(Vector2) }, null) != null
                && typeof(MapEditorController).GetMethod("PickSegment", Flags, null, new[] { typeof(Vector2) }, null) != null;
        }

        static bool CheckBoxSelect() {
            var field = typeof(MapEditorController).GetField("_boxSelectTool", Flags);
            var type = field?.FieldType;
            return type != null
                && type.GetProperty("IsDragging", Flags)?.PropertyType == typeof(bool)
                && type.GetProperty("Armed", Flags)?.PropertyType == typeof(bool)
                && type.GetMethod("Cancel", Flags, null, Type.EmptyTypes, null) != null;
        }

        static bool CheckWorldTools() {
            var paint = typeof(MapEditorController).GetField("_terrainPaintTool", Flags)?.FieldType;
            var tile = typeof(MapEditorController).GetField("_terrainTileTool", Flags)?.FieldType;
            var placement = typeof(MapEditorController).GetField("_builtinPlacementTool", Flags)?.FieldType;
            var anchor = typeof(MapEditorController).GetField("_builtinAnchorTool", Flags)?.FieldType;
            var span = typeof(MapEditorController).GetField("_spanEndpointTool", Flags)?.FieldType;
            return paint?.GetProperty("OwnsPointer", Flags) != null && paint.GetProperty("Armed", Flags) != null
                && tile?.GetProperty("OwnsPointer", Flags) != null && tile.GetProperty("Armed", Flags) != null
                && placement?.GetProperty("OwnsPointer", Flags) != null
                && anchor?.GetProperty("Target", Flags) != null
                && span?.GetProperty("OwnsPointer", Flags) != null && span.GetProperty("EndpointAssign", Flags) != null;
        }

        // --- UndoManager ---
        internal static bool HasUndoStacks => hasUndoStacks;

        internal static void RequireUndoStacks(UndoManager manager) {
            if (!hasUndoStacks || manager == null) throw new MissingMemberException("Native undo history members unavailable");
            if (ReadUndoStack(manager) == null || ReadRedoStack(manager) == null)
                throw new MissingMemberException("Native undo history members unavailable");
        }

        internal static IReadOnlyList<object> OldestUndoGroups(UndoManager manager) {
            if (!hasUndoStacks) throw new MissingMemberException("Native undo history members unavailable");
            return Oldest(ReadUndoStack(manager));
        }

        internal static IReadOnlyList<object> OldestRedoGroups(UndoManager manager) {
            if (!hasUndoStacks) throw new MissingMemberException("Native undo history members unavailable");
            return Oldest(ReadRedoStack(manager));
        }

        internal static IReadOnlyList<Action> UndoGroupActions(object group) {
            if (!hasUndoStacks) throw new InvalidOperationException("Native undo group actions unavailable");
            return ReadUndoGroupActions(group);
        }

        static IReadOnlyList<object> Oldest(IEnumerable stack) {
            var items = stack.Cast<object>().ToList();
            items.Reverse();
            return items;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IEnumerable ReadUndoStack(UndoManager manager) => manager._undoStack;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IEnumerable ReadRedoStack(UndoManager manager) => manager._redoStack;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IReadOnlyList<Action> ReadUndoGroupActions(object group) {
            if (!(group is UndoManager.UndoGroup typed) || typed.Actions == null)
                throw new InvalidOperationException("Native undo group actions unavailable");
            return typed.Actions.ToArray();
        }

        // --- MapEditor dirty tracking and chrome ---
        internal static void RequireMapEditorDirtyFields() {
            if (!hasMapEditorDirtyFields) throw new MissingMemberException(typeof(MapEditor).FullName, "_cleanChangeCount");
        }

        internal static int CleanChangeCount(MapEditor editor) {
            if (!hasMapEditorDirtyFields) throw new MissingFieldException(typeof(MapEditor).FullName, "_cleanChangeCount");
            return ReadCleanChangeCount(editor);
        }

        internal static bool UpgradedOnLoad(MapEditor editor) {
            if (!hasMapEditorDirtyFields) throw new MissingFieldException(typeof(MapEditor).FullName, "_upgradedOnLoad");
            return ReadUpgradedOnLoad(editor);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ReadCleanChangeCount(MapEditor editor) => editor._cleanChangeCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadUpgradedOnLoad(MapEditor editor) => editor._upgradedOnLoad;

        internal static MapEditorWindow WindowOf(MapEditorController controller) {
            if (controller == null) return null;
            if (!hasControllerWindow) throw new MissingFieldException(typeof(MapEditorController).FullName, "_window");
            return ReadWindow(controller);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static MapEditorWindow ReadWindow(MapEditorController controller) => controller._window;

        // --- TransformGizmo & Picker ---
        internal static void RequireWorldInputMembers() {
            if (!hasGizmoFields) throw new MissingFieldException(typeof(MapEditorTransformGizmo).FullName, "_gizmo");
            if (!hasControllerPicker) throw new MissingMemberException(typeof(MapEditorController).FullName, "_picker");
        }

        internal static TransformGizmo NativeVisual(MapEditorTransformGizmo wrapper) {
            if (wrapper == null) return null;
            if (!hasGizmoFields) throw new MissingFieldException(typeof(MapEditorTransformGizmo).FullName, "_gizmo");
            return ReadGizmo(wrapper);
        }

        internal static TransformGizmoController ControllerOf(TransformGizmo visual) {
            if (visual == null) return null;
            if (!hasGizmoFields) throw new MissingFieldException(typeof(TransformGizmo).FullName, "_controller");
            return ReadGizmoController(visual);
        }

        internal static bool PicksNodeOnly(MapEditorController controller, Vector2 screenPosition) {
            if (!hasControllerPicker) throw new MissingMemberException(typeof(MapEditorController).FullName, "_picker");
            return CheckPicksNodeOnly(controller, screenPosition);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TransformGizmo ReadGizmo(MapEditorTransformGizmo wrapper) => wrapper._gizmo;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TransformGizmoController ReadGizmoController(TransformGizmo visual) => visual._controller;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CheckPicksNodeOnly(MapEditorController controller, Vector2 screenPosition) {
            var picker = controller._picker;
            return picker != null
                && controller.PickHandle(screenPosition) == null
                && controller.PickSegment(screenPosition) == null
                && picker.PickBest(screenPosition) is GizmoTarget target
                && target.Selectable?.AsNode != null;
        }

        // --- BoxSelect & World Tools ---
        internal static bool BoxOwnsPointer(MapEditorController controller) {
            if (!hasBoxSelect) throw new MissingMemberException(typeof(MapEditorController).FullName, "_boxSelectTool");
            return ReadBoxOwnsPointer(controller);
        }

        internal static bool CancelBoxDrag(MapEditorController controller) {
            if (controller == null) return false;
            if (!hasBoxSelect) throw new MissingMemberException(typeof(MapEditorController).FullName, "_boxSelectTool");
            return RunCancelBoxDrag(controller);
        }

        internal static void RefreshWindowSelection(MapEditorController controller) {
            if (controller == null) return;
            if (!hasRefreshWindowSelection) throw new MissingMethodException(typeof(MapEditorController).FullName, "RefreshWindowSelection");
            CallRefreshWindowSelection(controller);
        }

        internal static bool WorldToolOwnsPointer(MapEditorController controller) {
            if (!hasWorldTools) throw new MissingMemberException(typeof(MapEditorController).FullName, "_terrainPaintTool");
            return ReadWorldToolOwnsPointer(controller);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadBoxOwnsPointer(MapEditorController controller) {
            var box = controller._boxSelectTool;
            return box != null && (box.Armed || box.IsDragging);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool RunCancelBoxDrag(MapEditorController controller) {
            var box = controller._boxSelectTool;
            if (box == null || !box.IsDragging) return false;
            box.Cancel();
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CallRefreshWindowSelection(MapEditorController controller) => controller.RefreshWindowSelection();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadWorldToolOwnsPointer(MapEditorController controller) {
            var paint = controller._terrainPaintTool;
            if (paint != null && (paint.OwnsPointer || paint.Armed)) return true;
            var tile = controller._terrainTileTool;
            if (tile != null && (tile.OwnsPointer || tile.Armed)) return true;
            var placement = controller._builtinPlacementTool;
            if (placement != null && placement.OwnsPointer) return true;
            var anchor = controller._builtinAnchorTool;
            if (anchor != null && anchor.Target != null) return true;
            var span = controller._spanEndpointTool;
            return span != null && (span.OwnsPointer || span.EndpointAssign != null);
        }

        // --- CameraSelector ---
        internal static bool HasCurrentCamera(CameraSelector selector) {
            if (selector == null) return false;
            if (!hasCameraFields) throw new MissingFieldException(typeof(CameraSelector).FullName, "_currentCamera");
            return ReadCurrentCamera(selector) != null;
        }

        internal static bool IsCameraBusy(CameraSelector selector) {
            if (selector == null) return true;
            if (!hasCameraFields) throw new MissingFieldException(typeof(CameraSelector).FullName, "_initializationScope");
            return ReadCameraBusy(selector);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static object ReadCurrentCamera(CameraSelector selector) => selector._currentCamera;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadCameraBusy(CameraSelector selector) => selector._initializationScope != null || selector._pendingJump != null;

        // --- RestoreNotifier & GameBehaviour ---
        internal static void RequireRestoreMembers() {
            if (!hasRestoreState) throw new MissingFieldException("RestoreNotifier._state");
            if (!hasEnablePriority) throw new MissingMemberException("GameBehaviour.EnablePriority");
        }

        internal static bool IsRestoreInProgress(RestoreNotifier notifier) =>
            notifier != null && hasRestoreState && ReadRestoreStateName(notifier) == "InProgress";

        internal static bool IsRestoreComplete(RestoreNotifier notifier) =>
            notifier == null || (hasRestoreState && ReadRestoreStateName(notifier) == "Complete");

        internal static int EnablePriorityOf(GameBehaviour behaviour) {
            if (!hasEnablePriority) throw new MissingMemberException("GameBehaviour.EnablePriority");
            return ReadEnablePriority(behaviour);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string ReadRestoreStateName(RestoreNotifier notifier) => notifier._state.ToString();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ReadEnablePriority(GameBehaviour behaviour) => behaviour.EnablePriority;

        // --- Harmony target lookups for Editing / Reload / WorldInput ---
        internal static Type BoxSelectToolType() => typeof(MapEditorController).GetField("_boxSelectTool", Flags)?.FieldType;

        internal static MethodInfo RelaunchEditorMethod() =>
            HarmonyHost.FindMethod(typeof(StateManager), nameof(StateManager.RelaunchEditorWithMap), typeof(string))
            ?? throw new MissingMethodException("Native Map Editor relaunch unavailable");

        internal static (MethodInfo Save, MethodInfo IsDirty, MethodInfo Undo, MethodInfo Redo, MethodInfo ConfirmExit) EditingHookTargets() {
            var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save));
            var dirty = HarmonyHost.FindPropertyGetter(typeof(MapEditor), nameof(MapEditor.IsDirty));
            var undo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Undo));
            var redo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Redo));
            var exit = HarmonyHost.FindMethod(typeof(MapEditorWindow), "ConfirmExitEditor");
            var chrome = HarmonyHost.FindMethod(typeof(MapEditorWindow), nameof(MapEditorWindow.RefreshChrome));
            if (save == null || dirty == null || undo == null || redo == null || exit == null || chrome == null)
                throw new MissingMethodException("Native map editor Save, history or exit functions unavailable");
            return (save, dirty, undo, redo, exit);
        }

        internal static (MethodInfo Method, FieldInfo MapEditorField) FindSaveClickTarget() {
            var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save))
                ?? throw new MissingMethodException("Native map editor Save unavailable");
            var candidates = NestedTypes(typeof(MapEditorWindow))
                .SelectMany(t => t.GetMethods(Flags | BindingFlags.DeclaredOnly))
                .Where(m => !m.IsStatic && m.GetParameters().Length == 0 && m.GetMethodBody() != null && CallsMethod(m, save))
                .ToArray();
            if (candidates.Length != 1) throw new MissingMethodException("Native Save click could not be identified uniquely");
            var fields = candidates[0].DeclaringType.GetFields(Flags).Where(f => !f.IsStatic && f.FieldType == typeof(MapEditor)).ToArray();
            if (fields.Length != 1) throw new MissingMemberException("Native Save click Map Editor identity unavailable");
            return (candidates[0], fields[0]);
        }

        static IEnumerable<Type> NestedTypes(Type type) {
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) {
                yield return nested;
                foreach (var child in NestedTypes(nested)) yield return child;
            }
        }

        static bool CallsMethod(MethodBase method, MethodInfo target) {
            try { return PatchProcessor.GetOriginalInstructions(method).Any(i => (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && Equals(i.operand, target)); }
            catch { return false; }
        }
    }
}
