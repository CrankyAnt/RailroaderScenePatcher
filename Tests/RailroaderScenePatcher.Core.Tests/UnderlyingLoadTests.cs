// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class UnderlyingLoadTests
{
    const string Unrelated = "c/unrelated";
    static readonly TargetIdentity Marker = MarkerAt("marker"),
        Twin = MarkerAt("twin"),
        Box = new TargetIdentity("s", "p", "c"),
        Alarka = new TargetIdentity("level4", "World/POIs/Alarka", SpawnPoints.Component, SpawnPoints.Structure);

    static TargetIdentity MarkerAt(string path) =>
        new TargetIdentity("s", path, "Track.TrackMarker", TrackMarkerScene.Structure);

    static string Entry(string id, TargetIdentity target, string value) =>
        "\"" + id + "\":{\"target\":" + LayeredMap.TargetJson(target) + "," + value + ",\"dependsOn\":[]}";

    static string MarkerId(string id) => "\"markerId\":\"" + id + "\"";

    public static void Run()
    {
        AnIdOfAnUnderlyingModIsRefusedUntilItChanges();
        AConflictWithAnotherLoadedModReadsTheSame();
        ARefusedIdKeepsItsReason();
        EarlyRepairsAndTheLoadPassUseTheSameClaims();
        AFailedUnderlyingModificationCountsForNothing();
        AnUnverifiedRestorationBlocksOnlyItsObject();
        ANewGameStartKeepsTheUnderlyingSpawnPoint();
        Console.WriteLine("PASS: loading underlying mods in the native map editor");
    }

    static void AnIdOfAnUnderlyingModIsRefusedUntilItChanges()
    {
        foreach (var target in new[] { Marker, Twin })
        {
            var (_, marker, scene) = UnderlyingModTests.MarkerWorld();
            var map = new LayeredMap(
                scene,
                Doc(Entry("same", Marker, MarkerId("Mshared"))),
                Doc(Entry("same", target, MarkerId("Mshared") + ",\"active\":false"))
            );
            string Now() => NotNull(map.Session.MarkerIdOf(target));
            var before = Now();
            void Refused(string when)
            {
                Assert(
                    map.Session.NotApplied(target) != null && Now() == before,
                    target.Path + " " + when + ": the modification shows as not applied"
                );
                Assert(map.Entry(target) != null, target.Path + " " + when + ": the modification stays in the file");
            }
            Refused("after the load");
            var edit = map.Session.Edit(target, null, true);
            Assert(!edit.Applied, target.Path + ": an edit that keeps the ID is refused");
            Refused("after the edit");
            _ = map.Session.Recheck(target);
            Refused("after Recheck");
            Assert(map.MapEditor.Save() == null, "Save succeeds");
            map.Repeat();
            Refused("after a repeated load pass");
            Assert(map.Session.Remove(target).Applied && Now() == before, target.Path + ": removal applies");
            map.MapEditor.Undo();
            Refused("after Undo of the removal");
            Assert(map.Session.IncompleteOperation == null, target.Path + ": Undo completes");
            Assert(
                map.Session.SetMarkerId(target, "Mfree", null).Applied
                    && map.Session.NotApplied(target) == null
                    && Now() == "Mfree",
                target.Path + ": a free ID applies"
            );
        }
    }

    static void AConflictWithAnotherLoadedModReadsTheSame()
    {
        var other = LoadedMod.Read(
            Unrelated,
            LayeredMap.Info("Unrelated", LayeredMap.Patcher),
            Doc(Entry("theirs", Twin, MarkerId("Mshared")))
        );
        (string Rows, bool Shown) Report(string? underlying)
        {
            var (_, _, scene) = UnderlyingModTests.MarkerWorld();
            var map = new LayeredMap(
                scene,
                underlying,
                Doc(Entry("own", Marker, MarkerId("Mshared"))),
                new[] { other }
            );
            return (
                String.Join("\n", map.Diagnostics.Rows.Select(r => r.ModIdentifier + " " + r.ReportTo)),
                map.Session.NotApplied(Marker) != null
            );
        }
        var alone = Report(null);
        Assert(
            alone.Rows == LayeredMap.Edited + " mod author" && !alone.Shown,
            "Without underlying mods the conflict is reported and not marked in the window: " + alone.Rows
        );
        Assert(
            Report(Doc(Entry("elsewhere", Twin, "\"active\":false"))) == alone,
            "An underlying mod doesn't change the report of a conflict with another loaded mod"
        );
    }

    static void ARefusedIdKeepsItsReason()
    {
        var (_, _, scene) = UnderlyingModTests.MarkerWorld();
        var declared = Doc(Entry("theirs", Twin, MarkerId("Mshared")));
        var map = new LayeredMap(
            scene,
            declared,
            Doc(Entry("own", Marker, MarkerId("Mshared"))),
            new[] { LoadedMod.Read(Unrelated, LayeredMap.Info("Unrelated", LayeredMap.Patcher), declared) }
        );
        var loaded = NotNull(map.Session.NotApplied(Marker)).Reason;
        var edited = map.Session.Edit(Marker, null, false);
        _ = map.Session.Recheck(Marker);
        Assert(
            !edited.Applied && edited.Error == loaded && map.Session.NotApplied(Marker)?.Reason == loaded,
            "The reason at the load is the reason afterwards: " + loaded + " / " + edited.Error
        );
    }

    static void EarlyRepairsAndTheLoadPassUseTheSameClaims()
    {
        foreach (var taken in new[] { false, true })
        {
            var (_, marker, scene) = UnderlyingModTests.MarkerWorld();
            var others = taken
                ? new[]
                {
                    LoadedMod.Read(
                        Unrelated,
                        LayeredMap.Info("Unrelated", LayeredMap.Patcher),
                        Doc(Entry("theirs", Twin, MarkerId("Mbase")))
                    ),
                }
                : Array.Empty<LoadedMod>();
            var underlying = Doc(Entry("base", Marker, MarkerId("Mbase")));
            var early = false;
            var map = new LayeredMap(scene, underlying, null, others, runtime =>
                early =
                    runtime
                        .BeforeNativeCheck(
                            () => new[] { LayeredMap.Supplying(LayeredMap.Underlying, underlying) },
                            Marker,
                            marker
                        )
                        ?.Outcomes.Values.Any(o => o.Applied) == true
            );
            var loaded = NotNull(map.Loaded.Single().Result).Outcomes["base"].Applied;
            Assert(early == !taken && loaded == !taken, "Both routes decide alike, taken: " + taken);
            Assert(
                map.Session.Edit(Marker, null, false).Applied
                    && map.Session.Remove(Marker).Applied
                    && marker.Id == (taken ? "Mraw" : "Mbase"),
                "An edit and its removal keep the ID that the early route set, taken: " + taken
            );
        }
    }

    static void AFailedUnderlyingModificationCountsForNothing()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        scene.FailNextApplies = 1;
        var place = "\"placement\":{\"mode\":\"fixed\",\"position\":[10,0,0],\"rotation\":[0,0,0,1]}";
        var map = new LayeredMap(
            scene,
            Doc(Entry("fails", Box, place), Entry("gone", new TargetIdentity("s", "missing", "c"), place))
        );
        Assert(map.Diagnostics.Rows.Count == 2 && box.X == 1, "Both failures are reported and leave the object");
        foreach (var row in map.Diagnostics.Rows)
            Assert(
                row.ModIdentifier == LayeredMap.Underlying && row.ReportTo != "mod author",
                "The failure belongs to the underlying mod and doesn't ask to contact its author"
            );
        Assert(
            map.Session.Edit(Box, null, false).Applied && box.X == 1 && map.MapEditor.Save() == null,
            "The object can be edited and saved from its unpatched state"
        );
        Assert(
            map.Session.Remove(Box).Applied && box.X == 1 && box.Active,
            "Remove modification returns to the unpatched state"
        );
        map.Repeat();
        Assert(box.X == 10, "A reload tries the modification again");

        var play = new TestDiagnostics();
        var (played, _) = UnderlyingModTests.BoxScene();
        new PatchRuntime(new PatchEngine(played), play, "0.6.0", "game").ApplyLoaded(
            new[]
            {
                LoadedMod.Read(
                    LayeredMap.Underlying,
                    LayeredMap.Info("Base map", LayeredMap.Patcher),
                    Doc(Entry("gone", new TargetIdentity("s", "missing", "c"), place))
                ),
            },
            null
        );
        Assert(play.Rows.Single().ReportTo == "mod author", "The game still asks to contact the author");
    }

    static void AnUnverifiedRestorationBlocksOnlyItsObject()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        scene.FailingTarget = box;
        scene.FailRestore = true;
        var map = new LayeredMap(scene, Doc(Entry("fails", Box, "\"active\":false")));
        scene.FailingTarget = null;
        scene.FailRestore = false;
        var other = new TargetIdentity("s", "q", "c");
        Assert(
            map.Session.Edit(Box, null, true).Failure == FailureKind.Blocked
                && map.Session.Edit(other, null, false).Applied
                && map.MapEditor.Save() == null,
            "Only the object with the unverified restoration is blocked"
        );
    }

    static void ANewGameStartKeepsTheUnderlyingSpawnPoint()
    {
        var world = new FakeSpawnWorld();
        var spawn = new FakeSpawn();
        world.Objects[Alarka.Path] = new List<object> { spawn };
        static string Place(double x) =>
            "\"placement\":{\"mode\":\"fixed\",\"position\":["
            + UnderlyingModTests.Text(x)
            + ",650,-3100],\"rotation\":[0,0,0,1]}";
        var underlying = Doc(Entry("spawn", Alarka, Place(5000)));
        var edited = Doc(Entry("spawn", Alarka, Place(6000)));
        var map = new LayeredMap(
            new SpawnPointScene(world, Capability.Unchecked),
            underlying,
            edited,
            beforeLoad: runtime =>
            {
                runtime.BeforeNewGameStart(
                    underlying,
                    new PatchSource(LayeredMap.Underlying, "Base map", "1.0.0", underlying: true)
                );
                runtime.BeforeNewGameStart(edited, new PatchSource(LayeredMap.Edited, "Edited map", "1.0.0"));
            }
        );
        Assert(Near(spawn.Position, new[] { 5000.0, 650, -3100 }), "The edited mod's spawn point is in place");
        Assert(
            map.Session.Remove(Alarka).Applied && Near(spawn.Position, new[] { 4000.0, 650, -3100 }),
            "Remove modification returns to the underlying mod's spawn point"
        );

        world.DriftOnPlacement = true;
        var diagnostics = new TestDiagnostics();
        new PatchRuntime(
            new PatchEngine(new SpawnPointScene(world, Capability.Unchecked)),
            diagnostics,
            "0.6.0",
            "game"
        ).BeforeNewGameStart(
            Doc(Entry("spawn", Alarka, Place(7000))),
            new PatchSource(LayeredMap.Underlying, "Base map", "1.0.0", "Base author", underlying: true)
        );
        Assert(
            diagnostics.Rows.Single() is { ModIdentifier: LayeredMap.Underlying, ReportTo: not "mod author" },
            "A failure before the new game starts doesn't ask to contact the author either"
        );
    }
}
