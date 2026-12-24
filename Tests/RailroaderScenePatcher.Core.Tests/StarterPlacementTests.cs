// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class StarterPlacementTests
{
    sealed class Marker
    {
        public required string Name;

        public override string ToString() => Name;
    }

    static readonly Marker Wreck = new Marker { Name = "starter-ewh-wreck" },
        Shed = new Marker { Name = "starter-ewh-shed1" },
        Hopper = new Marker { Name = "starter-ewh-int2" },
        Retired = new Marker { Name = "starter-old" },
        Sign = new Marker { Name = "Whistle Sign" };
    static readonly string[] WreckCars =  { "rr/ls-262-g16" },
        ShedCars =  { "rr/ls-460-t17" },
        HopperCars =  { "rr/gb-gondola3", "rr/gb-gondola02" },
        RetiredCars =  { "rr/ne-caboose01" },
        RetiredShedCars =  { "rr/xm-boxcar05" };

    static readonly double[] SegmentLength = { 100 };

    static StarterSetups Setups() =>
        new StarterSetups(
            new[]
            {
                new StarterCarPlacement("ewh-steam", true, 0, 3, Wreck, WreckCars, true),
                new StarterCarPlacement("ewh-steam", true, 1, 3, Shed, ShedCars, false),
                new StarterCarPlacement("ewh-steam", true, 2, 3, Hopper, HopperCars, false),
                new StarterCarPlacement("old-setup", false, 0, 2, Retired, RetiredCars, false),
                new StarterCarPlacement("old-setup", false, 1, 2, Shed, RetiredShedCars, true),
            }
        );

    sealed class SetupScene : FakeInspectionScene
    {
        public readonly List<(Marker Marker, bool Enabled, string Segment, bool? Resolves)> Markers =
            new List<(Marker, bool, string, bool?)>();
        public required StarterSetups Setups;

        public override IEnumerable<SceneObservation> Discover()
        {
            foreach (var (marker, enabled, segment, resolves) in Markers)
            {
                var family = Setups.Family(marker, FamilyId.TrackMarker);
                if (family == FamilyId.None)
                    continue;
                var starter = family == FamilyId.StarterPlacement;
                var bindings = new List<string>
                {
                    "Marker ID=" + marker.Name + "; type=Generic",
                    "Marker segment=" + segment + "; end=b; distance=45",
                };
                var reading = Setups.Reading(marker, "Generic", false);
                var problem = BindingRules.Problem(
                    reading.Need,
                    enabled,
                    "Marker",
                    new TrackReading(
                        new TrackLocation(segment, "b", 45),
                        resolves == null ? null
                            : resolves.Value ? SegmentLength
                            : Array.Empty<double>(),
                        TrackMargin.Game
                    )
                );
                var defects = problem == null ? Array.Empty<string>() : new[] { problem };
                yield return new SceneObservation(
                    marker,
                    new TargetIdentity(
                        "level4",
                        "Setups/Starter Equipment Setup/" + marker.Name,
                        "Track.TrackMarker",
                        starter ? null : "track-marker-v1"
                    ),
                    family,
                    enabled,
                    new double[] { 1, 2, 3 },
                    new double[] { 0, 0, 0, 1 },
                    BindingLines.Of(bindings),
                    Array.Empty<string>(),
                    defects,
                    starter ? StarterPlacements.Operations : "Track binding",
                    new SceneObservationDetails
                    {
                        Enabled = enabled,
                        Notes = reading.Note == null ? Array.Empty<string>() : new[] { reading.Note },
                        SetupReaders = reading.Readers,
                    }
                );
            }
        }
    }

    static SceneInventory Refresh(
        StarterSetups setups,
        params (Marker Marker, bool Enabled, string Segment, bool? Resolves)[] rows
    )
    {
        var scene = new SetupScene { Setups = setups };
        scene.Markers.AddRange(rows);
        var inv = new SceneInventory(scene);
        inv.Refresh();
        return inv;
    }

    internal static void Run()
    {
        FamilyFollowsTheActiveSetups();
        ReadersNameEverySetupAndPlacement();
        TheInventoryListsUsedMarkersOnce();
        ActiveAndInactiveReadingsAndUnreadableSetups();
    }

    static void ActiveAndInactiveReadingsAndUnreadableSetups()
    {
        var setups = Setups();
        var reading = setups.Reading(Shed, "Generic", false);
        Check(
            reading.Need == BindingNeed.ReadAnyway
                && reading.Note == null
                && reading.Readers.Count == 1
                && reading.Readers[0].Setup == "ewh-steam",
            "Reading takes only active setup"
        );
        var other = setups.Reading(Retired, "Generic", false);
        Check(other.Need == BindingNeed.Optional && other.Readers.Count == 0, "Inactive-only marker reads as ordinary");

        var unreadable = StarterSetups.Unreadable("placements unavailable");
        Check(
            unreadable.Error == "placements unavailable"
                && unreadable.Use(Wreck) == StarterUse.None
                && unreadable.Family(Wreck, FamilyId.TrackMarker) == FamilyId.TrackMarker,
            "Unreadable setups keep markers in own family"
        );
        var inventory = Refresh(unreadable, (Wreck, false, "", false), (Sign, true, "S2", true));
        Check(
            inventory.Entries.Count == 2
                && inventory.Entries.All(e => e.FamilyId == FamilyId.TrackMarker)
                && new StarterSetups(null).Error == null
                && new StarterSetups(null).Reading(Wreck, "Generic", false).Note == null,
            "Unreadable setups list markers in their own family while readable setups add no note"
        );
    }

    static void TheInventoryListsUsedMarkersOnce()
    {
        var inventory = Refresh(
            Setups(),
            (Wreck, true, "Stky030z8", true),
            (Shed, false, "", false),
            (Hopper, false, "Sgone", false),
            (Retired, true, "S1", true),
            (Sign, true, "S2", true)
        );
        var wreck = inventory.Entries.Single(e => ReferenceEquals(e.Handle, Wreck));
        Check(
            !inventory.Entries.Any(e => ReferenceEquals(e.Handle, Retired))
                && !inventory.Search("starter-old").Any()
                && inventory.Entries.Count(e => e.FamilyId == FamilyId.StarterPlacement) == 3
                && wreck.InspectionOnly == null
                && wreck.SetupReaders.Count == 1,
            "Inventory excludes unused markers and lists each used marker once as editable"
        );
    }

    static void ReadersNameEverySetupAndPlacement()
    {
        var setups = Setups();
        Check(
            setups.Readers(Wreck).Single().Setup == "ewh-steam"
                && setups.Readers(Wreck).Single().Cars.Contains("rr/ls-262-g16")
                && setups.Readers(Hopper).Single().Cars.Contains("rr/gb-gondola3")
                && setups.Readers(Hopper).Single().Cars.Contains("rr/gb-gondola02")
                && setups.Readers(Shed).Single().Setup == "ewh-steam"
                && setups.Readers(Retired).Count == 0
                && setups.Readers(Sign).Count == 0,
            "Readers include only active setups and all their cars"
        );
        var two = new StarterSetups(
            new[]
            {
                new StarterCarPlacement("ewh-steam", true, 0, 1, Wreck, WreckCars, true),
                new StarterCarPlacement("ewh-diesel", true, 4, 5, Wreck, Array.Empty<string>(), false),
            }
        );
        var twoReaders = two.Readers(Wreck);
        Check(
            twoReaders.Count == 2 && twoReaders[0].Setup == "ewh-steam" && twoReaders[1].Setup == "ewh-diesel",
            "Active readers listed in order"
        );
    }

    static void FamilyFollowsTheActiveSetups()
    {
        var setups = Setups();
        foreach (var used in new[] { Wreck, Shed, Hopper })
            Check(
                setups.Use(used) == StarterUse.Used
                    && setups.Family(used, FamilyId.TrackMarker) == FamilyId.StarterPlacement,
                "Active setup marker gets Starter family"
            );
        var cases = new[]
        {
            (setups, Retired, false, (StarterUse?)StarterUse.Unused, FamilyId.None),
            (setups, Sign, false, (StarterUse?)StarterUse.None, FamilyId.TrackMarker),
            (setups, Retired, true, null, FamilyId.None),
            (setups, Sign, true, null, FamilyId.None),
            (setups, Wreck, true, null, FamilyId.StarterPlacement),
            (StarterSetups.Unreadable("x"), Sign, true, null, FamilyId.TrackMarker),
        };
        foreach (var (s, marker, shares, use, family) in cases)
        {
            if (use != null)
                Check(s.Use(marker) == use.Value, "Use matches");
            Check(s.Family(marker, FamilyId.TrackMarker, sharesSetupHolder: shares) == family, "Family matches");
        }
    }
}
