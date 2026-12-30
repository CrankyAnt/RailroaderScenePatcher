// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class TabSpec(
    InspectorTab tab,
    string title,
    Action<UIPanelBuilder>? drawBody,
    Func<IReadOnlyList<UiAct>> actions,
    string? unavailable = null,
    bool fitFullLabels = false,
    bool blockBackground = false
)
{
    internal InspectorTab Tab => tab;
    internal string Title => title;
    internal Action<UIPanelBuilder>? DrawBody => drawBody;
    internal IReadOnlyList<UiAct> Actions => actions();
    internal string? Unavailable => unavailable;
    internal bool FitFullLabels => fitFullLabels;
    internal bool BlockBackground => blockBackground;
}

internal static class InspectorTabs
{
    const float HelpTopInset = 1f,
        HelpBottomClearance = 7f,
        HelpGap = 4f,
        TabTitleMargin = 2f,
        LeastTitleScale = 0.75f;

    internal static void DrawTab(ScenePatcherUi ui, UIPanelBuilder builder, TabSpec spec)
    {
        var view = ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            if (spec.DrawBody == null)
                content.AddExpandingVerticalSpacer();
            else
                spec.DrawBody(content);
        });
        if (spec.BlockBackground)
            NativePresentation.BlockBackground(view.GetComponent<ScrollRect>().viewport);
    }

    internal static void DrawActions(ScenePatcherUi ui, UIPanelBuilder builder, TabSpec spec, string? actionBlock)
    {
        var shown = spec.Actions.Where(act => act.Label != null).ToArray();
        if (shown.Length == 0)
            return;
        var actions = ui.ActionRow(builder, shown, actionBlock, fitFullLabels: spec.FitFullLabels);
        if (spec.BlockBackground)
            NativePresentation.BlockBackground(actions);
    }

    internal static void ConfigureTabStrip(
        global::UI.TabView.TabView tabView,
        IReadOnlyList<TabSpec> tabs,
        RectTransform helpButton
    )
    {
        var tabsLayout = tabView.Ensure<LayoutElement>();
        tabsLayout.minHeight = tabsLayout.preferredHeight =
            ScenePatcherUi.TabStripHeight + ScenePatcherUi.TabBodyMinimumHeight + ScenePatcherUi.RowHeight;
        tabsLayout.flexibleHeight = 10000;
        RectTransform? strip = null;
        var toggles = new List<Toggle>();
        foreach (var toggle in tabView.GetComponentsInChildren<Toggle>(true))
        {
            var parent = toggle.transform.parent as RectTransform;
            if (parent == null || parent.parent != tabView.transform)
                continue;
            strip = parent;
            toggles.Add(toggle);
        }
        toggles = toggles.OrderBy(toggle => ((RectTransform)toggle.transform).anchorMin.x).ToList();
        for (var i = 0; i < toggles.Count && i < tabs.Count; i++)
        {
            if (tabs[i].Unavailable is not { } reason)
                continue;
            var toggle = toggles[i];
            toggle.interactable = false;
            foreach (var text in toggle.GetComponentsInChildren<TMP_Text>(true))
                text.alpha = InactiveStyle.Alpha;
            toggle.Ensure<global::UI.Tooltips.UITooltipProvider>().TooltipInfo = new TooltipInfo(tabs[i].Title, reason);
        }
        if (strip == null)
            return;
        strip.Height(ScenePatcherUi.TabStripHeight);
        PlaceTabs(toggles, PlaceHelp(strip, helpButton) + HelpGap);
    }

    static float PlaceHelp(RectTransform strip, RectTransform button)
    {
        var layout = button.Ensure<LayoutElement>();
        var width = layout.preferredWidth;
        layout.ignoreLayout = true;
        button.SetParent(strip, false);
        button.anchorMin = button.anchorMax = button.pivot = Vector2.one;
        button.sizeDelta = new Vector2(width, ScenePatcherUi.TabStripHeight - HelpTopInset - HelpBottomClearance);
        button.anchoredPosition = new Vector2(0f, -HelpTopInset);
        return width;
    }

    static void PlaceTabs(List<Toggle> toggles, float reserved)
    {
        var titles = toggles.Select(toggle => toggle.GetComponentInChildren<TMP_Text>(true)).ToArray();
        foreach (var title in titles)
        {
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.margin = new Vector4(TabTitleMargin, title.margin.y, TabTitleMargin, title.margin.w);
        }
        var widths = titles.Select(title => title.GetPreferredValues(title.text).x).ToArray();
        var share = (widths.Sum() + reserved) / toggles.Count;
        var left = 0f;
        for (var i = 0; i < toggles.Count; i++)
        {
            var right = left + widths[i] - share;
            var tab = (RectTransform)toggles[i].transform;
            tab.anchorMin = new Vector2((float)i / toggles.Count, 0f);
            tab.anchorMax = new Vector2((i + 1f) / toggles.Count, 1f);
            tab.offsetMin = new Vector2(left, 0f);
            tab.offsetMax = new Vector2(right, 0f);
            left = right;
            titles[i].fontSizeMax = titles[i].fontSize;
            titles[i].fontSizeMin = titles[i].fontSize * LeastTitleScale;
            titles[i].enableAutoSizing = true;
        }
    }
}
