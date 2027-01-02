// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using TMPro;
using UI;
using UI.Builder;
using UI.Common;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal static class InactiveStyle
{
    internal const float Alpha = .4f;

    internal static IConfigurableElement Inactive(this IConfigurableElement element, bool inactive)
    {
        element.Disable(inactive);
        try
        {
            foreach (var text in element.RectTransform.GetComponentsInChildren<TMP_Text>(true))
                text.alpha = inactive ? InactiveStyle.Alpha : 1f;
        }
        catch { }
        return element;
    }

    internal static void InactiveList(DropdownMenu list, bool inactive)
    {
        list.interactable = !inactive;
        foreach (Transform part in list.transform)
        {
            if (!part.TryGetComponent<Graphic>(out var graphic))
                continue;
            part.gameObject.layer = LayerMask.NameToLayer("UI");
            if (inactive && graphic != list.targetGraphic)
                graphic.color = new Color(graphic.color.r, graphic.color.g, graphic.color.b, Alpha);
        }
    }
}

internal static class UiComponents
{
    internal static T Ensure<T>(this GameObject go)
        where T : Component
    {
        Component? found = go.GetComponent<T>();
        return found == null ? go.AddComponent<T>() : (T)found;
    }

    internal static T Ensure<T>(this Component c)
        where T : Component => c.gameObject.Ensure<T>();
}

internal static class GlyphRenderer
{
    internal static Sprite Draw(
        string name,
        int width,
        int height,
        int samples,
        Func<Vector2, bool> covers,
        out Texture2D texture
    )
    {
        texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp,
        };
        var pixels = new Color32[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var covered = 0;
            for (var sy = 0; sy < samples; sy++)
            for (var sx = 0; sx < samples; sx++)
                if (covers(new Vector2(x + (sx + 0.5f) / samples, y + (sy + 0.5f) / samples)))
                    covered++;
            pixels[y * width + x] = new Color32(255, 255, 255, (byte)(255 * covered / (samples * samples)));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = name;
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }

    internal static Sprite DrawSquare(
        string name,
        int size,
        int samples,
        Func<Vector2, bool> covers,
        out Texture2D texture
    ) => Draw(name, size, size, samples, covers, out texture);
}

