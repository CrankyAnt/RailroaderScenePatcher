// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestoneStepRow(
    ScenePatcherUi ui,
    EditFeedback feedback,
    MilestoneViewer viewer,
    Func<string?> choiceBlock
)
{
    static readonly FeedbackPlace Place = new("Milestone step", general: true);
    static readonly LogOnce failures = new();
    (string Milestone, int Shown)? drawn;

    internal bool Outdated(string milestone) =>
        drawn is { } row && row.Milestone == milestone && TryRead(milestone)?.Shown != row.Shown;

    internal void Draw(UIPanelBuilder builder, string milestone, string? milestoneName = null)
    {
        if (TryRead(milestone) is not { } read)
        {
            drawn = null;
            ScenePatcherUi.PlainLabel(builder, "The moments of this milestone are unavailable.");
            return;
        }
        var (moments, shown) = read;
        var last = moments.Count - 1;
        drawn = (milestone, shown);
        var name = shown < 0 ? "Mixed" : moments[shown].Label;
        ScenePatcherUi
            .WrappedLine(
                builder,
                "Shown: " + ScenePatcherUi.Literal(milestoneName == null ? name : milestoneName + ", " + name)
            )
            .Tooltip(
                name,
                shown < 0
                    ? "The track and map features don't match any moment of this milestone."
                    : "For viewing only. The map returns to its previous state afterward."
            );
        ui.ActionRow(
            builder,
            new[]
            {
                Step(
                    "Back",
                    "Show the previous moment of this milestone.",
                    shown == 0 ? "This is the first moment." : null,
                    Math.Max(shown - 1, 0)
                ),
                Step(
                    "Next",
                    "Show the next moment of this milestone.",
                    shown == last ? "This is the last moment." : null,
                    shown < 0 ? last : shown + 1
                ),
                Step(
                    "Reset view",
                    "Show this milestone as completed again.",
                    shown == last ? "This milestone already shows as completed." : null,
                    last
                ),
            },
            choiceBlock()
        );

        UiAct Step(string label, string tip, string? reason, int target) =>
            ScenePatcherUi.Slot(label, tip, reason, () => Show(() => viewer.Show(milestone, moments[target])));
    }

    internal void DrawView(UIPanelBuilder builder, string? orderBlock)
    {
        var block = choiceBlock();
        ScenePatcherUi.HRow(builder, row =>
        {
            ScenePatcherUi
                .Toggle(
                    row,
                    "Game order",
                    "Show what the selected milestone requires as completed, and hide what comes after it.",
                    block ?? orderBlock,
                    () => viewer.GameOrder,
                    on => ui.LivePresentation.Action(() => Show(() => viewer.SetGameOrder(on)))()
                )
                .EqualFlexibleWidth(0);
            ui.ActButton(
                row,
                ScenePatcherUi.Slot(
                    "Reset all views",
                    "Show all milestones as completed again. With Game order on, later milestones stay hidden.",
                    viewer.ResetState switch
                    {
                        ViewReset.AllCompleted => "All milestones already show as completed.",
                        ViewReset.NothingSet => "You haven't changed the moment of any milestone.",
                        _ => null,
                    },
                    () => Show(viewer.ResetAll)
                ),
                block
            );
        });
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
            return viewer.Read(milestone);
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
