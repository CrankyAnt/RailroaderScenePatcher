// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The triangle that opens and closes a section; a click on the section's label does the same.
    internal static class Disclosure {
        internal const float HitSize = 24;
        const float TriangleSize = 10;

        internal static RectTransform AddTriangle(
            Transform parent, bool expanded, Color color, Action toggle, RectTransform label, TooltipInfo tooltip) {
            var layer = label != null ? label.gameObject.layer : LayerMask.NameToLayer("UI");
            if (layer < 0) layer = parent.gameObject.layer;
            var hit = new GameObject("Disclosure", typeof(RectTransform)) { hideFlags = HideFlags.DontSave, layer = layer };
            var rect = (RectTransform)hit.transform;
            rect.SetParent(parent, false);
            var layout = hit.AddComponent<LayoutElement>();
            layout.minWidth = HitSize;
            layout.preferredWidth = HitSize;
            layout.minHeight = HitSize;
            layout.preferredHeight = HitSize;
            layout.flexibleWidth = 0;
            var area = hit.AddComponent<Image>();
            area.color = Color.clear;
            AddTriangleImage(rect, layer, expanded, color);
            var button = hit.AddComponent<Button>();
            button.targetGraphic = area;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => toggle());
            rect.Tooltip(tooltip.Title, tooltip.Text);
            if (label != null) MakeLabelClickable(label, toggle, tooltip);
            return rect;
        }

        static void AddTriangleImage(RectTransform hitArea, int layer, bool expanded, Color color) {
            var icon = new GameObject("Triangle", typeof(RectTransform)) { hideFlags = HideFlags.DontSave, layer = layer };
            var iconRect = (RectTransform)icon.transform;
            iconRect.SetParent(hitArea, false);
            iconRect.anchorMin = new Vector2(.5f, .5f);
            iconRect.anchorMax = new Vector2(.5f, .5f);
            iconRect.sizeDelta = new Vector2(TriangleSize, TriangleSize);
            iconRect.anchoredPosition = Vector2.zero;
            var image = icon.AddComponent<Image>();
            image.sprite = TriangleSprite(expanded);
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = color;
        }

        static Sprite TriangleSprite(bool expanded) {
            var assets = UIBuilderAssets.Shared;
            if (assets == null) return null;
            return expanded ? assets.disclosureExpanded : assets.disclosureCollapsed;
        }

        static void MakeLabelClickable(RectTransform label, Action toggle, TooltipInfo tooltip) {
            var text = label.GetComponentInChildren<TMP_Text>(true);
            if (text != null) text.raycastTarget = true;
            var button = label.Ensure<Button>();
            button.targetGraphic = text;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => toggle());
            label.Tooltip(tooltip.Title, tooltip.Text);
        }
    }
}
