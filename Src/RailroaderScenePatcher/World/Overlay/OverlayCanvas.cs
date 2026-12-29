// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using TMPro;
using UI.Windows;
using UnityEngine;
using UnityEngine.TextCore;

namespace RailroaderScenePatcher.World.Overlay;

internal enum OverlayLayerId
{
    PlacingMark,
    MapIcon,
    Ribbons,
    Frames,
    HelperIcons,
    Markers,
    Labels,
    ChoiceList,
}

[DefaultExecutionOrder(32000)]
internal sealed class OverlayCanvas : MonoBehaviour
{
    const string NativeFontName = "Montserrat-Medium SDF";
    const float OrderInterval = 0.5f;
    const int MeasuredLimit = 512;
    static TMP_FontAsset? nativeFont;
    Parts? parts;
    readonly Dictionary<(string, float, float, TMP_FontAsset?, FontStyles), Vector2> measured =
        new Dictionary<(string, float, float, TMP_FontAsset?, FontStyles), Vector2>();
    Canvas? nativeCanvas;
    float nextOrder;
    string? orderLine;
    bool visible;

    sealed class Parts
    {
        internal Parts(
            Canvas canvas,
            OverlayLayer[] layers,
            Action<OverlayCanvas> draw,
            TextMeshProUGUI measurer,
            RectTransform hidden
        )
        {
            Canvas = canvas;
            Layers = layers;
            Draw = draw;
            Measurer = measurer;
            Hidden = hidden;
        }

        internal Canvas Canvas { get; }
        internal OverlayLayer[] Layers { get; }
        internal Action<OverlayCanvas> Draw { get; }
        internal TextMeshProUGUI Measurer { get; }
        internal RectTransform Hidden { get; }
    }

    Parts Built => parts ?? throw new InvalidOperationException("The world overlay canvas has been released.");

    internal static OverlayCanvas Create(Transform owner, Action<OverlayCanvas> draw)
    {
        var layer = Layers.UI;
        if (layer < 0 || layer > 31)
            throw new InvalidOperationException("Native UI layer unavailable");
        var root = new GameObject("CrankyAnt Scene Patcher world overlay", typeof(RectTransform), typeof(Canvas));
        root.layer = layer;
        root.transform.SetParent(owner, false);
        var host = root.AddComponent<OverlayCanvas>();
        try
        {
            host.Build(draw);
        }
        catch
        {
            host.Release();
            throw;
        }
        return host;
    }

    void Build(Action<OverlayCanvas> onDraw)
    {
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.scaleFactor = 1;
        canvas.sortingOrder = -1;
        var ids = (OverlayLayerId[])Enum.GetValues(typeof(OverlayLayerId));
        var layers = new OverlayLayer[ids.Length];
        foreach (var id in ids)
            layers[(int)id] = new OverlayLayer(this, Child(transform, id.ToString()));
        var hidden = Child(transform, "Text measure");
        hidden.gameObject.AddComponent<CanvasGroup>().alpha = 0;
        var measurer = AddText(hidden, "Measure", 16);
        canvas.enabled = false;
        parts = new Parts(canvas, layers, onDraw, measurer, hidden);
    }

    internal OverlayLayer Layer(OverlayLayerId id) => Built.Layers[(int)id];

    internal static Vector2 ToCanvas(Vector2 screen) => new Vector2(screen.x, -screen.y);

    internal static void Place(RectTransform view, Rect screen)
    {
        view.anchorMin = view.anchorMax = view.pivot = new Vector2(0, 1);
        view.anchoredPosition = ToCanvas(screen.position);
        view.sizeDelta = screen.size;
    }

