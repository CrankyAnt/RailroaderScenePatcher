// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using TMPro;
using UI.Builder;
using UnityEngine.TextCore;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay;

internal sealed class OverlayChoiceList {
    const string Ellipsis = "\u2026";
    const float StripeWidth = 3, StripeInset = 4, MinimumHandle = 16, TipPadX = 8, TipPadY = 5, TipGap = 2;
    const int MeasuredLimit = 256, FragmentLength = 12;
    readonly OverlayCanvas canvas;
    readonly OverlayLayer layer;
    readonly OverlayChoiceStyle style;
    readonly RectTransform panel, viewport, track, handle, tip;
    readonly TextMeshProUGUI tipText, tipMeasure;
    readonly Dictionary<(string Text, float Width, float Size), Layout> laidOut =
        new Dictionary<(string Text, float Width, float Size), Layout>();
    readonly OverlayPool<Row> rows;
    Rect[] visible = Array.Empty<Rect>();
    double[] heights = Array.Empty<double>();
    Rect rowsView, bar, room;
    ScreenRect[] uncovered = Array.Empty<ScreenRect>();
    float scroll, maxScroll, grab, heldAt, rowHeight, fontSize, scale;
    bool dragging;
    string? tipShown;
    (string? Text, float Size, float Word, float Fragment) captionWords;
    (string Text, double Requested, float Size, long X, long Y, long Width, long Height)? tipLogged;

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
        tip = Part("Tooltip", style.Panel);
        tipText = canvas.AddText(tip, "Text", style.FontSize);
        style.Text(tipText);
        tipText.rectTransform.offsetMin = new Vector2(TipPadX, TipPadY);
        tipText.rectTransform.offsetMax = new Vector2(-TipPadX, -TipPadY);
        tipText.overflowMode = TextOverflowModes.Ellipsis;
        tipMeasure = canvas.AddMeasure("Caption measure");
    }

    RectTransform Part(string name, OverlayChoiceStyle.Look look) {
        var rect = canvas.Child(layer.Root, name);
        look.Apply(rect.gameObject.AddComponent<Image>(), 1);
        return rect;
    }

    internal void Reset() {
        scroll = maxScroll = 0;
        Bounds = rowsView = bar = room = default;
        dragging = false;
        for (var i = 0; i < visible.Length; i++) visible[i] = default;
    }

    internal void Hide() {
        Bounds = rowsView = bar = room = default;
        dragging = false;
        for (var i = 0; i < visible.Length; i++) visible[i] = default;
    }

    internal Rect RowRect(int index) => index >= 0 && index < visible.Length ? visible[index] : default;

    internal void Scroll(float wheel) {
        scroll = WindowInput.WheelOffset(scroll, wheel, rowHeight * WindowInput.WheelRows, maxScroll + rowsView.height, rowsView.height);
        if (dragging) grab = heldAt - HandleRect().y;
    }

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
        heldAt = pointer.y;
        var travel = bar.height - HandleRect().height;
        scroll = travel <= 0 ? 0 : maxScroll * Mathf.Clamp01((pointer.y - grab - bar.y) / travel);
    }

    internal bool Draw(Vector2 anchor, IReadOnlyList<string> texts, IReadOnlyList<Color> stripes, IReadOnlyList<Rect> zones,
        float maximumWidth, Vector2 pointer, bool hovering) {
        var count = texts.Count;
        if (dragging) {
            if (Input.GetMouseButton(0) && maxScroll > 0) Drag(pointer);
            else dragging = false;
        }
        Rescale(canvas.NativeScale());
        if (visible.Length != count || heights.Length != count) {
            visible = new Rect[count];
            heights = Enumerable.Repeat((double)rowHeight, count).ToArray();
        }
        var insets = style.TextLeft * scale + style.TextRight * scale;
        var border = style.Border * scale;
        var widths = new float[count];
        var widest = 0f;
        var widestRow = -1;
        for (var i = 0; i < count; i++) {
            visible[i] = default;
            widths[i] = canvas.TextSize(texts[i], fontSize, 0, style.Font, style.Weight).x;
            if (widths[i] > widest) { widest = widths[i]; widestRow = i; }
        }
        uncovered = zones.Select(zone => ScreenRect.FromEdges(zone.xMin, zone.yMin, zone.xMax, zone.yMax)).ToArray();
        var inner = zones.Where(zone => zone.width > 2 * border && zone.height > 2 * border)
            .Select(zone => ScreenRect.FromEdges(zone.xMin + border, zone.yMin + border, zone.xMax - border, zone.yMax - border)).ToArray();
        var width = Mathf.Min(maximumWidth, Mathf.Ceil(widest + insets + .5f));
        var captioned = widestRow >= 0 && widest + insets > maximumWidth ? texts[widestRow] : null;
        var rowTextMinimum = insets + canvas.TextSize(Ellipsis, fontSize, 0, style.Font, style.Weight).x;
        var area = inner.Length == 0 ? default : WorldPick.ChoiceListArea(anchor.x, anchor.y, width, heights, inner,
            captioned == null ? null : Caption(captioned, maximumWidth), TipGap + border, rowTextMinimum, style.BarWidth * scale);
        if (count == 0 || area.Width <= 0 || area.Height <= 0) { Bounds = rowsView = bar = room = default; return false; }
        room = Rect.MinMaxRect((float)area.X - border, (float)area.Y - border, (float)area.Right + border, (float)area.Bottom + border);
        var rowWidth = Mathf.Min(width, (float)area.Width);
        var layout = WorldPick.ListBeside(anchor.x, anchor.y, rowWidth, heights, area, scroll);
        var barWidth = 0f;
        if (layout.MaxScroll > 0) {
            var split = WorldPick.ChoiceListRowWidth(width, area.Width, true, style.BarWidth * scale);
            rowWidth = (float)split.Rows; barWidth = (float)split.Bar;
            layout = WorldPick.ListBeside(anchor.x, anchor.y, rowWidth + barWidth, heights, area, scroll);
        }
        var view = layout.Viewport;
        rowsView = Rect.MinMaxRect((float)view.X, (float)view.Y, (float)view.X + rowWidth, (float)view.Bottom);
        bar = new Rect(rowsView.xMax, rowsView.y, barWidth, rowsView.height);
        Bounds = Rect.MinMaxRect(rowsView.xMin - border, rowsView.yMin - border, bar.xMax + border, rowsView.yMax + border);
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
            var place = new Rect(0, (float)layout.Rows[i].Y - rowsView.y, rowWidth, rowHeight);
            rows.Next().Set(place, stripes[i], texts[i], hovered, fontSize, scale);
            if (hovered && widths[i] > rowWidth - insets) tipRow = i;
        }
        rows.End();
        var scrolls = maxScroll > 0 && barWidth > 0;
        Activate(track, scrolls); Activate(handle, scrolls);
        if (scrolls) { OverlayCanvas.Place(track, bar); OverlayCanvas.Place(handle, HandleRect()); }
        if (tipRow >= 0) PlaceTip(texts[tipRow], visible[tipRow], maximumWidth);
        else Activate(tip, false);
        return true;
    }

    void Rescale(float native) {
        if (native == scale) return;
        scale = native;
        rowHeight = Mathf.Round(style.RowHeight * scale);
        fontSize = style.FontSize * scale;
        heights = Array.Empty<double>();
        tipText.fontSize = fontSize;
        foreach (var part in new[] { (panel, style.Panel), (track, style.Track), (handle, style.Handle), (tip, style.Panel) })
            part.Item2.Apply(part.Item1.GetComponent<Image>(), scale);
    }

    static void Activate(RectTransform part, bool on) { if (part.gameObject.activeSelf != on) part.gameObject.SetActive(on); }

    CaptionMeasure Caption(string text, float limit) {
        var natural = Mathf.Max(1f, Mathf.Ceil(LaidOut(text, Unbounded).Width + 2 * TipPadX));
        var ellipsis = LaidOut(Ellipsis, Unbounded).Width;
        var line = Mathf.Ceil(LaidOut(text, Unbounded).LineHeight);
        var (longest, fragment) = Words(text);
        var word = Mathf.Min(longest, Mathf.Max(0, limit - 2 * TipPadX));
        return new CaptionMeasure(Mathf.Min(limit, natural), natural, wrapped => CaptionHeight(text, (float)wrapped), 2 * TipPadX,
            2 * TipPadY, ellipsis, line, word, fragment);
    }

    (float Longest, float Fragment) Words(string text) {
        if (captionWords.Text == text && captionWords.Size == fontSize) return (captionWords.Word, captionWords.Fragment);
        var widest = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => LaidOut(word, Unbounded).Width).DefaultIfEmpty(0).Max();
        var fragment = LaidOut(text.Substring(0, Math.Min(FragmentLength, text.Length)), Unbounded).Width;
        captionWords = (text, fontSize, widest, fragment);
        return (widest, fragment);
    }

    const float Unbounded = 32767;

    float CaptionHeight(string text, float width) => Mathf.Ceil(LaidOut(text, Mathf.Max(1, width - 2 * TipPadX)).Height + 2 * TipPadY);

    readonly struct Layout(float height, int lines, float width, float lineHeight) {
        internal float Height { get; } = height;
        internal int Lines { get; } = lines;
        internal float Width { get; } = width;
        internal float LineHeight { get; } = lineHeight;
    }

    Layout LaidOut(string text, float width) {
        var key = (text, width, fontSize);
        if (laidOut.TryGetValue(key, out var known)) return known;
        if (laidOut.Count >= MeasuredLimit) laidOut.Clear();
        MatchTip();
        OverlayCanvas.Place(tipMeasure.rectTransform, new Rect(0, 0, width, Unbounded));
        var info = tipMeasure.GetTextInfo(text);
        var lines = info.lineCount;
        var height = lines == 0 ? 0 : info.lineInfo[0].ascender - info.lineInfo[lines - 1].descender;
        var line = lines == 0 ? 0 : info.lineInfo[0].ascender - info.lineInfo[0].descender;
        var wide = tipMeasure.GetPreferredValues(text, width, Unbounded).x;
        return laidOut[key] = new Layout(height, lines, wide, line);
    }

    void MatchTip() {
        var from = tipText; var to = tipMeasure;
        if (to.font != from.font) to.font = from.font;
        if (to.fontSharedMaterial != from.fontSharedMaterial) to.fontSharedMaterial = from.fontSharedMaterial;
        to.fontSize = from.fontSize; to.fontStyle = from.fontStyle; to.fontWeight = from.fontWeight;
        to.characterSpacing = from.characterSpacing; to.wordSpacing = from.wordSpacing; to.lineSpacing = from.lineSpacing;
        to.paragraphSpacing = from.paragraphSpacing; to.characterWidthAdjustment = from.characterWidthAdjustment;
        to.lineSpacingAdjustment = from.lineSpacingAdjustment; to.margin = from.margin; to.extraPadding = from.extraPadding;
        to.richText = from.richText; to.parseCtrlCharacters = from.parseCtrlCharacters; to.isOrthographic = true;
        to.enableAutoSizing = from.enableAutoSizing; to.fontSizeMin = from.fontSizeMin; to.fontSizeMax = from.fontSizeMax;
        to.alignment = from.alignment; to.textWrappingMode = from.textWrappingMode; to.overflowMode = TextOverflowModes.Overflow;
        to.horizontalMapping = from.horizontalMapping; to.verticalMapping = from.verticalMapping;
        to.useMaxVisibleDescender = from.useMaxVisibleDescender; to.emojiFallbackSupport = from.emojiFallbackSupport;
        if (!to.fontFeatures.SequenceEqual(from.fontFeatures)) to.fontFeatures = new List<OTL_FeatureTag>(from.fontFeatures);
    }

    void PlaceTip(string text, Rect row, float maximumWidth) {
        var list = ScreenRect.FromEdges(Bounds.xMin, Bounds.yMin, Bounds.xMax, Bounds.yMax);
        var shown = ScreenRect.FromEdges(room.xMin, room.yMin, room.xMax, room.yMax);
        var hovered = ScreenRect.FromEdges(row.xMin, row.yMin, row.xMax, row.yMax);
        var caption = Caption(text, maximumWidth);
        var placement = WorldPick.CaptionArea(list, hovered, caption, shown, uncovered, TipGap);
        var place = placement.Area;
        Activate(tip, place.Width > 0 && place.Height > 0);
        OverlayCanvas.Place(tip, new Rect((float)place.X, (float)place.Y, (float)place.Width, (float)place.Height));
        if (tipShown != text) {
            tipShown = text;
            tipText.text = text;
        }
        if (PatcherLog.DebugEnabled) LogTip(text, caption, placement);
    }

    static long Pixel(double value) => (long)Math.Round(value);

    static string Tenths(double value) => Math.Round(value, 1).ToString("0.0", CultureInfo.InvariantCulture);

    void LogTip(string text, CaptionMeasure caption, CaptionPlacement placement) {
        var place = placement.Area;
        var key = (text, caption.Width, fontSize, Pixel(place.X), Pixel(place.Y), Pixel(place.Width), Pixel(place.Height));
        if (tipLogged == key) return;
        tipLogged = key;
        var measured = place.Width > 0 ? caption.HeightAt(place.Width) : 0;
        var lines = place.Width > 0 ? LaidOut(text, Mathf.Max(1, (float)place.Width - 2 * TipPadX)).Lines : 0;
        var drawn = 0;
        var truncated = false;
        if (place.Width > 0 && place.Height > 0) {
            tipText.ForceMeshUpdate();
            drawn = tipText.textInfo.lineCount;
            truncated = tipText.isTextTruncated;
        }
        PatcherLog.Debug("World choice list caption: requested width " + Tenths(caption.Width) + " (natural " + Tenths(caption.NaturalWidth)
            + "), chosen " + Tenths(place.Width) + " x " + Tenths(place.Height) + " at " + Tenths(place.X) + ", " + Tenths(place.Y)
            + ", measured height " + Tenths(measured) + ", longest word " + Tenths(caption.MinimumTextWidth)
            + ", fragment " + Tenths(caption.FragmentWidth)
            + " (" + lines + " lines), drawn " + drawn + " lines, truncated " + (truncated ? "yes" : "no")
            + ", clipped by placement " + (placement.Clipped ? "yes" : "no") + ".");
    }

    sealed class Row : IOverlayView {
        readonly OverlayChoiceStyle style;
        readonly RectTransform rect, edge;
        readonly Image backdrop, stripe;
        readonly TextMeshProUGUI caption;
        string? shown;
        bool lit;
        float scale;
        public GameObject Root { get; }

        internal Row(OverlayCanvas canvas, RectTransform parent, OverlayChoiceStyle style) {
            this.style = style;
            rect = canvas.Child(parent, "Row");
            Root = rect.gameObject;
            backdrop = rect.gameObject.AddComponent<Image>();
            style.Row.Apply(backdrop, 1);
            backdrop.enabled = style.Row.Color.a > 0;
            edge = canvas.Child(rect, "Stripe");
            edge.anchorMin = new Vector2(0, .5f);
            edge.anchorMax = new Vector2(0, .5f);
            edge.pivot = new Vector2(0, .5f);
            stripe = edge.gameObject.AddComponent<Image>();
            stripe.raycastTarget = false;
            caption = canvas.AddText(rect, "Text", style.FontSize);
            style.Text(caption);
            caption.alignment = TextAlignmentOptions.MidlineLeft;
            caption.textWrappingMode = TextWrappingModes.NoWrap;
            caption.overflowMode = TextOverflowModes.Ellipsis;
        }

        internal void Set(Rect place, Color stripeColor, string text, bool hovered, float fontSize, float scale) {
            OverlayCanvas.Place(rect, place);
            if (this.scale != scale) {
                this.scale = scale;
                caption.fontSize = fontSize;
                caption.rectTransform.offsetMin = new Vector2(style.TextLeft * scale, style.TextBottom * scale);
                caption.rectTransform.offsetMax = new Vector2(-style.TextRight * scale, -style.TextTop * scale);
                edge.anchoredPosition = new Vector2(StripeInset * scale, 0);
                edge.sizeDelta = new Vector2(StripeWidth * scale, Mathf.Max(1, style.FontSize * scale));
            }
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

internal sealed class OverlayChoiceStyle {
    internal readonly struct Look {
        internal readonly Sprite? Sprite;
        internal readonly Image.Type Type;
        internal readonly float PixelsPerUnitMultiplier;
        internal readonly Color Color;
        internal Look(Color color) { Sprite = null; Type = Image.Type.Simple; PixelsPerUnitMultiplier = 1; Color = color; }
        internal Look(Image source, Color color) {
            Sprite = source.sprite; Type = source.type; PixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier; Color = color;
        }
        internal void Apply(Image target, float scale) {
            target.sprite = Sprite;
            target.type = Sprite == null ? Image.Type.Simple : Type;
            target.pixelsPerUnitMultiplier = PixelsPerUnitMultiplier / Mathf.Max(.01f, scale);
            target.color = Color;
            target.raycastTarget = false;
        }
    }

    internal Color Ink = new Color(.8156863f, .7950737f, .746353f, 1f);
    internal Look Panel = new Look(new Color(.106f, .098f, .086f, 1f)), Row = new Look(new Color(.1098f, .1059f, .098f, 1f));
    internal Look Track = new Look(new Color(.553f, .5397f, .5051f, 1f)), Handle = new Look(new Color(.8156863f, .7950737f, .746353f, 1f));
    internal Color RowHover = new Color(.1055f, .1017f, .0941f, 1f);
    internal TMP_FontAsset? Font;
    internal FontStyles Weight = FontStyles.Normal;
    internal float FontSize = 14, RowHeight = 28, BarWidth = 20, Border = 2;
    internal float TextLeft = 24, TextRight = 10, TextTop = 2, TextBottom = 1;

    internal void Text(TextMeshProUGUI text) {
        var font = Font;
        if (font != null) text.font = font;
        text.fontStyle = Weight;
        text.color = Ink;
    }

    internal static OverlayChoiceStyle Read() {
        var style = new OverlayChoiceStyle();
        var native = new List<string>();
        try { style.ReadNative(native); }
        catch (Exception e) { PatcherLog.Debug("Couldn't read the game's dropdown style: " + PatcherLog.Reason(e, useBaseException: true)); }
        if (PatcherLog.DebugEnabled)
            PatcherLog.Debug("World choice list uses these parts of the game's dropdown style: " + (native.Count == 0 ? "none" : String.Join(", ", native)) + ".");
        return style;
    }

    void ReadNative(List<string> native) {
        var assets = UIBuilderAssets.Shared;
        var dropdown = assets == null ? null : assets.dropdownControl;
        if (dropdown == null) return;
        var template = dropdown.template;
        if (template == null) return;
        var background = template.Find("Background") as RectTransform;
        var backgroundImage = background == null ? null : background.GetComponent<Image>();
        if (background != null && backgroundImage != null) {
            Panel = new Look(backgroundImage, backgroundImage.color);
            var outset = background.sizeDelta.x / 2;
            if (outset >= 0 && outset <= 8) Border = outset;
            native.Add("panel");
        }
        var scroll = template.GetComponent<ScrollRect>();
        var bar = scroll == null ? null : scroll.verticalScrollbar;
        if (bar != null) {
            var tint = bar.transition == Selectable.Transition.ColorTint
                ? bar.colors.normalColor * bar.colors.colorMultiplier : Color.white;
            var trackImage = bar.GetComponent<Image>();
            var handleRect = bar.handleRect;
            var handleImage = handleRect == null ? null : handleRect.GetComponent<Image>();
            if (handleImage != null) {
                Handle = new Look(handleImage, handleImage.color * tint);
                Track = trackImage != null && trackImage.enabled ? new Look(trackImage, trackImage.color) : new Look(Color.clear);
                native.Add("scrollbar");
            }
            var width = ((RectTransform)bar.transform).sizeDelta.x;
            if (width >= 6 && width <= 32) BarWidth = width;
        }
        var item = template.GetComponentInChildren<Toggle>(true);
        if (item != null) {
            var height = ((RectTransform)item.transform).sizeDelta.y;
            if (height >= 12 && height <= 64) RowHeight = height;
            if (item.transition == Selectable.Transition.ColorTint && item.targetGraphic is Image backdrop && backdrop != null) {
                var colors = item.colors;
                Row = new Look(backdrop, backdrop.color * colors.normalColor * colors.colorMultiplier);
                RowHover = backdrop.color * colors.highlightedColor * colors.colorMultiplier;
                native.Add("rows");
            }
        }
        var label = dropdown.itemText;
        if (label != null) {
            if (label.font != null) Font = label.font;
            if (label.fontSize >= 8 && label.fontSize <= 32) FontSize = label.fontSize;
            Weight = label.fontStyle;
            Ink = label.color;
            var margins = label.rectTransform;
            TextLeft = margins.offsetMin.x; TextRight = -margins.offsetMax.x;
            TextBottom = margins.offsetMin.y; TextTop = -margins.offsetMax.y;
            native.Add("text");
        }
    }
}