internal static class ConfirmDialog
{
    internal static void Show(
        string title,
        string body,
        int width,
        Action<UIPanelBuilder, Action> buttons,
        Action<Action>? onCancel = null,
        Action<UIPanelBuilder>? extraContent = null,
        bool escapeDismisses = true
    )
    {
        ModalAlertController.Present(
            (builder, dismiss) =>
            {
                builder.ConfigureLayout(16f);
                builder.AddLabel(title, text =>
                {
                    text.fontSize = 22f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                builder.AddLabel(body, text =>
                {
                    text.fontSize = 18f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                extraContent?.Invoke(builder);
                builder.AlertButtons(row => buttons(row, dismiss));
            },
            escapeDismisses: escapeDismisses,
            width: width,
            onCancel: onCancel
        );
    }
}

internal static class WindowGeometry
{
    internal static Vector2 WindowFrame(global::UI.Windows.Window native) =>
        ((RectTransform)native.transform).rect.size - native.GetContentSize();

    internal static PanelPlacement.Area ToArea(Rect rect) =>
        new PanelPlacement.Area
        {
            X = rect.x,
            Y = rect.y,
            Width = rect.width,
            Height = rect.height,
        };

    internal static Rect FromArea(PanelPlacement.Area area) => new Rect(area.X, area.Y, area.Width, area.Height);

    internal static void RestoreScrollOffset(ScrollRect scroll, float offset)
    {
        if (scroll == null || scroll.content == null)
            return;
        var body = scroll.content;
        MeasureContent(body);
        Canvas.ForceUpdateCanvases();
        var view = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
        body.anchoredPosition = new Vector2(
            body.anchoredPosition.x,
            Mathf.Clamp(offset, 0, Mathf.Max(0, body.rect.height - view.rect.height))
        );
    }

    internal static float MeasureContent(RectTransform content)
    {
        foreach (var text in content.GetComponentsInChildren<TMP_Text>())
            text.SetLayoutDirty();
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        return content.rect.height;
    }

    internal static Rect Bounds(RectTransform transform)
    {
        var corners = new Vector3[4];
        transform.GetWorldCorners(corners);
        var canvas = transform.GetComponentInParent<Canvas>();
        if (canvas != null)
            canvas = canvas.rootCanvas;
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var points = corners.Select(corner => RectTransformUtility.WorldToScreenPoint(camera, corner)).ToArray();
        return Rect.MinMaxRect(
            points.Min(p => p.x),
            Screen.height - points.Max(p => p.y),
            points.Max(p => p.x),
            Screen.height - points.Min(p => p.y)
        );
    }

    internal static Rect PaintBounds(Graphic graphic)
    {
        if (
            !graphic.isActiveAndEnabled
            || graphic.color.a == 0
            || !ScreenCanvas(graphic.canvas)
            || graphic.canvasRenderer.cull
            || graphic.canvasRenderer.GetInheritedAlpha() == 0
        )
            return Rect.zero;
        var rect = Bounds(graphic.rectTransform);
        foreach (var mask in graphic.GetComponentsInParent<RectMask2D>())
            if (mask.isActiveAndEnabled)
                rect = Intersection(rect, Bounds(mask.rectTransform));
        foreach (var mask in graphic.GetComponentsInParent<Mask>())
            if (mask.isActiveAndEnabled)
                rect = Intersection(rect, Bounds(mask.rectTransform));
        return rect;
    }

    internal static bool ScreenCanvas(Canvas canvas)
    {
        if (canvas == null || !canvas.isActiveAndEnabled)
            return false;
        var root = canvas.rootCanvas;
        if (!root.isActiveAndEnabled || root.renderMode == RenderMode.WorldSpace)
            return false;
        if (root.renderMode == RenderMode.ScreenSpaceOverlay)
            return true;
        var camera = root.worldCamera;
        return camera != null && camera.isActiveAndEnabled && camera.targetTexture == null;
    }

    internal static void AddBounds(List<Rect> bounds, Rect rect)
    {
        if (rect.width <= 0 || rect.height <= 0 || !rect.Overlaps(new Rect(0, 0, Screen.width, Screen.height)))
            return;
        bool Contains(Rect outer, Rect inner) =>
            outer.xMin <= inner.xMin
            && outer.yMin <= inner.yMin
            && outer.xMax >= inner.xMax
            && outer.yMax >= inner.yMax;
        if (bounds.Any(existing => Contains(existing, rect)))
            return;
        bounds.RemoveAll(existing => Contains(rect, existing));
        bounds.Add(rect);
    }

    internal static Rect Intersection(Rect a, Rect b)
    {
        var min = Vector2.Max(a.min, b.min);
        var max = Vector2.Min(a.max, b.max);
        return new Rect(min, Vector2.Max(Vector2.zero, max - min));
    }

    internal static void Place(RectTransform transform, Rect pixels)
    {
        transform.anchorMin = transform.anchorMax = transform.pivot = new Vector2(0, 1);
        var s = transform.lossyScale;
        transform.sizeDelta = new Vector2(pixels.width / s.x, pixels.height / s.y);
        transform.position = new Vector3(pixels.x, Screen.height - pixels.y, 0);
    }
}

internal sealed class HoverReport : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    internal Action<bool>? Changed;
    bool over;

    public void OnPointerEnter(PointerEventData data)
    {
        over = true;
        Changed?.Invoke(true);
    }

    public void OnPointerExit(PointerEventData data)
    {
        Leave();
    }

    void OnDisable()
    {
        Leave();
    }

    void Leave()
    {
        if (!over)
            return;
        over = false;
        Changed?.Invoke(false);
    }
}

internal sealed class WheelFallback : MonoBehaviour
{
    ScrollRect? view;
    float last;
    bool reported;
    static readonly List<RaycastResult> hits = new List<RaycastResult>();

    void Awake()
    {
        view = GetComponent<ScrollRect>();
        if (view != null && view.content != null)
            last = view.content.anchoredPosition.y;
    }

    void LateUpdate()
    {
        if (view == null || view.content == null || !view.vertical)
            return;
        var content = view.content;
        var position = content.anchoredPosition.y;
        var wheel = Input.mouseScrollDelta.y;
        if ((wheel != 0 || Input.GetMouseButtonDown(0)) && UnderPointer(out var hit))
        {
            var viewport = view.viewport != null ? view.viewport : (RectTransform)view.transform;
            var drawn = content.rect.height;
            var preferred = LayoutUtility.GetPreferredHeight(content);
            var height = WindowGeometry.MeasureContent(content);
            if (Mathf.Abs(height - drawn) > 0.5f || Mathf.Abs(height - preferred) > 0.5f)
                PatcherLog.Debug(() =>
                    "Scroll area height was out of date. Drawn: "
                    + DisplayText.InvariantNumber(drawn)
                    + "; from the layout: "
                    + DisplayText.InvariantNumber(preferred)
                    + "; measured again: "
                    + DisplayText.InvariantNumber(height)
                    + "; visible: "
                    + DisplayText.InvariantNumber(viewport.rect.height)
                    + "."
                );
            var target =
                wheel == 0
                    ? position
                    : WindowInput.WheelOffset(position, wheel, view.scrollSensitivity, height, viewport.rect.height);
            if (Mathf.Abs(position - last) < 0.01f && Mathf.Abs(target - position) > 0.01f)
            {
                content.anchoredPosition = new Vector2(content.anchoredPosition.x, target);
                view.velocity = Vector2.zero;
                position = target;
                if (!reported)
                {
                    reported = true;
                    var handler = hit == null ? null : ExecuteEvents.GetEventHandler<IScrollHandler>(hit);
                    PatcherLog.Debug(() =>
                        "Scroll fallback applied; event handler: "
                        + (handler == null ? "no handler" : Path(handler))
                        + "; pointer target: "
                        + (hit == null ? "nothing" : Path(hit))
                        + "."
                    );
                }
            }
        }
        last = position;
    }

    bool UnderPointer(out GameObject? hit)
    {
        hit = null;
        var events = EventSystem.current;
        if (events == null)
            return false;
        hits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, hits);
        if (hits.Count == 0)
            return false;
        hit = hits[0].gameObject;
        return hit != null && hit.transform.IsChildOf(transform);
    }

    static string Path(GameObject item)
    {
        var names = new List<string>();
        for (var at = item.transform; at != null && names.Count < 6; at = at.parent)
            names.Insert(0, at.name);
        return string.Join("/", names);
    }
}

internal sealed class ColumnDivider : MonoBehaviour, IBeginDragHandler, IDragHandler
{
    internal LayoutElement? Column;
    internal float Minimum;
    internal Func<float>? Maximum;
    internal Action<float>? Changed;
    float start;

    public void OnBeginDrag(PointerEventData data)
    {
        start = Column == null ? 0 : Column.preferredWidth;
    }

    public void OnDrag(PointerEventData data)
    {
        if (Column == null)
            return;
        var canvas = GetComponentInParent<Canvas>();
        var scale = canvas == null || canvas.scaleFactor <= 0 ? 1 : canvas.scaleFactor;
        var width = Mathf.Clamp(
            start + (data.position.x - data.pressPosition.x) / scale,
            Minimum,
            Mathf.Max(Minimum, Maximum == null ? Minimum : Maximum())
        );
        Column.minWidth = width;
        Column.preferredWidth = width;
        Changed?.Invoke(width);
    }
}
