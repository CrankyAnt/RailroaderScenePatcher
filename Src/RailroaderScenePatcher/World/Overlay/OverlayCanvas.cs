// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using TMPro;
using UI.Windows;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay;

internal enum OverlayLayerId { PlacingMark, MapIcon, Ribbons, Frames, HelperIcons, Markers, Labels, ChoiceList }

[DefaultExecutionOrder(32000)]
internal sealed class OverlayCanvas : MonoBehaviour {
    const string NativeFontName = "Montserrat-Medium SDF";
    const float OrderInterval = 0.5f;
    const int MeasuredLimit = 512;
    static TMP_FontAsset nativeFont;
    Canvas canvas;
    OverlayLayer[] layers;
    Action draw;
    TextMeshProUGUI measurer;
    readonly Dictionary<(string, float, float), Vector2> measured = new Dictionary<(string, float, float), Vector2>();
    float nextOrder;
    string orderLine;
    bool visible;

    internal static OverlayCanvas Create(Transform owner, Action draw) {
        var layer = Layers.UI;
        if (layer < 0 || layer > 31) throw new InvalidOperationException("Native UI layer unavailable");
        var root = new GameObject("CrankyAnt Scene Patcher world overlay", typeof(RectTransform), typeof(Canvas));
        root.layer = layer;
        root.transform.SetParent(owner, false);
        var host = root.AddComponent<OverlayCanvas>();
        try { host.Build(draw); }
        catch { host.Release(); throw; }
        return host;
    }

    void Build(Action onDraw) {
        draw = onDraw;
        canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.scaleFactor = 1;
        canvas.sortingOrder = -1;
        var ids = (OverlayLayerId[])Enum.GetValues(typeof(OverlayLayerId));
        layers = new OverlayLayer[ids.Length];
        foreach (var id in ids) layers[(int)id] = new OverlayLayer(this, Child(transform, id.ToString()));
        var hidden = Child(transform, "Text measure");
        hidden.gameObject.AddComponent<CanvasGroup>().alpha = 0;
        measurer = AddText(hidden, "Measure", 16);
        canvas.enabled = false;
    }

    internal OverlayLayer Layer(OverlayLayerId id) => layers[(int)id];

    internal static Vector2 ToCanvas(Vector2 screen) => new Vector2(screen.x, -screen.y);
    internal static void Place(RectTransform view, Rect screen) {
        view.anchorMin = view.anchorMax = view.pivot = new Vector2(0, 1);
        view.anchoredPosition = ToCanvas(screen.position);
        view.sizeDelta = screen.size;
    }

    internal RectTransform Child(Transform parent, string name) {
        var child = new GameObject(name, typeof(RectTransform));
        child.layer = gameObject.layer;
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.pivot = new Vector2(0, 1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    internal TextMeshProUGUI AddText(RectTransform parent, string name, float size) {
        var text = Child(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
        var font = NativeFont();
        if (font != null) text.font = font;
        text.fontSize = size;
        text.richText = false;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        return text;
    }

    internal Vector2 TextSize(string text, float size, float wrapWidth) {
        var key = (text, size, wrapWidth);
        if (measured.TryGetValue(key, out var known)) return known;
        if (measured.Count >= MeasuredLimit) measured.Clear();
        measurer.fontSize = size;
        measurer.textWrappingMode = wrapWidth > 0 ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        var result = measurer.GetPreferredValues(text ?? "", wrapWidth > 0 ? wrapWidth : 32767f, 32767f);
        measured[key] = result;
        return result;
    }

    static TMP_FontAsset NativeFont() {
        if (nativeFont != null) return nativeFont;
        try {
            foreach (var asset in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (asset != null && asset.name == NativeFontName) return nativeFont = asset;
        } catch { }
        return null;
    }

    void LateUpdate() {
        if (layers == null) return;
        try { draw?.Invoke(); }
        finally {
            var frame = Time.frameCount;
            var any = false;
            foreach (var layer in layers) any |= layer.EndFrame(frame);
            if (any && (!visible || Time.unscaledTime >= nextOrder)) Order();
            visible = any;
            if (canvas.enabled != any) canvas.enabled = any;
        }
    }

    void Order() {
        nextOrder = Time.unscaledTime + OrderInterval;
        var manager = WindowManager.Shared;
        var native = manager == null ? null : manager.GetComponentInParent<Canvas>();
        if (native != null) native = native.rootCanvas;
        var camera = native != null && native.renderMode == RenderMode.ScreenSpaceCamera ? native.worldCamera : null;
        var mode = camera != null ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
        if (canvas.renderMode != mode) canvas.renderMode = mode;
        if (camera != null) {
            canvas.worldCamera = camera;
            canvas.planeDistance = native.planeDistance;
            canvas.sortingLayerID = native.sortingLayerID;
        }
        canvas.scaleFactor = 1;
        var lowest = Int32.MaxValue;
        var below = 0;
        foreach (var other in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) {
            if (other == null || other == canvas || !other.isActiveAndEnabled || (!other.isRootCanvas && !other.overrideSorting)) continue;
            if (other.rootCanvas.renderMode != mode || (camera != null && other.rootCanvas.worldCamera != camera)) continue;
            below++;
            if (other.sortingOrder < lowest) lowest = other.sortingOrder;
        }
        var order = lowest == Int32.MaxValue ? -1 : Math.Max(Int16.MinValue, lowest - 1);
        if (canvas.sortingOrder != order) canvas.sortingOrder = order;
        if (!PatcherLog.DebugEnabled) return;
        var line = "World overlay canvas: render mode " + mode + ", sorting order " + order + ", below " + below + " native canvases" +
            (lowest == Int32.MaxValue ? "." : " whose lowest sorting order is " + lowest + ".");
        if (line == orderLine) return;
        orderLine = line;
        PatcherLog.Debug(line);
    }

    internal void Release() {
        draw = null;
        layers = null;
        measured.Clear();
        if (this == null) return;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }
}

internal sealed class OverlayLayer {
    readonly OverlayCanvas canvas;
    OverlayShapes shapes;
    int shown = -1;
    internal RectTransform Root { get; }

    internal OverlayLayer(OverlayCanvas canvas, RectTransform root) {
        this.canvas = canvas; Root = root;
        root.gameObject.SetActive(false);
    }

    internal void Show() {
        shown = Time.frameCount;
        if (!Root.gameObject.activeSelf) Root.gameObject.SetActive(true);
    }
    internal void Hide() => shown = -1;
    internal OverlayShapes Shapes => shapes ?? (shapes = new OverlayShapes(canvas, Root));
    internal OverlayPool<T> Pool<T>(Func<OverlayCanvas, RectTransform, T> create) where T : class, IOverlayView =>
        new OverlayPool<T>(parent => create(canvas, parent), Root);

    internal bool EndFrame(int frame) {
        var on = shown == frame;
        if (Root.gameObject.activeSelf != on) Root.gameObject.SetActive(on);
        return on;
    }
}
