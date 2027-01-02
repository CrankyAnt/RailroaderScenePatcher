// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Session;
using TMPro;
using UI;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal static class FeatureViewList
{
    internal const string Title = "Feature view";
    internal static readonly FeedbackPlace Place = new(Title, general: true);
    const string ShowEverything = "Show everything",
        OnlyTheView = "This list changes only the view",
        Tip =
            "Show or hide mod features across the map. The list adjusts other choices to match settings players can use. One option stays visible for each multiple-choice setting. The map and files stay unchanged.";
    const float Width = 48,
        IconSize = 16;
    static Sprite? shownSprite,
        hiddenSprite;

    internal static string Notice(ShownFeatures view, bool selectedIsHidden) =>
        selectedIsHidden ? "This view hides the selected version. Select a visible position."
        : view.Hides
            ? "Some mod features are hidden. Click the eye in the Mod feature row, then " + ShowEverything + "."
        : "All mod features are on. Click the eye in the Mod feature row, then " + ShowEverything + " to exit.";

    internal static string MapNotice(string problem) => problem + ", so this view can hide only scene objects.";

    static string MapTip(ShownFeatures view) =>
        view.MapProblem is { } problem
            ? " Only scene objects are filtered because "
                + problem
                + ". All Map Editor track, objects, and ground stay visible."
            : "";

    internal static void Draw(ScenePatcherUi ui, UIPanelBuilder row, ShownFeatures shown, InspectorActions act)
    {
        var view = shown;
        var features = view.Catalogue.Features;
        var rect = row.AddOptionsDropdownValue(Array.Empty<DropdownMenu.RowData>(), _ => { }, "", Title)
            .Height(ScenePatcherUi.RowHeight)
            .Width(Width);
        var list = rect.GetComponent<DropdownMenu>();
        var icon = AddIcon(rect);
        var (open, changed) = (false, false);

        DropdownMenu.RowData RowOf(int index) =>
            index == 0
                ? new DropdownMenu.RowData(ShowEverything, OnlyTheView, !view.IsActive, keepsOpen: true)
                : new DropdownMenu.RowData(
                    DropdownMenu.CheckState.None,
                    ScenePatcherUi.Literal(view.Catalogue.NameOf(features[index - 1])),
                    null,
                    !view.CanToggle(features[index - 1]),
                    keepsOpen: true,
                    icon: Eye(view.Shows(features[index - 1]))
                );

        void Pick(int index)
        {
            if ((index == 0 ? act.ShowEveryFeature() : act.ToggleFeature(features[index - 1])) is not { } next)
                return;
            view = next;
            changed = true;
            icon.sprite = Eye(!view.Hides);
            for (var i = 0; i <= features.Count; i++)
                Redraw(list.GetRowRect(i), RowOf(i), i);
        }

        void Redraw(RectTransform drawn, DropdownMenu.RowData data, int index)
        {
            var labels = drawn
                .GetComponentsInChildren<TMP_Text>(true)
                .Select(label => (label.rectTransform, label.rectTransform.offsetMin))
                .ToArray();
            drawn.GetComponent<DropdownMenuItem>().Configure(data, () => Pick(index));
            foreach (var (label, offset) in labels)
                label.offsetMin = offset;
        }

        void Closed()
        {
            open = false;
            if (changed)
                ui.LivePresentation.RequestRefresh();
            changed = false;
        }

        InactiveStyle.InactiveList(list, view.Unavailable != null);
        if (view.Unavailable == null)
            list.Configure(Enumerable.Range(0, features.Count + 1).Select(RowOf).ToArray(), Pick);
        list.Shown += () => open = true;
        list.Hidden += Closed;
        row.AddObserver(ui.LivePresentation.TrackMenu(() => open, () => list.Hidden -= Closed));
        rect.Tooltip(() =>
            open ? TooltipInfo.Empty : new TooltipInfo(Title, EditReasons.Tooltip(Tip + MapTip(view), view.Unavailable))
        );

        Image AddIcon(RectTransform parent)
        {
            var image = new GameObject("Feature view icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var place = image.rectTransform;
            place.SetParent(parent, false);
            place.anchorMin = place.anchorMax = new Vector2(0, 0.5f);
            place.sizeDelta = new Vector2(IconSize, IconSize);
            place.anchoredPosition = new Vector2(6 + IconSize / 2, 0);
            image.sprite = Eye(!view.Hides);
            image.raycastTarget = false;
            return image;
        }
    }

    static Sprite Eye(bool shown)
    {
        if (shown)
            return shownSprite != null ? shownSprite : shownSprite = Glyph("shown", InEye);
        return hiddenSprite != null ? hiddenSprite : hiddenSprite = Glyph("hidden", point =>
            {
                var fromSlash = Mathf.Abs(point.x - point.y) / Mathf.Sqrt(2);
                return fromSlash <= 1.5f ? point.x >= 4 && point.x <= 28 : fromSlash > 3.5f && InEye(point);
            });
    }

    static Sprite Glyph(string name, Func<Vector2, bool> covers) =>
        GlyphRenderer.DrawSquare("CrankyAnt Scene Patcher feature " + name, 32, 2, covers, out _);

    static bool InEye(Vector2 point)
    {
        var centre = new Vector2(16, 16);
        bool InLens(float radius) =>
            Vector2.Distance(point, centre + Vector2.down * 8) <= radius
            && Vector2.Distance(point, centre + Vector2.up * 8) <= radius;
        return Vector2.Distance(point, centre) <= 4 || (InLens(16.5f) && !InLens(14));
    }
}
