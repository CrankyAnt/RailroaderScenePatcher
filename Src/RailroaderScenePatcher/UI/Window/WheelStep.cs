// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Game.Settings;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Gives the patcher's scroll views the wheel step of the game's own scroll views.
    // The outliner scrolls as many rows per notch as the world choice list.
    internal sealed class WheelStep {
        // The native outline view's row height (UIOutlineViewController.RowHeight).
        const float OutlinerRowHeight = 26;
        const int FramesUntilRepeat = 3;
        const int FramesBetweenChecks = 30;

        static float nativeStep;

        readonly NativePresentation presentation;
        // The frame on which a rebuilt window gets its step once more, or -1.
        int repeatFrame = -1;

        internal WheelStep(NativePresentation presentation) {
            this.presentation = presentation;
        }

        // Applies the step after a rebuild, and once more a few frames later.
        internal void ApplyAfterRebuild() {
            Apply();
            repeatFrame = Time.frameCount + FramesUntilRepeat;
        }

        internal void Tick() {
            var repeatDue = repeatFrame >= 0 && Time.frameCount >= repeatFrame;
            var checkDue = presentation.IsOpen && Time.frameCount % FramesBetweenChecks == 0;
            if (!repeatDue && !checkDue) return;
            repeatFrame = -1;
            Apply();
        }

        void Apply() {
            var step = NativeStep();
            ApplyTo(presentation.MainWindow, step);
            ApplyTo(presentation.Details.Window, step);
            ApplyTo(presentation.Help.Window, step);
        }

        void ApplyTo(PatcherWindowBase window, float step) {
            if (window == null) return;
            foreach (var view in window.GetComponentsInChildren<ScrollRect>(true)) {
                if (view == null) continue;
                var wanted = view == presentation.OutlinerView ? OutlinerRowHeight * CommandBand.WheelRows : step;
                if (view.scrollSensitivity != wanted) view.scrollSensitivity = wanted;
            }
        }

        // The step of the first scroll view of the game itself, read once.
        static float NativeStep() {
            if (nativeStep > 0) return nativeStep;
            try {
                foreach (var applicator in Object.FindObjectsByType<ScrollRectSettingsApplicator>(FindObjectsSortMode.None)) {
                    var view = applicator == null ? null : applicator.GetComponent<ScrollRect>();
                    if (view == null || view.GetComponentInParent<PatcherWindowBase>() != null) continue;
                    if (view.scrollSensitivity > 1) {
                        nativeStep = view.scrollSensitivity;
                        return nativeStep;
                    }
                }
            } catch { }
            nativeStep = ScrollViews.PlatformWheelStep;
            return nativeStep;
        }
    }
}
