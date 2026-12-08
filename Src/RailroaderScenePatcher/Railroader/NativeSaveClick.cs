// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Reflection;
using System;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader {
    // MapEditor's Save click writes terrain before calling MapEditor.Save; intercept early so patcher Save refusals abort before
    // dirtying terrain or showing Save Failed.
    internal static class NativeSaveClick {
        const string Id = "crankyant.scene-patcher.save-click";
        static HarmonyScope harmony;
        static Func<object, MapEditor> readMapEditor;
        internal static string Problem { get; private set; }
        internal static void Install() {
            if (harmony != null || Problem != null) return;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var click = FindClick(out var editorField);
                    readMapEditor = instance => instance == null ? null : editorField.GetValue(instance) as MapEditor;
                    patcher.Patch(click, prefix: new HarmonyMethod(typeof(NativeSaveClick), nameof(BeforeClick)));
                });
            } catch (Exception e) {
                readMapEditor = null;
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                Problem = $"The patcher couldn't add scene patch file checks to the Map Editor Save button. Reason: {reason}. "
                    + PatcherLog.ReportToAuthor;
            }
        }
        internal static void Remove() {
            harmony?.Dispose();
            harmony = null;
            readMapEditor = null;
        }
        static bool BeforeClick(object __instance) {
            var current = MapEditorEditingHooks.Current;
            if (current == null || !ReferenceEquals(readMapEditor?.Invoke(__instance), current.MapEditor)) return true;
            string refusal;
            try { refusal = current.Session.Saving.RefusalBeforeWrite(); }
            catch (Exception e) {
                refusal = $"The patcher couldn't check the scene patch file before saving: {PatcherLog.Reason(e, useBaseException: true)}";
            }
            if (refusal == null) return true;
            try {
                PatcherLog.Debug($"Save refused for {current.FileLabel}: {refusal}");
                current.SaveRefused(refusal);
            } finally {
                current.VersionChanged();
                current.RefreshChrome();
            }
            return false;
        }
        // The one parameterless method of a nested MapEditorWindow type that calls MapEditor.Save, and its MapEditor field.
        static MethodInfo FindClick(out FieldInfo editorField) {
            var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save))
                ?? throw new MissingMethodException("Native map editor Save unavailable");
            var candidates = NestedTypes(typeof(MapEditorWindow))
                .SelectMany(t => t.GetMethods(HarmonyHost.AllFlags | BindingFlags.DeclaredOnly))
                .Where(m => !m.IsStatic && m.GetParameters().Length == 0 && m.GetMethodBody() != null && CallsMethod(m, save))
                .ToArray();
            if (candidates.Length != 1) throw new MissingMethodException("Native Save click could not be identified uniquely");
            var fields = candidates[0].DeclaringType
                .GetFields(HarmonyHost.AllFlags)
                .Where(f => !f.IsStatic && f.FieldType == typeof(MapEditor))
                .ToArray();
            if (fields.Length != 1) throw new MissingMemberException("Native Save click Map Editor identity unavailable");
            editorField = fields[0];
            return candidates[0];
        }
        static IEnumerable<Type> NestedTypes(Type type) {
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) {
                yield return nested;
                foreach (var child in NestedTypes(nested)) yield return child;
            }
        }
        static bool CallsMethod(MethodBase method, MethodInfo target) {
            try {
                return PatchProcessor.GetOriginalInstructions(method)
                    .Any(i => (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && Equals(i.operand, target));
            } catch { return false; }
        }
    }
}
