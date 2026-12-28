// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;

static class MilestoneViewTests
{
    static readonly ShownMoment NotStarted = new ShownMoment(MilestoneProgress.NotStarted),
        Started = new ShownMoment(MilestoneProgress.InProgress),
        Ties = new ShownMoment(MilestoneProgress.InProgress, "ties"),
        Completed = new ShownMoment(MilestoneProgress.Completed);

    static void Run()
    {
        AMilestoneHasTheMomentsOfItsKind();
        EachMilestoneKeepsItsMomentUntilAReset();
        OnlyWhatTheViewChangedReturns();
    }

    static void AMilestoneHasTheMomentsOfItsKind()
    {
        foreach (
            var (kind, phases, expected) in new[]
            {
                (
                    MilestoneKind.Construction,
                    new[] { "bridgeWood", "ties", "rails" },
                    "Not started, Started, Bridge wood finished, Ties finished, Rails finished, Completed"
                ),
                (MilestoneKind.Delivery, Array.Empty<string>(), "Not started, Started, Completed"),
                (MilestoneKind.Activation, Array.Empty<string>(), "Not started, Completed"),
            }
        )
        {
            var moments = String.Join(", ", MilestoneView.MomentsOf(kind, phases).Select(moment => moment.Label));
            Assert(moments == expected, "Moments of a milestone of kind " + kind + ": " + moments);
        }
    }

    static void EachMilestoneKeepsItsMomentUntilAReset()
    {
        var view = new MilestoneView();
        foreach (
            var (what, change, a, b) in new (string, Action, ShownMoment, ShownMoment)[]
            {
                ("Nothing set", () => { }, Completed, Completed),
                ("One milestone stepped", () => view.Set("A", Ties), Ties, Completed),
                ("Another one stepped", () => view.Set("B", NotStarted), Ties, NotStarted),
                ("The first one stepped again", () => view.Set("A", Started), Started, NotStarted),
                ("One view reset", () => view.Set("A", Completed), Completed, NotStarted),
                ("Stepped after a reset", () => view.Set("A", Ties), Ties, NotStarted),
                ("All views reset", view.ResetAll, Completed, Completed),
            }
        )
        {
            change();
            Assert(view.At("A").Equals(a) && view.At("B").Equals(b), what);
            var set = new[] { ("A", a), ("B", b) }.Where(pair => !pair.Item2.Equals(Completed));
            Assert(
                view.Milestones.OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(set.Select(pair => pair.Item1)),
                what + ": the milestones to show again"
            );
        }
    }

    static void OnlyWhatTheViewChangedReturns()
    {
        var map = new Dictionary<string, bool>
        {
            ["shown"] = true,
            ["hidden"] = false,
            ["alike"] = true,
            ["other"] = true,
        };
        var view = new EarlierState<bool>();
        void Apply(Dictionary<string, bool> changes)
        {
            foreach (var pair in changes)
                map[pair.Key] = pair.Value;
        }
        string Show(params (string Key, bool Wanted)[] wanted)
        {
            var changes = view.Change(wanted.Select(state => (state.Key, map[state.Key], state.Wanted)));
            Apply(changes);
            return String.Join(" ", changes.Keys);
        }
        Assert(Show(("shown", false), ("hidden", true), ("alike", true)) == "shown hidden", "The first moment");
        Assert(Show(("shown", false), ("hidden", false)) == "hidden", "Only what differs changes");
        Show(("hidden", true));
        map["alike"] = map["other"] = false;
        Apply(view.TakeBack());
        Assert(
            map["shown"] && !map["hidden"] && !map["alike"] && !map["other"],
            "The state from before the first change returns, and the rest stays as the modder left it"
        );
        Assert(view.TakeBack().Count == 0, "Nothing is left to return");
    }
}
