// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher;
using RailroaderScenePatcher.Core;

static class PadBindingWindowTests {
    static void Check(bool value, string message) { if (!value) throw new Exception("Pad binding window: " + message); }
    internal static void Run() {
        TheWorldMarksTheEndsWhileABindingFieldIsEdited();
        TheDistanceGizmoStandsOnlyOnAnEditablePadsConnectionsTab();
        TheReleaseFillsTheFieldsAndBindsThePadOnce();
        AnEmptyEndTakesEndAOnceTheFieldsAreUsed();
        TheCompletedPadBindingStoresFromEndA();
        AReleaseWhereTheDragBeganBindsNothing();
        Console.WriteLine("PASS: pad binding window rules");
    }
    static void TheWorldMarksTheEndsWhileABindingFieldIsEdited() {
        Check(CommandBand.MarkedEnds(true, false, " S0ys ") == "S0ys", "a focused binding field marks the entered segment");
        Check(CommandBand.MarkedEnds(false, true, "S0ys") == "S0ys", "a distance gizmo drag edits the fields and marks the segment");
        Check(CommandBand.MarkedEnds(false, false, "S0ys") == null, "without an edit nothing is marked");
        Check(CommandBand.MarkedEnds(true, false, "") == null && CommandBand.MarkedEnds(true, false, null) == null, "no segment entered marks nothing");
    }
    static void TheDistanceGizmoStandsOnlyOnAnEditablePadsConnectionsTab() {
        Check(CommandBand.ShowsPadGizmo(true, true, true, false, false), "an editable pad on Connections without a pending choice shows the gizmo");
        Check(!CommandBand.ShowsPadGizmo(false, true, true, false, false), "only a crossing pad");
        Check(!CommandBand.ShowsPadGizmo(true, false, true, false, false), "only on Connections");
        Check(!CommandBand.ShowsPadGizmo(true, true, false, false, false), "only while the pad can be edited");
        Check(!CommandBand.ShowsPadGizmo(true, true, true, true, false), "not while a world choice is pending");
        Check(!CommandBand.ShowsPadGizmo(true, true, true, false, true), "not during a guided task");
    }
    static void TheReleaseFillsTheFieldsAndBindsThePadOnce() {
        var track = new FakeSegmentGeometry(); track.Line("S1", 100, 130.945);
        var start = new TrackLocation("S1", "a", 20);
        var released = PadDistance.At(track, "S1", new double[] { 220.945, 0, 0 });
        var fields = new[] { "S1", "a", "20" };
        var before = new[] { "S1", "a", "20" };
        var bound = new List<string[]>();
        var applied = CommandBand.ReleasePad(fields, before, start, released, () => bound.Add((string[])fields.Clone()));
        Check(applied, "the release binds");
        Check(bound.Count == 1, "the binding is applied once: " + bound.Count);
        Check(bound[0][0] == "S1" && bound[0][1] == "a" && bound[0][2] == "120.945", "the fields hold S1 / a / 120.945 when the binding is applied: " + String.Join(" / ", bound[0]));
        var fromA = new[] { "S1", "b", "100" };
        Check(CommandBand.ReleasePad(fromA, null, start, PadDistance.At(track, "S1", new double[] { 105.5, 0, 0 }), () => bound.Add((string[])fromA.Clone()))
            && bound.Count == 2 && bound[1][1] == "a" && bound[1][2] == "5.5", "a release near end a binds from end a: " + String.Join(" / ", bound[1]));
    }
    static void AnEmptyEndTakesEndAOnceTheFieldsAreUsed() {
        var picked = new[] { "S0ys", "", "" };
        Check(CommandBand.DefaultEnd(picked) && picked[1] == "a" && picked[0] == "S0ys" && picked[2] == "", "a picked segment fills End with a");
        var typed = new[] { "S0", "  ", "12" };
        Check(CommandBand.DefaultEnd(typed) && typed[1] == "a", "a typed segment fills a blank End with a");
        var chosen = new[] { "S0ys", "b", "12" };
        Check(!CommandBand.DefaultEnd(chosen) && chosen[1] == "b", "an End the modder entered stays");
        var untouched = new[] { "", "", "" };
        Check(!CommandBand.DefaultEnd(untouched) && untouched[1] == "", "without a segment nothing is filled");
        Check(!CommandBand.DefaultEnd(null) && !CommandBand.DefaultEnd(new[] { "S1" }), "fields of another shape are left alone");
    }
    static void TheCompletedPadBindingStoresFromEndA() {
        var entered = new TrackLocation("S0ys", "b", 10);
        var stored = CommandBand.StoredBinding(entered, true, 151.936);
        Check(stored.Segment == "S0ys" && stored.End == "a" && Math.Abs(stored.Distance - 141.936) < 0.001, "a pad normalizes End b to End a");
        Check(ReferenceEquals(CommandBand.StoredBinding(entered, false, 151.936), entered), "a marker's binding keeps End b");
        Check(ReferenceEquals(CommandBand.StoredBinding(entered, true, null), entered), "without a loaded segment the entry stays for the edit's own refusal");
        Check(CommandBand.StoredBinding(new TrackLocation("S0ys", "b", 200), true, 151.936).End == "b", "a distance outside the segment stays for its refusal");
        var fromA = new TrackLocation("S0ys", "a", 10);
        Check(ReferenceEquals(CommandBand.StoredBinding(fromA, true, 151.936), fromA), "End a stays as entered");
    }
    static void AReleaseWhereTheDragBeganBindsNothing() {
        var start = new TrackLocation("S1", "a", 20);
        var fields = new[] { "S1", "a", "20.0004" };
        var before = new[] { "S1", "a", "20" };
        var calls = 0;
        Check(!CommandBand.ReleasePad(fields, before, start, new TrackLocation("S1", "a", 20.0004), () => calls++) && calls == 0, "a release at the start binds nothing");
        Check(fields[2] == "20", "the fields return to their values from before the drag: " + fields[2]);
        Check(!CommandBand.ReleasePad(fields, null, start, null, () => calls++) && calls == 0 && fields[2] == "20", "a release without a move binds nothing and keeps the fields");
    }
}
