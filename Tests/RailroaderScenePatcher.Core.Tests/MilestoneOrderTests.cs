// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;

static class MilestoneOrderTests
{
    static void Run()
    {
        MilestonesRequireTheirPrerequisites();
        MilestonesRequireTheTrackThatConnectsThem();
        ATurntableConnectsTrackButIsNoNeighbor();
        AnInterchangeThatAMilestoneOpensConnectsTrack();
    }

    static MilestoneNeeds Builds(string id, params string[] prerequisites) =>
        new MilestoneNeeds(id, prerequisites, new[] { id });

    static MilestoneNeeds Delivers(string id, params string[] prerequisites) => new MilestoneNeeds(id, prerequisites);

    static OpenedBy Opens(string group) =>
        group == "never"
            ? new OpenedBy(Array.Empty<string>())
            : new OpenedBy(group.Split('+').Select(milestones => milestones.Split('/')).ToArray());

    static MilestoneOrder Order(
        MilestoneNeeds[] milestones,
        string track,
        string[]? turntable = null,
        (string Segment, string By)? laterInterchange = null
    )
    {
        var segments = track
            .Split(' ')
            .Select(segment => (Id: segment, Parts: segment.Split(':', '-')))
            .Select(segment => (segment.Id, Group: segment.Parts[0], NodeA: segment.Parts[1], NodeB: segment.Parts[2]))
            .ToArray();
        var interchanges = new List<(IReadOnlyCollection<string>, OpenedBy)>
        {
            (segments.Where(segment => segment.Group == "").Select(segment => segment.Id).ToArray(), new OpenedBy()),
        };
        if (laterInterchange is { } later)
            interchanges.Add((new[] { later.Segment }, Opens(later.By)));
        return new MilestoneOrder(
            new MilestoneMap(
                milestones,
                segments
                    .Select(segment => segment.Group)
                    .Where(group => group != "")
                    .Distinct()
                    .ToDictionary(group => group, Opens),
                segments,
                turntable == null ? Array.Empty<IReadOnlyCollection<string>>() : new[] { turntable },
                interchanges
            )
        );
    }

    static string Text(IEnumerable<string> ids) => String.Join(" ", ids.OrderBy(id => id, StringComparer.Ordinal));

    static void Check(MilestoneOrder order, string what, string milestone, string all, string direct)
    {
        var read = Text(order.Requires(milestone)) + " | " + Text(order.DirectlyRequires(milestone));
        Assert(read == all + " | " + direct, what + ": " + read);
    }

    static void MilestonesRequireTheirPrerequisites()
    {
        var order = Order(
            new[] { Delivers("A"), Delivers("B", "A"), Delivers("C", "A", "B"), Delivers("D", "C"), Delivers("E") },
            ":0-1"
        );
        foreach (
            var (milestone, all, direct, requiredBy) in new[]
            {
                ("A", "", "", "B C"),
                ("B", "A", "A", "C"),
                ("C", "A B", "A B", "D"),
                ("D", "A B C", "C", ""),
                ("E", "", "", ""),
            }
        )
        {
            Check(order, "Prerequisites of " + milestone, milestone, all, direct);
            var after = Text(order.DirectlyRequiredBy(milestone));
            Assert(after == requiredBy, "Milestones that directly require " + milestone + ": " + after);
        }
    }

    static void MilestonesRequireTheTrackThatConnectsThem()
    {
        foreach (
            var (what, milestones, track, all, direct) in new[]
            {
                ("Track from the start", new[] { Builds("A"), Builds("M") }, ":0-1 M:1-2 A:1-3", "", ""),
                ("Connecting track", new[] { Builds("A"), Builds("M") }, ":0-1 A:1-2 M:2-3", "A", "A"),
                (
                    "A chain of track",
                    new[] { Builds("A"), Builds("B"), Builds("M") },
                    ":0-1 A:1-2 B:2-3 M:3-4",
                    "A B",
                    "B"
                ),
                (
                    "A milestone that can start while another is in progress",
                    new[] { Builds("A"), Builds("M") },
                    ":0-1 A:1-2 A:2-3 M:2-4",
                    "A",
                    "A"
                ),
                (
                    "Either of two ways",
                    new[] { Builds("A"), Builds("B"), Builds("M") },
                    ":0-1 A:1-2 B:1-2 M:2-3",
                    "",
                    ""
                ),
                (
                    "The mod's own way in the milestone",
                    new[] { Builds("A"), Builds("M") },
                    ":0-1 A:1-2 M:2-3 M:1-9",
                    "",
                    ""
                ),
                (
                    "Connecting track that a prerequisite requires",
                    new[] { Builds("A"), Delivers("P", "A"), Builds("M", "P") },
                    ":0-1 A:1-2 M:2-3",
                    "A P",
                    "P"
                ),
                (
                    "Track that either of two milestones opens",
                    new[] { Delivers("A"), Delivers("B"), Builds("M") },
                    ":0-1 A/B:1-2 M:2-3",
                    "",
                    ""
                ),
                (
                    "Track that two milestones open together",
                    new[] { Delivers("A"), Delivers("B"), Builds("M") },
                    ":0-1 A+B:1-2 M:2-3",
                    "A B",
                    "A B"
                ),
                ("Goods need no track", new[] { Builds("A"), Delivers("M") }, ":0-1 A:1-2 M:2-3", "", ""),
                (
                    "Track that nothing connects leaves the prerequisites",
                    new[] { Builds("A"), Builds("B"), Builds("M", "B"), Delivers("C") },
                    ":0-1 A:1-2 B:2-3 never:1-7 M:7-8",
                    "A B",
                    "B"
                ),
            }
        )
            Check(Order(milestones, track), what, "M", all, direct);
    }

    static void ATurntableConnectsTrackButIsNoNeighbor()
    {
        var turntable = new[] { "1", "2" };
        var milestones = new[] { Builds("A"), Builds("M") };
        Check(Order(milestones, ":0-1 A:1-9 A:2-5 M:5-6", turntable), "Track across a turntable", "M", "A", "A");
        Check(Order(milestones, ":0-1 A:1-4 M:2-3 M:3-4", turntable), "Own track at a turntable", "M", "A", "A");
    }

    static void AnInterchangeThatAMilestoneOpensConnectsTrack() =>
        Check(
            Order(new[] { Delivers("A"), Delivers("B"), Builds("M") }, ":0-1 B:5-6 M:6-7", null, ("B:5-6", "A")),
            "An interchange that opens later",
            "M",
            "A B",
            "A B"
        );
}
