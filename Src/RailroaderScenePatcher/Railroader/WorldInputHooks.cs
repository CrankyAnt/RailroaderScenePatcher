// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Cameras;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI;
using UI.ContextMenu;
using UI.Gizmos;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RailroaderScenePatcher.Railroader;

internal readonly struct PlacementGizmos(
    TransformGizmo? visual,
    MapEditorController? moveController,
    bool moveShown,
    bool moveDragging,
    bool padDragging,
    bool padBlocking
)
{
    internal TransformGizmo? Visual { get; } = visual;
    internal MapEditorController? MoveController { get; } = moveController;
    internal bool MoveShown { get; } = moveShown;
    internal bool MoveDragging { get; } = moveDragging;
    internal bool PadDragging { get; } = padDragging;
    internal bool PadBlocking { get; } = padBlocking;
}

internal static class WorldInputHooks
{
    const string HookId = "CrankyAnt.ScenePatcher.WorldInput";
    static HarmonyScope? hooks;
    static int owners;
    static bool editOpen;
    static MapEditorController? trackedEditor;
    static GizmoVisibility visibility = new GizmoVisibility();
    static object? placementTarget;
    static Func<PlacementGizmos> gizmos = () => default;

    internal static bool EditOpen
    {
        get => editOpen;
        set => WindowInput.SetBoxEditLock(ref editOpen, value, CancelBoxDrag);
    }
    internal static bool OverlayShielded { get; set; }
    internal static bool PointerOnChoiceList { get; set; }
    internal static bool GizmoEditOpen { get; set; }

    static bool Editing(PlacementGizmos shown) => GizmoEditOpen || shown.MoveDragging || shown.PadDragging;

    internal static void Connect(Func<PlacementGizmos> placementGizmos) => gizmos = placementGizmos;

    internal static void PlacementContext(object? target)
    {
        TrackEditor();
        if (ReferenceEquals(placementTarget, target))
            return;
        placementTarget = target;
        if (target != null)
            visibility.PlacementAction();
    }

    internal static void PlacementAction()
    {
        TrackEditor();
        visibility.PlacementAction();
    }

    internal static void Acquire()
    {
        if (owners != 0)
        {
            owners++;
            return;
        }
        hooks = HarmonyHost.Install(HookId, patcher =>
        {
            MapEditorAccess.RequireWorldInputMembers();
            var editor = typeof(MapEditorController);
            var wrapper = typeof(MapEditorTransformGizmo);
            Prefix(patcher, editor, "HandleMouseInput", nameof(BlockEditorClick));
            patcher.Patch(
                HarmonyHost.Method(editor, "PickAt", typeof(Vector2)),
                prefix: First(nameof(AllowEditorPick)),
                postfix: Hook(nameof(AfterEditorPick))
            );
            patcher.Patch(HarmonyHost.Method(wrapper, "OnSelectionChanged"), postfix: Hook(nameof(AfterSelection)));
            patcher.Patch(HarmonyHost.Method(wrapper, "OnToolModeChanged"), postfix: Hook(nameof(AfterNativeAction)));
            patcher.Patch(HarmonyHost.Method(wrapper, "OnDragStarted"), postfix: Hook(nameof(AfterNativeAction)));
            Prefix(
                patcher,
                typeof(TrackContextMenu),
                nameof(TrackContextMenu.TryShow),
                nameof(BlockWorldClick),
                typeof(Camera)
            );
            Prefix(
                patcher,
                typeof(ObjectPicker),
                "TryGetPickableUnderMouse",
                nameof(FindPickable),
                typeof(Ray),
                typeof(PickableActivation?),
                typeof(IPickable).MakeByRefType(),
                typeof(float).MakeByRefType()
            );
            Prefix(patcher, MapEditorAccess.BoxSelectToolType(), "Update", nameof(UpdateBoxSelect));
            Prefix(patcher, typeof(TransformGizmo), "OnRenderObject", nameof(RenderGizmo));
            patcher.Patch(
                HarmonyHost.Method(typeof(TransformGizmo), "Update"),
                prefix: First(nameof(BeforeGizmoInput)),
                finalizer: Hook(nameof(AfterGizmoInput))
            );
            var uiGate = HarmonyHost.Method(
                typeof(GameInput),
                nameof(GameInput.IsMouseOverUI),
                typeof(TooltipInfo).MakeByRefType(),
                typeof(string).MakeByRefType()
            );
            patcher.Patch(uiGate, postfix: new HarmonyMethod(typeof(WorldInputHooks), nameof(IncludeOverlay)));
            patcher.Patch(
                HarmonyHost.Method(
                    typeof(GameInput),
                    nameof(GameInput.IsMouseOverGameWindow),
                    typeof(global::UI.Windows.Window)
                ),
                postfix: Hook(nameof(ExcludeChoiceList))
            );
            var cameraInput = HarmonyHost.FindMethod(typeof(StrategyCameraController), "UpdateInput");
            if (cameraInput != null && hasCameraWheel)
                patcher.Patch(
                    cameraInput,
                    prefix: First(nameof(BeforeCameraInput)),
                    postfix: Hook(nameof(KeepWheelOnChoiceList))
                );
            else
                PatcherLog.Warning(
                    "The patcher couldn't prevent the camera from zooming when you use the mouse wheel over a world choice list. "
                        + "This game version lacks the required camera wheel hook ("
                        + (
                            cameraInput == null
                                ? "StrategyCameraController.UpdateInput"
                                : "StrategyCameraController._distanceScrollInput"
                        )
                        + "). "
                        + PatcherLog.ReportToAuthor
                );
        });
        owners = 1;
    }

