// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneObservationBindingTests {
    const string MarkerId = "Marker ID=M1; type=Milepost", MarkerSegment = "Marker segment=S1; end=a; distance=3", MarkerNote = "Marker binding note: unbound",
        Reader = StarterPlacements.ReaderPrefix + "ewh-steam, car placement 1 of 2: cars rr/a; wreck: no",
        Relative = "Track-relative targetTransform=None", Milepost = "Milepost prefix=MP";

    internal static void Run() {
        InventoryOrderAndKindsAreKept();
        WreckEligibilityReadsTheClassifiedReaders();
        Console.WriteLine("PASS: scene observation binding lines");
    }

    static void InventoryOrderAndKindsAreKept() {
        var observed = new SceneObservation(new object(), new TargetIdentity("scene", "World/Marker", "Track.TrackMarker", "track-marker"), "Track marker", true,
            new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, new[] { Relative, Milepost }, Array.Empty<string>(), Array.Empty<string>(), "ops",
            new SceneObservationDetails { MarkerBindings = new[] { MarkerId, MarkerSegment, MarkerNote }, SetupReaders = new[] { Reader } });
        Check(observed.Bindings.SequenceEqual(new[] { MarkerId, MarkerSegment, MarkerNote, Reader, Relative, Milepost }), "Bindings keep the inventory order");
        Check(observed.MarkerId == "M1", "Marker ID is read from its binding line");
        Check(observed.MarkerBindings.SequenceEqual(new[] { MarkerId, MarkerSegment, MarkerNote }), "Marker binding lines");
        Check(observed.SetupReaders.SequenceEqual(new[] { Reader }), "Setup reader lines");
        Check(observed.OtherBindings.SequenceEqual(new[] { Relative, Milepost }), "Observed binding lines leave out marker and reader lines");
    }

    static void WreckEligibilityReadsTheClassifiedReaders() {
        var identity = new TargetIdentity("scene", "World/Starter", "Track.TrackMarker", StarterPlacementScene.Structure);
        foreach (var (count, expected) in new[] { (0, RefusalCode.NoReader), (1, RefusalCode.None), (3, RefusalCode.SeveralReaders) }) {
            var readers = Enumerable.Range(1, count).Select(n => StarterPlacements.ReaderPrefix + "setup-" + n + ", car placement 1 of 1: cars rr/a; wreck: no").ToArray();
            foreach (var (form, flat, details, order) in new[] {
                ("flat", new[] { MarkerId }.Concat(readers).Concat(new[] { Relative }).ToArray(), new SceneObservationDetails(), new[] { MarkerId }.Concat(readers).Concat(new[] { Relative })),
                ("typed", new[] { Relative }, new SceneObservationDetails { MarkerBindings = new[] { MarkerId }, SetupReaders = readers }, new[] { MarkerId }.Concat(readers).Concat(new[] { Relative })) }) {
                var starter = new SceneObservation(new object(), identity, StarterPlacements.Family, true, new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, flat,
                    Array.Empty<string>(), Array.Empty<string>(), StarterPlacements.Operations, details);
                var row = count + " readers, " + form + " input";
                Check(starter.SetupReaders.SequenceEqual(readers), row + ": setup readers");
                Check(starter.Bindings.SequenceEqual(order), row + ": flattened order");
                Check(SupportedEdits.Of(starter).Single(e => e.Key == SupportedEdits.Wreck).Code == expected, row + ": wreck eligibility");
                Check(StarterPlacements.WreckRefusal(null, starter.SetupReaders)?.Code == (expected == RefusalCode.None ? null : expected), row + ": guided and readback reason");
            }
        }
    }
}
