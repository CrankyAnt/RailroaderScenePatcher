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
        OnlyResettableMomentsAreOffered();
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

    static string Uncompleted(MilestoneView view, MilestoneOrder order, params string[] changed) =>
        String.Join(
            ", ",
            view.Shown(order, changed)
                .Where(shown => !shown.Moment.Equals(Completed))
                .Select(shown => shown.Milestone + " " + shown.Moment.Label)
                .OrderBy(text => text, StringComparer.Ordinal)
        );

    static void TheMapFollowsTheGameOrder()
    {
        var order = Order();
        foreach (
            var (what, selected, set, on, off) in new (string, string?, (string, ShownMoment)[], string, string)[]
            {
                ("Nothing selected or set", null, Array.Empty<(string, ShownMoment)>(), "", ""),
                ("Nothing selected", null, new[] { ("engines", Started) }, "engines Started", "engines Started"),
                (
                    "Later milestones, directly and through others",
                    "yard",
                    Array.Empty<(string, ShownMoment)>(),
                    "quarry Not started, storage Not started",
                    ""
                ),
                (
                    "The selected milestone at a moment",
                    "storage",
                    new[] { ("storage", Ties) },
                    "quarry Not started, storage Ties finished",
                    "storage Ties finished"
                ),
                (
                    "Required and later milestones at a moment",
                    "storage",
                    new[] { ("first", NotStarted), ("yard", Ties), ("quarry", Started) },
                    "quarry Not started",
                    "first Not started, quarry Started, yard Ties finished"
                ),
                (
                    "A milestone without an order at a moment",
                    "quarry",
                    new[] { ("fuel", Started) },
                    "fuel Started",
                    "fuel Started"
                ),
                (
                    "A milestone without an order that requires one in progress",
                    "quarry",
                    new[] { ("engines", Started), ("fuel", Started) },
                    "engines Started, fuel Not started",
                    "engines Started, fuel Started"
                ),
                (
                    "A milestone without an order whose requirement the selected one shares",
                    "quarry",
                    new[] { ("first", NotStarted) },
                    "",
                    "first Not started"
                ),
            }
        )
        {
            var view = new MilestoneView();
            foreach (var (milestone, moment) in set)
                view.Set(milestone, moment);
            if (selected != null)
                view.Select(selected);
            var shown = Uncompleted(view, order);
            Assert(shown == on, what + ", in game order: " + shown);
            view.GameOrder = false;
            shown = Uncompleted(view, order);
            Assert(shown == off, what + ", without game order: " + shown);
            view.GameOrder = true;
            shown = Uncompleted(view, order);
            Assert(shown == on, what + ", in game order again: " + shown);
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

    static void OnlyResettableMomentsAreOffered()
    {
        var order = Order();
        foreach (
            var (what, set, notCompleted, expected) in new[]
            {
                ("Everything completed", "", "", ViewReset.AllCompleted),
                ("Only what the order hides", "", "storage quarry", ViewReset.NothingSet),
                ("Hidden in the Map Editor", "", "storage fuel", ViewReset.Available),
                ("A moment that the order overrides", "first", "storage quarry", ViewReset.Available),
            }
        )
        {
            var view = new MilestoneView();
            view.Select("yard");
            if (set != "")
                view.Set(set, NotStarted);
            var reset = view.ResetOf(order, notCompleted.Split(' ').Where(id => id != "").ToArray());
            Assert(reset == expected, what + ": " + reset);
            view.ResetAll();
            Assert(
                Uncompleted(view, order) == "quarry Not started, storage Not started",
                what + ": a reset keeps the game order"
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
