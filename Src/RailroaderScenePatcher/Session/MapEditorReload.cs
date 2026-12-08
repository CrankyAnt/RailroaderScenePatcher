// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game.MapEditor;
using Game.State;
using Game;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Reloads the Map Editor on request: asks what to do with unsaved work, relaunches the editor on the same map
    // and brings the camera back to where the player worked. It is separate from Save and fails on its own.
    internal static class MapEditorReload {
        static readonly ReloadReturn returns = new ReloadReturn();
        // True while the prompt is open, and from the relaunch until the camera is back.
        static bool confirming, relaunching;

        internal static string ActiveMapId => ActiveMapDefinition.Identifier;
        internal static string Error => MapEditorReloadHook.Error;

        internal static void Install() => MapEditorReloadHook.Install(BeforeRelaunch);

        internal static void Remove() {
            MapEditorReloadHook.Remove();
            // The return to the working location stays: the instance that replaces this one still needs it.
            confirming = false;
            relaunching = false;
        }

        // The game is about to relaunch the editor: returns false to stop it and ask the player first.
        static bool BeforeRelaunch(string mapIdentifier) {
            if (MapEditorEditingHooks.Current == null) return true;
            Request(MapEditorEditingHooks.Current, mapIdentifier);
            return false;
        }

        internal static void Request(MapEditorAttachment current, string mapIdentifier) {
            if (Error != null) {
                current.Fault.Fail(EditingFailure.HookUnavailable, Error);
                return;
            }
            if (!returns.CanReload(DateTime.UtcNow, message => current.Fault.Fail(EditingFailure.ReloadPending, message))) return;
            if (confirming || relaunching) return;
            try {
                current.Session.VersionRecovery.CheckFileVersion();
                var unsaved = current.Session.Saving.IsDirty(current.NativeDirty);
                var canSave = unsaved && current.Session.VersionRecovery.CanSaveForReload;
                var message = current.Session.ReloadAdvisor.Prompt(current.NativeDirty);
                confirming = true;
                PresentChoices(message, value => Choose(current, mapIdentifier, value), canSave, unsaved);
            } catch (Exception e) {
                confirming = false;
                current.Fault.Fail(EditingFailure.ReloadCancelled, PatcherLog.Reason(e, useBaseException: true));
            }
        }

        static void Choose(MapEditorAttachment current, string mapIdentifier, int value) {
            confirming = false;
            if (value == 0 || !ReferenceEquals(MapEditorEditingHooks.Current, current)) return;
            var choice = value switch {
                1 => ReloadChoice.Save,
                2 => ReloadChoice.Discard,
                _ => ReloadChoice.Cancel,
            };
            var problem = current.Session.ReloadAdvisor.Reload(
                choice, () => current.NativeDirty, () => Save(current), () => Relaunch(current, mapIdentifier));
            if (problem == null) return;
            current.Fault.Fail(EditingFailure.ReloadStopped, problem);
            ModalAlertController.Present(
                "Reload stopped",
                $"{problem} The Map Editor is still open. To try again or discard unsaved work, open the reload prompt again.",
                new[] { (0, "OK") },
                _ => { });
        }

        static void Relaunch(MapEditorAttachment current, string mapIdentifier) {
            if (!ModScenePatchFiles.IsMapEditor || !ReferenceEquals(MapEditorEditingHooks.Current, current)) {
                throw new InvalidOperationException("The active Map Editor changed before reload. Try reloading again.");
            }
            CaptureLocation(current, mapIdentifier);
            var state = StateManager.Shared ?? throw new InvalidOperationException("Native state manager unavailable");
            relaunching = returns.Active(DateTime.UtcNow);
            try {
                MapEditorReloadHook.RunAllowed(() => state.RelaunchEditorWithMap(mapIdentifier));
            } catch (Exception e) {
                relaunching = false;
                returns.Cancel();
                throw new InvalidOperationException(PatcherLog.Reason(e, useBaseException: true));
            }
        }

        static void PresentChoices(string message, Action<int> choose, bool canSave, bool unsaved) {
            var dismissed = false;
            void Select(int value, Action dismiss) {
                if (dismissed) return;
                // Keep prompt open if choice callback throws, matching native generic modal behavior.
                try {
                    choose(value);
                } catch (Exception e) {
                    PatcherLog.Error($"The Map Editor couldn't finish the requested reload. {PatcherLog.ReportToAuthor}", e);
                    return;
                }
                dismissed = true;
                dismiss();
            }
            // Generic ModalAlertController fixes width at 400u and clips our labels; use the builder overload.
            ModalAlertController.Present((builder, dismiss) => {
                builder.ConfigureLayout(16f);
                builder.AddLabel("Reload Map Editor", text => Centered(text, 22f));
                builder.AddLabel(message, text => Centered(text, 18f));
                builder.AlertButtons(buttons => {
                    buttons.AddButtonMedium("Cancel", () => Select(0, dismiss));
                    if (canSave) buttons.AddButtonMedium("Save and Reload", () => Select(1, dismiss));
                    buttons.AddButtonMedium(unsaved ? "Discard and Reload" : "Reload", () => Select(2, dismiss));
                });
            }, escapeDismisses: false, width: 600, onCancel: dismiss => Select(0, dismiss));
        }

        static void Centered(TMP_Text text, float size) {
            text.fontSize = size;
            text.horizontalAlignment = HorizontalAlignmentOptions.Center;
        }

        static void Save(MapEditorAttachment current) {
            // Match native Save order: terrain failure must abort map and patch writes.
            var controller = MapEditorController.Shared ?? throw new InvalidOperationException("Native Map Editor controller unavailable");
            if (!ReferenceEquals(controller.MapEditor, current.MapEditor)) {
                throw new InvalidOperationException("The active Map Editor changed before Save");
            }
            var terrain = controller.TerrainPaintTool;
            try {
                if (terrain != null) terrain.SaveEditedTiles();
            } catch (Exception e) {
                throw new InvalidOperationException(
                    $"The Map Editor couldn't save terrain data: {PatcherLog.Reason(e, useBaseException: true)}. Outstanding: "
                    + $"terrain data, {current.Outstanding()}. The Map Editor stayed open with your unsaved edits.");
            }
            try {
                current.MapEditor.Save();
            } catch (Exception e) {
                throw new InvalidOperationException(PatcherLog.Reason(e, useBaseException: true));
            } finally {
                current.RefreshChrome();
            }
        }

        static void CaptureLocation(MapEditorAttachment current, string mapIdentifier) {
            returns.Cancel();
            if (mapIdentifier != ActiveMapId) return;
            try {
                var point = GroundPoint(CameraSelector.shared);
                var id = returns.Capture(mapIdentifier, ControllerId(), Coordinates(point), DateTime.UtcNow);
                PatcherLog.Debug($"Recorded working location {point} on map {mapIdentifier} for reload return {id}.");
            } catch (Exception e) {
                returns.Cancel();
                PatcherLog.Debug(
                    $"Working-location capture for reload on map {mapIdentifier} failed: {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }

        static int ControllerId() {
            var controller = MapEditorController.Shared;
            if (controller == null) throw new InvalidOperationException("Native Map Editor controller unavailable");
            return controller.GetInstanceID();
        }

        static Vector3 GroundPoint(CameraSelector selector) {
            if (selector == null || !MapEditorAccess.HasCurrentCamera(selector)) {
                throw new InvalidOperationException("Native camera unavailable");
            }
            return SceneCoordinates.ToMap(selector.CurrentCameraGroundPosition);
        }

        static double[] Coordinates(Vector3 point) => new double[] { point.x, point.y, point.z };

        // After a relaunch, moves the camera back to the working location once the new session is ready, and
        // gives up when that takes too long.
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
                // Cancel handoff on a non-editor map; avoid reading transient map definitions during old-session teardown.
                if (!ModScenePatchFiles.IsMapEditor) {
                    returns.Cancel();
                    relaunching = false;
                    return;
                }
                var map = ActiveMapId;
                if (String.IsNullOrEmpty(map)) return;
                var controller = ControllerId();
                var pending = returns.Pending(map, controller, now);
                if (pending == null) {
                    relaunching = returns.Active(now);
                    return;
                }
                if (current == null) return;
                var selector = CameraSelector.shared;
                if (selector == null) return;
                // Native camera setup and priority terrain loading finish asynchronously.
                if (MapEditorAccess.IsCameraBusy(selector)) return;
                if (!pending.Requested) {
                    var point = new Vector3((float)pending.Point[0], (float)pending.Point[1], (float)pending.Point[2]);
                    if (!returns.MarkRequested(pending.RequestId, map, controller, now)) return;
                    selector.JumpToPoint(point, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
                    PatcherLog.Debug(
                        $"Reload return {pending.RequestId} requested to working location {point} on map {map}; arrival pending.");
                    return;
                }
                var measured = GroundPoint(selector);
                if (returns.Complete(pending.RequestId, map, controller, Coordinates(measured), now)) {
                    relaunching = false;
                    PatcherLog.Debug($"Reload return {pending.RequestId} completed at working location {measured} on map {map}.");
                }
            } catch (Exception e) {
                relaunching = false;
                returns.Cancel();
                if (current != null) current.Fault.Fail(EditingFailure.LocationNotRestored, PatcherLog.Reason(e, useBaseException: true));
            }
        }
    }
}
