// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session;

internal sealed class MilestoneViewer(MilestoneSteps steps, Func<MilestoneOrder?> order, Action stepped)
{
    readonly LogOnce failures = new();
    MilestoneView view = new();
    string? steppedMilestone;

    internal ViewReset ResetState { get; private set; } = ViewReset.AllCompleted;

    internal bool GameOrder => view.GameOrder;

    internal (IReadOnlyList<ShownMoment> Moments, int Shown) Read(string milestone) => steps.Read(milestone);

    internal void Follow(bool listed, string? milestone)
    {
        if (listed || milestone != steppedMilestone)
            steppedMilestone = null;
        var viewing = listed || steppedMilestone != null;
        var follows = listed && milestone != null && view.Select(milestone);
        try
        {
            if ((follows || viewing != steps.Viewing) && (viewing ? ShowView() : steps.Leave()))
                Stepped();
            else if (listed)
                ReadResetState();
        }
        catch (Exception e)
        {
            failures.Warning(
                PatcherLog.Reason(e, useBaseException: true),
                "The patcher couldn't show the milestones at the moments you set.",
                ReportTo.PatcherAuthor,
                e
            );
        }
    }

    internal void Show(string milestone, ShownMoment moment)
    {
        steppedMilestone = milestone;
        view.Select(milestone);
        view.Set(milestone, moment);
        Step(milestone);
    }

    internal void ResetAll()
    {
        view.ResetAll();
        Step(steps.Milestones.NotCompleted());
    }

    internal void SetGameOrder(bool on)
    {
        view.GameOrder = on;
        Step();
    }

    internal void End()
    {
        steps.Leave();
        view = new MilestoneView();
        ResetState = ViewReset.AllCompleted;
        steppedMilestone = null;
    }

    void Step(params IEnumerable<string> changed)
    {
        try
        {
            ShowView(changed);
        }
        finally
        {
            Stepped();
        }
    }

    bool ShowView(params IEnumerable<string> changed) => steps.Show(view.Shown(order(), steps.Viewed.Concat(changed)));

    void Stepped()
    {
        stepped();
        ReadResetState();
    }

    void ReadResetState() => ResetState = view.ResetOf(order(), steps.Milestones.NotCompleted().ToArray());
}
