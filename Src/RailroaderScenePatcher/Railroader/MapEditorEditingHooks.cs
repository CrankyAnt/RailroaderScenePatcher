// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.IO;
using System.Linq;
using System;
using Core;
using Game.MapEditor;
using Game.State;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using UI.CarEditor;
using UI.Common;

namespace RailroaderScenePatcher.Railroader {
    internal static class MapEditorEditingHooks {
        const string Id = "crankyant.scene-patcher";
        static HarmonyScope harmony;
        internal static MapEditorAttachment Current;
        internal static string Error { get; private set; }
        internal static void Install() {
            if (harmony != null || Error != null) return;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var save = HarmonyHost.FindMethod(typeof(MapEditor), nameof(MapEditor.Save));
                    var dirty = HarmonyHost.FindPropertyGetter(typeof(MapEditor), nameof(MapEditor.IsDirty));
                    var undo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Undo));
                    var redo = HarmonyHost.FindMethod(typeof(UndoManager), nameof(UndoManager.Redo));
                    var exit = HarmonyHost.FindMethod(typeof(MapEditorWindow), "ConfirmExitEditor");
                    var chrome = HarmonyHost.FindMethod(typeof(MapEditorWindow), nameof(MapEditorWindow.RefreshChrome));
                    if (new[] { save, dirty, undo, redo, exit, chrome }.Contains(null))
                        throw new MissingMethodException("Native map editor Save, history or exit functions unavailable");
                    patcher.Patch(save,
                        prefix: Method(nameof(BeforeSave)), postfix: Method(nameof(AfterSave)), finalizer: Method(nameof(SaveFinalizer)));
                    patcher.Patch(dirty, postfix: Method(nameof(AfterIsDirty)));
                    patcher.Patch(undo, prefix: Method(nameof(BeforeHistory)), finalizer: Method(nameof(HistoryFinalizer)));
                    patcher.Patch(redo, prefix: Method(nameof(BeforeHistory)), finalizer: Method(nameof(HistoryFinalizer)));
                    patcher.Patch(exit, prefix: Method(nameof(BeforeConfirmExit)));
                });
            } catch (Exception e) {
                Error = $"The patcher couldn't connect scene patch file saves to Map Editor saves, Undo, and Redo: {Reason(e)}";
            }
        }
        internal static void Remove() {
            Current = null;
            harmony?.Dispose();
            harmony = null;
        }
        static HarmonyMethod Method(string name) => new HarmonyMethod(typeof(MapEditorEditingHooks), name);
        static string Reason(Exception e) => PatcherLog.Reason(e, useBaseException: true);
        static MapEditorAttachment For(object mapEditor) {
            var current = Current;
            return current != null && ReferenceEquals(current.MapEditor, mapEditor) ? current : null;
        }
        static MapEditorAttachment ForManager(object manager) {
            var current = Current;
            return current != null && ReferenceEquals(current.Manager, manager) ? current : null;
        }
        // Fallback guard before native map write for refusals/errors not caught at the Save click.
        static void BeforeSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            try {
                _ = current.NativeDirty;
                current.Session.Saving.Begin();
            } finally { current.VersionChanged(); }
        }
        static void AfterSave(object __instance) {
            var current = For(__instance);
            if (current == null) return;
            current.Session.Saving.CompleteNativeSave();
            current.NativeSaved();
            PatcherLog.Debug(() => {
                var completed = String.Join(", ", current.Session.Saving.LastSave.Completed.Select(PatchEditingSession.DisplayItem));
                return $"Save completed for {current.FileLabel}: {completed}; still to save: {current.Outstanding()}";
            });
        }
        static Exception SaveFinalizer(object __instance, Exception __exception) {
            var current = For(__instance);
            if (__exception == null || current == null) return __exception;
            try {
                var failure = new IOException(current.Session.Saving.Fail(__exception), __exception);
                var status = current.Session.Saving.LastSave.WriteStatus;
                PatcherLog.Error($"The Map Editor save of {current.FileLabel} failed. {status} {PatcherLog.ReportToAuthor}", __exception);
                return failure;
            } catch { return __exception; }
        }
        static void AfterIsDirty(object __instance, ref bool __result) {
            var current = For(__instance);
            if (current == null) return;
            try { __result = current.Session.Saving.IsDirty(current.NativeDirty); }
            catch (Exception e) {
                __result = true;
                current.Fault.Fail(EditingFailure.OutstandingUnknown, Reason(e), current.FileLabel);
            }
        }
        static void BeforeHistory(object __instance) { ForManager(__instance)?.BeginHistoryExecution(); }
        static Exception HistoryFinalizer(object __instance, Exception __exception) {
            var current = ForManager(__instance);
            if (current == null) return __exception;
            current.EndHistoryExecution(__exception);
            // Native Undo/Redo refreshes chrome before our history identity settles.
            current.RefreshChrome();
            if (__exception != null) current.Fault.Fail(EditingFailure.HistoryError, Reason(__exception), current.FileLabel);
            try { PatcherLog.Debug(() => HistoryStep(current, __exception)); }
            catch (Exception e) { current.Fault.Fail(EditingFailure.HistoryCheck, Reason(e)); }
            return __exception;
        }
        static string HistoryStep(MapEditorAttachment current, Exception error) {
            var withError = error == null ? "" : $" with error {Reason(error)}";
            var incomplete = current.Session.IncompleteOperation == null ? "" : $"; incomplete: {current.Session.IncompleteOperation}";
            return $"Map Editor Undo or Redo step for {current.FileLabel}{withError}; still to save: {current.Outstanding()}{incomplete}";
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
            } catch (Exception e) {
                current.Fault.Fail(EditingFailure.ExitCancelled, Reason(e));
                return false;
            }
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
                    var relaunch = HarmonyHost.FindMethod(typeof(StateManager), nameof(StateManager.RelaunchEditorWithMap), typeof(string))
                        ?? throw new MissingMethodException("Native Map Editor relaunch unavailable");
                    patcher.Patch(relaunch, prefix: new HarmonyMethod(typeof(MapEditorReloadHook), nameof(BeforeRelaunch)));
                });
            } catch (Exception e) {
                onRelaunch = null;
                Error = $"The patcher couldn't prepare to reload the Map Editor: {PatcherLog.Reason(e, useBaseException: true)}";
            }
        }
        internal static void Remove() {
            harmony?.Dispose();
            harmony = null;
            onRelaunch = null;
            allowed = false;
        }
        internal static void RunAllowed(Action relaunch) {
            allowed = true;
            try { relaunch(); } finally { allowed = false; }
        }
        static bool BeforeRelaunch(string mapIdentifier) => allowed || onRelaunch == null || onRelaunch(mapIdentifier);
    }
}
