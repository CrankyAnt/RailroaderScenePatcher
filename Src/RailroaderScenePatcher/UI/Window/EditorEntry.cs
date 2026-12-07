// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The button that opens and closes the main window: an icon in the Map Editor's top-right button bar,
    // or a floating button when the icon cannot be added there.
    internal sealed class EditorEntry {
        const float FloatingWidth = 180;
        const float FloatingHeight = 30;
        const float ScreenMargin = 12;
        const float StackGap = 8;

        readonly Action clicked;
        readonly EntryIcon icon = new EntryIcon();
        GameObject button;
        UIPanel floatingPanel;
        string caption = "Scene Patcher";
        string reason = "";

        internal EditorEntry(Action clicked) {
            this.clicked = clicked;
        }

        // Why the icon is missing from the button bar, or null when it is there.
        internal string Problem { get; private set; }
        internal bool Floating { get; private set; }

        // The area the visible button paints, in screen pixels.
        internal Rect Bounds {
            get {
                if (!Visible) return Rect.zero;
                var result = Rect.zero;
                foreach (var graphic in button.GetComponentsInChildren<Graphic>()) {
                    var rect = WindowGeometry.PaintBounds(graphic);
                    if (rect.width <= 0 || rect.height <= 0) continue;
                    result = result.width == 0 ? rect : Union(result, rect);
                }
                return result;
            }
        }

        bool Visible => button != null && button.activeInHierarchy;

        internal void Add(WindowManager manager) {
            try {
                button = ButtonBarEntry.Add(manager.transform, icon, clicked, Tooltip);
            } catch (Exception e) {
                var cause = PatcherLog.Reason(e, useBaseException: true);
                Problem = $"Scene Patcher couldn't add its icon to the Map Editor's top-right button bar ({cause}). " +
                    "Use the floating Scene Patcher button.";
                icon.Destroy();
                AddFloating(manager);
            }
        }

        internal void SetStatus(string caption, string reason) {
            this.caption = caption;
            this.reason = reason;
        }

        internal bool Owns(Transform target) => button != null && target.IsChildOf(button.transform);

        internal bool OnScreenCanvas => button != null && WindowGeometry.ScreenCanvas(button.GetComponentInParent<Canvas>());

        // Puts the floating button at the right screen edge, clear of the occupied areas, and hides it when no place is free.
        internal bool PlaceFloating(List<Rect> occupied, float scale) {
            var margin = ScreenMargin * scale;
            var gap = StackGap * scale;
            var width = FloatingWidth * scale;
            var height = FloatingHeight * scale;
            var previous = Visible ? WindowGeometry.Bounds((RectTransform)button.transform) : Rect.zero;
            var top = previous.height > 0 ? previous.y : margin;
            var place = new Rect(Screen.width - width - margin, top, width, height);
            if (!IsFree(place, margin, occupied)) {
                place.y = margin;
                while (place.yMax < Screen.height - margin && Overlaps(occupied, place)) {
                    place.y += height + gap;
                }
            }
            var fits = IsFree(place, margin, occupied);
            button.SetActive(fits);
            if (fits) WindowGeometry.Place((RectTransform)button.transform, place);
            return fits;
        }

        internal void Dispose() {
            floatingPanel?.Dispose();
            if (button != null) {
                button.SetActive(false);
                UnityEngine.Object.Destroy(button);
            }
            icon.Destroy();
        }

        void AddFloating(WindowManager manager) {
            Floating = true;
            button = new GameObject("CrankyAnt Scene Patcher entry", typeof(RectTransform));
            button.layer = manager.windowPrefab.gameObject.layer;
            button.transform.SetParent(manager.transform, false);
            floatingPanel = UIPanel.Create((RectTransform)button.transform, manager.builderAssets, BuildFloating);
        }

        void BuildFloating(UIPanelBuilder builder) {
            builder
                .AddButtonCompact(() => caption, clicked)
                .Tooltip(Tooltip);
        }

        TooltipInfo Tooltip() => new TooltipInfo(caption, reason);

        static bool IsFree(Rect rect, float margin, List<Rect> occupied) {
            var hasArea = rect.width > 0 && rect.height > 0;
            var insideLeftTop = rect.xMin >= margin && rect.yMin >= margin;
            var insideRightBottom = rect.xMax <= Screen.width - margin && rect.yMax <= Screen.height - margin;
            return hasArea && insideLeftTop && insideRightBottom && !Overlaps(occupied, rect);
        }

        static bool Overlaps(List<Rect> occupied, Rect rect) {
            foreach (var taken in occupied) {
                if (taken.Overlaps(rect)) return true;
            }
            return false;
        }

        static Rect Union(Rect a, Rect b) {
            return Rect.MinMaxRect(
                Mathf.Min(a.xMin, b.xMin),
                Mathf.Min(a.yMin, b.yMin),
                Mathf.Max(a.xMax, b.xMax),
                Mathf.Max(a.yMax, b.yMax));
        }
    }
}
