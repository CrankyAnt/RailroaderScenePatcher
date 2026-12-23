// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game;
using Game.MapEditor;
using Game.State;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal static class MapEditorReload
{
    static bool confirming,
        relaunching;
    static readonly ReloadReturn returns = new ReloadReturn();
    internal static string ActiveMapId => ActiveMapDefinition.Identifier;
    internal static bool Unavailable => MapEditorReloadHook.Installation.HasFailed;
    internal static string UnavailableReason => MapEditorReloadHook.Installation.Reason;

    internal static void Install() => MapEditorReloadHook.Install();

    internal static void Remove()
    {
        MapEditorReloadHook.Remove();
        confirming = relaunching = false;
    }

    internal static void Request(MapEditorAttachment current, string mapIdentifier)
    {
        if (Unavailable)
        {
            current.Fault.Fail(EditingFailure.HookUnavailable, UnavailableReason);
            return;
        }
        if (!returns.CanReload(DateTime.UtcNow, message => current.Fault.Fail(EditingFailure.ReloadPending, message)))
            return;
        if (confirming || relaunching)
            return;
        try
        {
            current.Session.CheckFileVersion();
            var unsaved = current.Session.ReloadDiscardsWork(current.NativeDirty);
            var canSave = unsaved && current.Session.CanSaveAndReload;
            var message = current.Session.ReloadPrompt(current.NativeDirty);
            Action<int> choose = value =>
            {
                confirming = false;
                if (value == 0 || !MapEditorEditingHooks.IsAttached(current))
                    return;
                var choice =
                    value == 1 ? ReloadChoice.Save
                    : value == 2 ? ReloadChoice.Discard
                    : ReloadChoice.Cancel;
                var stop = current.Session.Reload(
                    choice,
                    () => current.NativeDirty,
                    new TerrainEdits(current),
                    () => Save(current),
                    () =>
                    {
                        if (!ModScenePatchFiles.IsMapEditor || !MapEditorEditingHooks.IsAttached(current))
                            throw new InvalidOperationException(
                                "The active Map Editor changed before reload. Try reloading again."
                            );
                        CaptureLocation(current, mapIdentifier);
                        var state = StateManager.Shared;
                        if (state == null)
                            throw new InvalidOperationException("Native state manager unavailable");
                        relaunching = returns.Active(DateTime.UtcNow);
                        try
                        {
                            MapEditorReloadHook.RunAllowed(() => state.RelaunchEditorWithMap(mapIdentifier));
                        }
                        catch (Exception e)
                        {
                            relaunching = false;
                            returns.Cancel();
                            throw new InvalidOperationException(PatcherLog.Reason(e, useBaseException: true));
                        }
                    }
                );
                if (stop != null)
                {
                    if (stop.Correctable)
                        current.Fault.Refuse(EditingFailure.ReloadStopped, stop.Message);
                    else
                        current.Fault.Fail(EditingFailure.ReloadStopped, stop.Message);
                    ModalAlertController.Present(
                        "Reload stopped",
                        stop.Message
                            + " The Map Editor is still open. To try again or discard unsaved work, open the reload prompt again.",
                        new[] { (0, "OK") },
                        _ => { }
                    );
                }
            };
            confirming = true;
            PresentChoices(message, choose, canSave, unsaved);
        }
        catch (Exception e)
        {
            confirming = false;
            current.Fault.Fail(EditingFailure.ReloadCancelled, PatcherLog.Reason(e, useBaseException: true) ?? "");
        }
    }

    static void PresentChoices(string message, Action<int> choose, bool canSave, bool unsaved)
    {
        var dismissed = false;
        void Select(int value, Action dismiss)
        {
            if (dismissed)
                return;
            try
            {
                choose(value);
            }
            catch (Exception e)
            {
                PatcherLog.Error(
                    "The Map Editor couldn't finish the requested reload. " + PatcherLog.ReportToAuthor,
                    e
                );
                return;
            }
            dismissed = true;
            dismiss();
        }
        ModalAlertController.Present(
            (builder, dismiss) =>
            {
                builder.ConfigureLayout(16f);
                builder.AddLabel("Reload Map Editor", text =>
                {
                    text.fontSize = 22f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                builder.AddLabel(message, text =>
                {
                    text.fontSize = 18f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                builder.AlertButtons(buttons =>
                {
                    buttons.AddButtonMedium("Cancel", () => Select(0, dismiss));
                    if (canSave)
                        buttons.AddButtonMedium("Save and Reload", () => Select(1, dismiss));
                    buttons.AddButtonMedium(unsaved ? "Discard and Reload" : "Reload", () => Select(2, dismiss));
                });
            },
            escapeDismisses: false,
            width: 600,
            onCancel: dismiss => Select(0, dismiss)
        );
    }

    sealed class TerrainEdits(MapEditorAttachment current) : ITerrainEdits
    {
        TerrainPaintTool? Tool
        {
            get
            {
                var controller = MapEditorController.Shared;
                if (controller == null)
                    throw new InvalidOperationException("Native Map Editor controller unavailable");
                if (!ReferenceEquals(controller.MapEditor, current.MapEditor))
                    throw new InvalidOperationException("The active Map Editor changed before Save");
                return controller.TerrainPaintTool;
            }
        }

        public int UnsavedTiles => Tool?.UnsavedTileCount ?? 0;

        public void Save() => Tool?.SaveEditedTiles();
    }

    static void Save(MapEditorAttachment current)
    {
        try
        {
            current.MapEditor.Save();
        }
        finally
        {
            current.RefreshChrome();
        }
    }

    static void CaptureLocation(MapEditorAttachment current, string mapIdentifier)
    {
        returns.Cancel();
        if (mapIdentifier != ActiveMapId)
            return;
        try
        {
            var selector = CameraSelector.shared;
            var point = GroundPoint(selector);
            var view = MapEditorAccess.StrategyView(selector);
            var id = returns.Capture(mapIdentifier, ControllerId(), Coordinates(point), view, DateTime.UtcNow);
            PatcherLog.Debug(
                "Recorded working location " + point + " on map " + mapIdentifier + " for reload return " + id + "."
            );
        }
        catch (Exception e)
        {
            returns.Cancel();
            PatcherLog.Debug(
                "Couldn't record the working location for reload on map "
                    + mapIdentifier
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    static int ControllerId()
    {
        var controller = MapEditorController.Shared;
        if (controller == null)
            throw new InvalidOperationException("Native Map Editor controller unavailable");
        return controller.GetInstanceID();
    }

    static Vector3 GroundPoint(CameraSelector selector)
    {
        if (selector == null || !MapEditorAccess.HasCurrentCamera(selector))
            throw new InvalidOperationException("Native camera unavailable");
        return SceneCoordinates.ToMap(selector.CurrentCameraGroundPosition);
    }

    static double[] Coordinates(Vector3 point) => new double[] { point.x, point.y, point.z };

    internal static void Poll(MapEditorAttachment? current)
    {
        var now = DateTime.UtcNow;
        if (!returns.Active(now))
        {
            if (relaunching && current != null)
                current.Fault.Fail(EditingFailure.ReturnTimedOut);
            relaunching = false;
            return;
        }
        relaunching = true;
        try
        {
            var state = StateManager.Shared;
            if (state == null || !state.IsSessionReady)
                return;
            if (!ModScenePatchFiles.IsMapEditor)
            {
                returns.Cancel();
                relaunching = false;
                return;
            }
            var map = ActiveMapId;
            if (String.IsNullOrEmpty(map))
                return;
            var controller = ControllerId();
            var pending = returns.Pending(map, controller, now);
            if (pending == null)
            {
                relaunching = returns.Active(now);
                return;
            }
            if (current == null)
                return;
            var selector = CameraSelector.shared;
            if (selector == null)
                return;
            if (MapEditorAccess.IsCameraBusy(selector))
                return;
            var point = new Vector3((float)pending.Point[0], (float)pending.Point[1], (float)pending.Point[2]);
            if (!pending.Requested)
            {
                if (!returns.MarkRequested(pending.RequestId, map, controller, now))
                    return;
                if (pending.View != null)
                    MapEditorAccess.SetStrategyView(selector, pending.View);
                selector.JumpToPoint(point, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
                PatcherLog.Debug(
                    "Reload return "
                        + pending.RequestId
                        + ": requested a return to working location "
                        + point
                        + " on map "
                        + map
                        + ". Waiting for arrival."
                );
                return;
            }
            returns.Cancel();
            relaunching = false;
            var measured = GroundPoint(selector);
            var arrived = pending.ArrivedAt(Coordinates(measured));
            if (arrived && pending.View != null)
                MapEditorAccess.SetStrategyPlace(selector, point);
            PatcherLog.Debug(
                "Reload return "
                    + pending.RequestId
                    + (arrived ? " completed at working location " : " ended because the camera moved on to ")
                    + measured
                    + " on map "
                    + map
                    + "."
            );
        }
        catch (Exception e)
        {
            relaunching = false;
            returns.Cancel();
            if (current != null)
                current.Fault.Fail(
                    EditingFailure.LocationNotRestored,
                    PatcherLog.Reason(e, useBaseException: true) ?? ""
                );
        }
    }
}
