// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The command band above the outliner and the inspector: Refresh and the Current and Saved lamps on the left,
    // the commands for the inspected object on the right.
    internal sealed class WindowCommandBand {
        const string RefreshTip = "Read the scene and the scene patch files of the enabled mods again, without applying changes.";
        const string StarterFocusTip = "Move the camera to the marker's track point, where the start setup places its cars.";
        const string KeepDraftClearTip = "Cancel the world choice and keep the object and draft.";
        const string ClearTip = "End the inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay.";
        const string CopyIdTip = "Copy the object's ID, placement, and the map ID needed by the scene patch file.";

        // One lamp with the width its word and the whole lamp reserve, so that a change of state doesn't shift the band.
        sealed class LampSlot {
            internal CommandBand.Lamp Lamp;
            internal string Reason;
            internal float WordWidth;
            internal float LampWidth;
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;

        internal WindowCommandBand(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        // The controls that stay usable while the scene patch file is locked.
        internal RectTransform RefreshButton { get; private set; }
        internal RectTransform HelpButton { get; private set; }

        internal void DrawLeft(UIPanelBuilder builder, float bandWidth) {
            var inventory = InventoryLamp();
            var save = SaveLamp();
            var showWords = CommandBand.WordsFit(bandWidth);
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                DrawRefresh(row);
                DrawLamp(row, inventory, showWords);
                DrawLamp(row, save, showWords);
                row.Spacer();
            }).Height(ScenePatcherUi.RowHeight);
        }

        internal RectTransform DrawRight(UIPanelBuilder builder) {
            return builder.HStack(row => {
                row.ConfigureLayout(4f);
                DrawSelectInWorld(row);
                DrawFocus(row);
                DrawClear(row);
                DrawCopyId(row);
                row.Spacer();
                var titleBarHasHelp = ui.Presentation.TitleBar.HasHelp;
                HelpButton = titleBarHasHelp ? null : ui.HelpButton(row, HelpWindowController.WindowRegion, "Window");
            }).Height(ScenePatcherUi.RowHeight);
        }

        void DrawRefresh(UIPanelBuilder row) {
            var refresh = ui.Button(row, "Refresh", Refresh);
            RefreshButton = refresh.RectTransform;
            if (host.FilePanel.Locked) ScenePatcherUi.AllowDuringRepair(refresh.RectTransform);
            refresh.Tooltip("Refresh", RefreshTip);
        }

        void Refresh() {
            host.FileVersion.Check();
            if (host.FilePanel.Locked) return;
            OutlinerGrouping.InvalidatePlaces();
            host.InventoryRefresh.Begin();
        }

        LampSlot InventoryLamp() {
            var locked = host.FilePanel.Locked;
            var stale = host.Definitions.ScanOutdated;
            var notice = InventoryPresentationState.Notice(host.Scan.Inventory, host.Definitions.Stale);
            return new LampSlot {
                Lamp = CommandBand.Inventory(stale, !locked),
                Reason = locked ? host.FilePanel.LockReason : notice,
                WordWidth = CommandBand.InventoryWord,
                LampWidth = CommandBand.InventoryLamp,
            };
        }

        LampSlot SaveLamp() {
            var unsaved = Unsaved(out var notice);
            var canSave = host.Editor.Attachment != null && host.Editor.Attachment.Session.VersionRecovery.SaveRefusal == null;
            return new LampSlot {
                Lamp = CommandBand.Save(unsaved, canSave),
                Reason = notice,
                WordWidth = CommandBand.SaveWord,
                LampWidth = CommandBand.SaveLamp,
            };
        }

        // A session that can't say what is outstanding counts as unsaved.
        bool Unsaved(out string notice) {
            if (host.Editor.Attachment == null) {
                notice = String.IsNullOrEmpty(host.Editor.EditingStatus) ? "Editing is unavailable." : host.Editor.EditingStatus;
                return false;
            }
            try {
                var session = host.Editor.Attachment.Session;
                var outstanding = session.Saving.Outstanding(host.Editor.Attachment.NativeDirty);
                var version = session.VersionRecovery;
                notice = CommandBand.SaveNotice(outstanding, version.VersionState, version.VersionFileMissing);
                return outstanding.Count != 0;
            } catch (Exception e) {
                notice = $"Couldn't check for outstanding work: {PatcherLog.Reason(e, useBaseException: true)}";
                return true;
            }
        }

        // Without room for the words, the lamp is its dot alone.
        void DrawLamp(UIPanelBuilder row, LampSlot slot, bool showWord) {
            var lamp = slot.Lamp;
            var tooltip = CommandBand.LampTooltip(lamp, slot.Reason);
            var rect = row.HStack(parts => {
                parts.ConfigureLayout(CommandBand.Gap);
                if (!showWord) return;
                parts.AddLabel(ScenePatcherUi.Tint(lamp.Color, lamp.Word))
                    .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                    .Width(slot.WordWidth)
                    .Height(ScenePatcherUi.RowHeight)
                    .Tooltip(tooltip.Title, tooltip.Body);
            });
            ScenePatcherUi.AddLampDot(rect, lamp.Color).Tooltip(tooltip.Title, tooltip.Body);
            rect.ChildrenKeepHeight().Height(ScenePatcherUi.RowHeight);
            if (!showWord) return;
            var layout = rect.Ensure<LayoutElement>();
            layout.minWidth = slot.LampWidth;
            layout.preferredWidth = slot.LampWidth;
            layout.flexibleWidth = 0;
        }

        void DrawSelectInWorld(UIPanelBuilder row) {
            var pending = host.Input.Selection?.Pending != null;
            var refusal = CommandBand.SelectInWorld(host.Input.Selection != null, pending);
            ui.Button(row, "Select in world", () => host.Choice.Begin(SelectionKind.SceneObject, null))
                .Inactive(refusal != null)
                .Tooltip("Select in world", CommandBand.Tooltip("Click a marker in the world to inspect its object.", refusal));
        }

        // With nothing inspected, Focus goes to the crossing selected in the outliner.
        void DrawFocus(UIPanelBuilder row) {
            var selected = host.Inspected.Row;
            var crossing = selected == null ? host.Outliner.CrossingNode : null;
            string refusal;
            string description;
            if (crossing != null) {
                refusal = crossing.Point == null ? "This crossing has no position." : null;
                description = "Move the camera to the selected crossing.";
            } else {
                refusal = CommandBand.Focus(selected != null, host.Starter.FocusUnavailable());
                var starter = selected != null && selected.Family == StarterPlacements.Family;
                description = starter ? StarterFocusTip : "Move the camera to the inspected object.";
            }
            ui.Button(row, "Focus", () => Focus(selected))
                .Inactive(refusal != null)
                .Tooltip("Focus", CommandBand.Tooltip(description, refusal));
        }

        void Focus(SceneObservation selected) {
            if (selected != null) FocusOn(selected);
            else host.Outliner.FocusCrossingNode();
        }

        void FocusOn(SceneObservation entry) {
            try {
                if (!(entry.Handle is GameObject target) || target == null) {
                    throw new InvalidOperationException($"The inspected object no longer exists. {WindowGuidance.ClickRefreshAndInspect}");
                }
                var isStarter = entry.Family == StarterPlacements.Family;
                // Focus on the middle of what the frame shows; a pivot can lie hundreds of metres from it.
                var middle = isStarter ? null : host.Input.Selection?.FrameMiddle(entry);
                var map = middle ?? NativeInventory.MapPosition(target.transform);
                var position = new double[] { map.x, map.y, map.z };
                var point = FocusTarget.Point(entry.Family, position, host.Starter.TrackPoints(entry), out var refusal);
                if (point == null) throw new InvalidOperationException(refusal);
                CameraFocus.JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
            } catch (Exception e) {
                host.Feedback.Report("Focus", $"Focus refused: {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }

        // A guided task that already holds a draft keeps its object: Clear then only cancels a world choice.
        void DrawClear(UIPanelBuilder row) {
            var pending = host.Input.Selection?.Pending != null;
            var step = host.Guided.Step;
            var keepDraft = host.Guided.Enabled && (step == GuidedTaskStep.Values || step == GuidedTaskStep.Review);
            var nothingToCancel = keepDraft && !pending;
            var refusal = nothingToCancel ? "No world choice is pending." : CommandBand.Clear(host.Inspected.Row != null, pending);
            ui.Button(row, "Clear", host.Inspection.Clear)
                .Inactive(refusal != null)
                .Tooltip("Clear", CommandBand.Tooltip(keepDraft ? KeepDraftClearTip : ClearTip, refusal));
        }

        void DrawCopyId(UIPanelBuilder row) {
            var refusal = CommandBand.CopyId(host.Inspected.Row != null, host.Editor.Attachment?.Session.CopyIdRefusal);
            ui.Button(row, "Copy ID", CopyId)
                .Inactive(refusal != null)
                .Tooltip("Copy ID", CommandBand.Tooltip(CopyIdTip, refusal));
        }

        void CopyId() {
            if (host.Inspected.Row == null) return;
            try {
                GUIUtility.systemCopyBuffer = host.Editor.CopyIdText(host.Inspected.Row);
                var target = ReferenceReadout.Target(host.Inspected.Row.Identity, ReferenceStatus.Observed);
                host.Feedback.Report(EditFeedback.CopyIdPlace, $"Copied the ID for {target}.");
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                host.Feedback.Report(EditFeedback.CopyIdPlace, $"Couldn't copy the ID: {reason}");
            }
        }
    }
}
