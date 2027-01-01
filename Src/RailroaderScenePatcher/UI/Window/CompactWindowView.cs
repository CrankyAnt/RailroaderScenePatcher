// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using TMPro;
using UI.Builder;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class CompactWindowView(
    ScenePatcherUi ui,
    InspectorLayout inspector,
    OutlinerPanel outliner,
    Func<SceneObservation?> selected,
    WorldInteraction worldInteraction
)
{
    internal void Draw(UIPanelBuilder builder)
    {
        ui.ClearTyped();
        inspector.ResetLiveDragVisuals();
        builder.ConfigureLayout(4f);
        inspector.DrawLeftBandSection(builder, () => CompactWindowLayout.Width);
        MenuProbe.Draw(builder);
        inspector.DrawInspector(builder);
        DrawOutlinerSection(builder);
        builder.Spacer(CompactWindowLayout.GripClearance);
    }

    void DrawOutlinerSection(UIPanelBuilder builder)
    {
        builder.AddHRule();
        var filter = outliner.SearchText;
        var outlinerFilter = outliner.Filter;
        var filtered = !String.IsNullOrEmpty(filter) || outlinerFilter != OutlinerFilter.All;
        var filterParts = new List<string>();
        if (outlinerFilter != OutlinerFilter.All)
            filterParts.Add(CompactWindowLayout.FilterName(outlinerFilter));
        if (!String.IsNullOrEmpty(filter))
            filterParts.Add("\"" + filter + "\"");
        Func<string, string> countMarkup = summary =>
            filtered
                ? "<style=Footnote><color="
                    + ScenePatcherUi.Amber
                    + ">"
                    + ScenePatcherUi.Literal(summary)
                    + "</color> ("
                    + ScenePatcherUi.Literal(String.Join(", ", filterParts))
                    + ")</style>"
                : "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>";
        var labelTip = filtered
            ? "Active outliner filter: "
                + String.Join(", ", filterParts)
                + ". Switch to the full window to change or reset the filter."
            : "Inactive loaded objects are included.";
        var open = ui.LivePresentation.CompactOutlinerShown;
        var initial = open ? "" : countMarkup(outliner.Summary(outliner.BuildTree(out _)));
        TMP_Text? countLine = null;
        ScenePatcherUi.HRow(builder, row =>
        {
            var countRect = ScenePatcherUi.Line(row, initial, "Objects", labelTip, ScenePatcherUi.RowHeight);
            countRect.EqualFlexibleWidth(0);
            var countText = countRect.GetComponent<TMP_Text>();
            countLine = countText == null ? countRect.GetComponentInChildren<TMP_Text>(true) : countText;
            var toggle = ui.Button(row, open ? "Hide outliner" : "Show outliner", () =>
                ui.LivePresentation.ToggleCompactOutliner()
            );
            ScenePatcherUi.FitButton(toggle, "Hide outliner", "Show outliner");
            toggle.Tooltip(
                open ? "Hide outliner" : "Show outliner",
                open
                    ? "Hide the outliner to leave more of the world in view."
                    : "Show the outliner in the compact window."
            );
        });
        if (!open)
            return;
        var rows = builder
            .VStack(column => outliner.DrawRows(column, countLine, countMarkup))
            .gameObject.AddComponent<LayoutElement>();
        rows.minHeight = rows.preferredHeight = ui.LivePresentation.CompactOutlinerHeight;
        rows.flexibleHeight = 0;
        rows.flexibleWidth = 10000;
    }

    internal void LogSwitch(string state)
    {
        var selection = worldInteraction.Selection;
        inspector.EnsureAvailableTab();
        PatcherLog.Debug(
            "Compact window: "
                + state
                + "; tab="
                + inspector.ActiveTab
                + "; inspected="
                + (selected() is not { } current ? "none" : current.DisplayName + " (" + current.Identity.Path + ")")
                + "; pending world choice="
                + (selection?.Choice is not { } pending ? "no" : "yes (" + pending.Kind + ")")
        );
    }
}
