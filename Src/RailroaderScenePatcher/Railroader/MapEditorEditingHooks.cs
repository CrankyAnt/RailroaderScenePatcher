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
    // The native map editor's Save button stays enabled with its own unsaved tint and tooltip. Its click callback writes the
    // edited terrain before MapEditor.Save, so a Save refusal runs before that callback: it reports the patcher's reason in the
    // scene patch editing feedback, or in a native alert while the Scene Patcher window is closed, and skips the callback,
    // which leaves no native Save Failed alert. Without this hook the edited terrain tiles are already written when the
    // refusal stops the map write from the Save prefix, and the refusal reaches the native Save Failed alert.
    internal static class NativeSaveClick {
        const string Id = "crankyant.scene-patcher.save-click";
        static HarmonyScope harmony;
        static Func<object, MapEditor> readMapEditor;
        // Why the click hook is not installed, for the log only, or null.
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
            try { refusal = current.Session.SaveRefusalBeforeWrite(); }
            catch (Exception e) { refusal = "The scene patch file could not be checked before saving: " + PatcherLog.Reason(e, useBaseException: true); }
            if (refusal == null) return true;
            try { PatcherLog.Debug("Save refused for " + current.FileLabel + ": " + refusal); current.SaveRefused(refusal); }
            finally { current.VersionChanged(); current.RefreshChrome(); }
            return false;
        }
    }

    // Extends the native map editor's Save, dirty state, Undo/Redo and exit confirmation. Installed once per process.
    internal static class Hooks {
        const string Id = "crankyant.scene-patcher";
        static HarmonyScope harmony;
        internal static MapEditorAttachment Current;
        // Why Save and history integration is unavailable, or null. Scene patch editing stays disabled without it.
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
        // Runs before the native map write. A refusal the Save click did not catch first, and a failing patcher write, abort the
        // Save and reach the native Save Failed alert.
        static void BeforeSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            try { var ignored = current.NativeDirty; current.Session.BeginSave(); }
            finally { current.VersionChanged(); }
        }
        static void AfterSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            current.Session.CompleteNativeSave();
            current.NativeSaved();
            PatcherLog.Debug(() => "Save completed for " + current.FileLabel + ": " + String.Join(", ", current.Session.LastSave.Completed.Select(PatchEditingSession.DisplayItem)) + "; still to save: " + current.Outstanding());
        }
        static Exception SaveFinalizer(object __instance, Exception __exception) {
            var current = For(__instance);
            if (__exception == null || current == null) return __exception;
            try {
                var failure = new IOException(current.Session.FailSave(__exception), __exception);
                PatcherLog.Error("The Map Editor save of " + current.FileLabel + " failed. " + current.Session.LastSave.WriteStatus + " " + PatcherLog.ReportToAuthor, __exception);
                return failure;
            } catch { return __exception; }
        }
        static void AfterIsDirty(object __instance, ref bool __result) {
            var current = For(__instance);
            if (current == null) return;
            try { __result = current.Session.IsDirty(current.NativeDirty); }
            catch (Exception e) { __result = true; current.Fault.Fail(EditingFailure.OutstandingUnknown, PatcherLog.Reason(e, useBaseException: true), current.FileLabel); }
        }
        static void BeforeHistory(object __instance) { ForManager(__instance)?.BeginHistoryExecution(); }
        static Exception HistoryFinalizer(object __instance, Exception __exception) {
            var current = ForManager(__instance);
            if (current != null) {
                current.EndHistoryExecution(__exception);
                // Native Undo and Redo rebuild the chrome before the history identity is settled here.
                current.RefreshChrome();
                if (__exception != null) current.Fault.Fail(EditingFailure.HistoryError, PatcherLog.Reason(__exception, useBaseException: true), current.FileLabel);
                try { PatcherLog.Debug(() => "Map Editor Undo or Redo step for " + current.FileLabel + (__exception == null ? "" : " with error " + PatcherLog.Reason(__exception, useBaseException: true)) + "; still to save: " + current.Outstanding() + (current.Session.IncompleteOperation == null ? "" : "; incomplete: " + current.Session.IncompleteOperation)); }
                catch (Exception e) { current.Fault.Fail(EditingFailure.HistoryCheck, PatcherLog.Reason(e, useBaseException: true)); }
            }
            return __exception;
        }
        // Replaces the native exit confirmation only while work is outstanding, with the same Cancel and Exit choices.
        static bool BeforeConfirmExit() {
            var current = Current;
            if (current == null) return true;
            try {
                current.Session.CheckFileVersion();
                var message = current.Session.ExitPrompt(current.NativeDirty);
                if (message == null) return true;
                Action<int> choose = choice => {
                    if (choice == 1 && DefinitionEditorModeController.IsEditing) DefinitionEditorModeController.ExitEditorMode();
                };
                ModalAlertController.Present("Exit Map Editor", message, new[] { (0, "Cancel"), (1, "Exit") }, choose);
                return false;
            } catch (Exception e) { current.Fault.Fail(EditingFailure.ExitCancelled, PatcherLog.Reason(e, useBaseException: true)); return false; }
        }
    }

    // Intercepts StateManager.RelaunchEditorWithMap so reload requests pass through Scene Patcher's confirmation.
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
