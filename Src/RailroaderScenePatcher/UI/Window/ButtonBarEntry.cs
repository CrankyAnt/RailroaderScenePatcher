// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UI.Builder;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Adds the entry button to the Map Editor's top-right button bar as a copy of one of the bar's own icon buttons.
    internal static class ButtonBarEntry {
        const int RemovalPasses = 4;

        // The components a copied icon button keeps; everything else on the copy belongs to the native button's own job.
        static readonly HashSet<string> KeptComponents = new HashSet<string>(StringComparer.Ordinal) {
            "UnityEngine.Transform",
            "UnityEngine.RectTransform",
            "UnityEngine.CanvasRenderer",
            "UnityEngine.UI.Button",
            "UnityEngine.UI.Image",
            "UnityEngine.UI.LayoutElement",
            "UnityEngine.UI.Outline",
            "UnityEngine.UI.Shadow",
            "UI.Tooltips.UITooltipProvider",
        };

        // Throws with the reason when the bar, a button to copy or the icon is unavailable.
        internal static GameObject Add(Transform holderParent, EntryIcon icon, Action click, Func<TooltipInfo> tooltip) {
            var bar = FindBar();
            var siblings = Enumerable
                .Range(0, bar.childCount)
                .Select(index => bar.GetChild(index))
                .ToArray();
            var template = siblings.FirstOrDefault(child => IsIconButton(child) && child.gameObject.activeInHierarchy)
                ?? siblings.FirstOrDefault(IsIconButton);
            if (template == null) throw new InvalidOperationException("the button bar has no icon button to copy");
            icon.Load();
            // The copy is made under an inactive holder, so no native component on it starts before it is removed.
            var holder = new GameObject("CrankyAnt Scene Patcher entry holder");
            holder.SetActive(false);
            holder.transform.SetParent(holderParent, false);
            GameObject copy = null;
            try {
                copy = UnityEngine.Object.Instantiate(template.gameObject, holder.transform, false);
                copy.name = "CrankyAnt Scene Patcher entry";
                RemoveNativeBehaviour(copy);
                Wire(copy, icon.Sprite, click, tooltip);
                var index = PlaceAfterIcons(siblings);
                copy.transform.SetParent(bar, false);
                copy.transform.SetSiblingIndex(Mathf.Min(index, bar.childCount - 1));
                copy.SetActive(true);
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)bar);
                return copy;
            } catch {
                if (copy != null) UnityEngine.Object.Destroy(copy);
                throw;
            } finally {
                UnityEngine.Object.Destroy(holder);
            }
        }

        // The bar is the parent that holds most of the top-right area's buttons.
        static Transform FindBar() {
            var area = UnityEngine.Object.FindAnyObjectByType<global::UI.TopRightArea>();
            if (area == null) throw new InvalidOperationException("the patcher couldn't find the button bar");
            var bar = area
                .GetComponentsInChildren<Button>(true)
                .Where(button => button.transform.parent != null)
                .GroupBy(button => button.transform.parent)
                .OrderByDescending(group => group.Count())
                .Select(group => group.Key)
                .FirstOrDefault();
            if (bar == null || bar.GetComponent<LayoutGroup>() == null) {
                throw new InvalidOperationException("the button bar has no buttons to use for placement");
            }
            return bar;
        }

        static bool IsIconButton(Transform child) {
            var hasText = child.GetComponentsInChildren<TMP_Text>(true).Length != 0;
            return child.GetComponent<Button>() != null && !hasText;
        }

        static bool IsTextButton(Transform child) => child.GetComponent<Button>() != null && !IsIconButton(child);

        static void RemoveNativeBehaviour(GameObject copy) {
            for (var pass = 0; pass < RemovalPasses; pass++) {
                var extra = NativeComponents(copy);
                if (extra.Length == 0) break;
                foreach (var component in extra) {
                    try {
                        UnityEngine.Object.DestroyImmediate(component);
                    } catch { }
                }
            }
            var left = NativeComponents(copy);
            if (left.Length == 0) return;
            var names = String.Join(", ", left.Select(component => component.GetType().Name));
            throw new InvalidOperationException($"native components could not be removed: {names}");
        }

        static Component[] NativeComponents(GameObject copy) {
            return copy
                .GetComponentsInChildren<Component>(true)
                .Where(component => component != null && !KeptComponents.Contains(component.GetType().FullName))
                .ToArray();
        }

        static void Wire(GameObject copy, Sprite sprite, Action click, Func<TooltipInfo> tooltip) {
            var button = copy.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => click());
            button.interactable = true;
            var provider = copy.GetComponentInChildren<UITooltipProvider>(true) ?? copy.AddComponent<UITooltipProvider>();
            provider.DynamicTooltipInfo = tooltip;
            var images = copy.GetComponentsInChildren<Image>(true);
            var icons = images
                .Where(image => image != button.targetGraphic)
                .ToArray();
            var faces = icons.Length == 0 ? images : icons;
            foreach (var image in faces) {
                image.sprite = sprite;
                image.color = Color.white;
            }
        }

        // After the last icon button that comes before the first text button; without one, before that text button or at the end.
        static int PlaceAfterIcons(Transform[] siblings) {
            var firstText = Array.FindIndex(siblings, IsTextButton);
            var searchFrom = firstText < 0 ? siblings.Length - 1 : firstText;
            var lastIcon = Array.FindLastIndex(siblings, searchFrom, IsIconButton);
            if (lastIcon >= 0) return lastIcon + 1;
            if (firstText >= 0) return firstText;
            return siblings.Length;
        }
    }
}
