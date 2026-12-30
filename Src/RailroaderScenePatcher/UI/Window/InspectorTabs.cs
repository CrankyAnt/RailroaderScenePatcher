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
    HelpRegion help,
    string helpTitle,
    Action<UIPanelBuilder>? drawBody,
    IReadOnlyList<UiAct> actions,
    string? unavailable = null,
    bool fitFullLabels = false,
    bool blockBackground = false
)
{
    internal InspectorTab Tab => tab;
    internal string Title => title;
    internal HelpRegion Help => help;
    internal string HelpTitle => helpTitle;
    internal Action<UIPanelBuilder>? DrawBody => drawBody;
    internal IReadOnlyList<UiAct> Actions => actions;
    internal string? Unavailable => unavailable;
    internal bool FitFullLabels => fitFullLabels;
    internal bool BlockBackground => blockBackground;
}

internal static class InspectorTabs
{
    const float HelpTopInset = 1f,
        HelpBottomClearance = 7f;

    internal static void DrawTab(ScenePatcherUi ui, UIPanelBuilder builder, TabSpec spec, string? actionBlock)
    {
        var view = ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            if (spec.DrawBody == null)
                content.AddExpandingVerticalSpacer();
            else
                spec.DrawBody(content);
        });
        var shown = spec.Actions.Where(act => act.Label != null).ToArray();
        RectTransform? actions =
            shown.Length == 0 ? null : ui.ActionRow(builder, shown, actionBlock, fitFullLabels: spec.FitFullLabels);
        if (spec.BlockBackground)
        {
            NativePresentation.BlockBackground(view.GetComponent<ScrollRect>().viewport);
            if (actions != null)
                NativePresentation.BlockBackground(actions);
        }
    }

    internal static void ConfigureTabStrip(
        global::UI.TabView.TabView tabView,
        IReadOnlyList<TabSpec> tabs,
        RectTransform? helpButton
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
            parent.Height(ScenePatcherUi.TabStripHeight);
            var title = toggle.GetComponentInChildren<TMP_Text>(true);
            if (title == null)
                continue;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.margin = new Vector4(8, title.margin.y, 8, title.margin.w);
        }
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
        if (strip == null || helpButton == null)
            return;
        var expands = false;
        var horizontal = strip.GetComponent<HorizontalLayoutGroup>();
        if (horizontal != null && horizontal.childForceExpandWidth)
            expands = true;
        else
            foreach (var toggle in toggles)
            {
                var element = toggle.GetComponent<LayoutElement>();
                if (element != null && element.flexibleWidth > 0)
                {
                    expands = true;
                    break;
                }
            }
        if (!expands)
        {
            var spacer = new GameObject("Tab help spacer", typeof(RectTransform), typeof(LayoutElement))
            {
                layer = strip.gameObject.layer,
            };
            spacer.transform.SetParent(strip, false);
            var spacerLayout = spacer.GetComponent<LayoutElement>();
            spacerLayout.minWidth = 4f;
            spacerLayout.flexibleWidth = 10000f;
            spacerLayout.flexibleHeight = 0f;
        }
        var buttonLayout = helpButton.GetComponent<LayoutElement>();
        var buttonWidth = buttonLayout != null && buttonLayout.preferredWidth > 0 ? buttonLayout.preferredWidth : 28f;
        var slot = new GameObject("Tab help slot", typeof(RectTransform), typeof(LayoutElement))
        {
            layer = strip.gameObject.layer,
        };
        slot.transform.SetParent(strip, false);
        slot.transform.SetAsLastSibling();
        var slotLayout = slot.GetComponent<LayoutElement>();
        slotLayout.minWidth = slotLayout.preferredWidth = buttonWidth;
        slotLayout.flexibleWidth = 0f;
        slotLayout.minHeight = slotLayout.preferredHeight = ScenePatcherUi.TabStripHeight;
        slotLayout.flexibleHeight = 0f;
        helpButton.SetParent(slot.transform, false);
        helpButton.anchorMin = new Vector2(0f, 1f);
        helpButton.anchorMax = new Vector2(1f, 1f);
        helpButton.pivot = new Vector2(0.5f, 1f);
        helpButton.sizeDelta = new Vector2(0f, ScenePatcherUi.TabStripHeight - HelpTopInset - HelpBottomClearance);
        helpButton.anchoredPosition = new Vector2(0f, -HelpTopInset);
    }
}
