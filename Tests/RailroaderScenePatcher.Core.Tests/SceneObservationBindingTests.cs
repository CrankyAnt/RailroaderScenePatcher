// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneObservationBindingTests {
    const string Reader = StarterPlacements.ReaderPrefix + "ewh-steam, car placement 1 of 2: cars rr/a; wreck: no";
    static readonly ObservedBinding MarkerId = SceneObservation.MarkerIdBinding("M1", "Milepost"),
        MarkerSegment = ObservedBinding.Of("Marker", ("segment", "S1"), ("end", "a"), ("distance", "3")),
        Relative = ObservedBinding.Of("Track-relative", ("targetTransform", "None")), Milepost = ObservedBinding.Of("Milepost", ("prefix", "MP"));

    internal static void Run() {
        InventoryOrderAndKindsAreKept();
        WreckEligibilityReadsTheClassifiedReaders();
        Console.WriteLine("PASS: scene observation binding lines");
    }

    static void InventoryOrderAndKindsAreKept() {
        var observed = new SceneObservation(new object(), new TargetIdentity("scene", "World/Marker", "Track.TrackMarker", "track-marker"), "Track marker", true,
            new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, new[] { Relative, Milepost }, Array.Empty<string>(), Array.Empty<string>(), "ops",
            new SceneObservationDetails { MarkerBindings = new[] { MarkerId, MarkerSegment }, MarkerNote = "unbound", SetupReaders = new[] { Reader }, MarkerId = "M1" });
        Check(observed.Bindings.SequenceEqual(new[] { "Marker ID=M1; type=Milepost", "Marker segment=S1; end=a; distance=3", "Marker binding note: unbound", Reader,
            "Track-relative targetTransform=None", "Milepost prefix=MP" }), "Bindings keep the inventory order");
        Check(observed.MarkerId == "M1", "Marker ID is the observed one");
        Check(observed.MarkerNote == "unbound" && observed.MarkerBindings.Take(2).SequenceEqual(new[] { MarkerId, MarkerSegment })
            && observed.MarkerBindings[2].Caption == ObservedBinding.MarkerNoteCaption && observed.MarkerBindings[2].Text == "unbound", "Marker binding lines end with the note");
        Check(observed.SetupReaders.SequenceEqual(new[] { Reader }), "Setup reader lines");
        Check(observed.OtherBindings.SequenceEqual(new[] { Relative, Milepost }), "Observed binding lines leave out marker and reader lines");
    }

    static void WreckEligibilityReadsTheClassifiedReaders() {
        var identity = new TargetIdentity("scene", "World/Starter", "Track.TrackMarker", StarterPlacementScene.Structure);
        foreach (var (count, expected) in new[] { (0, RefusalCode.NoReader), (1, RefusalCode.None), (3, RefusalCode.SeveralReaders) }) {
            var readers = Enumerable.Range(1, count).Select(n => StarterPlacements.ReaderPrefix + "setup-" + n + ", car placement 1 of 1: cars rr/a; wreck: no").ToArray();
            foreach (var (form, flat, details, order, others) in new (string, IEnumerable<ObservedBinding>, SceneObservationDetails, string[], ObservedBinding[])[] {
                ("typed", new[] { Relative }, new SceneObservationDetails { MarkerBindings = new[] { MarkerId }, SetupReaders = readers },
                    new[] { MarkerId.Line }.Concat(readers).Concat(new[] { Relative.Line }).ToArray(), new[] { Relative }),
                ("single-use typed", new SingleUse<ObservedBinding>(new[] { Relative, Milepost }),
                    new SceneObservationDetails { MarkerBindings = new SingleUse<ObservedBinding>(new[] { MarkerId }), SetupReaders = new SingleUse<string>(readers) },
                    new[] { MarkerId.Line }.Concat(readers).Concat(new[] { Relative.Line, Milepost.Line }).ToArray(), new[] { Relative, Milepost }) }) {
                var row = count + " readers, " + form + " input";
                var starter = new SceneObservation(new object(), identity, StarterPlacements.Family, true, new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, flat,
                    Array.Empty<string>(), Array.Empty<string>(), StarterPlacements.Operations, details);
                Check(starter.SetupReaders.SequenceEqual(readers), row + ": setup readers");
                Check(starter.MarkerBindings.SequenceEqual(new[] { MarkerId }), row + ": marker binding lines");
                Check(starter.OtherBindings.SequenceEqual(others), row + ": other binding lines");
                Check(starter.Bindings.SequenceEqual(order), row + ": flattened order");
                Check(SupportedEdits.Of(starter).Single(e => e.Key == SupportedEdits.Wreck).Code == expected, row + ": wreck eligibility");
                Check(StarterPlacements.WreckRefusal(null, starter.SetupReaders)?.Code == (expected == RefusalCode.None ? null : expected), row + ": guided and readback reason");
            }
        }
    }

    sealed class SingleUse<T>(IEnumerable<T> lines) : IEnumerable<T> {
        bool used;
        public IEnumerator<T> GetEnumerator() {
            if (used) throw new InvalidOperationException("a single-use binding sequence was enumerated twice");
            used = true;
            return lines.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
