// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Outliner;

internal static class OutlinerViewIcons
{
    const string ByCategoryIcon = "CrankyAnt Scene Patcher by category",
        ByPlaceIcon = "CrankyAnt Scene Patcher by place",
        CollapseIcon = "CrankyAnt Scene Patcher collapse all",
        IconObject = "Outliner view icon";
    const float ViewIconButtonWidth = 28f,
        ViewIconGlyphSize = 16f;
    static IDisposable? byCategoryRegistration,
        byPlaceRegistration,
        collapseRegistration;
    static Sprite? byCategorySprite,
        byPlaceSprite,
        collapseSprite;
    static Texture2D? byCategoryTexture,
        byPlaceTexture,
        collapseTexture;
    static bool spriteLibraryLogged;

    static void Switch(bool place)
    {
        if (OutlinerGrouping.ByPlace == place)
            return;
        OutlinerGrouping.ByPlace = place;
        OutlinerGrouping.LogPending = true;
    }

    internal static void DrawSwitch(UIPanelBuilder row, ScenePatcherUi ui)
    {
        try
        {
            Register();
            var items = new[]
            {
                (
                    ByCategoryIcon,
                    byCategorySprite,
                    false,
                    "By category",
                    "Group objects by category, then kind, then place."
                ),
                (ByPlaceIcon, byPlaceSprite, true, "By place", "Group objects by place, then category, then kind."),
            };
            row.AddSegmentedControlCompact(segments =>
            {
                foreach (var (iconName, sprite, place, title, body) in items)
                {
                    var active = OutlinerGrouping.ByPlace == place;
                    var action = active ? (Action)(() => { }) : ui.LivePresentation.Action(() => Switch(place));
                    var segment = segments.AddSegment("", active, action);
                    segment.Tooltip(title, body + (active ? " This is the current view." : ""));
                    AttachViewIcon(segment.RectTransform, sprite, iconName);
                }
            });
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't show the outliner view icons.", ReportTo.PatcherAuthor, e);
            ui.Button(row, OutlinerGrouping.ByPlace ? "By category" : "By place", () =>
                Switch(!OutlinerGrouping.ByPlace)
            );
        }
    }

