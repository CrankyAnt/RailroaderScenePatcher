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
        TheMapFollowsTheGameOrder();
        AResetKeepsTheGameOrder();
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
                    new[]
                    {
                        NotStarted,
                        Started,
                        new ShownMoment(MilestoneProgress.InProgress, "bridgeWood"),
                        Ties,
                        new ShownMoment(MilestoneProgress.InProgress, "rails"),
                        Completed,
                    }
                ),
                (MilestoneKind.Delivery, Array.Empty<string>(), new[] { NotStarted, Started, Completed }),
                (MilestoneKind.Activation, Array.Empty<string>(), new[] { NotStarted, Completed }),
            }
        )
            Assert(
                MilestoneView.MomentsOf(kind, phases).SequenceEqual(expected),
                "Moments of a milestone of kind " + kind
            );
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
            Assert(
                view.Shown(null, "A B".Split(' '))
                    .OrderBy(shown => shown.Milestone)
                    .SequenceEqual(new[] { ("A", a), ("B", b) }),
                what
            );
            var set = new[] { ("A", a), ("B", b) }.Where(pair => !pair.Item2.Equals(Completed));
            Assert(
                view.Shown(null, Array.Empty<string>()).OrderBy(shown => shown.Milestone).SequenceEqual(set),
                what + ": the milestones to show again"
            );
        }
    }

    static MilestoneOrder Order() =>
        new MilestoneOrder(
            new MilestoneMap(
                "first; yard first; storage yard; quarry storage; engines first; fuel engines"
                    .Split("; ")
                    .Select(milestone => milestone.Split(' '))
                    .Select(ids => new MilestoneNeeds(ids[0], ids.Skip(1).ToArray()))
                    .ToArray(),
                new Dictionary<string, OpenedBy>(),
                Array.Empty<(string, string, string, string)>(),
                Array.Empty<IReadOnlyCollection<string>>(),
                Array.Empty<(IReadOnlyCollection<string>, OpenedBy)>()
            )
        );

    static readonly (string, ShownMoment)[] None = Array.Empty<(string, ShownMoment)>();

    static void AssertUncompleted(
        MilestoneView view,
        MilestoneOrder order,
        (string, ShownMoment)[] expected,
        string what
    )
    {
        var shown = view.Shown(order, Array.Empty<string>())
            .Where(shown => !shown.Moment.Equals(Completed))
            .OrderBy(shown => shown.Milestone, StringComparer.Ordinal)
            .ToArray();
        Assert(
            shown.SequenceEqual(expected),
            what
                + ": "
                + String.Join(
                    ", ",
                    shown.Select(item => item.Milestone + " " + item.Moment.Progress + " " + item.Moment.FinishedPhase)
                )
        );
    }

    static void TheMapFollowsTheGameOrder()
    {
        var order = Order();
        foreach (
            var (what, selected, set, on, off) in new (
                string,
                string?,
                (string, ShownMoment)[],
                (string, ShownMoment)[],
                (string, ShownMoment)[]
            )[]
            {
                ("Nothing selected or set", null, None, None, None),
                (
                    "Nothing selected",
                    null,
                    new[] { ("engines", Started) },
                    new[] { ("engines", Started) },
                    new[] { ("engines", Started) }
                ),
                (
                    "Later milestones, directly and through others",
                    "yard",
                    None,
                    new[] { ("quarry", NotStarted), ("storage", NotStarted) },
                    None
                ),
                (
                    "The selected milestone at a moment",
                    "storage",
                    new[] { ("storage", Ties) },
                    new[] { ("quarry", NotStarted), ("storage", Ties) },
                    new[] { ("storage", Ties) }
                ),
                (
                    "Required and later milestones at a moment",
                    "storage",
                    new[] { ("first", NotStarted), ("yard", Ties), ("quarry", Started) },
                    new[] { ("quarry", NotStarted) },
                    new[] { ("first", NotStarted), ("quarry", Started), ("yard", Ties) }
                ),
                (
                    "A milestone without an order at a moment",
                    "quarry",
                    new[] { ("fuel", Started) },
                    new[] { ("fuel", Started) },
                    new[] { ("fuel", Started) }
                ),
                (
                    "A milestone without an order that requires one in progress",
                    "quarry",
                    new[] { ("engines", Started), ("fuel", Started) },
                    new[] { ("engines", Started), ("fuel", NotStarted) },
                    new[] { ("engines", Started), ("fuel", Started) }
                ),
                (
                    "A milestone without an order whose requirement the selected one shares",
                    "quarry",
                    new[] { ("first", NotStarted) },
                    None,
                    new[] { ("first", NotStarted) }
                ),
            }
        )
        {
            var view = new MilestoneView();
            foreach (var (milestone, moment) in set)
                view.Set(milestone, moment);
            if (selected != null)
                view.Select(selected);
            AssertUncompleted(view, order, on, what + ", in game order");
            view.GameOrder = false;
            AssertUncompleted(view, order, off, what + ", without game order");
            view.GameOrder = true;
            AssertUncompleted(view, order, on, what + ", in game order again");
        }
        var followed = new MilestoneView();
        Assert(followed.Select("yard") && !followed.Select("yard"), "A selection changes the view once");
        Assert(
            followed.Shown(order, Array.Empty<string>()).Length == 6,
            "In game order the view covers every milestone"
        );
        followed.GameOrder = false;
        Assert(
            !followed.Select("quarry") && followed.Shown(order, "storage".Split(' ')).Single().Moment.Equals(Completed),
            "Without game order a selection changes nothing, and what the order hid returns to completed"
        );
    }

    static void AResetKeepsTheGameOrder()
    {
        var view = new MilestoneView();
        view.Select("yard");
        view.Set("first", NotStarted);
        view.Set("yard", Started);
        view.ResetAll();
        AssertUncompleted(
            view,
            Order(),
            new[] { ("quarry", NotStarted), ("storage", NotStarted) },
            "After a reset only what comes after the selected milestone is hidden"
        );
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
