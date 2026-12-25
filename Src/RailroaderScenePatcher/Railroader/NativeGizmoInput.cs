// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Core;
using Game.MapEditor;
using HarmonyLib;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class NativeGizmoInput
{
    static readonly List<(Func<bool> Active, object MapEditor, object UndoManager, Action Cancel)> cancellations =
        new List<(Func<bool>, object, object, Action)>();

    internal static bool CanStartDrag(Behaviour controller)
    {
        try
        {
            if (!(controller is MapEditorController editor) || WorldToolOwnsPointer(editor) || BoxOwnsPointer(editor))
                return false;
            if (DtoFieldEditSession.AnySessionActive)
                return false;
            foreach (var native in editor.GetComponents<TransformGizmo>())
                if (native != null && native.IsDragging)
                    return false;
        }
        catch
        {
            return false;
        }
        return true;
    }

    internal static void SnapToGround(TransformGizmo gizmo, Func<float> heightAboveGround)
    {
        gizmo.SurfaceSnap = TerrainRaycaster.SurfaceOrNull;
        gizmo.SurfaceRaycast = TerrainRaycaster.RaycastSurfaceOrNull;
        gizmo.SurfaceSnapOffset = heightAboveGround;
    }

    internal static bool WorldToolOwnsPointer(Behaviour controller) =>
        controller is MapEditorController editor && MapEditorAccess.WorldToolOwnsPointer(editor);

    internal static bool BoxOwnsPointer(Behaviour controller)
    {
        try
        {
            return controller is MapEditorController editor && MapEditorAccess.BoxOwnsPointer(editor);
        }
        catch (MissingMemberException)
        {
            return true;
        }
    }

    internal static IDisposable InstallDragCancellation(
        string hookId,
        Func<bool> isActive,
        object mapEditor,
        object undoManager,
        Action cancel
    )
    {
        var entry = (isActive, mapEditor, undoManager, cancel);
        cancellations.Add(entry);
        try
        {
            return HarmonyHost.Install(
                hookId,
                patcher =>
                {
                    Patch(patcher, typeof(MapEditorController), "HandleEscapeCancel", nameof(BeforeEscape));
                    Patch(patcher, typeof(MapEditor), nameof(MapEditor.Save), nameof(BeforeSaveOrHistory));
                    Patch(patcher, typeof(UndoManager), nameof(UndoManager.Undo), nameof(BeforeSaveOrHistory));
                    Patch(patcher, typeof(UndoManager), nameof(UndoManager.Redo), nameof(BeforeSaveOrHistory));
                },
                () => cancellations.Remove(entry)
            );
        }
        catch
        {
            cancellations.Remove(entry);
            throw;
        }
    }

    static void Patch(Harmony hooks, Type type, string name, string prefix)
    {
        var method = HarmonyHost.Method(type, name);
        hooks.Patch(method, prefix: new HarmonyMethod(typeof(NativeGizmoInput), prefix) { priority = Priority.First });
    }

    static bool BeforeEscape(ref bool __result)
    {
        foreach (var entry in cancellations.ToArray())
        {
            if (!entry.Active())
                continue;
            entry.Cancel();
            __result = true;
            return false;
        }
        return true;
    }

    static void BeforeSaveOrHistory(object __instance)
    {
        foreach (var entry in cancellations.ToArray())
        {
            if (
                entry.Active()
                && (ReferenceEquals(entry.MapEditor, __instance) || ReferenceEquals(entry.UndoManager, __instance))
            )
                entry.Cancel();
        }
    }
}
