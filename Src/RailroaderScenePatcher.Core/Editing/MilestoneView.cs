// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Editing;

public readonly struct ShownMoment(MilestoneProgress progress, string? finishedPhase = null)
{
    public MilestoneProgress Progress { get; } = progress;
    public string? FinishedPhase { get; } = finishedPhase;

    public string Label =>
        FinishedPhase != null ? MilestoneMoment.PhaseLabel(FinishedPhase)
        : Progress == MilestoneProgress.NotStarted ? "Not started"
        : Progress == MilestoneProgress.InProgress ? "Started"
        : "Completed";
}

public enum ViewReset
{
    Available,
    AllCompleted,
    NothingSet,
}

public sealed class MilestoneView
{
    readonly Dictionary<string, ShownMoment> set = new(StringComparer.Ordinal);

    string? selected;

    public bool GameOrder { get; set; } = true;

    public bool Select(string milestone)
    {
        var changes = GameOrder && selected != milestone;
        selected = milestone;
        return changes;
    }

    public (string Milestone, ShownMoment Moment)[] Shown(MilestoneOrder? order, IEnumerable<string> changed) =>
        (GameOrder && selected != null && order != null ? order.Milestones : set.Keys.Union(changed))
            .Select(milestone => (milestone, At(milestone, order)))
            .ToArray();

    ShownMoment At(string milestone, MilestoneOrder? order)
    {
        var own = SetAt(milestone);
        if (!GameOrder || selected == null || order == null || milestone == selected)
            return own;
        var required = order.Requires(selected);
        if (required.Contains(milestone))
            return new ShownMoment(MilestoneProgress.Completed);
        return order
            .Requires(milestone)
            .All(before =>
                before != selected
                && (required.Contains(before) || SetAt(before).Progress == MilestoneProgress.Completed)
            )
            ? own
            : new ShownMoment(MilestoneProgress.NotStarted);
    }

    ShownMoment SetAt(string milestone) =>
        set.TryGetValue(milestone, out var moment) ? moment : new ShownMoment(MilestoneProgress.Completed);

    public void Set(string milestone, ShownMoment moment)
    {
        if (moment.Progress == MilestoneProgress.Completed)
            set.Remove(milestone);
        else
            set[milestone] = moment;
    }

    public void ResetAll() => set.Clear();

    public ViewReset ResetOf(MilestoneOrder? order, IReadOnlyCollection<string> notCompleted) =>
        set.Count != 0 || notCompleted.Any(id => At(id, order).Progress == MilestoneProgress.Completed)
            ? ViewReset.Available
        : notCompleted.Count == 0 ? ViewReset.AllCompleted
        : ViewReset.NothingSet;

    public static ShownMoment[] MomentsOf(MilestoneKind kind, IEnumerable<string> phases)
    {
        var moments = new List<ShownMoment> { new(MilestoneProgress.NotStarted) };
        if (kind != MilestoneKind.Activation)
            moments.Add(new(MilestoneProgress.InProgress));
        moments.AddRange(phases.Select(phase => new ShownMoment(MilestoneProgress.InProgress, phase)));
        moments.Add(new(MilestoneProgress.Completed));
        return moments.ToArray();
    }
}

public sealed class EarlierState<T>
{
    readonly Dictionary<string, T> earlier = new(StringComparer.Ordinal);

    public Dictionary<string, T> Change(IEnumerable<(string Key, T Current, T Wanted)> states)
    {
        var changes = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (key, current, wanted) in states)
        {
            if (EqualityComparer<T>.Default.Equals(current, wanted))
                continue;
            changes[key] = wanted;
            if (!earlier.ContainsKey(key))
                earlier.Add(key, current);
        }
        return changes;
    }

    public Dictionary<string, T> TakeBack()
    {
        var before = new Dictionary<string, T>(earlier, StringComparer.Ordinal);
        earlier.Clear();
        return before;
    }
}
