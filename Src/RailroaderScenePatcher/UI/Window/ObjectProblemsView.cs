// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window;

internal static class ObjectProblemsView
{
    internal static void Draw(
        ScenePatcherUi ui,
        UIPanelBuilder builder,
        IReadOnlyList<ObjectProblem> problems,
        bool stale,
        Func<ProblemRepair, string?> repairBlock,
        Action<ProblemRepair> runRepair
    )
    {
        if (problems.Count == 0 && !stale)
            return;
        ScenePatcherUi.Section(builder, "Detected problems");
        if (stale)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleProblems));
        foreach (var item in problems)
        {
            var current = item;
            ScenePatcherUi.HRow(
                builder,
                row =>
                {
                    ScenePatcherUi
                        .Line(
                            row,
                            ScenePatcherUi.Tint(ScenePatcherUi.Red, current.ShortLine),
                            current.ShortLine,
                            current.FullText,
                            ScenePatcherUi.RowHeight
                        )
                        .EqualFlexibleWidth(0);
                    if (!current.CanRepair)
                        return;
                    var reason = current.PrerequisiteReason ?? repairBlock(current.Repair);
                    ui.ActButton(
                        row,
                        ScenePatcherUi.Slot(ObjectProblems.RepairLabel, current.RepairTip, reason, () =>
                            runRepair(current.Repair)
                        )
                    );
                },
                ScenePatcherUi.RowHeight
            );
        }
    }

    internal static void DrawDuplicateIdRepairView(
        ScenePatcherUi ui,
        UIPanelBuilder builder,
        ReplacementMarkerIdPanel markerIdPanel,
        SceneObservation inspected,
        Action drawMessages,
        UiAct[]? pendingFooterActs,
        string? windowLockReason
    )
    {
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
            markerIdPanel.Draw(content, inspected, divider: false)
        );
        drawMessages();
        var acts = pendingFooterActs
            ?? new[]
            {
                ScenePatcherUi.Slot(
                    ObjectProblems.CloseLabel,
                    ObjectProblems.CloseTip,
                    null,
                    markerIdPanel.CloseRepair
                ),
            };
        ui.ActionRow(builder, acts, windowLockReason);
    }
}
