// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using UI.Tooltips;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Keeps the native tooltip above the patcher's windows and hides it while the game is paused.
    internal sealed class TooltipPause {
        readonly NativePresentation presentation;
        // Set while this class holds the tooltip hidden for a pause.
        bool hidden;

        internal TooltipPause(NativePresentation presentation) {
            this.presentation = presentation;
        }

        internal static void HideNow() {
            try {
                var callout = UiAccess.TooltipCalloutGroup(UITooltipController.Shared);
                if (callout != null) callout.alpha = 0;
            } catch { }
        }

        internal void Tick() {
            var open = presentation.IsOpen;
            if (!open && !hidden) return;
            try {
                var paused = PauseMenu.IsPaused;
                var controller = UITooltipController.Shared;
                var callout = UiAccess.TooltipCalloutGroup(controller);
                if (callout == null) {
                    hidden = false;
                    return;
                }
                if (open && callout.alpha > 0f) RaiseAboveWindows(callout.transform);
                if (CommandBand.HidesTooltip(paused, open, hidden)) {
                    if (callout.alpha != 0f) callout.alpha = 0f;
                    hidden = true;
                    return;
                }
                if (!hidden) return;
                hidden = false;
                if (UiAccess.IsTooltipVisible(controller)) callout.alpha = 1f;
            } catch {
                hidden = false;
            }
        }

        static void RaiseAboveWindows(Transform callout) {
            var last = callout.parent.childCount - 1;
            if (callout.GetSiblingIndex() != last) callout.SetAsLastSibling();
        }
    }
}
