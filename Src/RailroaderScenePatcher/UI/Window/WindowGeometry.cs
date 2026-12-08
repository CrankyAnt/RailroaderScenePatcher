// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;
using UnityEngine.UI;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // Where windows and other UI stand on the screen. A screen rectangle is in pixels, with y counted down from the top.
    internal static class WindowGeometry {
        // The size of a window's title bar and borders: what the window takes around its content.
        internal static Vector2 WindowFrame(GameWindow native) => ((RectTransform)native.transform).rect.size - native.GetContentSize();

        internal static PanelPlacement.Area ToArea(Rect rect) =>
            new PanelPlacement.Area { X = rect.x, Y = rect.y, Width = rect.width, Height = rect.height };

        internal static Rect FromArea(PanelPlacement.Area area) => new Rect(area.X, area.Y, area.Width, area.Height);

        // Scrolls the view to the offset, as far as its content still reaches.
        internal static void RestoreScrollOffset(ScrollRect scroll, float offset) {
            if (scroll == null || scroll.content == null) return;
            Canvas.ForceUpdateCanvases();
            var body = scroll.content;
            var view = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
            var furthest = Mathf.Max(0, body.rect.height - view.rect.height);
            body.anchoredPosition = new Vector2(body.anchoredPosition.x, Mathf.Clamp(offset, 0, furthest));
        }

        // The screen rectangle of a transform.
        internal static Rect Bounds(RectTransform transform) {
            var corners = new Vector3[4];
            transform.GetWorldCorners(corners);
            var canvas = transform.GetComponentInParent<Canvas>();
            if (canvas != null) canvas = canvas.rootCanvas;
            var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var points = corners.Select(corner => RectTransformUtility.WorldToScreenPoint(camera, corner)).ToArray();
            var left = points.Min(p => p.x);
            var right = points.Max(p => p.x);
            var top = Screen.height - points.Max(p => p.y);
            var bottom = Screen.height - points.Min(p => p.y);
            return Rect.MinMaxRect(left, top, right, bottom);
        }

        // The screen rectangle a graphic paints in, inside the masks above it; empty for a graphic that shows nothing.
        internal static Rect PaintBounds(Graphic graphic) {
            var hidden = !graphic.isActiveAndEnabled || graphic.color.a == 0 || !ScreenCanvas(graphic.canvas);
            if (hidden || graphic.canvasRenderer.cull || graphic.canvasRenderer.GetInheritedAlpha() == 0) return Rect.zero;
            var rect = Bounds(graphic.rectTransform);
            foreach (var mask in graphic.GetComponentsInParent<RectMask2D>()) {
                if (mask.isActiveAndEnabled) rect = Intersection(rect, Bounds(mask.rectTransform));
            }
            foreach (var mask in graphic.GetComponentsInParent<Mask>()) {
                if (mask.isActiveAndEnabled) rect = Intersection(rect, Bounds(mask.rectTransform));
            }
            return rect;
        }

        // True for an active canvas that draws on the screen, not in the world or into a texture.
        internal static bool ScreenCanvas(Canvas canvas) {
            if (canvas == null || !canvas.isActiveAndEnabled) return false;
            var root = canvas.rootCanvas;
            if (!root.isActiveAndEnabled || root.renderMode == RenderMode.WorldSpace) return false;
            if (root.renderMode == RenderMode.ScreenSpaceOverlay) return true;
            var camera = root.worldCamera;
            return camera != null && camera.isActiveAndEnabled && camera.targetTexture == null;
        }

        // Adds a rectangle on the screen to the list, which holds no rectangle that lies inside another one.
        internal static void AddBounds(List<Rect> bounds, Rect rect) {
            var onScreen = rect.Overlaps(new Rect(0, 0, Screen.width, Screen.height));
            if (rect.width <= 0 || rect.height <= 0 || !onScreen) return;
            if (bounds.Any(existing => Contains(existing, rect))) return;
            bounds.RemoveAll(existing => Contains(rect, existing));
            bounds.Add(rect);
        }

        internal static Rect Intersection(Rect a, Rect b) {
            var min = Vector2.Max(a.min, b.min);
            var max = Vector2.Min(a.max, b.max);
            return new Rect(min, Vector2.Max(Vector2.zero, max - min));
        }

        // Moves and sizes the transform to the screen rectangle.
        internal static void Place(RectTransform transform, Rect pixels) {
            var upperLeft = new Vector2(0, 1);
            transform.pivot = upperLeft;
            transform.anchorMax = upperLeft;
            transform.anchorMin = upperLeft;
            var scale = transform.lossyScale;
            transform.sizeDelta = new Vector2(pixels.width / scale.x, pixels.height / scale.y);
            transform.position = new Vector3(pixels.x, Screen.height - pixels.y, 0);
        }

        static bool Contains(Rect outer, Rect inner) {
            var fromUpperLeft = outer.xMin <= inner.xMin && outer.yMin <= inner.yMin;
            return fromUpperLeft && outer.xMax >= inner.xMax && outer.yMax >= inner.yMax;
        }
    }
}