    internal static void Release()
    {
        if (--owners != 0)
            return;
        hooks?.Dispose();
        hooks = null;
        trackedEditor = null;
        visibility = new GizmoVisibility();
        placementTarget = null;
        GizmoEditOpen = false;
        PointerOnChoiceList = false;
    }

    static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(WorldInputHooks), name);

    static HarmonyMethod First(string name) =>
        new HarmonyMethod(typeof(WorldInputHooks), name) { priority = Priority.First };

    static void Prefix(Harmony patcher, Type? type, string name, string prefix, params Type[] parameters) =>
        patcher.Patch(HarmonyHost.Method(type, name, parameters), prefix: First(prefix));

    static MapEditorController? TrackEditor()
    {
        var editor = MapEditorController.Shared;
        if (!ReferenceEquals(trackedEditor, editor))
        {
            trackedEditor = editor;
            visibility = new GizmoVisibility();
            placementTarget = null;
        }
        return editor;
    }

    internal static bool PlacementVisible
    {
        get
        {
            var shown = gizmos();
            return IsVisible(shown.Visual, shown);
        }
    }

    static bool NativeToolOwnsPointer(PlacementGizmos shown)
    {
        if (!shown.MoveShown || shown.MoveDragging)
            return false;
        var controller = shown.MoveController;
        if (controller == null)
            return false;
        try
        {
            return NativeGizmoInput.WorldToolOwnsPointer(controller);
        }
        catch
        {
            return false;
        }
    }

    static bool GizmoBlocksWorld(PlacementGizmos shown) =>
        WindowInput.GizmoBlocksWorld(
            shown.MoveShown && IsVisible(shown.Visual, shown),
            shown.PadBlocking,
            NativeToolOwnsPointer(shown)
        );

    static bool BlockEditorClick(ref bool __result)
    {
        var shown = gizmos();
        if (!EditOpen && !Editing(shown) && !shown.PadBlocking)
            return true;
        __result = false;
        return false;
    }

    static bool AllowEditorPick(MapEditorController __instance, Vector2 __0, ref bool __result)
    {
        var shown = gizmos();
        var placement = shown.Visual;
        if (
            placement != null
            && IsVisible(placement, shown)
            && !NativeToolOwnsPointer(shown)
            && !NativeGizmoInput.BoxOwnsPointer(__instance)
            && HitsHandle(placement, __0)
        )
        {
            __result = true;
            return false;
        }
        if (!GizmoBlocksWorld(shown))
            return true;
        if (MapEditorAccess.PicksNodeOnly(__instance, __0))
            return true;
        __result = false;
        return false;
    }

    static void AfterEditorPick(MapEditorController __instance, bool __runOriginal, bool __result)
    {
        if (__runOriginal && __result)
            AfterNativeAction(__instance.TransformGizmo);
    }

    static void AfterSelection(MapEditorTransformGizmo __instance)
    {
        var editor = TrackEditor();
        if (!Editing(gizmos()) && editor != null && ReferenceEquals(editor.TransformGizmo, __instance))
            visibility.NativeAction(cleared: !editor.MapEditor.Selection.HasSelection);
    }

    static void AfterNativeAction(MapEditorTransformGizmo __instance)
    {
        var editor = TrackEditor();
        if (
            !Editing(gizmos())
            && editor != null
            && ReferenceEquals(editor.TransformGizmo, __instance)
            && editor.MapEditor.Selection.HasSelection
        )
            visibility.NativeAction();
    }

    static bool BlockWorldClick(ref bool __result)
    {
        if (!EditOpen && !GizmoBlocksWorld(gizmos()))
            return true;
        __result = false;
        return false;
    }

    static bool FindPickable(PickableActivation? __1, ref IPickable? __2, ref float __3, ref bool __result)
    {
        if (!WindowInput.BlocksPickable(GizmoBlocksWorld(gizmos()), __1.HasValue, EditOpen, OverlayShielded))
            return true;
        __2 = null;
        __3 = float.MaxValue;
        __result = false;
        return false;
    }

    static void IncludeOverlay(ref bool __result, ref TooltipInfo __0, ref string __1)
    {
        if (!OverlayShielded || __result)
            return;
        __0 = TooltipInfo.Empty;
        __1 = "Over a Scene Patcher world label";
        __result = true;
    }

    static void ExcludeChoiceList(global::UI.Windows.Window? __0, ref bool __result)
    {
        if (__result && __0 == null && PointerOnChoiceList)
            __result = false;
    }

    static readonly bool hasCameraWheel = MemberCheck.Field<StrategyCameraController>(
        "_distanceScrollInput",
        typeof(float)
    );

    static void BeforeCameraInput(float ____distanceScrollInput, out float __state) =>
        __state = ____distanceScrollInput;

    static void KeepWheelOnChoiceList(ref float ____distanceScrollInput, float __state)
    {
        if (PointerOnChoiceList)
            ____distanceScrollInput = __state;
    }

    static bool UpdateBoxSelect()
    {
        var shown = gizmos();
        return !WindowInput.BlocksBoxSelect(EditOpen, shown.MoveDragging, shown.PadBlocking);
    }

    static void CancelBoxDrag()
    {
        var controller = MapEditorController.Shared;
        if (controller == null)
            return;
        MapEditorAccess.CancelBoxDrag(controller);
    }

    static TransformGizmo? NativeVisual(MapEditorController? editor) =>
        editor == null ? null : MapEditorAccess.NativeVisual(editor.TransformGizmo);

    static TransformGizmoController Controller(TransformGizmo visual) =>
        MapEditorAccess.ControllerOf(visual)
        ?? throw new InvalidOperationException("The native gizmo controller is unavailable");

    static TransformGizmo? Usable(TransformGizmo? visual) =>
        visual != null && visual.isActiveAndEnabled && visual.Visible && visual.Mode != TransformGizmoMode.None
            ? visual
            : null;

    static GizmoPair Shown(TransformGizmo? native, TransformGizmo? placement, bool editing)
    {
        var usableNative = Usable(native);
        var usablePlacement = Usable(placement);
        var available =
            (usableNative != null ? GizmoPair.Native : GizmoPair.None)
            | (usablePlacement != null ? GizmoPair.Placement : GizmoPair.None);
        if (usableNative == null || usablePlacement == null || editing)
            return visibility.Shown(available, editing, 0, 0);
        var camera = Camera.main;
        if (camera == null)
            return available;
        var a = Controller(usableNative);
        var b = Controller(usablePlacement);
        var size = Mathf.Max(a.HandleWorldLength(camera, a.Position), b.HandleWorldLength(camera, b.Position));
        return visibility.Shown(available, false, Vector3.Distance(a.Position, b.Position), size);
    }

    static bool IsVisible(TransformGizmo? visual, PlacementGizmos shown) => visual != null && Renders(visual, shown);

    static bool RenderGizmo(TransformGizmo __instance) => Renders(__instance, gizmos());

    static bool Renders(TransformGizmo instance, PlacementGizmos shown)
    {
        var placement = shown.Visual;
        var editing = Editing(shown);
        if (instance == null || (placement == null && !editing))
            return true;
        var native = NativeVisual(TrackEditor());
        if (ReferenceEquals(instance, placement))
            return (Shown(native, placement, editing) & GizmoPair.Placement) != 0;
        if (ReferenceEquals(instance, native))
            return (Shown(native, placement, editing) & GizmoPair.Native) != 0;
        return true;
    }

    static void BeforeGizmoInput(TransformGizmo __instance, out bool __state)
    {
        __state = __instance.Visible && !__instance.IsDragging && !RenderGizmo(__instance);
        if (__state)
            __instance.Visible = false;
    }

    static void AfterGizmoInput(TransformGizmo __instance, bool __state)
    {
        if (__state)
            __instance.Visible = true;
    }

    internal static bool NativeHandleTakesPress()
    {
        var mouse = Mouse.current;
        var native = Usable(NativeVisual(TrackEditor()));
        return mouse != null
            && native != null
            && IsVisible(native, gizmos())
            && (native.CanStartDrag?.Invoke() ?? true)
            && HitsHandle(native, mouse.position.ReadValue());
    }

    internal static bool PlacementHandleTakesPress()
    {
        var mouse = Mouse.current;
        var shown = gizmos();
        var placement = Usable(shown.Visual);
        return mouse != null
            && placement != null
            && IsVisible(placement, shown)
            && HitsHandle(placement, mouse.position.ReadValue());
    }

    static bool HitsHandle(TransformGizmo visual, Vector2 pointer)
    {
        var camera = visual.Camera != null ? visual.Camera : Camera.main;
        if (camera == null)
            return false;
        var input = new GizmoInput(camera, pointer, Vector2.zero, true, true, false, GizmoModifierMode.None);
        return Controller(visual).HitTest(in input) != GizmoConstraint.None;
    }
}
