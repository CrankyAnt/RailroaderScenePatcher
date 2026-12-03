// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game;
using Game.MapEditor;
using Game.State;
using HarmonyLib;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;
using RailroaderScenePatcher.Core;

namespace RailroaderScenePatcher {
    // Reload is an explicit native world relaunch, separate from Save. This capability fails independently.
    internal static class MapEditorReload {
        const string Id = "crankyant.scene-patcher.reload";
        static HarmonyScope harmony;
        static bool confirming, allowed, relaunching;
        static readonly ReloadReturn returns = new ReloadReturn();
        internal static string ActiveMapId => ActiveMapDefinition.Identifier;
        internal static string Error { get; private set; }
        internal static void Install() {
            if (harmony != null || Error != null) return;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var relaunch = MapEditorAccess.RelaunchEditorMethod();
                    patcher.Patch(relaunch, prefix: new HarmonyMethod(typeof(MapEditorReload), nameof(BeforeRelaunch)));
                });
            } catch (Exception e) {
                Error = "The patcher couldn't prepare to reload the Map Editor: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }
        internal static void Remove() {
            harmony?.Dispose(); harmony = null;
            // The runtime owns the bounded scalar return handoff. Teardown must release our hooks and
            // local state without deleting the request that a replacement mod instance needs.
            confirming = allowed = relaunching = false;
        }
        static bool BeforeRelaunch(string mapIdentifier) {
            if (allowed || Hooks.Current == null) return true;
            Request(Hooks.Current, mapIdentifier);
            return false;
        }
        internal static void Request(MapEditorAttachment current, string mapIdentifier) {
            if (Error != null) { current.Fault.Fail(EditingFailure.HookUnavailable, Error); return; }
            if (!returns.CanReload(DateTime.UtcNow, message => current.Fault.Fail(EditingFailure.ReloadPending, message))) return;
            if (confirming || relaunching) return;
            try {
                current.Session.CheckFileVersion();
                var unsaved = current.Session.ReloadDiscardsWork(current.NativeDirty);
                var canSave = unsaved && current.Session.CanSaveForReload;
                var message = current.Session.ReloadPrompt(current.NativeDirty);
                Action<int> choose = value => {
                    confirming = false;
                    if (value == 0 || !ReferenceEquals(Hooks.Current, current)) return;
                    var choice = value == 1 ? ReloadChoice.Save : value == 2 ? ReloadChoice.Discard : ReloadChoice.Cancel;
                    var problem = current.Session.Reload(choice, () => current.NativeDirty, () => Save(current), () => {
                        if (!ModScenePatchFiles.IsMapEditor || !ReferenceEquals(Hooks.Current, current)) throw new InvalidOperationException("The active Map Editor changed before reload. " + WindowGuidance.RequestReloadAgain);
                        CaptureLocation(current, mapIdentifier);
                        var state = StateManager.Shared ?? throw new InvalidOperationException("Native state manager unavailable");
                        relaunching = returns.Active(DateTime.UtcNow);
                        try { allowed = true; state.RelaunchEditorWithMap(mapIdentifier); }
                        catch (Exception e) { relaunching = false; returns.Cancel(); throw new InvalidOperationException(PatcherLog.Reason(e, useBaseException: true)); }
                        finally { allowed = false; }
                    });
                    if (problem != null) {
                        current.Fault.Fail(EditingFailure.ReloadStopped, problem);
                        ModalAlertController.Present("Reload Cancelled", problem + " The Map Editor remains open. You can try again, discard the remaining unsaved work, or cancel.", new[] { (0, "OK") }, _ => { });
                    }
                };
                confirming = true;
                PresentChoices(message, choose, canSave, unsaved);
            } catch (Exception e) { confirming = false; current.Fault.Fail(EditingFailure.ReloadCancelled, PatcherLog.Reason(e, useBaseException: true)); }
        }
        // Without unsaved work the reload discards nothing, so its one action is Reload.
        static void PresentChoices(string message, Action<int> choose, bool canSave, bool unsaved) {
            var dismissed = false;
            void Select(int value, Action dismiss) {
                if (dismissed) return;
                // Like the native generic factory, a failed callback leaves the prompt open.
                try { choose(value); }
                catch (Exception e) { PatcherLog.Error("The Map Editor couldn't carry out the reload choice. " + PatcherLog.ReportToAuthor, e); return; }
                dismissed = true;
                dismiss();
            }
            // The generic factory fixes the modal at 400 units, which clips these three action labels.
            // Use its native builder overload with the same typography, buttons and Cancel ordering.
            ModalAlertController.Present((builder, dismiss) => {
                builder.ConfigureLayout(16f);
                builder.AddLabel("Reload Map Editor", text => { text.fontSize = 22f; text.horizontalAlignment = HorizontalAlignmentOptions.Center; });
                builder.AddLabel(message, text => { text.fontSize = 18f; text.horizontalAlignment = HorizontalAlignmentOptions.Center; });
                builder.AlertButtons(buttons => {
                    buttons.AddButtonMedium("Cancel", () => Select(0, dismiss));
                    if (canSave) buttons.AddButtonMedium("Save and Reload", () => Select(1, dismiss));
                    buttons.AddButtonMedium(unsaved ? "Discard and Reload" : "Reload", () => Select(2, dismiss));
                });
            }, escapeDismisses: false, width: 600, onCancel: dismiss => Select(0, dismiss));
        }
        static void Save(MapEditorAttachment current) {
            // This is the native Save button's order. A terrain failure must stop the map and patch writes too.
            var controller = MapEditorController.Shared ?? throw new InvalidOperationException("Native Map Editor controller unavailable");
            if (!ReferenceEquals(controller.MapEditor, current.MapEditor)) throw new InvalidOperationException("The active Map Editor changed before Save");
            var terrain = controller.TerrainPaintTool;
            try { if (terrain != null) terrain.SaveEditedTiles(); }
            catch (Exception e) {
                throw new InvalidOperationException("Native terrain data was not saved: " + PatcherLog.Reason(e, useBaseException: true)
                    + ". Outstanding: terrain data, " + current.Outstanding() + ". No reload was started; edits remain in memory.");
            }
            try { current.MapEditor.Save(); }
            catch (Exception e) { throw new InvalidOperationException(PatcherLog.Reason(e, useBaseException: true)); }
            finally { current.RefreshChrome(); }
        }
        static void CaptureLocation(MapEditorAttachment current, string mapIdentifier) {
            returns.Cancel();
            if (mapIdentifier != ActiveMapId) return;
            try {
                var selector = CameraSelector.shared;
                var point = GroundPoint(selector);
                var id = returns.Capture(mapIdentifier, ControllerId(), Coordinates(point), DateTime.UtcNow);
                PatcherLog.Debug("Recorded working location " + point + " on map " + mapIdentifier + " for reload return " + id + ".");
            } catch (Exception e) { returns.Cancel(); PatcherLog.Debug("Working-location capture for reload on map " + mapIdentifier + " failed: " + PatcherLog.Reason(e, useBaseException: true)); }
        }
        static int ControllerId() {
            var controller = MapEditorController.Shared;
            if (controller == null) throw new InvalidOperationException("Native Map Editor controller unavailable");
            return controller.GetInstanceID();
        }
        static Vector3 GroundPoint(CameraSelector selector) {
            if (selector == null || !MapEditorAccess.HasCurrentCamera(selector))
                throw new InvalidOperationException("Native camera unavailable");
            return SceneCoordinates.ToMap(selector.CurrentCameraGroundPosition);
        }
        static double[] Coordinates(Vector3 point) => new double[] { point.x, point.y, point.z };
        internal static void Poll(MapEditorAttachment current) {
            var now = DateTime.UtcNow;
            if (!returns.Active(now)) {
                if (relaunching && current != null) current.Fault.Fail(EditingFailure.ReturnTimedOut);
                relaunching = false;
                return;
            }
            relaunching = true;
            try {
                var state = StateManager.Shared;
                if (state == null || !state.IsSessionReady) return;
                // A different ready map invalidates the handoff even if scene patch editing is unavailable there.
                // Do not inspect a transient map definition while the old session is tearing down.
                if (!ModScenePatchFiles.IsMapEditor) { returns.Cancel(); relaunching = false; return; }
                var map = ActiveMapId;
                if (String.IsNullOrEmpty(map)) return;
                var controller = ControllerId();
                var pending = returns.Pending(map, controller, now);
                if (pending == null) { relaunching = returns.Active(now); return; }
                if (current == null) return;
                var selector = CameraSelector.shared;
                if (selector == null) return;
                // Native camera initialization and priority terrain loading finish asynchronously.
                if (MapEditorAccess.IsCameraBusy(selector)) return;
                if (!pending.Requested) {
                    var point = new Vector3((float)pending.Point[0], (float)pending.Point[1], (float)pending.Point[2]);
                    if (!returns.MarkRequested(pending.RequestId, map, controller, now)) return;
                    selector.JumpToPoint(point, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
                    PatcherLog.Debug("Reload return " + pending.RequestId + " requested to working location " + point + " on map " + map + "; arrival pending.");
                    return;
                }
                var measured = GroundPoint(selector);
                if (returns.Complete(pending.RequestId, map, controller, Coordinates(measured), now)) {
                    relaunching = false;
                    PatcherLog.Debug("Reload return " + pending.RequestId + " completed at working location " + measured + " on map " + map + ".");
                }
            } catch (Exception e) {
                relaunching = false; returns.Cancel();
                if (current != null) current.Fault.Fail(EditingFailure.LocationNotRestored, PatcherLog.Reason(e, useBaseException: true));
            }
        }
    }
}
