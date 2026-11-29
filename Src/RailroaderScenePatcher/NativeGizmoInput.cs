// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using HarmonyLib;
using UI.Gizmos;
using UnityEngine;

namespace RailroaderScenePatcher {
    internal static class NativeGizmoInput {
        static readonly string[] TerrainTools = { "_terrainPaintTool", "_terrainTileTool" };

        internal static bool CanStartDrag(Behaviour controller) {
            try {
                // These armed tools reserve a click before their per-frame pointer state is set.
                foreach (var name in TerrainTools) {
                    var tool = Native.Read(controller, name);
                    if (tool != null && ((bool)Native.Read(tool, "OwnsPointer") || (bool)Native.Read(tool, "Armed"))) return false;
                }
                var placement = Native.Read(controller, "_builtinPlacementTool");
                if (placement != null && (bool)Native.Read(placement, "OwnsPointer")) return false;
                var anchor = Native.Read(controller, "_builtinAnchorTool");
                if (anchor != null && Native.Read(anchor, "Target") != null) return false;
                var span = Native.Read(controller, "_spanEndpointTool");
                if (span != null && ((bool)Native.Read(span, "OwnsPointer") || Native.Read(span, "EndpointAssign") != null)) return false;
                if (BoxOwnsPointer(controller)) return false;
                if ((bool)Native.Read(Native.Type("Game.MapEditor.DtoFieldEditSession"), "AnySessionActive")) return false;
                foreach (var native in controller.GetComponents<TransformGizmo>())
                    if (native != null && native.IsDragging) return false;
            } catch { return false; }
            return true;
        }

        internal static bool BoxOwnsPointer(Behaviour controller) {
            try {
                var box = Native.Read(controller, "_boxSelectTool");
                return box != null && ((bool)Native.Read(box, "Armed") || (bool)Native.Read(box, "IsDragging"));
            } catch (MissingMemberException) { return true; }
        }

        internal static void PatchDragCancellation(Harmony hooks, Behaviour controller, MapEditorAttachment attachment, Type owner, string escape, string saveOrHistory) {
            Patch(hooks, controller.GetType(), "HandleEscapeCancel", owner, escape);
            Patch(hooks, attachment.MapEditor.GetType(), "Save", owner, saveOrHistory);
            Patch(hooks, attachment.Manager.GetType(), "Undo", owner, saveOrHistory);
            Patch(hooks, attachment.Manager.GetType(), "Redo", owner, saveOrHistory);
        }

        static void Patch(Harmony hooks, Type type, string name, Type owner, string prefix) {
            var method = type.GetMethod(name, Native.Flags, null, Type.EmptyTypes, null);
            if (method == null) throw new MissingMethodException(type.FullName, name);
            hooks.Patch(method, prefix: new HarmonyMethod(owner.GetMethod(prefix, Native.Flags)) { priority = Priority.First });
        }
    }
}
