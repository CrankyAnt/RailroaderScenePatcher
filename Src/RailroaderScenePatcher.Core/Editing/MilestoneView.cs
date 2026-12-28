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

public sealed class MilestoneView
{
    readonly Dictionary<string, ShownMoment> set = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Milestones => set.Keys;

    public ShownMoment At(string milestone) =>
        set.TryGetValue(milestone, out var moment) ? moment : new ShownMoment(MilestoneProgress.Completed);

    public void Set(string milestone, ShownMoment moment)
    {
        if (moment.Progress == MilestoneProgress.Completed)
            set.Remove(milestone);
        else
            set[milestone] = moment;
    }

    public void ResetAll() => set.Clear();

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
