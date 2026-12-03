// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Core;
using Game.MapEditor;
using HarmonyLib;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher {
    internal static class NativeGizmoInput {
        internal static bool CanStartDrag(Behaviour controller) {
            try {
                if (!(controller is MapEditorController editor) || WorldToolOwnsPointer(editor) || BoxOwnsPointer(editor)) return false;
                if (DtoFieldEditSession.AnySessionActive) return false;
                foreach (var native in editor.GetComponents<TransformGizmo>())
                    if (native != null && native.IsDragging) return false;
            } catch { return false; }
            return true;
        }

        // Box updates through its own hook. These tools reserve a click in the native world input path.
        internal static bool WorldToolOwnsPointer(Behaviour controller) =>
            controller is MapEditorController editor && MapEditorAccess.WorldToolOwnsPointer(editor);

        internal static bool BoxOwnsPointer(Behaviour controller) {
            try { return controller is MapEditorController editor && MapEditorAccess.BoxOwnsPointer(editor); }
            catch (MissingMemberException) { return true; }
        }

        internal static void PatchDragCancellation(Harmony hooks, Behaviour controller, MapEditorAttachment attachment, Type owner, string escape, string saveOrHistory) {
            Patch(hooks, typeof(MapEditorController), "HandleEscapeCancel", owner, escape);
            Patch(hooks, typeof(MapEditor), nameof(MapEditor.Save), owner, saveOrHistory);
            Patch(hooks, typeof(UndoManager), nameof(UndoManager.Undo), owner, saveOrHistory);
            Patch(hooks, typeof(UndoManager), nameof(UndoManager.Redo), owner, saveOrHistory);
        }

        static void Patch(Harmony hooks, Type type, string name, Type owner, string prefix) {
            var method = HarmonyHost.Method(type, name);
            hooks.Patch(method, prefix: new HarmonyMethod(owner, prefix) { priority = Priority.First });
        }
    }
}
