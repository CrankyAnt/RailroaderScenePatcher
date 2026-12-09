// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneObservationBindingTests {
    const string MarkerId = "Marker ID=M1; type=Milepost", MarkerSegment = "Marker segment=S1; end=a; distance=3", MarkerNote = "Marker binding note: unbound",
        Reader = StarterPlacements.ReaderPrefix + "ewh-steam, car placement 1 of 2: cars rr/a; wreck: no",
        Relative = "Track-relative targetTransform=None", Milepost = "Milepost prefix=MP";

    internal static void Run() {
        InventoryOrderAndKindsAreKept();
        Console.WriteLine("PASS: scene observation binding lines");
    }

    static void InventoryOrderAndKindsAreKept() {
        var observed = new SceneObservation(new object(), new TargetIdentity("scene", "World/Marker", "Track.TrackMarker", "track-marker"), "Track marker", true,
            new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, new[] { MarkerId, MarkerSegment, MarkerNote, Reader, Relative, Milepost },
            Array.Empty<string>(), Array.Empty<string>(), "ops");
        Check(observed.Bindings.SequenceEqual(new[] { MarkerId, MarkerSegment, MarkerNote, Reader, Relative, Milepost }), "Bindings keep the inventory order");
        Check(observed.MarkerId == "M1", "Marker ID is read from its binding line");
        Check(observed.Bindings.Where(line => line.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal)).SequenceEqual(new[] { Reader }), "Setup reader lines");
        Check(observed.Bindings.Where(line => !line.StartsWith("Marker", StringComparison.Ordinal) && !line.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal))
            .SequenceEqual(new[] { Relative, Milepost }), "Observed binding lines leave out marker and reader lines");
    }
}
