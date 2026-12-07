// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Sizes a footer message area to its content, between a minimum and a maximum height.
    // Content taller than the maximum scrolls inside the area.
    internal sealed class MessageAreaFit : MonoBehaviour {
        ScrollRect scroll;
        LayoutElement area;
        float minimum, maximum, applied = -1f;

        internal void Set(ScrollRect view, LayoutElement layout, float minimumHeight, float maximumHeight) {
            scroll = view; area = layout; minimum = minimumHeight; maximum = maximumHeight;
        }

        void LateUpdate() {
            if (scroll == null || scroll.content == null || area == null) return;
            var wanted = Mathf.Clamp(LayoutUtility.GetPreferredHeight(scroll.content), minimum, maximum);
            if (Mathf.Abs(wanted - applied) < 0.5f) return;
            applied = wanted;
            area.preferredHeight = wanted;
        }
    }
}
