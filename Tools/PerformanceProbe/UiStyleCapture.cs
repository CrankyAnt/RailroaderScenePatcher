// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static PerformanceProbe.SceneReads;

namespace PerformanceProbe;

internal static class UiStyleCapture
{
    const int NodeLimit = 5000,
        TextLimit = 80,
        ChildListLimit = 200;

    static readonly PropertyInfo? SelectionStateProperty = typeof(Selectable).GetProperty(
        "currentSelectionState",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
    );

    internal static (JObject Capture, int NodeCount) Capture(string root, List<string> errors)
    {
        var canvases = UnityEngine
            .Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(c => c != null && c.isRootCanvas && c.isActiveAndEnabled)
            .Select(c => (Canvas: c, Path: FullPath(c.transform)))
            .OrderBy(c => c.Path, StringComparer.Ordinal)
            .ThenBy(c => c.Canvas.GetInstanceID())
            .ToArray();
        var listed = new JArray();
        var nodes = new JArray();
        int skipped = 0;
        bool truncated = false;
        foreach (var (canvas, canvasPath) in canvases)
        {
            var t = canvas.transform;
            var children = new JArray();
            for (int i = 0; i < t.childCount && i < ChildListLimit; i++)
            {
                var child = t.GetChild(i);
                children.Add(
                    new JObject { ["name"] = child.name, ["activeInHierarchy"] = child.gameObject.activeInHierarchy }
                );
            }
            var worldCamera = canvas.worldCamera;
            listed.Add(
                new JObject
                {
                    ["path"] = canvasPath,
                    ["instanceId"] = canvas.GetInstanceID(),
                    ["renderMode"] = canvas.renderMode.ToString(),
                    ["scaleFactor"] = canvas.scaleFactor,
                    ["referencePixelsPerUnit"] = canvas.referencePixelsPerUnit,
                    ["sortingOrder"] = canvas.sortingOrder,
                    ["worldCamera"] = worldCamera == null ? null : worldCamera.gameObject.name,
                    ["childCount"] = t.childCount,
                    ["children"] = children,
                }
            );
            var overlay = canvas.renderMode == RenderMode.ScreenSpaceOverlay;
            Camera? camera = overlay ? null : worldCamera;
            bool screenSpace = overlay || camera != null;
            var stack = new Stack<Transform>();
            stack.Push(t);
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                string path = FullPath(x);
                bool match = path == root || path.StartsWith(root + "/", StringComparison.Ordinal);
                if (!match && !root.StartsWith(path + "/", StringComparison.Ordinal))
                    continue;
                if (!x.gameObject.activeInHierarchy)
                {
                    if (match)
                        skipped++;
                    continue;
                }
                if (match && x is RectTransform rt)
                {
                    if (nodes.Count >= NodeLimit)
                    {
                        truncated = true;
                        break;
                    }
                    nodes.Add(Node(rt, path, camera, screenSpace, errors));
                }
                for (int i = x.childCount - 1; i >= 0; i--)
                    stack.Push(x.GetChild(i));
            }
            if (truncated)
                break;
        }
        if (truncated)
            errors.Add("node limit " + NodeLimit + " reached; capture truncated");
        if (nodes.Count == 0)
        {
            errors.Add(
                "root '"
                    + root
                    + "' matches no active RectTransform under an active root canvas; see rootCanvases for the paths on offer"
            );
        }
        var capture = new JObject
        {
            ["screen"] = new JObject
            {
                ["width"] = Screen.width,
                ["height"] = Screen.height,
                ["dpi"] = Screen.dpi,
            },
            ["rootCanvases"] = listed,
            ["nodeCount"] = nodes.Count,
            ["inactiveSkipped"] = skipped,
            ["truncated"] = truncated,
            ["nodes"] = nodes,
        };
        return (capture, nodes.Count);
    }

    static JArray Rgba(Color c) => new(c.r, c.g, c.b, c.a);

    static JArray V2(Vector2 v) => new(v.x, v.y);

    static string? NameOf(UnityEngine.Object? o) => o == null ? null : o.name;

    static Canvas? NearestCanvas(Transform t)
    {
        for (var x = t; x != null; x = x.parent)
        {
            var found = x.GetComponents<Canvas>();
            if (found.Length != 0)
                return found[0];
        }
        return null;
    }

    static JObject Node(RectTransform rt, string path, Camera? camera, bool screenSpace, List<string> errors)
    {
        var g = rt.gameObject;
        var node = new JObject { ["path"] = path, ["instanceId"] = g.GetInstanceID() };
        try
        {
            var canvas = NearestCanvas(rt);
            node["canvas"] = canvas == null ? null : FullPath(canvas.transform);
            if (screenSpace)
            {
                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                var points = corners.Select(p => RectTransformUtility.WorldToScreenPoint(camera, p)).ToArray();
                node["screenRect"] = new JArray(
                    points.Min(p => p.x),
                    points.Min(p => p.y),
                    points.Max(p => p.x),
                    points.Max(p => p.y)
                );
            }
            else
            {
                node["screenRect"] = null;
            }
            var r = rt.rect;
            node["size"] = new JArray(r.width, r.height);
        }
        catch (Exception e)
        {
            Fail(errors, node, path, "bounds", e);
        }
        node["graphics"] = Graphics(g, path, errors);
        node["layoutGroups"] = LayoutGroups(g, path, errors);
        node["layoutElements"] = LayoutElements(g, path, errors);
        node["selectables"] = Selectables(g, path, errors);
        return node;
    }

    static JArray Graphics(GameObject g, string path, List<string> errors)
    {
        var graphics = new JArray();
        foreach (var graphic in g.GetComponents<Graphic>())
        {
            if (graphic == null)
                continue;
            var o = new JObject { ["component"] = graphic.GetType().FullName };
            try
            {
                var renderer = g.GetComponent<CanvasRenderer>();
                o["enabled"] = graphic.enabled;
                o["color"] = Rgba(graphic.color);
                o["inheritedAlpha"] = renderer == null ? null : (JToken)renderer.GetInheritedAlpha();
                o["raycastTarget"] = graphic.raycastTarget;
                if (graphic is TMP_Text tmp)
                {
                    var s = tmp.text ?? "";
                    o["text"] = s.Length > TextLimit ? s.Substring(0, TextLimit) : s;
                    o["textLength"] = s.Length;
                    o["font"] = NameOf(tmp.font);
                    o["fontSize"] = tmp.fontSize;
                    o["autoSize"] = tmp.enableAutoSizing;
                    o["fontStyle"] = tmp.fontStyle.ToString();
                    o["alignment"] = tmp.alignment.ToString();
                    o["richText"] = tmp.richText;
                }
                else if (graphic is Text text)
                {
                    var s = text.text ?? "";
                    o["text"] = s.Length > TextLimit ? s.Substring(0, TextLimit) : s;
                    o["textLength"] = s.Length;
                    o["font"] = NameOf(text.font);
                    o["fontSize"] = text.fontSize;
                    o["autoSize"] = text.resizeTextForBestFit;
                    o["fontStyle"] = text.fontStyle.ToString();
                    o["alignment"] = text.alignment.ToString();
                    o["richText"] = text.supportRichText;
                }
                else if (graphic is Image image)
                {
                    o["sprite"] = NameOf(image.sprite);
                    o["imageType"] = image.type.ToString();
                }
            }
            catch (Exception e)
            {
                Fail(errors, o, path, o["component"] + "", e);
            }
            graphics.Add(o);
        }
        return graphics;
    }

    static JArray LayoutGroups(GameObject g, string path, List<string> errors)
    {
        var groups = new JArray();
        foreach (var group in g.GetComponents<LayoutGroup>())
        {
            if (group == null)
                continue;
            var o = new JObject { ["component"] = group.GetType().FullName };
            try
            {
                var p = group.padding;
                o["enabled"] = group.enabled;
                o["padding"] = p == null ? null : new JArray(p.left, p.right, p.top, p.bottom);
                o["childAlignment"] = group.childAlignment.ToString();
                if (group is HorizontalOrVerticalLayoutGroup line)
                {
                    o["spacing"] = line.spacing;
                    o["childControl"] = new JArray(line.childControlWidth, line.childControlHeight);
                    o["childForceExpand"] = new JArray(line.childForceExpandWidth, line.childForceExpandHeight);
                }
                else if (group is GridLayoutGroup grid)
                {
                    o["spacing"] = V2(grid.spacing);
                    o["cellSize"] = V2(grid.cellSize);
                    o["constraint"] = grid.constraint.ToString();
                }
            }
            catch (Exception e)
            {
                Fail(errors, o, path, o["component"] + "", e);
            }
            groups.Add(o);
        }
        return groups;
    }

    static JArray LayoutElements(GameObject g, string path, List<string> errors)
    {
        var elements = new JArray();
        foreach (var element in g.GetComponents<LayoutElement>())
        {
            if (element == null)
                continue;
            var o = new JObject { ["component"] = element.GetType().FullName };
            try
            {
                o["enabled"] = element.enabled;
                o["ignoreLayout"] = element.ignoreLayout;
                o["min"] = new JArray(element.minWidth, element.minHeight);
                o["preferred"] = new JArray(element.preferredWidth, element.preferredHeight);
                o["flexible"] = new JArray(element.flexibleWidth, element.flexibleHeight);
            }
            catch (Exception e)
            {
                Fail(errors, o, path, o["component"] + "", e);
            }
            elements.Add(o);
        }
        return elements;
    }

    static JArray Selectables(GameObject g, string path, List<string> errors)
    {
        var selectables = new JArray();
        foreach (var s in g.GetComponents<Selectable>())
        {
            if (s == null)
                continue;
            var o = new JObject { ["component"] = s.GetType().FullName };
            try
            {
                o["enabled"] = s.enabled;
                o["interactable"] = s.interactable;
                o["isInteractable"] = s.IsInteractable();
                o["transition"] = s.transition.ToString();
                o["selectionState"] = SelectionStateProperty?.GetValue(s, null)?.ToString();
                var target = s.targetGraphic;
                o["targetGraphic"] = target == null ? null : FullPath(target.transform);
                if (s.transition == Selectable.Transition.ColorTint)
                {
                    var b = s.colors;
                    o["colors"] = new JObject
                    {
                        ["normal"] = Rgba(b.normalColor),
                        ["highlighted"] = Rgba(b.highlightedColor),
                        ["pressed"] = Rgba(b.pressedColor),
                        ["selected"] = Rgba(b.selectedColor),
                        ["disabled"] = Rgba(b.disabledColor),
                        ["colorMultiplier"] = b.colorMultiplier,
                    };
                }
                if (s is Toggle toggle)
                    o["isOn"] = toggle.isOn;
            }
            catch (Exception e)
            {
                Fail(errors, o, path, o["component"] + "", e);
            }
            selectables.Add(o);
        }
        return selectables;
    }

    static void Fail(List<string> errors, JObject o, string path, string what, Exception e)
    {
        var message = e.GetType().Name + ": " + e.Message;
        o["error"] = message;
        errors.Add("ui read failed for " + path + " " + what + ": " + message);
    }
}
