// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Blocks the main window while an edit is pending or running: a dimmed cover with a status text and a Cancel button.
    internal sealed class BusyOverlay {
        const string CancelBlockedReason = "The action has started. Wait for it to finish.";

        readonly NativePresentation presentation;
        RectTransform cover;
        TMP_Text status;
        IConfigurableElement cancel;
        bool canCancel;
        // The window's resize grip, held while this overlay has switched it off.
        PanelResizer frozenResizer;

        internal Action CancelRequested;

        internal BusyOverlay(NativePresentation presentation) {
            this.presentation = presentation;
        }

        internal bool Active { get; private set; }

        // Adds the cover on top of the window content that the builder already holds.
        internal void Build(UIPanelBuilder builder) {
            cover = builder.VStack(column => {
                column.AddExpandingVerticalSpacer();
                column.HStack(BuildStatusRow).Height(32);
                column.AddExpandingVerticalSpacer();
            });
            cover.Ensure<LayoutElement>().ignoreLayout = true;
            cover.anchorMin = Vector2.zero;
            cover.anchorMax = Vector2.one;
            cover.offsetMin = Vector2.zero;
            cover.offsetMax = Vector2.zero;
            cover.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            cover.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
            cover.gameObject.SetActive(Active);
        }

        internal void Set(bool busy, bool waitingForTerrain, bool cancellable) {
            SetCanCancel(cancellable);
            if (Active != busy) {
                Active = busy;
                presentation.TitleBar.ApplyAvailability();
                BlockWindow(busy);
            }
            if (cover == null) return;
            var text = waitingForTerrain ? "Updating terrain..." : "In progress...";
            if (status.text != text) status.text = text;
            if (cover.gameObject.activeSelf != busy) cover.gameObject.SetActive(busy);
        }

        void BuildStatusRow(UIPanelBuilder row) {
            row.Spacer();
            status = row.AddLabel("").GetComponent<TMP_Text>();
            cancel = row
                .AddButtonCompact("Cancel", () => CancelRequested?.Invoke())
                .Inactive(!canCancel)
                .Tooltip(CancelTooltip);
            row.Spacer();
        }

        TooltipInfo CancelTooltip() {
            var blocked = canCancel ? null : CancelBlockedReason;
            return new TooltipInfo("Cancel", CommandBand.Tooltip("Cancel the pending action.", blocked));
        }

        void SetCanCancel(bool cancellable) {
            if (canCancel == cancellable) return;
            canCancel = cancellable;
            if (cancel?.RectTransform != null) cancel.Inactive(!cancellable);
        }

        void BlockWindow(bool blocked) {
            var window = presentation.MainWindow;
            window.NativeWindow.contentRectTransform.Ensure<CanvasGroup>().interactable = !blocked;
            if (blocked) {
                presentation.ClearFocus();
                FreezeResizer(window);
                return;
            }
            if (frozenResizer == null) return;
            frozenResizer.enabled = true;
            frozenResizer = null;
        }

        void FreezeResizer(ScenePatchWindow window) {
            var grip = window.GetComponentInChildren<PanelResizer>(true);
            if (grip == null || !grip.enabled) return;
            frozenResizer = grip;
            grip.enabled = false;
        }
    }
}
