// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The session details window: opens beside the main window until the user has given it a place of its own.
    internal sealed class SessionDetailsController {
        const float GapBesideMainWindow = 8;

        readonly NativePresentation presentation;
        SessionDetailsWindow window;
        bool placed;
        float? scrollOffsetToRestore;
        int refreshFrame;

        internal Action<UIPanelBuilder> Draw;

        internal SessionDetailsController(NativePresentation presentation) {
            this.presentation = presentation;
        }

        internal bool Open => !presentation.Disposed && window != null && window.NativeWindow.IsShown;
        internal SessionDetailsWindow Window => window;

        internal void Toggle() {
            if (presentation.Disposed) return;
            try {
                if (Open) {
                    window.NativeWindow.CloseWindow();
                    return;
                }
                if (window == null) Create();
                window.Show();
                if (placed) RestoreUsableSize();
                else PlaceBesideMainWindow();
                presentation.VisibleUi.Invalidate();
                presentation.RequestRefresh();
            } catch { }
        }

        internal void Close() {
            try {
                if (Open) window.NativeWindow.CloseWindow();
            } catch { }
        }

        // Makes the next opening place the window beside the main window again.
        internal void ForgetPlace() {
            placed = false;
        }

        internal void PlaceBesideMainWindowIfOpen() {
            try {
                if (Open) PlaceBesideMainWindow();
            } catch { }
        }

        // Rebuilds the open window; RestoreScroll puts its scroll position back on a later frame.
        internal void Refresh() {
            if (!Open) return;
            var scroll = window.GetComponentInChildren<ScrollRect>();
            scrollOffsetToRestore = scroll == null ? (float?)null : scroll.content.anchoredPosition.y;
            refreshFrame = Time.frameCount;
            window.Refresh();
        }

        internal void RestoreScroll() {
            var rebuilt = Time.frameCount > refreshFrame;
            if (!scrollOffsetToRestore.HasValue || !Open || !rebuilt) return;
            WindowGeometry.RestoreScrollOffset(window.GetComponentInChildren<ScrollRect>(), scrollOffsetToRestore.Value);
            scrollOffsetToRestore = null;
        }

        internal void Dispose() {
            if (window == null) return;
            window.Remove();
            window = null;
        }

        void Create() {
            placed = SavedWindowBounds.Read(SessionDetailsWindow.WindowIdentifier).Exists;
            window = WindowManager.Shared.CreateWindowWithComponent<SessionDetailsWindow>();
            window.Build = builder => Draw?.Invoke(builder);
        }

        // A saved size below the minimum goes back to the default size.
        void RestoreUsableSize() {
            var bounds = (RectTransform)window.transform;
            var tooNarrow = bounds.rect.width < SessionDetailsWindow.MinimumWidth;
            var tooLow = bounds.rect.height < SessionDetailsWindow.MinimumHeight;
            if (!tooNarrow && !tooLow) return;
            if (tooNarrow) bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, SessionDetailsWindow.DefaultWidth);
            if (tooLow) bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, SessionDetailsWindow.DefaultHeight);
            SavedWindowBounds.Save(window.NativeWindow);
        }

        void PlaceBesideMainWindow() {
            var panel = presentation.PanelBounds;
            var scale = presentation.Layout.Scale;
            var width = SessionDetailsWindow.DefaultWidth * scale;
            var height = SessionDetailsWindow.DefaultHeight * scale;
            var x = LeftEdgeBeside(panel, width, GapBesideMainWindow * scale);
            var y = Mathf.Clamp(panel.yMin, 0, Mathf.Max(0, Screen.height - height));
            WindowGeometry.Place((RectTransform)window.transform, new Rect(x, y, width, height));
            placed = true;
            SavedWindowBounds.Save(window.NativeWindow);
        }

        // Right of the main window when it fits there, else left of it, else against the right screen edge.
        static float LeftEdgeBeside(Rect panel, float width, float gap) {
            var rightOfPanel = panel.xMax + gap;
            if (rightOfPanel + width <= Screen.width) return rightOfPanel;
            var leftOfPanel = panel.xMin - gap - width;
            if (leftOfPanel >= 0) return leftOfPanel;
            return Mathf.Max(0, Screen.width - width);
        }
    }
}
