// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // The help window: shows one help region at a time, as tall as its text, beside the main window.
    internal sealed class HelpWindowController {
        internal const string WindowRegion = "main";
        const float TextPadding = 12;

        readonly NativePresentation presentation;
        HelpWindow window;
        // Ticks left before the shown window is fitted; the text needs a built layout first.
        int ticksUntilFit;
        bool removeWhenClosed;

        internal Action<UIPanelBuilder, string> Draw;

        internal HelpWindowController(NativePresentation presentation) {
            this.presentation = presentation;
        }

        // The region the window shows, or null while it is closed.
        internal string Region { get; private set; }
        internal HelpWindow Window => window;
        bool Shown => window != null && window.NativeWindow.IsShown;

        // Opens the window on the region; closes it when it already shows that region.
        internal void Toggle(string region) {
            if (presentation.Disposed || region == null) return;
            try {
                var showsRegion = Region == region && Shown;
                if (showsRegion) {
                    window.NativeWindow.CloseWindow();
                    Region = null;
                    presentation.RequestRefresh();
                    return;
                }
                if (window == null) Create();
                Region = region;
                if (Shown) window.Refresh();
                else window.Show();
                ticksUntilFit = 2;
                presentation.VisibleUi.Invalidate();
                presentation.RequestRefresh();
            } catch {
                Region = null;
            }
        }

        internal void Close() {
            if (presentation.Disposed || window == null) return;
            CloseWithMainWindow();
            presentation.RequestRefresh();
        }

        internal void CloseWithMainWindow() {
            try {
                if (Shown) window.NativeWindow.CloseWindow();
            } catch { }
            Region = null;
        }

        // Fits and places the shown window again on this tick or the next.
        internal void RequestFit() {
            if (Shown) ticksUntilFit = 1;
        }

        internal void Tick() {
            RemoveClosed();
            if (ticksUntilFit == 0) return;
            ticksUntilFit--;
            if (ticksUntilFit == 0) Fit();
        }

        internal void Dispose() {
            if (window != null) {
                window.NativeWindow.OnShownDidChange -= ShownChanged;
                window.Remove();
                window = null;
            }
            Region = null;
        }

        void Create() {
            window = WindowManager.Shared.CreateWindowWithComponent<HelpWindow>();
            window.Build = DrawRegion;
            window.NativeWindow.OnShownDidChange += ShownChanged;
        }

        void DrawRegion(UIPanelBuilder builder) {
            if (Region != null) Draw?.Invoke(builder, Region);
        }

        void ShownChanged(bool shown) {
            presentation.VisibleUi.Invalidate();
            if (shown || presentation.Disposed) return;
            Region = null;
            presentation.RequestRefresh();
            removeWhenClosed = true;
        }

        // Removes the window on the tick after it closed.
        void RemoveClosed() {
            if (!removeWhenClosed) return;
            removeWhenClosed = false;
            if (window == null || Shown) return;
            try {
                window.NativeWindow.OnShownDidChange -= ShownChanged;
                window.Remove();
            } catch { }
            window = null;
        }

        void Fit() {
            if (!Shown) return;
            try {
                Canvas.ForceUpdateCanvases();
                var native = window.NativeWindow;
                var frame = WindowGeometry.WindowFrame(native);
                var view = window.GetComponentInChildren<ScrollRect>(true);
                var screenHeight = Screen.height / Mathf.Max(0.01f, presentation.Layout.Scale);
                float TextHeight(float width) => TextHeightAt(native, view, new Vector2(width, screenHeight));
                var fit = PanelPlacement.HelpSize(TextHeight, screenHeight, frame.y, HelpWindow.MinimumHeight);
                native.SetContentSize(new Vector2(fit.Width, fit.Height));
                Canvas.ForceUpdateCanvases();
                if (view != null) view.verticalNormalizedPosition = 1;
                PlaceBesideMainWindow(native, fit.Width, frame.y);
                presentation.VisibleUi.Invalidate();
            } catch { }
        }

        // The height the help text takes in a window whose content has the trial size.
        static float TextHeightAt(GameWindow native, ScrollRect view, Vector2 trialSize) {
            if (view == null || view.content == null) return native.GetContentSize().y;
            native.SetContentSize(trialSize);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(view.content);
            return LayoutUtility.GetPreferredHeight(view.content) + TextPadding;
        }

        // Places the window beside the main window and shortens it when the free area is lower than the window.
        void PlaceBesideMainWindow(GameWindow native, float contentWidth, float frameHeight) {
            var transform = (RectTransform)native.transform;
            var size = WindowGeometry.Bounds(transform).size;
            var panel = presentation.PanelBounds;
            var gap = PanelPlacement.HelpMargin * presentation.Layout.Scale;
            var mapEditorTitleBar = MapEditorWindowBounds.TitleBar();
            var area = PanelPlacement.HelpPlace(
                panel.xMin, panel.xMax, size.x, size.y, Screen.width, Screen.height, gap, mapEditorTitleBar);
            var tooTall = area.Height < size.y - 0.5f;
            if (tooTall) {
                var pixelsPerUnit = size.y / Mathf.Max(1, transform.rect.size.y);
                var contentHeight = Mathf.Max(HelpWindow.MinimumHeight, area.Height / pixelsPerUnit - frameHeight);
                native.SetContentSize(new Vector2(contentWidth, contentHeight));
                Canvas.ForceUpdateCanvases();
                area.Height = WindowGeometry.Bounds(transform).height;
            }
            WindowGeometry.Place(transform, WindowGeometry.FromArea(area));
        }
    }
}
