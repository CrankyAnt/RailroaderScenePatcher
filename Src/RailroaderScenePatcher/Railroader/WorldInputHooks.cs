// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.World;
using UI.ContextMenu;
using UI.Gizmos;
using UI;
using UnityEngine.InputSystem;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    internal static class WorldInputHooks {
        const string HookId = "CrankyAnt.ScenePatcher.WorldInput";
        static HarmonyScope hooks;
        static int owners;
        static bool editOpen;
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
            if (owners != 0) {
                owners++;
                return;
            }
            hooks = HarmonyHost.Install(HookId, patcher => {
                MapEditorAccess.RequireWorldInputMembers();
                var editor = typeof(MapEditorController);
                var wrapper = typeof(MapEditorTransformGizmo);
                Prefix(patcher, editor, "HandleMouseInput", nameof(BlockEditorClick));
                patcher.Patch(HarmonyHost.Method(editor, "PickAt", typeof(Vector2)),
                    prefix: First(nameof(AllowEditorPick)), postfix: Hook(nameof(AfterEditorPick)));
                patcher.Patch(HarmonyHost.Method(wrapper, "OnSelectionChanged"), postfix: Hook(nameof(AfterSelection)));
                patcher.Patch(HarmonyHost.Method(wrapper, "OnToolModeChanged"), postfix: Hook(nameof(AfterNativeAction)));
                patcher.Patch(HarmonyHost.Method(wrapper, "OnDragStarted"), postfix: Hook(nameof(AfterNativeAction)));
                Prefix(patcher, typeof(TrackContextMenu), nameof(TrackContextMenu.TryShow), nameof(BlockWorldClick), typeof(Camera));
                Prefix(patcher, typeof(ObjectPicker), "TryGetPickableUnderMouse", nameof(FindPickable),
                    typeof(Ray), typeof(PickableActivation?), typeof(IPickable).MakeByRefType(), typeof(float).MakeByRefType());
                Prefix(patcher, MapEditorAccess.BoxSelectToolType(), "Update", nameof(UpdateBoxSelect));
                Prefix(patcher, typeof(TransformGizmo), "OnRenderObject", nameof(RenderGizmo));
                patcher.Patch(HarmonyHost.Method(typeof(TransformGizmo), "Update"),
                    prefix: First(nameof(BeforeGizmoInput)), finalizer: Hook(nameof(AfterGizmoInput)));
                var uiGate = HarmonyHost.Method(typeof(GameInput), nameof(GameInput.IsMouseOverUI),
                    typeof(TooltipInfo).MakeByRefType(), typeof(string).MakeByRefType());
                // The overlay canvas has no raycaster, so EventSystem's cached hover state never includes it, not even on the
                // first frame over a row.
                patcher.Patch(uiGate, postfix: new HarmonyMethod(typeof(WorldInputHooks), nameof(IncludeOverlay)));
            });
            owners = 1;
        }

        internal static void Release() {
            if (--owners != 0) return;
            hooks.Dispose();
            hooks = null;
            trackedEditor = null;
            visibility = new GizmoVisibility();
            placementTarget = null;
            GizmoEditOpen = false;
        }

        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(WorldInputHooks), name);
        static HarmonyMethod First(string name) => new HarmonyMethod(typeof(WorldInputHooks), name) { priority = Priority.First };

        static void Prefix(Harmony patcher, Type type, string name, string prefix, params Type[] parameters) =>
            patcher.Patch(HarmonyHost.Method(type, name, parameters), prefix: First(prefix));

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
            if (MapEditorAccess.PicksNodeOnly(__instance, __0)) return true;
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
            var controller = MapEditorController.Shared;
            if (controller == null) return;
            MapEditorAccess.CancelBoxDrag(controller);
        }

        static TransformGizmo NativeVisual(MapEditorController editor) =>
            editor == null ? null : MapEditorAccess.NativeVisual(editor.TransformGizmo);

        static TransformGizmoController Controller(TransformGizmo visual) =>
            MapEditorAccess.ControllerOf(visual);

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

        // Let hidden gizmos clear hover/pointer ownership through their normal Update.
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
