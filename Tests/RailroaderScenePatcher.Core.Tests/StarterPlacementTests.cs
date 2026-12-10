// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class StarterPlacementTests {
    sealed class Marker { public string Name; public override string ToString() => Name; }
    static readonly Marker Wreck = new Marker { Name = "starter-ewh-wreck" }, Shed = new Marker { Name = "starter-ewh-shed1" },
        Hopper = new Marker { Name = "starter-ewh-int2" }, Retired = new Marker { Name = "starter-old" }, Sign = new Marker { Name = "Whistle Sign" };
    static StarterSetups Setups() => new StarterSetups(new[] {
        new StarterCarPlacement("ewh-steam", true, 0, 3, Wreck, new[] { "rr/ls-262-g16" }, true),
        new StarterCarPlacement("ewh-steam", true, 1, 3, Shed, new[] { "rr/ls-460-t17" }, false),
        new StarterCarPlacement("ewh-steam", true, 2, 3, Hopper, new[] { "rr/gb-gondola3", "rr/gb-gondola02" }, false),
        new StarterCarPlacement("old-setup", false, 0, 2, Retired, new[] { "rr/ne-caboose01" }, false),
        new StarterCarPlacement("old-setup", false, 1, 2, Shed, new[] { "rr/xm-boxcar05" }, true),
    });

    sealed class SetupScene : FakeInspectionScene {
        public readonly List<(Marker Marker, bool Enabled, string Segment, bool? Resolves)> Markers = new List<(Marker, bool, string, bool?)>();
        public StarterSetups Setups;
        public override IEnumerable<SceneObservation> Discover() {
            foreach (var (marker, enabled, segment, resolves) in Markers) {
                var family = Setups.Family(marker, "Generic track marker");
                if (family == null) continue;
                var starter = family == StarterPlacements.Family;
                var bindings = new List<string> { "Marker ID=" + marker.Name + "; type=Generic", "Marker segment=" + segment + "; end=b; distance=45" };
                var reading = Setups.Reading(marker, "Generic", false);
                bindings.AddRange(reading.Readers);
                var problem = BindingRules.Problem(reading.Need, enabled, "Marker", segment, resolves);
                var lines = new List<string>(); if (problem != null) lines.Add(problem); if (reading.Note != null) lines.Add(reading.Note);
                var defects = BindingRules.Problems(enabled, lines.Where(l => !BindingRules.IsNote(l)), reading.Need == BindingNeed.ReadAnyway ? lines.Where(l => !BindingRules.IsNote(l)) : new string[0]);
                yield return new SceneObservation(marker, new TargetIdentity("level4", "Setups/Starter Equipment Setup/" + marker.Name, "Track.TrackMarker", starter ? null : "track-marker-v1"), family, enabled,
                    new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, BindingLines.Of(bindings), new string[0], defects,
                    starter ? StarterPlacements.Operations : "Track binding", new SceneObservationDetails { Enabled = enabled, Notes = lines.Where(BindingRules.IsNote).ToArray() });
            }
        }
    }
    static SceneInventory Refresh(StarterSetups setups, params (Marker Marker, bool Enabled, string Segment, bool? Resolves)[] rows) {
        var scene = new SetupScene { Setups = setups }; scene.Markers.AddRange(rows);
        var inv = new SceneInventory(scene); inv.Refresh(); return inv;
    }

    internal static void Run() {
        FamilyFollowsTheActiveSetups();
        ReadersNameEverySetupAndPlacement();
        UsedBindingsAreReadWhateverTheActivity();
        FocusGoesToTheTrackPoint();
        TheOutlinerListsUsedMarkersOnce();
        EditsOutsideTheWorkflowSayWhy();
        ActiveAndInactiveReadingsAndUnreadableSetups();
    }

    static void ActiveAndInactiveReadingsAndUnreadableSetups() {
        var setups = Setups();
        var reading = setups.Reading(Shed, "Generic", false);
        Check(reading.Need == BindingNeed.ReadAnyway && reading.Note == null && reading.Readers.Count == 1 && reading.Readers[0].Contains("ewh-steam"), "Reading takes only active setup");
        foreach (var enabled in new[] { true, false }) {
            foreach (var (segment, resolves, count) in new[] { ("", false, 1), ("Sgone", false, 1), ("S1", true, 0) }) {
                var entry = Refresh(setups, (Shed, enabled, segment, resolves)).Entries.Single();
                Check(entry.Family == StarterPlacements.Family && entry.Problems.Count == count, $"Binding '{segment}', enabled {enabled}");
            }
        }
        var other = setups.Reading(Retired, "Generic", false);
        Check(other.Need == BindingNeed.Optional && other.Readers.Count == 0, "Inactive-only marker reads as ordinary");

        var unreadable = StarterSetups.Unreadable("placements unavailable");
        Check(unreadable.Error == "placements unavailable" && unreadable.Use(Wreck) == StarterUse.None
            && unreadable.Family(Wreck, "Generic track marker") == "Generic track marker" && BindingRules.IsNote(StarterPlacements.Unreadable("x")),
            "Unreadable setups keep markers in own family with note");
        var inventory = Refresh(unreadable, (Wreck, false, "", false), (Sign, true, "S2", true));
        Check(inventory.Entries.All(e => e.Family == "Generic track marker" && e.Problems.Count == 0 && e.Notes.Count == 1)
            && new StarterSetups(null).Error == null && new StarterSetups(null).Reading(Wreck, "Generic", false).Note == null,
            "Unreadable setups attach notes while readable setups add none");
    }

    static void TheOutlinerListsUsedMarkersOnce() {
        var inventory = Refresh(Setups(), (Wreck, true, "Stky030z8", true), (Shed, false, "", false), (Hopper, false, "Sgone", false), (Retired, true, "S1", true), (Sign, true, "S2", true));
        var problems = InventoryPresentationState.Rows(inventory, "", OutlinerFilter.Problems, null).Select(InventoryPresentationState.Name).ToArray();
        var wreck = inventory.Entries.Single(e => ReferenceEquals(e.Handle, Wreck));
        Check(!inventory.Entries.Any(e => ReferenceEquals(e.Handle, Retired)) && !inventory.Search("starter-old").Any()
            && problems.SequenceEqual(new[] { "starter-ewh-shed1", "starter-ewh-int2" })
            && wreck.InspectionOnly == null && wreck.Problems.Count == 0 && wreck.Bindings.Any(b => b.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal)),
            "Outliner excludes unused markers, filters disabled broken used markers, and lists valid used markers as editable");
    }

    static void EditsOutsideTheWorkflowSayWhy() {
        var edits = SupportedEdits.Of(EditEntries.Of(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations));
        Check(new[] { SupportedEdits.NumericMode, SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode }.All(mode => SupportedEdits.ModeBlock(edits, mode, false) == null),
            "Every placement mode is open for starter placement markers");
    }

    static void UsedBindingsAreReadWhateverTheActivity() {
        var setups = Setups();
        var cases = new[] {
            (Wreck, true, "", false, 1), (Wreck, false, "", false, 1), (Shed, true, "Sgone", false, 1), (Shed, false, "Sgone", false, 1),
            (Hopper, true, "Stky030z8", true, 0), (Hopper, false, "Stky030z8", true, 0), (Sign, false, "Sgone", false, 0), (Sign, true, "Sgone", false, 1),
        };
        foreach (var (marker, enabled, segment, resolves, expected) in cases) {
            var need = BindingRules.Need("Generic", false, setups.Use(marker) == StarterUse.Used);
            var problem = BindingRules.Problem(need, enabled, "Marker", segment, resolves);
            var all = problem == null ? new string[0] : new[] { problem };
            Check(BindingRules.Problems(enabled, all, need == BindingNeed.ReadAnyway ? all : new string[0]).Count == expected, $"Problems for {marker}");
        }
    }

    static void FocusGoesToTheTrackPoint() {
        var objectPos = new double[] { 12450.2, 560.5, 4700.1 }; var trackPoint = new double[] { 13036.9, 563.6, 4402.8 };
        Check(FocusTarget.Point(StarterPlacements.Family, objectPos, new[] { trackPoint }, out var refusal).SequenceEqual(trackPoint) && refusal == null
            && FocusTarget.Point(StarterPlacements.Family, objectPos, new double[0][], out refusal) == null && refusal == StarterPlacements.NoTrackPoint
            && FocusTarget.Point(StarterPlacements.Family, objectPos, null, out refusal) == null && refusal == StarterPlacements.NoTrackPoint
            && FocusTarget.Point("Generic track marker", objectPos, new[] { trackPoint }, out refusal).SequenceEqual(objectPos) && refusal == null
            && EditReasons.Focus(true, StarterPlacements.NoTrackPoint) == StarterPlacements.NoTrackPoint
            && EditReasons.Focus(true, null) == null && EditReasons.Focus(false, null) != null,
            "Focus targets track point for starter markers, object position otherwise, and disables without target");
    }

    static void ReadersNameEverySetupAndPlacement() {
        var setups = Setups();
        Check(setups.Readers(Wreck).Single().Contains("ewh-steam") && setups.Readers(Wreck).Single().Contains("rr/ls-262-g16")
            && setups.Readers(Hopper).Single().Contains("rr/gb-gondola3") && setups.Readers(Hopper).Single().Contains("rr/gb-gondola02")
            && setups.Readers(Shed).Single().Contains("ewh-steam") && !setups.Readers(Shed).Single().Contains("old-setup")
            && setups.Readers(Retired).Count == 0 && setups.Readers(Sign).Count == 0,
            "Readers include only active setups and all their cars");
        var two = new StarterSetups(new[] {
            new StarterCarPlacement("ewh-steam", true, 0, 1, Wreck, new[] { "rr/ls-262-g16" }, true),
            new StarterCarPlacement("ewh-diesel", true, 4, 5, Wreck, new string[0], false),
        });
        var twoReaders = two.Readers(Wreck);
        Check(twoReaders.Count == 2 && twoReaders[0].Contains("ewh-steam") && twoReaders[1].Contains("ewh-diesel"), "Active readers listed in order");
    }

    static void FamilyFollowsTheActiveSetups() {
        var setups = Setups();
        foreach (var used in new[] { Wreck, Shed, Hopper })
            Check(setups.Use(used) == StarterUse.Used && setups.Family(used, "Generic track marker") == StarterPlacements.Family, "Active setup marker gets Starter family");
        var cases = new[] {
            (setups, Retired, false, (StarterUse?)StarterUse.Unused, (string)null), (setups, Sign, false, (StarterUse?)StarterUse.None, "Generic track marker"),
            (setups, Retired, true, null, (string)null), (setups, Sign, true, null, (string)null),
            (setups, Wreck, true, null, StarterPlacements.Family), (StarterSetups.Unreadable("x"), Sign, true, null, "Generic track marker"),
        };
        foreach (var (s, marker, shares, use, family) in cases) {
            if (use != null) Check(s.Use(marker) == use.Value, "Use matches");
            Check(s.Family(marker, "Generic track marker", sharesSetupHolder: shares) == family, "Family matches");
        }
    }
}