    internal RectTransform Child(Transform parent, string name)
    {
        var child = new GameObject(name, typeof(RectTransform));
        child.layer = gameObject.layer;
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0, 1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    internal TextMeshProUGUI AddText(RectTransform parent, string name, float size)
    {
        var text = Child(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
        var font = NativeFont();
        if (font != null)
            text.font = font;
        text.fontSize = size;
        text.richText = false;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        if (TMP_Settings.instance != null)
            text.fontFeatures = new List<OTL_FeatureTag>(TMP_Settings.fontFeatures);
        return text;
    }

    internal TextMeshProUGUI AddMeasure(TextMeshProUGUI drawn)
    {
        var measure = Instantiate(drawn, Built.Hidden);
        measure.overflowMode = TextOverflowModes.Overflow;
        return measure;
    }

    internal Vector2 TextSize(
        string text,
        float size,
        float wrapWidth,
        TMP_FontAsset? font = null,
        FontStyles style = FontStyles.Normal
    )
    {
        var key = (text, size, wrapWidth, font, style);
        if (measured.TryGetValue(key, out var known))
            return known;
        if (measured.Count >= MeasuredLimit)
            measured.Clear();
        var measurer = Built.Measurer;
        var shown = font != null ? font : NativeFont();
        if (shown != null && measurer.font != shown)
            measurer.font = shown;
        measurer.fontSize = size;
        measurer.fontStyle = style;
        measurer.textWrappingMode = wrapWidth > 0 ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        var result = measurer.GetPreferredValues(text ?? "", wrapWidth > 0 ? wrapWidth : 32767f, 32767f);
        measured[key] = result;
        return result;
    }

    static TMP_FontAsset? NativeFont()
    {
        var known = nativeFont;
        if (known != null)
            return known;
        try
        {
            foreach (var asset in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (asset != null && asset.name == NativeFontName)
                    return nativeFont = asset;
        }
        catch { }
        return null;
    }

    void LateUpdate()
    {
        if (parts == null)
            return;
        var canvas = parts.Canvas;
        var layers = parts.Layers;
        try
        {
            parts.Draw(this);
        }
        finally
        {
            var frame = Time.frameCount;
            var any = false;
            foreach (var layer in layers)
                any |= layer.EndFrame(frame);
            if (any && (!visible || Time.unscaledTime >= nextOrder))
                Order(canvas);
            visible = any;
            if (canvas.enabled != any)
                canvas.enabled = any;
        }
    }

    internal float NativeScale()
    {
        var native = nativeCanvas;
        if (native == null)
            native = nativeCanvas = NativeRoot();
        return native == null || native.scaleFactor <= 0 ? 1 : native.scaleFactor;
    }

    static Canvas? NativeRoot()
    {
        var manager = WindowManager.Shared;
        var native = manager == null ? null : manager.GetComponentInParent<Canvas>();
        return native == null ? null : native.rootCanvas;
    }

    void Order(Canvas canvas)
    {
        nextOrder = Time.unscaledTime + OrderInterval;
        var native = nativeCanvas = NativeRoot();
        var camera = native != null && native.renderMode == RenderMode.ScreenSpaceCamera ? native.worldCamera : null;
        var mode = camera != null ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
        if (canvas.renderMode != mode)
            canvas.renderMode = mode;
        if (native != null && camera != null)
        {
            canvas.worldCamera = camera;
            canvas.planeDistance = native.planeDistance;
            canvas.sortingLayerID = native.sortingLayerID;
        }
        canvas.scaleFactor = 1;
        var lowest = Int32.MaxValue;
        var below = 0;
        foreach (var other in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (
                other == null
                || other == canvas
                || !other.isActiveAndEnabled
                || (!other.isRootCanvas && !other.overrideSorting)
            )
                continue;
            if (other.rootCanvas.renderMode != mode || (camera != null && other.rootCanvas.worldCamera != camera))
                continue;
            below++;
            if (other.sortingOrder < lowest)
                lowest = other.sortingOrder;
        }
        var order = lowest == Int32.MaxValue ? -1 : Math.Max(Int16.MinValue, lowest - 1);
        if (canvas.sortingOrder != order)
            canvas.sortingOrder = order;
        if (!PatcherLog.DebugEnabled)
            return;
        var line =
            "World overlay canvas: render mode "
            + mode
            + ", sorting order "
            + order
            + ", below "
            + below
            + " native canvases"
            + (lowest == Int32.MaxValue ? "." : " whose lowest sorting order is " + lowest + ".");
        if (line == orderLine)
            return;
        orderLine = line;
        PatcherLog.Debug(line);
    }

    internal void Release()
    {
        parts = null;
        measured.Clear();
        if (this == null)
            return;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }
}

internal sealed class OverlayLayer
{
    readonly OverlayCanvas canvas;
    OverlayShapes? shapes;
    int shown = -1;
    internal RectTransform Root { get; }
    internal Action? Hidden { get; set; }

    internal OverlayLayer(OverlayCanvas canvas, RectTransform root)
    {
        this.canvas = canvas;
        Root = root;
        root.gameObject.SetActive(false);
    }

    internal void Show()
    {
        shown = Time.frameCount;
        if (!Root.gameObject.activeSelf)
            Root.gameObject.SetActive(true);
    }

    internal void Hide() => shown = -1;

    internal OverlayShapes Shapes => shapes ??= new OverlayShapes(canvas, Root);

    internal OverlayPool<T> Pool<T>(Func<OverlayCanvas, RectTransform, T> create)
        where T : class, IOverlayView => new OverlayPool<T>(parent => create(canvas, parent), Root);

    internal bool EndFrame(int frame)
    {
        var on = shown == frame;
        if (Root.gameObject.activeSelf != on)
        {
            Root.gameObject.SetActive(on);
            if (!on)
                Hidden?.Invoke();
        }
        return on;
    }
}
