// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.IO;
using System.Linq;
using System;
using Game.MapEditor;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using UI.CarEditor;
using UI.Common;

namespace RailroaderScenePatcher.Railroader {
    // MapEditor's Save click writes terrain before calling MapEditor.Save; intercept early so patcher Save refusals abort before dirtying terrain or showing Save Failed.
    internal static class NativeSaveClick {
        const string Id = "crankyant.scene-patcher.save-click";
        static HarmonyScope harmony;
        static Func<object, MapEditor> readMapEditor;
        internal static string Problem { get; private set; }
        internal static void Install() {
            if (harmony != null || Problem != null) return;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var target = MapEditorAccess.FindSaveClickTarget();
                    readMapEditor = target.ReadMapEditor;
                    patcher.Patch(target.Method, prefix: new HarmonyMethod(typeof(NativeSaveClick), nameof(BeforeClick)));
                });
            } catch (Exception e) {
                readMapEditor = null;
                Problem = "The patcher couldn't add scene patch file checks to the Map Editor Save button. Reason: " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". " + PatcherLog.ReportToAuthor;
            }
        }
        internal static void Remove() { harmony?.Dispose(); harmony = null; readMapEditor = null; }
        static bool BeforeClick(object __instance) {
            var current = Hooks.Current;
            if (current == null || !ReferenceEquals(readMapEditor?.Invoke(__instance), current.MapEditor)) return true;
            string refusal;
            try { refusal = current.Session.Saving.RefusalBeforeWrite(); }
            catch (Exception e) { refusal = "The patcher couldn't check the scene patch file before saving: " + PatcherLog.Reason(e, useBaseException: true); }
            if (refusal == null) return true;
            try { PatcherLog.Debug("Save refused for " + current.FileLabel + ": " + refusal); current.SaveRefused(refusal); }
            finally { current.VersionChanged(); current.RefreshChrome(); }
            return false;
        }
    }

    internal static class Hooks {
        const string Id = "crankyant.scene-patcher";
        static HarmonyScope harmony;
        internal static MapEditorAttachment Current;
        internal static string Error { get; private set; }
        internal static void Install() {
            if (harmony != null || Error != null) return;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var targets = MapEditorAccess.EditingHookTargets();
                    patcher.Patch(targets.Save, prefix: Method(nameof(BeforeSave)), postfix: Method(nameof(AfterSave)), finalizer: Method(nameof(SaveFinalizer)));
                    patcher.Patch(targets.IsDirty, postfix: Method(nameof(AfterIsDirty)));
                    patcher.Patch(targets.Undo, prefix: Method(nameof(BeforeHistory)), finalizer: Method(nameof(HistoryFinalizer)));
                    patcher.Patch(targets.Redo, prefix: Method(nameof(BeforeHistory)), finalizer: Method(nameof(HistoryFinalizer)));
                    patcher.Patch(targets.ConfirmExit, prefix: Method(nameof(BeforeConfirmExit)));
                });
            } catch (Exception e) {
                Error = "The patcher couldn't connect scene patch file saves to Map Editor saves, Undo, and Redo: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }
        internal static void Remove() {
            Current = null;
            harmony?.Dispose();
            harmony = null;
        }
        static HarmonyMethod Method(string name) => new HarmonyMethod(typeof(Hooks), name);
        static MapEditorAttachment For(object mapEditor) { var current = Current; return current != null && ReferenceEquals(current.MapEditor, mapEditor) ? current : null; }
        static MapEditorAttachment ForManager(object manager) { var current = Current; return current != null && ReferenceEquals(current.Manager, manager) ? current : null; }
        // Fallback guard before native map write for refusals/errors not caught at the Save click.
        static void BeforeSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            try { var ignored = current.NativeDirty; current.Session.Saving.Begin(); }
            finally { current.VersionChanged(); }
        }
        static void AfterSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            current.Session.Saving.CompleteNativeSave();
            current.NativeSaved();
            PatcherLog.Debug(() => "Save completed for " + current.FileLabel + ": " + String.Join(", ", current.Session.Saving.LastSave.Completed.Select(PatchEditingSession.DisplayItem)) + "; still to save: " + current.Outstanding());
        }
        static Exception SaveFinalizer(object __instance, Exception __exception) {
            var current = For(__instance);
            if (__exception == null || current == null) return __exception;
            try {
                var failure = new IOException(current.Session.Saving.Fail(__exception), __exception);
                PatcherLog.Error("The Map Editor save of " + current.FileLabel + " failed. " + current.Session.Saving.LastSave.WriteStatus + " " + PatcherLog.ReportToAuthor, __exception);
                return failure;
            } catch { return __exception; }
        }
        static void AfterIsDirty(object __instance, ref bool __result) {
            var current = For(__instance);
            if (current == null) return;
            try { __result = current.Session.Saving.IsDirty(current.NativeDirty); }
            catch (Exception e) { __result = true; current.Fault.Fail(EditingFailure.OutstandingUnknown, PatcherLog.Reason(e, useBaseException: true), current.FileLabel); }
        }
        static void BeforeHistory(object __instance) { ForManager(__instance)?.BeginHistoryExecution(); }
        static Exception HistoryFinalizer(object __instance, Exception __exception) {
            var current = ForManager(__instance);
            if (current != null) {
                current.EndHistoryExecution(__exception);
                // Native Undo/Redo refreshes chrome before our history identity settles.
                current.RefreshChrome();
                if (__exception != null) current.Fault.Fail(EditingFailure.HistoryError, PatcherLog.Reason(__exception, useBaseException: true), current.FileLabel);
                try { PatcherLog.Debug(() => "Map Editor Undo or Redo step for " + current.FileLabel + (__exception == null ? "" : " with error " + PatcherLog.Reason(__exception, useBaseException: true)) + "; still to save: " + current.Outstanding() + (current.Session.IncompleteOperation == null ? "" : "; incomplete: " + current.Session.IncompleteOperation)); }
                catch (Exception e) { current.Fault.Fail(EditingFailure.HistoryCheck, PatcherLog.Reason(e, useBaseException: true)); }
            }
            return __exception;
        }
        // Intercept native exit confirmation only while patcher or native work is outstanding.
        static bool BeforeConfirmExit() {
            var current = Current;
            if (current == null) return true;
            try {
                current.Session.VersionRecovery.CheckFileVersion();
                var message = current.Session.ReloadAdvisor.ExitPrompt(current.NativeDirty);
                if (message == null) return true;
                Action<int> choose = choice => {
                    if (choice == 1 && DefinitionEditorModeController.IsEditing) DefinitionEditorModeController.ExitEditorMode();
                };
                ModalAlertController.Present("Exit Map Editor", message, new[] { (0, "Cancel"), (1, "Exit") }, choose);
                return false;
            } catch (Exception e) { current.Fault.Fail(EditingFailure.ExitCancelled, PatcherLog.Reason(e, useBaseException: true)); return false; }
        }
    }

    // Intercept StateManager.RelaunchEditorWithMap so reload confirms unsaved patch work.
    internal static class MapEditorReloadHook {
        const string Id = "crankyant.scene-patcher.reload";
        static HarmonyScope harmony;
        static Func<string, bool> onRelaunch;
        static bool allowed;
        internal static string Error { get; private set; }
        internal static void Install(Func<string, bool> handler) {
            if (harmony != null || Error != null) return;
            onRelaunch = handler;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var relaunch = MapEditorAccess.RelaunchEditorMethod();
                    patcher.Patch(relaunch, prefix: new HarmonyMethod(typeof(MapEditorReloadHook), nameof(BeforeRelaunch)));
                });
            } catch (Exception e) {
                onRelaunch = null;
                Error = "The patcher couldn't prepare to reload the Map Editor: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }
        internal static void Remove() { harmony?.Dispose(); harmony = null; onRelaunch = null; allowed = false; }
        internal static void RunAllowed(Action relaunch) { allowed = true; try { relaunch(); } finally { allowed = false; } }
        static bool BeforeRelaunch(string mapIdentifier) => allowed || onRelaunch == null || onRelaunch(mapIdentifier);
    }
}
