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
    // The world choice list: single-line rows in a panel beside the pick, in the look of the native dropdown,
    // with a scrollbar when the rows exceed the space and a full-text tooltip for a shortened row.
    // It only paints. Presses and the wheel reach it through the world input arbitration, as top-left screen pixels.
    internal sealed class OverlayChoiceList {
        internal const float RowFill = .45f;
        internal static string ChoiceTag(string word, int number, int offers) => offers > 1 && number > 0 ? word + " " + number : word;
        internal static string ChoiceLine(string word, int number, int offers, SelectionIdentity identity) =>
            EditReasons.Sentence(ChoiceTag(word, number, offers) + ": " + ReferenceReadout.Selection(identity, ReferenceStatus.Observed));
        internal static string ChoiceLog(string? forObject, string problem, IReadOnlyList<string>? offers) =>
            EditFeedback.LogEntry("World choice", forObject, problem + (offers == null || offers.Count < 2 ? ""
                : " Candidates: " + String.Join("; ", offers.Select((label, i) => (i + 1) + " " + ChoiceLabel(label, offers, 80)))));
        internal static string ChoiceConfirmedLog(string? forObject, string label) =>
            EditFeedback.LogEntry("World choice", forObject, "Confirmed choice: " + label + ".");
        internal static string ChoiceLabel(string? label, IEnumerable<string>? offered, int? length = 40, SceneObservation? observation = null) {
            if (label == null) return "";
            var text = label;
            if (Split(label, out var family, out var segments, out var inactive)) {
                var observedPath = observation?.Identity.Path;
                var visibleName = observation?.DisplayName;
                if (observedPath != null && visibleName != observedPath.Substring(observedPath.LastIndexOf('/') + 1))
                    text = visibleName + (inactive ? " [inactive]" : "") + " (" + family + ")";
                else {
                    var depth = 1;
                    var others = new List<string[]>();
                    foreach (var other in offered ?? Array.Empty<string>())
                        if (other != null && other != label && Split(other, out _, out var path, out _)) others.Add(path);
                    while (depth < segments.Length && others.Exists(path => Tail(path, depth) == Tail(segments, depth))) depth++;
                    text = Tail(segments, depth) + (inactive ? " [inactive]" : "") + " (" + family + ")";
                }
            }
            return length is int limit && text.Length > limit ? text.Substring(0, Math.Max(1, limit - 3)) + "..." : text;
        }
        static bool Split(string label, out string family, out string[] segments, out bool inactive) {
            family = ""; segments = Array.Empty<string>(); inactive = false;
            var colon = label.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) return false;
            family = label.Substring(0, colon);
            var path = label.Substring(colon + 2);
            const string suffix = " [inactive]";
            if (path.EndsWith(suffix, StringComparison.Ordinal)) { inactive = true; path = path.Substring(0, path.Length - suffix.Length); }
            segments = path.Split('/');
            return segments.Length != 0 && segments[segments.Length - 1].Length != 0;
        }
        static string Tail(string[] segments, int count) => String.Join("/", segments, Math.Max(0, segments.Length - count), Math.Min(count, segments.Length));
        const float FontSize = 16, RowHeight = global::UI.DropdownMenu.RowHeight, TextInset = 14, Border = 3, StripeWidth = 3;
        const float MinimumHandle = 16, TipPadX = 8, TipPadY = 5, TipGap = 2;
        readonly OverlayCanvas canvas;
        readonly OverlayLayer layer;
        readonly OverlayChoiceStyle style;
        readonly RectTransform panel, viewport, track, handle, tip;
        readonly TextMeshProUGUI tipText;
        readonly OverlayPool<Row> rows;
        Rect[] visible = new Rect[0];
        double[] heights = new double[0];
        Rect rowsView, bar;
        float scroll, maxScroll, grab;
        bool dragging;
        string tipShown;

        // The whole list, border and scrollbar included; empty while no list is shown.
        internal Rect Bounds { get; private set; }

        internal OverlayChoiceList(OverlayCanvas canvas, OverlayLayer layer) {
            this.canvas = canvas; this.layer = layer;
            style = OverlayChoiceStyle.Read();
            panel = Part("Panel", style.Panel);
            viewport = canvas.Child(layer.Root, "Rows");
            viewport.gameObject.AddComponent<RectMask2D>();
            rows = new OverlayPool<Row>(parent => new Row(canvas, parent, style), viewport);
            track = Part("Scrollbar", style.Track);
            handle = Part("Scrollbar handle", style.Handle);
            tip = Part("Tooltip", style.Tip);
            tipText = canvas.AddText(tip, "Text", FontSize);
            tipText.color = style.Ink;
            tipText.rectTransform.offsetMin = new Vector2(TipPadX, TipPadY);
            tipText.rectTransform.offsetMax = new Vector2(-TipPadX, -TipPadY);
        }

        RectTransform Part(string name, OverlayChoiceStyle.Look look) {
            var rect = canvas.Child(layer.Root, name);
            look.Apply(rect.gameObject.AddComponent<Image>());
            return rect;
        }

        // A new offer starts at the top, and the list stays closed until the next Draw.
        internal void Reset() {
            scroll = maxScroll = 0;
            Bounds = rowsView = bar = default;
            dragging = false;
            for (var i = 0; i < visible.Length; i++) visible[i] = default;
        }

        // Out of sight and out of reach until the next Draw, with its scroll position kept.
        internal void Hide() {
            Bounds = rowsView = bar = default;
            dragging = false;
            for (var i = 0; i < visible.Length; i++) visible[i] = default;
        }

        // The part of row index that takes clicks; empty for a row scrolled out of view.
        internal Rect RowRect(int index) => index >= 0 && index < visible.Length ? visible[index] : default;

        internal void Scroll(float wheel) =>
            scroll = WindowInput.WheelOffset(scroll, wheel, RowHeight * WindowInput.WheelRows, maxScroll + rowsView.height, rowsView.height);

        // A press on the list outside its rows. On the scrollbar it starts a drag that lasts while the button is held;
        // beside the handle, the handle first jumps to the pointer.
        internal void Press(Vector2 pointer) {
            if (maxScroll <= 0 || !bar.Contains(pointer)) return;
            var thumb = HandleRect();
            grab = thumb.Contains(pointer) ? pointer.y - thumb.y : thumb.height * .5f;
            dragging = true;
            Drag(pointer);
        }

        Rect HandleRect() {
            var content = maxScroll + rowsView.height;
            var height = content <= 0 ? bar.height : Mathf.Clamp(bar.height * rowsView.height / content, Mathf.Min(MinimumHandle, bar.height), bar.height);
            var travel = bar.height - height;
            return new Rect(bar.x, bar.y + (maxScroll <= 0 ? 0 : travel * scroll / maxScroll), bar.width, height);
        }

        void Drag(Vector2 pointer) {
            var travel = bar.height - HandleRect().height;
            scroll = travel <= 0 ? 0 : maxScroll * Mathf.Clamp01((pointer.y - grab - bar.y) / travel);
        }

        // Lays out and paints the list for this frame, beside anchor and inside one of the zones.
        // texts and stripes are the offers in order. hovering is false while something else owns the pointer.
        // Returns false when no zone can hold the list.
        internal bool Draw(Vector2 anchor, IReadOnlyList<string> texts, IReadOnlyList<Color> stripes, IReadOnlyList<Rect> zones,
            float maximumWidth, Vector2 pointer, bool hovering) {
            var count = texts.Count;
            if (dragging) {
                if (Input.GetMouseButton(0) && maxScroll > 0) Drag(pointer);
                else dragging = false;
            }
            if (visible.Length != count) { visible = new Rect[count]; heights = Enumerable.Repeat((double)RowHeight, count).ToArray(); }
            var widths = new float[count];
            var widest = 0f;
            for (var i = 0; i < count; i++) {
                visible[i] = default;
                widths[i] = canvas.TextSize(texts[i], FontSize, 0).x;
                if (widths[i] > widest) widest = widths[i];
            }
            // The border lies around the rows, so the rows are laid out in zones shrunk by it.
            var inner = zones.Where(zone => zone.width > 2 * Border && zone.height > 2 * Border)
                .Select(zone => ScreenRect.FromEdges(zone.xMin + Border, zone.yMin + Border, zone.xMax - Border, zone.yMax - Border)).ToArray();
            var width = Mathf.Min(maximumWidth, Mathf.Ceil(widest + 2 * TextInset + .5f));
            var area = inner.Length == 0 ? default : WorldPick.ChoiceListArea(anchor.x, anchor.y, width, heights, inner);
            if (count == 0 || area.Width <= 0 || area.Height <= 0) { Bounds = rowsView = bar = default; return false; }
            var rowWidth = Mathf.Min(width, (float)area.Width);
            var layout = WorldPick.ListBeside(anchor.x, anchor.y, rowWidth, heights, area, scroll);
            var barWidth = 0f;
            if (layout.MaxScroll > 0) {
                barWidth = Mathf.Min(style.BarWidth, rowWidth * .5f);
                var outerWidth = Mathf.Min(rowWidth + barWidth, (float)area.Width);
                rowWidth = outerWidth - barWidth;
                layout = WorldPick.ListBeside(anchor.x, anchor.y, outerWidth, heights, area, scroll);
            }
            var view = layout.Viewport;
            rowsView = Rect.MinMaxRect((float)view.X, (float)view.Y, (float)view.X + rowWidth, (float)view.Bottom);
            bar = new Rect(rowsView.xMax, rowsView.y, barWidth, rowsView.height);
            Bounds = Rect.MinMaxRect(rowsView.xMin - Border, rowsView.yMin - Border, bar.xMax + Border, rowsView.yMax + Border);
            maxScroll = (float)layout.MaxScroll;
            scroll = (float)layout.Scroll;

            layer.Show();
            OverlayCanvas.Place(panel, Bounds);
            OverlayCanvas.Place(viewport, rowsView);
            var tipRow = -1;
            rows.Begin();
            for (var i = 0; i < count; i++) {
                var shown = layout.VisibleRow(i);
                if (shown.Height == 0) continue;
                visible[i] = new Rect(rowsView.x, (float)shown.Y, rowWidth, (float)shown.Height);
                var hovered = hovering && !dragging && visible[i].Contains(pointer);
                rows.Next().Set(new Rect(0, (float)layout.Rows[i].Y - rowsView.y, rowWidth, RowHeight), stripes[i], texts[i], hovered);
                if (hovered && widths[i] > rowWidth - 2 * TextInset) tipRow = i;
            }
            rows.End();
            var scrolls = maxScroll > 0 && barWidth > 0;
            Activate(track, scrolls); Activate(handle, scrolls);
            if (scrolls) { OverlayCanvas.Place(track, bar); OverlayCanvas.Place(handle, HandleRect()); }
            Activate(tip, tipRow >= 0);
            if (tipRow >= 0) PlaceTip(texts[tipRow], visible[tipRow]);
            return true;
        }

        static void Activate(RectTransform part, bool on) { if (part.gameObject.activeSelf != on) part.gameObject.SetActive(on); }

        // Full text below the list, else above it, else over it; always inside the screen.
        void PlaceTip(string text, Rect row) {
            var width = Mathf.Min(Screen.width, Mathf.Ceil(canvas.TextSize(text, FontSize, 0).x + 2 * TipPadX + .5f));
            var height = Mathf.Ceil(canvas.TextSize(text, FontSize, Mathf.Max(1, width - 2 * TipPadX)).y + 2 * TipPadY);
            var x = Mathf.Clamp(row.x, 0f, Mathf.Max(0f, Screen.width - width));
            var below = Bounds.yMax + TipGap;
            var above = Bounds.yMin - height - TipGap;
            var y = below + height <= Screen.height ? below : above >= 0f ? above : Mathf.Clamp(row.yMax, 0f, Mathf.Max(0f, Screen.height - height));
            OverlayCanvas.Place(tip, new Rect(x, y, width, height));
            if (tipShown == text) return;
            tipShown = text;
            tipText.text = text;
        }

        // One offer: the native row backdrop, the stripe in the colour of its world mark, and its text on one line.
        sealed class Row : IOverlayView {
            readonly OverlayChoiceStyle style;
            readonly RectTransform rect;
            readonly Image backdrop, stripe;
            readonly TextMeshProUGUI caption;
            string shown;
            bool lit;
            public GameObject Root { get; }

            internal Row(OverlayCanvas canvas, RectTransform parent, OverlayChoiceStyle style) {
                this.style = style;
                rect = canvas.Child(parent, "Row");
                Root = rect.gameObject;
                backdrop = rect.gameObject.AddComponent<Image>();
                style.Row.Apply(backdrop);
                backdrop.enabled = style.Row.Color.a > 0;
                var edge = canvas.Child(rect, "Stripe");
                edge.anchorMax = new Vector2(0, 1);
                edge.sizeDelta = new Vector2(StripeWidth, 0);
                stripe = edge.gameObject.AddComponent<Image>();
                stripe.raycastTarget = false;
                caption = canvas.AddText(rect, "Text", FontSize);
                caption.color = style.Ink;
                caption.alignment = TextAlignmentOptions.MidlineLeft;
                caption.textWrappingMode = TextWrappingModes.NoWrap;
                caption.overflowMode = TextOverflowModes.Ellipsis;
                caption.rectTransform.offsetMin = new Vector2(TextInset, 0);
                caption.rectTransform.offsetMax = new Vector2(-TextInset, 0);
            }

            // place is relative to the rows viewport.
            internal void Set(Rect place, Color stripeColor, string text, bool hovered) {
                OverlayCanvas.Place(rect, place);
                if (stripe.color != stripeColor) stripe.color = stripeColor;
                if (lit != hovered) {
                    lit = hovered;
                    backdrop.color = hovered ? style.RowHover : style.Row.Color;
                    backdrop.enabled = backdrop.color.a > 0;
                }
                if (shown == text) return;
                shown = text;
                caption.text = text;
            }
        }
    }

    // The look of the native dropdown, read from the game's own dropdown prefab. A part that prefab does not give keeps the look of the world labels.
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
            var hover = WorldMarks.WorldColor(WorldMarks.WorldMark.CandidateHover);
            style.RowHover = new Color(hover[0], hover[1], hover[2], OverlayChoiceList.RowFill);
            var native = new List<string>();
            try { style.ReadNative(native); }
            catch (Exception e) { PatcherLog.Debug("Couldn't read the game's dropdown style: " + PatcherLog.Reason(e, useBaseException: true)); }
            if (PatcherLog.DebugEnabled)
                PatcherLog.Debug("World choice list uses these parts of the game's dropdown style: " + (native.Count == 0 ? "none" : String.Join(", ", native)) + ".");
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
                    var tint = bar.transition == Selectable.Transition.ColorTint ? bar.colors.normalColor * bar.colors.colorMultiplier : Color.white;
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
