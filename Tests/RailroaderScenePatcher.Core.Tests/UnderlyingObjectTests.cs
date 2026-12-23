// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

static class UnderlyingObjectTests
{
    const string Station = ModObjectTests.Station,
        Dillsboro = "World/Large Scenery/Dillsboro/Dillsboro Station",
        Build = "v1:4:station-build";
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        Theirs =  { 4493, 12, 5415 },
        Ours =  { 4520, 12, 5390 },
        Third =  { 2084, 12, -288 };
    static readonly string Copy = ModObjects.Path(Station, LayeredMap.Underlying, "mod-object-station"),
        Mask = ModObjects.Path("World/Large Scenery/Alarka Jct/Mask", LayeredMap.Underlying, "mod-object-mask");

    static string Made(string key, string path, TargetIdentity source, string? build = null)
    {
        var from = JObject.Parse(LayeredMap.TargetJson(source));
        if (build != null)
            from["build"] = build;
        return "\""
            + key
            + "\":{\"target\":"
            + LayeredMap.TargetJson(ModObjectTests.Id(path))
            + ",\"source\":"
            + from.ToString(Newtonsoft.Json.Formatting.None)
            + ",\"placement\":"
            + FixedPlacement(Theirs, "[0,0,0,1]")
            + ",\"dependsOn\":[]}";
    }

    static string StationCopy => Doc(Made("mod-object-station", Copy, ModObjectTests.Id(Station)));

    public static void Run()
    {
        ACopyIsEditedOverHowTheUnderlyingModCreatesIt();
        ACopyIsNotTheEditedModsToRemove();
        APartOfACopyIsEditedOverTheCopy();
        DuplicatingACopyStartsFromItsOwnSource();
        DuplicatingACopyKeepsTheRecordedBuild();
        DetectionAdditionsStayWithTheirMod();
        AnObjectThatTheUnderlyingModDisablesUnderATrackGroupStaysDisabled();
        Console.WriteLine("PASS: mod objects of underlying mods");
    }

    static void ACopyIsEditedOverHowTheUnderlyingModCreatesIt()
    {
        using var world = new ModObjectTests.Loaded();
        var map = new LayeredMap(world.Scene, StationCopy);
        double[] At() => world.At(NotNull(world.At(Copy)));
        var target = ModObjectTests.Id(Copy);
        Assert(Near(At(), Theirs) && map.Session.Edit(target, new Placement(Ours, Upright), null).Applied, "It moves");
        Assert(
            Near(At(), Ours) && map.Entry(target) is { } entry && entry["source"] == null,
            "The edited file stores the placement without a source"
        );
        map.MapEditor.Undo();
        Assert(Near(At(), Theirs) && map.Entries.Count == 0, "Undo returns to the underlying mod's placement");
        map.MapEditor.Redo();
        Assert(map.MapEditor.Save() == null, "Save succeeds");
        map.Repeat();
        Assert(Near(At(), Ours) && world.Builder.Builds == 1, "A repeated load pass keeps the edit and the object");
        Assert(
            map.Session.Remove(target).Applied && Near(At(), Theirs) && map.Entries.Count == 0,
            "Remove modification returns to how the underlying mod creates it"
        );
    }

    static void ACopyIsNotTheEditedModsToRemove()
    {
        using var world = new ModObjectTests.Loaded();
        var map = new LayeredMap(world.Scene, StationCopy);
        var target = ModObjectTests.Id(Copy);
        Assert(
            !map.Session.IsModObject(target) && map.Session.CreatedBy(target)?.Identifier == LayeredMap.Underlying,
            "The underlying mod creates the object"
        );
        Assert(map.Session.CreatedBy(ModObjectTests.Id(Station)) == null, "An object of the map has no creating mod");
        var refused = map.Session.Remove(target);
        Assert(
            !refused.Applied && world.At(Copy) != null && map.Entries.Count == 0,
            "The object stays without a modification of the edited mod"
        );
    }

    static void APartOfACopyIsEditedOverTheCopy()
    {
        using var world = new ModObjectTests.Loaded();
        var map = new LayeredMap(world.Scene, StationCopy);
        var made = NotNull(world.At(Copy));
        world.World.PartsAt[Copy + "/Mask"] = new List<object> { made.Parts[0] };
        var part = ModObjectTests.PartId(Copy + "/Mask");
        Assert(map.Session.Edit(part, null, false).Applied && !made.Parts[0].Active, "A part of the copy is edited");
        Assert(
            map.Session.Remove(part).Applied && made.Parts[0].Active && world.At(Copy) == made,
            "Removal returns the part and leaves the copy"
        );
    }

