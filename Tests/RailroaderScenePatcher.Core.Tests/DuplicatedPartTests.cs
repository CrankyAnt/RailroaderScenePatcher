// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class DuplicatedPartTests
{
    static readonly ModFeature Yard = FeatureInstanceTests.Yard,
        Depot = FeatureInstanceTests.Depot;
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        AtCopy =  { 4000, 9, 1473 };
    static readonly TargetIdentity Station = ModObjectTests.Id(ModObjectTests.Station),
        Mask = ModObjectTests.PartId(ModObjectTests.Part),
        Text = ModObjectTests.PartId(ModObjectTests.Part + "/Text");

    sealed class Edit(string name, Func<PatchEditingSession, Outcome> make)
    {
        internal void On(PatchEditingSession session, string what) => Done(make(session), what + ", " + name);
    }

    static Edit Tie(TargetIdentity part) => new("a mod feature", session => session.AddModFeature(part, Yard));

    static Edit Link(TargetIdentity part) =>
        new("a milestone link", session =>
            session.SetMilestoneLink(part, new MilestoneLink(MilestoneMoment.Completed("M")))
        );

    static Edit Disable(TargetIdentity part) => new("disable", session => session.Edit(part, null, false));

    static Edit Move(TargetIdentity part, double x, double z = 1473) =>
        new("move to " + x, session => session.Edit(part, new Placement(new[] { x, 9, z }, Turn.Yaw(30)), null));

    static readonly (string Name, Edit[] Edits)[] Changed =
    {
        ("A disabled child", new[] { Disable(Mask) }),
        ("A moved child", new[] { Move(Mask, 1743) }),
        ("A disabled child of a mod feature", new[] { Tie(Mask), Disable(Mask) }),
        ("A moved child of a mod feature", new[] { Tie(Mask), Move(Mask, 1743) }),
        ("A disabled child with a link", new[] { Link(Mask), Disable(Mask) }),
        ("A moved child with a link", new[] { Link(Mask), Move(Mask, 1743) }),
        ("A tied child in a moved child", new[] { Move(Mask, 1743), Tie(Text) }),
        ("A linked child in a moved child", new[] { Move(Mask, 1743), Link(Text) }),
        ("A disabled child in a moved child", new[] { Move(Mask, 1743), Disable(Text) }),
        ("A moved child in a moved child", new[] { Move(Mask, 1743), Move(Text, 1736) }),
        ("A moved child in a child that moves later", new[] { Move(Text, 1736), Move(Mask, 1743) }),
        ("A moved original", new[] { Move(Station, 1783) }),
        ("A moved original with a moved child", new[] { Move(Station, 1783), Move(Mask, 1743), Disable(Text) }),
        ("An original that moves after its child", new[] { Move(Text, 1736), Move(Station, 1783) }),
    };

    public static void Run()
    {
        foreach (var (name, edits) in Changed)
        foreach (var editedFirst in new[] { false, true })
            ACopyIsMadeFromTheObjectWithoutTheChangesOfThisMod(name, edits, editedFirst);
        AFailedCopyLeavesTheOriginalAsItWas();
        AnUneditedPartOfACopyAppliesWithItsModFeature();
        Console.WriteLine("PASS: duplicated parts");
    }

    static ModObjectTests.Loaded World()
    {
        var world = new ModObjectTests.Loaded();
        world.Builder.HoldsParts = true;
        var mask = world.Building.Parts[0];
        world.World.PartsAt[Text.Path] = new List<object>
        {
            world.Building.Add(
                new FakePart
                {
                    Id = "Text#4",
                    Offset = new[] { 1.0, 0, 6 },
                    Parent = mask,
                }
            ),
        };
        world.World.MapSeparate.Add(world.Building.Parts[1]);
        return world;
    }

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static string MaskOf(ModObjectTests.Loaded world, FakeGroup group) =>
        group.Parts[0].Active
            ? String.Join(
                ", ",
                NotNull(world.World.ObservePart(group.Parts[0]).Part.Placement).Position.Select(x => Math.Round(x, 3))
            )
            : "disabled";

    static FakeGroup CopyIn(ModObjectTests.Loaded world) =>
        world.World.Objects.Values.SelectMany(found => found).Cast<FakeGroup>().Single(g => g != world.Building);

    static ModObjectTests.Loaded Played(PatchEditingSession session, string what, params ModFeature[] on)
    {
        var play = World();
        var played = RuntimeRuns.InPlay(play.Engine, session.ScenePatchFileText, on);
        foreach (var (key, outcome) in played.Outcomes)
            Done(outcome, what + ", " + key);
        return play;
    }

    static string LayoutOf(ModObjectTests.Loaded world, FakeGroup group) =>
        String.Join(
            "; ",
            group
                .Parts.Select(part => (part.Active, world.World.ObservePart(part).Part.Placement))
                .Prepend((group.Active, world.World.Observe(group).Root.Placement))
                .Select(item =>
                    item.Active
                    + " "
                    + String.Join(
                        ", ",
                        NotNull(item.Placement)
                            .Position.Concat(NotNull(item.Placement).Rotation)
                            .Select(x => Math.Round(x, 3) + 0.0)
                    )
                )
        );

    static Outcome Duplicate(PatchEditingSession session) =>
        session.PlaceModObject(Station, new Placement(AtCopy, Upright));

    static string LayoutOfACopyOfTheUnchangedObject()
    {
        using var world = World();
        Done(Duplicate(ModObjectTests.Session(world, out _, out _)), "Duplicate the unchanged object");
        return LayoutOf(world, CopyIn(world));
    }

    static void ACopyIsMadeFromTheObjectWithoutTheChangesOfThisMod(string name, Edit[] edits, bool editedFirst)
    {
        name += editedFirst ? ", then duplicate" : " after duplicating";
        using var world = World();
        var session = ModObjectTests.Session(world, out _, out var editor);
        if (!editedFirst)
            Done(Duplicate(session), name);
        foreach (var edit in edits)
            edit.On(session, name);
        var original = LayoutOf(world, world.Building);
        void OriginalStays(string step) =>
            Assert(LayoutOf(world, world.Building) == original, name + ", " + step + ": the original changed");
        if (editedFirst)
        {
            Done(Duplicate(session), name);
            OriginalStays("Duplicate");
            editor.Undo();
            OriginalStays("Undo");
            editor.Redo();
            OriginalStays("Redo");
        }
        var copy = LayoutOfACopyOfTheUnchangedObject();
        Assert(LayoutOf(world, CopyIn(world)) == copy, name + ", in the editor: " + LayoutOf(world, CopyIn(world)));
        using var play = Played(session, name, Yard);
        Assert(LayoutOf(play, CopyIn(play)) == copy, name + ", in play: " + LayoutOf(play, CopyIn(play)));
        Assert(LayoutOf(play, play.Building) == original, name + ": the original differs in play");
        using var again = World();
        Assert(
            again.Engine.Apply(NotNull(session.ScenePatchFileText), "author/pack").Outcomes.Values.All(o => o.Applied)
                && LayoutOf(again, CopyIn(again)) == copy
                && LayoutOf(again, again.Building) == original,
            name + ": the map differs when it is opened again"
        );
    }

    static void AFailedCopyLeavesTheOriginalAsItWas()
    {
        using var world = World();
        var session = ModObjectTests.Session(world, out _, out _);
        foreach (var edit in new[] { Move(Station, 1783), Move(Mask, 1743), Move(Text, 1736) })
            edit.On(session, "Change the original");
        var original = LayoutOf(world, world.Building);
        var file = session.ScenePatchFileText;
        foreach (
            var fail in new Action[]
            {
                () => world.World.ThrowAfterPlacement = true,
                () => world.World.ThrowAfterPartPlacement = true,
            }
        )
        {
            fail();
            Assert(!Duplicate(session).Applied, "The failure is reported");
            Assert(
                LayoutOf(world, world.Building) == original
                    && world.World.Objects.Values.Sum(found => found.Count) == 1
                    && session.ScenePatchFileText == file,
                "A failed duplicate leaves no copy, and the original as it was"
            );
        }
        Done(Duplicate(session), "Duplicate again");
    }

#if SCENE_PATCHER_FAULTS
    internal static void AnOriginalThatCannotBePutBackIsReported()
    {
        foreach (var step in new[] { "Duplicate", "Redo", "Import" })
        {
            using var world = World();
            var session = ModObjectTests.Session(world, out var store, out var editor);
            foreach (var edit in new[] { Move(Mask, 1743), Move(Text, 1736) })
                edit.On(session, "Change the original");
            var original = LayoutOf(world, world.Building);
            if (step != "Duplicate")
            {
                Done(Duplicate(session), step);
                var withCopy = session.ScenePatchFileText;
                editor.Undo();
                if (step == "Import")
                {
                    store.Patch = withCopy;
                    session.CheckFileVersion();
                    Done(session.OpenImport(), step);
                    foreach (var conflict in NotNull(session.Import).Conflicts)
                        session.ChooseImportVersion(conflict.Number, useFile: true);
                }
            }
            FaultInjection.Arm(FaultInjection.DuringRestoration);
            if (step == "Redo")
            {
                editor.Redo();
                Assert(session.IncompleteOperation != null, "Redo reports the incomplete cleanup");
            }
            else
            {
                var failed = step == "Import" ? session.ApplyImport() : Duplicate(session);
                Assert(
                    failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count != 0,
                    step + " names what is left: " + failed.Error
                );
            }
            session.CancelImport();
            Assert(
                FaultInjection.Armed == null
                    && session.CleanupUnverified(Mask)
                    && world.World.Objects.Values.Sum(found => found.Count) == 1,
                step + " leaves no copy and marks the child"
            );
            Done(session.Recheck(Mask), step + ", Recheck");
            Assert(LayoutOf(world, world.Building) == original, step + ": Recheck puts the original back");
        }
    }
#endif

    static void AnUneditedPartOfACopyAppliesWithItsModFeature()
    {
        using var world = World();
        var session = ModObjectTests.Session(world, out _, out _);
        var copy = NotNull(session.PlaceModObject(Station, new Placement(AtCopy, Upright)).Target);
        var part = ModObjectTests.PartId(copy.Path + "/Mask");
        var both = new (TargetIdentity, InspectedTarget?)[] { (copy, null), (part, null) };
        Done(session.AddModFeature(both, Yard), "Tie the copy and its part");
        Done(session.AddModFeature(both, Depot), "Tie them to another");
        Done(session.ChooseModFeatures(part, Array.Empty<ModFeature>()), "Choose the base mod");
        Done(session.Edit(part, null, false), "Disable the part for the base mod");
        foreach (var on in new[] { Yard, Depot })
        {
            using var play = Played(session, "With " + on, on);
            Assert(MaskOf(play, CopyIn(play)) == "4000, 9, 1478", "The part stands in the copy with " + on);
        }
    }
}
