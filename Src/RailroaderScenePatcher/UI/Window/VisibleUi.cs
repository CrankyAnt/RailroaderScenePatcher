// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UI.Tooltips;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // Finds the screen areas that visible UI covers: shown windows and every other graphic that takes clicks.
    internal sealed class VisibleUi {
        const float CacheSeconds = 0.15f;
        // A graphic that covers half the screen or more is a backdrop, not a control.
        const float LargestGraphicScreenShare = 0.5f;

        readonly NativePresentation presentation;
        readonly List<Rect> worldBounds = new List<Rect>();
        // The frame the cached bounds were collected on, or -1 when they must be collected again.
        int cachedFrame = -1;
        float cachedUntil;
        Transform tooltipCallout;

        internal VisibleUi(NativePresentation presentation) {
            this.presentation = presentation;
        }

        internal void Invalidate() {
            cachedFrame = -1;
        }

        // The areas the world view must treat as covered, the patcher's own windows included.
        // Collected again after an invalidation, on a click edge, and when the cache has run out.
        internal IReadOnlyList<Rect> WorldBounds() {
            var frame = Time.frameCount;
            if (frame == cachedFrame) return worldBounds;
            var clickEdge = Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0);
            var cacheHolds = cachedFrame >= 0 && !clickEdge && Time.unscaledTime < cachedUntil;
            if (cacheHolds) return worldBounds;
            worldBounds.Clear();
            Collect(worldBounds, true);
            cachedFrame = frame;
            cachedUntil = Time.unscaledTime + CacheSeconds;
            return worldBounds;
        }

        // Adds the covered areas to the list. Without the owned UI, the patcher's windows and entry button are left out
        // and a graphic counts only when it takes a click at its centre.
        internal void Collect(List<Rect> bounds, bool includeOwned) {
            if (includeOwned) AddOwned(bounds);
            AddShownWindows(bounds, includeOwned);
            tooltipCallout = FindTooltipCallout();
            // Walk root canvases while pruning Window subtrees so thousands of outliner graphics are never visited.
            foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)) {
                if (canvas == null || !canvas.isActiveAndEnabled || !canvas.isRootCanvas) continue;
                AddGraphicsUnder(canvas.transform, canvas, bounds, includeOwned);
            }
        }

        void AddOwned(List<Rect> bounds) {
            var window = presentation.MainWindow;
            var windowOnScreen = window != null && WindowGeometry.ScreenCanvas(window.GetComponentInParent<Canvas>());
            if (windowOnScreen) WindowGeometry.AddBounds(bounds, presentation.PanelBounds);
            if (presentation.Entry.OnScreenCanvas) WindowGeometry.AddBounds(bounds, presentation.Entry.Bounds);
        }

        void AddShownWindows(List<Rect> bounds, bool includeOwned) {
            var manager = WindowManager.Shared;
            if (manager == null) return;
            foreach (var native in manager.GetComponentsInChildren<GameWindow>()) {
                if (!IsVisibleWindow(native)) continue;
                if (!includeOwned && presentation.Owns(native.gameObject)) continue;
                WindowGeometry.AddBounds(bounds, WindowGeometry.Bounds((RectTransform)native.transform));
            }
        }

        static bool IsVisibleWindow(GameWindow native) {
            if (!native.IsShown || !native.gameObject.activeInHierarchy) return false;
            if (!WindowGeometry.ScreenCanvas(native.GetComponentInParent<Canvas>())) return false;
            foreach (var group in native.GetComponentsInParent<CanvasGroup>()) {
                if (group.alpha == 0) return false;
            }
            return true;
        }

        // The native tooltip follows the pointer and takes no clicks, so it covers no world: counting it would move
        // world labels and the choice list each time a tooltip shows or hides.
        static Transform FindTooltipCallout() {
            try {
                return UiAccess.TooltipCalloutGroup(UITooltipController.Shared)?.transform;
            } catch {
                return null;
            }
        }

        void AddGraphicsUnder(Transform node, Canvas rootCanvas, List<Rect> bounds, bool includeOwned) {
            if (!node.gameObject.activeSelf || node == tooltipCallout) return;
            var isWindowRoot = node.GetComponent<GameWindow>() != null || node.GetComponent<InspectionInputBlocker>() != null;
            if (isWindowRoot) return;
            if (!includeOwned && presentation.Owns(node.gameObject)) return;
            var graphic = node.GetComponent<Graphic>();
            var takesClicks = graphic != null && graphic.enabled && graphic.raycastTarget;
            if (takesClicks) AddGraphic(graphic, rootCanvas, bounds, includeOwned);
            for (var i = 0; i < node.childCount; i++) {
                AddGraphicsUnder(node.GetChild(i), rootCanvas, bounds, includeOwned);
            }
        }

        static void AddGraphic(Graphic graphic, Canvas rootCanvas, List<Rect> bounds, bool includeOwned) {
            var rect = WindowGeometry.PaintBounds(graphic);
            var hasArea = rect.width > 0 && rect.height > 0;
            var isControl = rect.width * rect.height < Screen.width * Screen.height * LargestGraphicScreenShare;
            if (!hasArea || !isControl) return;
            if (!includeOwned && !TakesClickAtCentre(graphic, rect, rootCanvas)) return;
            WindowGeometry.AddBounds(bounds, rect);
        }

        static bool TakesClickAtCentre(Graphic graphic, Rect rect, Canvas rootCanvas) {
            var camera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
            var centre = new Vector2(rect.center.x, Screen.height - rect.center.y);
            return graphic.Raycast(centre, camera);
        }
    }
}