    static void DuplicatingACopyStartsFromItsOwnSource()
    {
        using var world = new ModObjectTests.Loaded();
        var map = new LayeredMap(
            world.Scene,
            Doc(Made("mod-object-mask", Mask, ModObjectTests.PartId(ModObjectTests.Part)))
        );
        var target = ModObjectTests.Id(Mask);
        Assert(
            map.Session.DuplicateSource(target)?.Path == ModObjectTests.Part
                && map.Session.DuplicateSource(target)?.Structure == ChildObjects.Structure,
            "The source is the one that the underlying modification names"
        );
        var placed = map.Session.PlaceModObject(target, new Placement(Third, Upright));
        Assert(placed.Applied, "The copy is duplicated: " + placed.Error);
        var source = NotNull(map.Entry(NotNull(placed.Target))?["source"]);
        Assert(
            (string?)source["path"] == ModObjectTests.Part
                && (string?)source["structure"] == ChildObjects.Structure
                && placed.Target?.Path.Contains("b:edited") == true
                && ((JArray?)map.Entry(NotNull(placed.Target))?["dependsOn"])?.Count == 0,
            "The edited mod's own copy stores the same source"
        );
        Assert(
            map.Session.IsModObject(placed.Target) && map.Session.CreatedBy(placed.Target) == null,
            "The new copy belongs to the edited mod"
        );
        Assert(
            map.Session.Remove(NotNull(placed.Target)).Applied && world.At(Mask) != null,
            "Removing it leaves the underlying mod's copy"
        );
    }

    static void AnObjectThatTheUnderlyingModDisablesUnderATrackGroupStaysDisabled()
    {
        var (_, sign, _, scene) = GroupActivityTests.Setup();
        var map = new LayeredMap(
            scene,
            Doc(
                "\"off\":{\"target\":"
                    + LayeredMap.TargetJson(GroupActivityTests.Sign)
                    + ",\"active\":false,\"dependsOn\":[]}"
            )
        );
        Assert(!sign.Active, "The underlying mod disables the object");
        var refused = map.Session.Edit(GroupActivityTests.Sign, null, true);
        Assert(
            !refused.Applied && !sign.Active && map.Entries.Count == 0,
            "The edited mod can't enable it: " + refused.Error
        );
    }

    static void DetectionAdditionsStayWithTheirMod()
    {
        using var f = new CoverageKit.Fixture();
        var map = new LayeredMap(f.Scene, Doc(CoverageKit.Add("adds", CoverageKit.Tracks("siding", "Sspur"))));
        int Added(string owner) => f.Crossing.Circuits.Count(c => c.Addition?.Owner == owner);
        var underlying = f.Crossing.Circuits.Single(c => c.Addition != null);
        Assert(
            !map.Session.DeleteDetection(CoverageKit.Crossing, "siding").Applied
                && Added(LayeredMap.Underlying) == 1
                && map.Entries.Count == 0,
            "The edited mod can't delete the underlying mod's addition"
        );
        Assert(
            map.Session.AddDetection(CoverageKit.Crossing, "siding", CoverageKit.Extra("Snew")).Applied
                && Added(LayeredMap.Underlying) == 1
                && Added(LayeredMap.Edited) == 1,
            "An addition with the same ID stands beside it"
        );
        var stored = NotNull(map.Entry(CoverageKit.Crossing)?["relationships"]?["crossingCoverage"]);
        Assert(
            ((JObject)NotNull(stored["additions"])).Count == 1
                && (string?)stored["additions"]?["siding"]?["island"]?["from"]?["segment"] == "Snew",
            "The edited file stores its own addition only"
        );
        Assert(map.MapEditor.Save() == null, "Save succeeds");
        map.Repeat();
        Assert(
            Added(LayeredMap.Underlying) == 1 && Added(LayeredMap.Edited) == 1,
            "A repeated load pass keeps both additions"
        );
        Assert(
            map.Session.DeleteDetection(CoverageKit.Crossing, "siding").Applied
                && f.Crossing.Circuits.Single(c => c.Addition != null) == underlying
                && map.Entries.Count == 0,
            "Deleting its own addition leaves the underlying mod's"
        );
    }

    static void DuplicatingACopyKeepsTheRecordedBuild()
    {
        using var world = new ModObjectSourceTests.World((Dillsboro, 1000, Build));
        var map = new LayeredMap(world.Scene, Doc(Made("mod-object-station", Copy, ModObjectTests.Id(Station), Build)));
        var placed = map.Session.PlaceModObject(ModObjectTests.Id(Copy), new Placement(Third, Upright));
        Assert(placed.Applied, "A copy built from an identical object is duplicated: " + placed.Error);
        var source = NotNull(map.Entry(NotNull(placed.Target))?["source"]);
        Assert(
            (string?)source["path"] == Station && (string?)source["build"] == Build,
            "The edited mod's own copy stores the original source and its build"
        );
    }
}
