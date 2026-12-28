// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestoneStepRow(
    ScenePatcherUi ui,
    EditFeedback feedback,
    (
        Func<string, (IReadOnlyList<ShownMoment> Moments, int Shown)> Read,
        Action<string, ShownMoment> Show,
        Func<bool> AllCompleted,
        Action ResetAll,
        Func<string?> ChoiceBlock
    ) steps
)
{
    static readonly FeedbackPlace Place = new("Milestone step", general: true);
    static readonly LogOnce failures = new();
    (string Milestone, int Shown)? drawn;

    internal bool Outdated(string milestone) =>
        drawn is { } row && row.Milestone == milestone && TryRead(milestone)?.Shown != row.Shown;

    internal void Draw(UIPanelBuilder builder, string milestone)
    {
        if (TryRead(milestone) is not { } read)
        {
            drawn = null;
            ScenePatcherUi.PlainLabel(builder, "The moments of this milestone are unavailable.");
            return;
        }
        var (moments, shown) = read;
        var last = moments.Count - 1;
        var block = steps.ChoiceBlock();
        drawn = (milestone, shown);
        ScenePatcherUi.HRow(builder, row =>
        {
            var name = shown < 0 ? "Mixed" : moments[shown].Label;
            ScenePatcherUi
                .Line(
                    row,
                    "Shown: " + ScenePatcherUi.Literal(name),
                    name,
                    shown < 0
                        ? "The track and map features don't match any moment of this milestone."
                        : "For viewing only. The map returns to its previous state when you leave Milestones.",
                    ScenePatcherUi.RowHeight
                )
                .EqualFlexibleWidth(0);
            void Step(string label, string tip, string? reason, int target) =>
                ui.ActButton(
                    row,
                    ScenePatcherUi.Slot(label, tip, reason, () => Show(() => steps.Show(milestone, moments[target]))),
                    block
                );
            Step(
                "Back",
                "Show the previous moment of this milestone.",
                shown == 0 ? "This is the first moment." : null,
                Math.Max(shown - 1, 0)
            );
            Step(
                "Next",
                "Show the next moment of this milestone.",
                shown == last ? "This is the last moment." : null,
                shown < 0 ? last : shown + 1
            );
            Step(
                "Reset view",
                "Show this milestone as completed again.",
                shown == last ? "This milestone already shows as completed." : null,
                last
            );
        });
    }

    internal void DrawResetAll(UIPanelBuilder builder)
    {
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Reset all views",
                    "Show all milestones as completed again.",
                    steps.AllCompleted() ? "All milestones already show as completed." : null,
                    () => Show(steps.ResetAll)
                ),
            },
            steps.ChoiceBlock()
        );
        ScenePatcherUi.Line(
            builder,
            "<style=Footnote>These change only the view. Nothing is saved.</style>",
            null,
            null
        );
    }

    (IReadOnlyList<ShownMoment> Moments, int Shown)? TryRead(string milestone)
    {
        try
        {
            return steps.Read(milestone);
        }
        catch (Exception e)
        {
            failures.Debug(milestone, () => "Reading the moments of a milestone: " + PatcherLog.Reason(e));
            return null;
        }
    }

    void Show(Action show)
    {
        try
        {
            show();
            feedback.ClearPlace(Place);
        }
        catch (Exception e)
        {
            feedback.Refuse(Place, "Show moment", PatcherLog.Reason(e, useBaseException: true));
        }
    }
}
