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

internal readonly struct PlacementGizmos(TransformGizmo? visual, PatcherGizmo kind)
{
    internal TransformGizmo? Visual { get; } = visual;
    internal PatcherGizmo Kind { get; } = kind;
}

internal static class WorldInputHooks
{
    const string HookId = "CrankyAnt.ScenePatcher.WorldInput";
    static HarmonyScope? hooks;
    static int owners;
    static MapEditorController? trackedEditor;
    static GizmoVisibility visibility = new GizmoVisibility();
    static object? placementTarget;
    static Func<PlacementGizmos> gizmos = () => default;
    static NativeClickRule clicks = new NativeClickRule();

    internal static bool Editing
    {
        get => clicks.Editing;
        set
        {
            if (clicks.Editing == value)
                return;
            clicks.Editing = value;
            if (!value)
                return;
            PlacementAction();
            MapEditorAccess.CancelBoxDrag(MapEditorController.Shared);
        }
    }
    internal static bool OverlayShielded { get; set; }
    internal static bool PointerOnChoiceList { get; set; }
    internal static bool MarkersClickable { get; set; }
    internal static Func<Vector2, float>? MarkerDistance { get; set; }
    internal static Action<NativeClick>? ClickAnswered { get; set; }

    internal static void Buttons(bool pressed, bool down) => clicks.Buttons(pressed, down);

    internal static void PhysicsStep() => clicks.PhysicsStep();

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
            Prefix(patcher, editor, "HandleMouseInput", nameof(AllowEditorInput));
            Prefix(patcher, typeof(TerrainTileTool), "HandleClick", nameof(AllowEditorInput), typeof(Vector2));
            Prefix(patcher, typeof(TerrainPaintTool), "BeginStroke", nameof(AllowEditorTool), typeof(Vector2));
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
                nameof(AllowTrackMenu),
                typeof(global::Track.Location)
            );
            patcher.Patch(
                HarmonyHost.Method(
                    typeof(ObjectPicker),
                    "TryGetPickableUnderMouse",
                    typeof(Ray),
                    typeof(PickableActivation?),
                    typeof(IPickable).MakeByRefType(),
                    typeof(float).MakeByRefType()
                ),
                postfix: Hook(nameof(AfterFindPickable))
            );
            Prefix(patcher, MapEditorAccess.BoxSelectToolType(), "Update", nameof(AllowEditorTool));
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
        clicks = new NativeClickRule();
        PointerOnChoiceList = false;
        MarkersClickable = false;
        MarkerDistance = null;
        ClickAnswered = null;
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

    static bool AllowEditorTool() => !clicks.HoldsAll;

    static bool AllowEditorInput(ref bool __result)
    {
        if (!clicks.HoldsAll)
            return true;
        __result = false;
        return false;
    }

    static bool AllowEditorPick(MapEditorController __instance, Vector2 __0, ref bool __result)
    {
        var click = ClickAt(__0, MapEditorAccess.TargetAt(__instance, __0));
        if (Reaches(click))
            return true;
        __result = click.OnHandle;
        return false;
    }

    static WorldClick ClickAt(Vector2 pointer, ClickTarget target)
    {
        var shown = gizmos();
        var placement = shown.Visual;
        var visible = placement != null && Renders(placement, shown) ? placement : null;
        return new WorldClick(
            visible == null ? PatcherGizmo.None : shown.Kind,
            visible == null ? Single.PositiveInfinity : HandleDistance(visible, pointer),
            PointerOnChoiceList
                ? 0
                : MarkerDistance?.Invoke(new Vector2(pointer.x, Screen.height - pointer.y)) ?? Single.PositiveInfinity,
            MarkersClickable,
            NativeToolActive(),
            target
        );
    }

    static bool Reaches(in WorldClick click)
    {
        var answer = clicks.Answer(click);
        ClickAnswered?.Invoke(answer);
        return answer == NativeClick.Reaches;
    }

    static bool NativeToolActive()
    {
        var editor = MapEditorController.Shared;
        if (editor == null)
            return false;
        try
        {
            return MapEditorAccess.WorldToolOwnsPointer(editor) || MapEditorAccess.BoxOwnsPointer(editor);
        }
        catch (MissingMemberException)
        {
            return false;
        }
    }

    static void AfterEditorPick(MapEditorController __instance, bool __runOriginal, bool __result)
    {
        if (__runOriginal && __result)
            AfterNativeAction(__instance.TransformGizmo);
    }

    static void AfterSelection(MapEditorTransformGizmo __instance)
    {
        var editor = TrackEditor();
        if (!clicks.HoldsAll && editor != null && ReferenceEquals(editor.TransformGizmo, __instance))
            visibility.NativeAction(cleared: !editor.MapEditor.Selection.HasSelection);
    }

    static void AfterNativeAction(MapEditorTransformGizmo __instance)
    {
        var editor = TrackEditor();
        if (
            !clicks.HoldsAll
            && editor != null
            && ReferenceEquals(editor.TransformGizmo, __instance)
            && editor.MapEditor.Selection.HasSelection
        )
            visibility.NativeAction();
    }

    static bool AllowTrackMenu(ref bool __result)
    {
        if (Reaches(ClickAt(Input.mousePosition, ClickTarget.Other)))
            return true;
        __result = false;
        return false;
    }

    static void AfterFindPickable(PickableActivation? __1, ref IPickable? __2, ref float __3, ref bool __result)
    {
        if (!__1.HasValue || !__result || !OverlayShielded && Reaches(ClickAt(Input.mousePosition, ClickTarget.Other)))
            return;
        __2 = null;
        __3 = float.MaxValue;
        __result = false;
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

    static bool RenderGizmo(TransformGizmo __instance) => Renders(__instance, gizmos());

    static bool Renders(TransformGizmo instance, PlacementGizmos shown)
    {
        var placement = shown.Visual;
        var editing = clicks.HoldsAll;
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
            && Renders(native, gizmos())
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
            && Renders(placement, shown)
            && HitsHandle(placement, mouse.position.ReadValue());
    }

    static float HandleDistance(TransformGizmo visual, Vector2 pointer)
    {
        const int rings = 2,
            directions = 16;
        if (HitsHandle(visual, pointer))
            return 0;
        for (var ring = 1; ring <= rings; ring++)
        {
            var distance = NativeClickRule.Near * ring / rings;
            for (var i = 0; i < directions; i++)
            {
                var angle = 2 * Mathf.PI * i / directions;
                if (HitsHandle(visual, pointer + distance * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle))))
                    return distance;
            }
        }
        return Single.PositiveInfinity;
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
