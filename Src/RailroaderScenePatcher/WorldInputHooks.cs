// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core;
using UI.Gizmos;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RailroaderScenePatcher {
    internal static class WorldInputHooks {
        const string HookId = "CrankyAnt.ScenePatcher.WorldInput";
        static Harmony hooks;
        static int owners;
        static bool editOpen;
        static FieldInfo nativeVisualField, gizmoControllerField, pickerField;
        static MethodInfo pickBest, pickHandle, pickSegment;
        static MapEditorController trackedEditor;
        static GizmoVisibility visibility = new GizmoVisibility();
        static object placementTarget;

        internal static bool EditOpen {
            get => editOpen;
            set => CommandBand.SetBoxEditLock(ref editOpen, value, CancelBoxDrag);
        }
        internal static bool OverlayShielded { get; set; }
        internal static bool GizmoEditOpen { get; set; }
        static TransformGizmo PlacementVisual => GizmoController.Visual ?? PadDistanceGizmo.Visual;
        static bool EditingGizmos => GizmoEditOpen || GizmoController.IsDragging || PadDistanceGizmo.IsDragging;

        internal static void PlacementContext(object target) {
            TrackEditor();
            if (ReferenceEquals(placementTarget, target)) return;
            placementTarget = target;
            if (target != null) visibility.PlacementAction();
        }

        internal static void PlacementAction() {
            TrackEditor();
            visibility.PlacementAction();
        }

        internal static void Acquire() {
            if (owners != 0) { owners++; return; }
            var patcher = new Harmony(HookId);
            try {
                var editor = typeof(MapEditorController);
                var wrapper = typeof(MapEditorTransformGizmo);
                nativeVisualField = Field(wrapper, "_gizmo");
                gizmoControllerField = Field(typeof(TransformGizmo), "_controller");
                pickerField = Field(editor, "_picker");
                pickBest = Method(pickerField.FieldType, "PickBest", typeof(Vector2));
                pickHandle = Method(editor, "PickHandle", typeof(Vector2));
                pickSegment = Method(editor, "PickSegment", typeof(Vector2));
                Prefix(patcher, editor, "HandleMouseInput", nameof(BlockEditorClick));
                patcher.Patch(Method(editor, "PickAt", typeof(Vector2)),
                    prefix: First(nameof(AllowEditorPick)), postfix: Hook(nameof(AfterEditorPick)));
                patcher.Patch(Method(wrapper, "OnSelectionChanged"), postfix: Hook(nameof(AfterSelection)));
                patcher.Patch(Method(wrapper, "OnToolModeChanged"), postfix: Hook(nameof(AfterNativeAction)));
                patcher.Patch(Method(wrapper, "OnDragStarted"), postfix: Hook(nameof(AfterNativeAction)));
                Prefix(patcher, Native.Type("UI.ContextMenu.TrackContextMenu"), "TryShow", nameof(BlockWorldClick), typeof(Camera));
                Prefix(patcher, typeof(ObjectPicker), "TryGetPickableUnderMouse", nameof(FindPickable),
                    typeof(Ray), typeof(PickableActivation?), typeof(IPickable).MakeByRefType(), typeof(float).MakeByRefType());
                Prefix(patcher, Native.Type("Game.MapEditor.BoxSelectTool"), "Update", nameof(UpdateBoxSelect));
                Prefix(patcher, typeof(TransformGizmo), "OnRenderObject", nameof(RenderGizmo));
                patcher.Patch(Method(typeof(TransformGizmo), "Update"),
                    prefix: First(nameof(BeforeGizmoInput)), finalizer: Hook(nameof(AfterGizmoInput)));
                var gameInput = Native.Type("UI.GameInput");
                var uiGate = gameInput?.GetMethod("IsMouseOverUI", Native.Flags);
                if (uiGate == null) throw new MissingMethodException("UI.GameInput", "IsMouseOverUI");
                // IMGUI is absent from EventSystem's cached hover state, including on the first frame over a row.
                patcher.Patch(uiGate, postfix: new HarmonyMethod(typeof(WorldInputHooks), nameof(IncludeOverlay)));
                hooks = patcher;
                owners = 1;
            } catch { patcher.UnpatchAll(HookId); throw; }
        }

        internal static void Release() {
            if (--owners != 0) return;
            hooks.UnpatchAll(HookId);
            hooks = null;
            trackedEditor = null;
            visibility = new GizmoVisibility();
            placementTarget = null;
            GizmoEditOpen = false;
        }

        static FieldInfo Field(Type type, string name) => type.GetField(name, Native.Flags)
            ?? throw new MissingFieldException(type.FullName, name);

        static MethodInfo Method(Type type, string name, params Type[] parameters) =>
            type?.GetMethod(name, Native.Flags, null, parameters, null) ?? throw new MissingMethodException(type?.FullName, name);

        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(WorldInputHooks), name);
        static HarmonyMethod First(string name) => new HarmonyMethod(typeof(WorldInputHooks), name) { priority = Priority.First };

        static void Prefix(Harmony patcher, Type type, string name, string prefix, params Type[] parameters) =>
            patcher.Patch(Method(type, name, parameters), prefix: First(prefix));

        static MapEditorController TrackEditor() {
            var editor = MapEditorController.Shared;
            if (!ReferenceEquals(trackedEditor, editor)) {
                trackedEditor = editor;
                visibility = new GizmoVisibility();
                placementTarget = null;
            }
            return editor;
        }

        internal static bool PlacementVisible => IsVisible(PlacementVisual);
        static bool GizmoBlocksWorld() => CommandBand.GizmoBlocksWorld(GizmoController.IsShown && PlacementVisible,
            PadDistanceGizmo.Blocking, GizmoController.NativeToolOwnsPointer());

        // The editor can route reserved tools and the visible native handles. PickAt gates ordinary selections.
        static bool BlockEditorClick(ref bool __result) {
            if (!EditOpen && !EditingGizmos && !PadDistanceGizmo.Blocking) return true;
            __result = false;
            return false;
        }

        static bool AllowEditorPick(MapEditorController __instance, Vector2 __0, ref bool __result) {
            if (PlacementVisible && !GizmoController.NativeToolOwnsPointer() && !NativeGizmoInput.BoxOwnsPointer(__instance)
                && HitsHandle(PlacementVisual, __0)) {
                __result = true;
                return false;
            }
            if (!GizmoBlocksWorld()) return true;
            var args = new object[] { __0 };
            var picker = pickerField.GetValue(__instance);
            if (picker != null && pickHandle.Invoke(__instance, args) == null && pickSegment.Invoke(__instance, args) == null
                && pickBest.Invoke(picker, args) is GizmoTarget target && target.Selectable?.AsNode != null) return true;
            __result = false;
            return false;
        }

        static void AfterEditorPick(MapEditorController __instance, bool __runOriginal, bool __result) {
            if (__runOriginal && __result) AfterNativeAction(__instance.TransformGizmo);
        }

        static void AfterSelection(MapEditorTransformGizmo __instance) {
            var editor = TrackEditor();
            if (!EditingGizmos && editor != null && ReferenceEquals(editor.TransformGizmo, __instance))
                visibility.NativeAction(cleared: !editor.MapEditor.Selection.HasSelection);
        }

        static void AfterNativeAction(MapEditorTransformGizmo __instance) {
            var editor = TrackEditor();
            if (!EditingGizmos && editor != null && ReferenceEquals(editor.TransformGizmo, __instance)
                && editor.MapEditor.Selection.HasSelection) visibility.NativeAction();
        }

        static bool BlockWorldClick(ref bool __result) {
            if (!EditOpen && !GizmoBlocksWorld()) return true;
            __result = false;
            return false;
        }

        static bool FindPickable(PickableActivation? __1, ref IPickable __2, ref float __3, ref bool __result) {
            // The picker can activate a world object directly before it falls back to the track context menu.
            if (!CommandBand.BlocksPickable(GizmoBlocksWorld(), __1.HasValue, EditOpen, OverlayShielded)) return true;
            __2 = null;
            __3 = float.MaxValue;
            __result = false;
            return false;
        }

        static void IncludeOverlay(ref bool __result, ref TooltipInfo __0, ref string __1) {
            if (!OverlayShielded || __result) return;
            __0 = TooltipInfo.Empty;
            __1 = "Over a Scene Patcher world label";
            __result = true;
        }

        static bool UpdateBoxSelect() => !CommandBand.BlocksBoxSelect(EditOpen, GizmoController.IsDragging, PadDistanceGizmo.Blocking);

        static void CancelBoxDrag() {
            var controller = Native.Read(Native.Type("Game.MapEditor.MapEditorController"), "Shared") as Behaviour;
            if (controller == null) return;
            var box = Native.Read(controller, "_boxSelectTool");
            if (box != null && (bool)Native.Read(box, "IsDragging")) Native.Call(box, "Cancel");
        }

        static TransformGizmo NativeVisual(MapEditorController editor) {
            var wrapper = editor == null ? null : editor.TransformGizmo;
            return wrapper == null ? null : (TransformGizmo)nativeVisualField.GetValue(wrapper);
        }

        static TransformGizmoController Controller(TransformGizmo visual) =>
            (TransformGizmoController)gizmoControllerField.GetValue(visual);

        static bool Available(TransformGizmo visual) =>
            visual != null && visual.isActiveAndEnabled && visual.Visible && visual.Mode != TransformGizmoMode.None;

        static GizmoPair Shown(TransformGizmo native, TransformGizmo placement) {
            var available = (Available(native) ? GizmoPair.Native : GizmoPair.None) |
                (Available(placement) ? GizmoPair.Placement : GizmoPair.None);
            if (available != GizmoPair.Both || EditingGizmos) return visibility.Shown(available, EditingGizmos, 0, 0);
            var camera = Camera.main;
            if (camera == null) return available;
            var a = Controller(native);
            var b = Controller(placement);
            // Handle length scales with camera depth. Use the larger of the two rendered handle lengths.
            var size = Mathf.Max(a.HandleWorldLength(camera, a.Position), b.HandleWorldLength(camera, b.Position));
            return visibility.Shown(available, false, Vector3.Distance(a.Position, b.Position), size);
        }

        static bool IsVisible(TransformGizmo visual) => visual != null && RenderGizmo(visual);

        static bool RenderGizmo(TransformGizmo __instance) {
            var placement = PlacementVisual;
            if (__instance == null || (placement == null && !EditingGizmos)) return true;
            var native = NativeVisual(TrackEditor());
            if (ReferenceEquals(__instance, placement)) return (Shown(native, placement) & GizmoPair.Placement) != 0;
            if (ReferenceEquals(__instance, native)) return (Shown(native, placement) & GizmoPair.Native) != 0;
            return true;
        }

        // Let the game clear hidden hover and pointer ownership through its usual Update.
        // The native wrapper retains its own tool, pose, and visibility between updates.
        static void BeforeGizmoInput(TransformGizmo __instance, out bool __state) {
            __state = __instance.Visible && !__instance.IsDragging && !RenderGizmo(__instance);
            if (__state) __instance.Visible = false;
        }

        static void AfterGizmoInput(TransformGizmo __instance, bool __state) {
            if (__state) __instance.Visible = true;
        }

        internal static bool NativeHandleTakesPress() {
            var mouse = Mouse.current;
            var native = NativeVisual(TrackEditor());
            return mouse != null && Available(native) && IsVisible(native) &&
                (native.CanStartDrag?.Invoke() ?? true) && HitsHandle(native, mouse.position.ReadValue());
        }

        static bool HitsHandle(TransformGizmo visual, Vector2 pointer) {
            var camera = visual.Camera != null ? visual.Camera : Camera.main;
            if (camera == null) return false;
            var input = new GizmoInput(camera, pointer, Vector2.zero, true, true, false, GizmoModifierMode.None);
            return Controller(visual).HitTest(in input) != GizmoConstraint.None;
        }
    }
}
