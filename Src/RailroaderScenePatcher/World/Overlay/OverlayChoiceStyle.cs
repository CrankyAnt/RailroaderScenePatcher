// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay {
    // The look of the native dropdown, read from the game's own dropdown prefab. A part that prefab does not give keeps
    // the look of the world labels.
    internal sealed class OverlayChoiceStyle {
        internal readonly struct Look {
            internal readonly Sprite Sprite;
            internal readonly Image.Type Type;
            internal readonly float PixelsPerUnitMultiplier;
            internal readonly Color Color;
            internal Look(Color color) { Sprite = null; Type = Image.Type.Simple; PixelsPerUnitMultiplier = 1; Color = color; }
            internal Look(Image source, Color color) {
                Sprite = source.sprite; Type = source.type; PixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier; Color = color;
            }
            internal void Apply(Image target) {
                target.sprite = Sprite;
                target.type = Sprite == null ? Image.Type.Simple : Type;
                target.pixelsPerUnitMultiplier = PixelsPerUnitMultiplier;
                target.color = Color;
                target.raycastTarget = false;
            }
        }

        static readonly Color Backing = new Color(.106f, .098f, .086f, 1f);
        internal Color Ink = new Color(.8156863f, .7950737f, .746353f, 1f);
        internal Look Panel = new Look(Backing), Tip = new Look(Backing), Row = new Look(Color.clear);
        internal Look Track = new Look(new Color(0, 0, 0, .35f)), Handle = new Look(new Color(.8156863f, .7950737f, .746353f, .5f));
        internal Color RowHover;
        internal float BarWidth = 12;

        internal static OverlayChoiceStyle Read() {
            var style = new OverlayChoiceStyle();
            var hover = CommandBand.WorldColor(CommandBand.WorldMark.CandidateHover);
            style.RowHover = new Color(hover[0], hover[1], hover[2], CommandBand.RowFill);
            var native = new List<string>();
            try { style.ReadNative(native); }
            catch (Exception e) {
                PatcherLog.Debug($"Couldn't read the game's dropdown style: {PatcherLog.Reason(e, useBaseException: true)}");
            }
            PatcherLog.Debug(() => "World choice list uses these parts of the game's dropdown style: "
                + (native.Count == 0 ? "none" : String.Join(", ", native)) + ".");
            return style;
        }

        void ReadNative(List<string> native) {
            var assets = UIBuilderAssets.Shared;
            var menu = assets == null ? null : assets.dropdownOptionsControl;
            if (menu == null) return;
            var scroll = menu.GetComponentInChildren<ScrollRect>(true);
            if (scroll != null) {
                // The popup background is the nearest painted image around the rows, below the dropdown's own button.
                for (var node = scroll.transform; node != null && node != menu.transform; node = node.parent) {
                    var image = node.GetComponent<Image>();
                    if (image == null || !image.enabled || image.color.a < .5f) continue;
                    Panel = new Look(image, image.color);
                    native.Add("panel");
                    break;
                }
                var bar = scroll.verticalScrollbar;
                if (bar != null) {
                    var tint = bar.transition == Selectable.Transition.ColorTint
                        ? bar.colors.normalColor * bar.colors.colorMultiplier
                        : Color.white;
                    var trackImage = bar.GetComponent<Image>();
                    var handleImage = bar.handleRect == null ? null : bar.handleRect.GetComponent<Image>();
                    if (handleImage != null && (handleImage.color * tint).a >= .2f) {
                        Handle = new Look(handleImage, handleImage.color * tint);
                        Track = trackImage != null && trackImage.enabled ? new Look(trackImage, trackImage.color) : new Look(Color.clear);
                        native.Add("scrollbar");
                    }
                    var width = ((RectTransform)bar.transform).rect.width;
                    if (width >= 6 && width <= 32) BarWidth = width;
                }
            }
            var item = menu.GetComponentInChildren<global::UI.DropdownMenuItem>(true);
            if (item == null) return;
            var button = item.GetComponentInChildren<Button>(true);
            if (button != null && button.transition == Selectable.Transition.ColorTint && button.targetGraphic is Image backdrop) {
                var colors = button.colors;
                var normal = backdrop.color * colors.normalColor * colors.colorMultiplier;
                var lit = backdrop.color * colors.highlightedColor * colors.colorMultiplier;
                if (lit.a >= .05f && lit != normal) {
                    Row = new Look(backdrop, normal);
                    RowHover = lit;
                    native.Add("row highlight");
                }
            }
            // The title is the larger of a row's two texts.
            var title = item.GetComponentsInChildren<TMP_Text>(true).OrderByDescending(text => text.fontSize).FirstOrDefault();
            if (title != null && title.color.a >= .5f) { Ink = title.color; native.Add("text colour"); }
        }
    }
}