    internal static void DrawCollapseAll(UIPanelBuilder row, ScenePatcherUi ui, Action collapse)
    {
        const string title = "Collapse all",
            body =
                "Collapse every group in the outliner. If you click this during a search, the groups collapse when you clear the search.";
        try
        {
            Register();
            var button = ui.Button(row, "", collapse);
            button.Tooltip(title, body);
            var fitter = button.RectTransform.GetComponent<ContentSizeFitter>();
            if (fitter != null)
                fitter.enabled = false;
            AttachViewIcon(button.RectTransform, collapseSprite, CollapseIcon);
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't show the outliner's Collapse all icon.",
                ReportTo.PatcherAuthor,
                e
            );
            var button = ui.Button(row, title, collapse);
            ScenePatcherUi.FitButton(button, title);
            button.Tooltip(title, body);
        }
    }

    internal static void Dim(Selectable control)
    {
        var icon = control.transform.Find(IconObject);
        if (icon != null)
            icon.GetComponent<Image>().color = new Color(1, 1, 1, InactiveStyle.Alpha);
    }

    static void AttachViewIcon(RectTransform segment, Sprite? fallback, string iconName)
    {
        foreach (var label in segment.GetComponentsInChildren<TMP_Text>(true))
        {
            label.text = "";
            if (label.gameObject != segment.gameObject)
                label.Ensure<LayoutElement>().ignoreLayout = true;
        }
        var hlg = segment.GetComponent<HorizontalLayoutGroup>();
        if (hlg != null)
        {
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.padding = new RectOffset(6, 6, 4, 4);
        }
        var layout = segment.Ensure<LayoutElement>();
        layout.minWidth = layout.preferredWidth = ViewIconButtonWidth;
        layout.minHeight = layout.preferredHeight = ScenePatcherUi.RowHeight;
        layout.flexibleWidth = 0;
        layout.flexibleHeight = 0;

        var sprite =
            global::UI.SpriteLibrary.TryGet(iconName, out var registered) && registered != null ? registered : fallback;
        var iconObject = new GameObject(IconObject, typeof(RectTransform), typeof(Image))
        {
            layer = segment.gameObject.layer,
        };
        var iconRect = (RectTransform)iconObject.transform;
        iconRect.SetParent(segment, false);
        iconRect.sizeDelta = new Vector2(ViewIconGlyphSize, ViewIconGlyphSize);
        var image = iconObject.GetComponent<Image>();
        image.sprite = sprite;
        image.color = Color.white;
        image.preserveAspect = true;
        image.raycastTarget = false;
        var iconLayout = iconObject.AddComponent<LayoutElement>();
        iconLayout.minWidth = iconLayout.preferredWidth = ViewIconGlyphSize;
        iconLayout.minHeight = iconLayout.preferredHeight = ViewIconGlyphSize;
        iconLayout.flexibleWidth = 0;
        iconLayout.flexibleHeight = 0;
    }

    static void Register()
    {
        if (!spriteLibraryLogged)
        {
            spriteLibraryLogged = true;
            try
            {
                var names =
                    global::UI.SpriteLibrary.Shared == null
                        ? "the game has no shared icon library"
                        : String.Join(", ", global::UI.SpriteLibrary.Shared.entries.Select(entry => entry.name));
                PatcherLog.Debug("Icon names available to the outliner: " + names);
            }
            catch (Exception e)
            {
                PatcherLog.Debug(
                    "The patcher couldn't read the game's icon names for the outliner: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
        if (byCategorySprite == null)
            byCategorySprite = GlyphRenderer.DrawSquare(
                ByCategoryIcon,
                32,
                2,
                p => ListPixel(p.x, p.y),
                out byCategoryTexture
            );
        if (byPlaceSprite == null)
            byPlaceSprite = GlyphRenderer.DrawSquare(ByPlaceIcon, 32, 2, p => PinPixel(p.x, p.y), out byPlaceTexture);
        if (byCategoryRegistration == null)
            byCategoryRegistration = global::UI.SpriteLibrary.Register(ByCategoryIcon, byCategorySprite);
        if (byPlaceRegistration == null)
            byPlaceRegistration = global::UI.SpriteLibrary.Register(ByPlaceIcon, byPlaceSprite);
        if (collapseSprite == null)
            collapseSprite = GlyphRenderer.DrawSquare(
                CollapseIcon,
                32,
                2,
                p => CollapsePixel(p.x, p.y),
                out collapseTexture
            );
        if (collapseRegistration == null)
            collapseRegistration = global::UI.SpriteLibrary.Register(CollapseIcon, collapseSprite);
    }

    static bool ListPixel(float x, float y)
    {
        foreach (var centre in new[] { 7f, 16f, 25f })
            if (Mathf.Abs(y - centre) <= 2.5f && ((x >= 3 && x <= 8) || (x >= 12 && x <= 29)))
                return true;
        return false;
    }

    static bool CollapsePixel(float x, float y)
    {
        var outline = x >= 3 && x <= 29 && y >= 3 && y <= 29 && (x <= 5.5f || x >= 26.5f || y <= 5.5f || y >= 26.5f);
        var minus = Mathf.Abs(y - 16) <= 2f && x >= 9 && x <= 23;
        return outline || minus;
    }

    static bool PinPixel(float x, float y)
    {
        float cx = 16,
            cy = 20,
            outer = 10,
            inner = 4;
        var d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
        if (d <= outer && d >= inner)
            return true;
        return y >= 2 && y <= cy && Mathf.Abs(x - cx) <= (y - 2) / (cy - 2) * outer * 0.87f && d > inner;
    }
}
