// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game.Settings;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Builds the patcher's scroll views on the game's own scroll view.
    internal static class ScrollViews {
        // The wheel step this platform gets when no native scroll view shows the game's own step.
        internal static float PlatformWheelStep {
            get {
                var platform = Application.platform;
                var windows = platform == RuntimePlatform.WindowsPlayer || platform == RuntimePlatform.WindowsEditor;
                var mac = platform == RuntimePlatform.OSXPlayer || platform == RuntimePlatform.OSXEditor;
                return CommandBand.WheelStep(windows, mac);
            }
        }

        internal static RectTransform Add(UIPanelBuilder builder, Action<UIPanelBuilder> body) {
            var view = builder.VScrollView(body);
            view.Ensure<ScrollRectSettingsApplicator>();
            var scrollRect = view.GetComponent<ScrollRect>();
            if (scrollRect == null) return view;
            scrollRect.scrollSensitivity = PlatformWheelStep;
            view.Ensure<WheelFallback>();
            return view;
        }

        // Makes the whole viewport take pointer events, so a click between rows does not reach the world behind the window.
        internal static void BlockBackground(RectTransform viewport) {
            var image = viewport.GetComponent<Image>();
            if (image == null) {
                image = viewport.gameObject.AddComponent<Image>();
                image.color = Color.clear;
            }
            image.raycastTarget = true;
            image.canvasRenderer.cullTransparentMesh = false;
        }
    }
}
