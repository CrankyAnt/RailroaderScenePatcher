// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // Where the Map Editor's own window is on screen, for placing the patcher's windows around it.
    internal static class MapEditorWindowBounds {
        // The shown window's bounds, or an empty rectangle.
        internal static Rect Whole() {
            try {
                var native = ShownWindow();
                return native == null ? Rect.zero : WindowGeometry.Bounds((RectTransform)native.transform);
            } catch {
                return Rect.zero;
            }
        }

        // The shown window's title bar, or null.
        internal static PanelPlacement.Area? TitleBar() {
            try {
                var native = ShownWindow();
                if (native == null) return null;
                var titleBar = native
                    .GetComponentsInChildren<RectTransform>(true)
                    .FirstOrDefault(child => child.name == "Title Bar");
                var bar = titleBar != null ? WindowGeometry.Bounds(titleBar) : FrameTop(native);
                return WindowGeometry.ToArea(bar);
            } catch {
                return null;
            }
        }

        static GameWindow ShownWindow() {
            var mapEditor = Object.FindAnyObjectByType<MapEditorWindow>();
            var native = mapEditor == null ? null : mapEditor.GetComponent<GameWindow>();
            return native != null && native.IsShown ? native : null;
        }

        // Without a title bar object, the top of the window as high as the frame around the content.
        static Rect FrameTop(GameWindow native) {
            var whole = WindowGeometry.Bounds((RectTransform)native.transform);
            var units = ((RectTransform)native.transform).rect.size;
            var frame = WindowGeometry.WindowFrame(native).y;
            var share = Mathf.Clamp01(frame / Mathf.Max(1, units.y));
            return new Rect(whole.x, whole.y, whole.width, whole.height * share);
        }
    }
}
