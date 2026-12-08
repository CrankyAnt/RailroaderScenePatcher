// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;

static class PadBindingWindowTests {
    internal static void Run() {
        foreach (var (focused, dragging, seg, expected) in new[] {
            (true, false, " S0ys ", "S0ys"), (false, true, "S0ys", "S0ys"),
            (false, false, "S0ys", (string)null), (true, false, "", null), (true, false, (string)null, null)
        }) Check(PadBindingWindow.MarkedEnds(focused, dragging, seg) == expected, "MarkedEnds");

        foreach (var (pad, connections, editable, pending, guided, expected) in new[] {
            (true, true, true, false, false, true), (false, true, true, false, false, false),
            (true, false, true, false, false, false), (true, true, false, false, false, false),
            (true, true, true, true, false, false), (true, true, true, false, true, false)
        }) Check(PadBindingWindow.ShowsPadGizmo(pad, connections, editable, pending, guided) == expected, "ShowsPadGizmo");

        var track = new FakeSegmentGeometry(); track.Line("S1", 100, 130.945);
        var start = new TrackLocation("S1", "a", 20);
        var fields = new[] { "S1", "a", "20" };
        var bound = new List<string[]>();
        Check(PadBindingWindow.ReleasePad(fields, new[] { "S1", "a", "20" }, start, PadDistance.At(track, "S1", new[] { 220.945, 0, 0 }), () => bound.Add((string[])fields.Clone()))
            && bound.Count == 1 && bound[0][0] == "S1" && bound[0][1] == "a" && bound[0][2] == "120.945", "release binds once from end a");
        var fromA = new[] { "S1", "b", "100" };
        Check(PadBindingWindow.ReleasePad(fromA, null, start, PadDistance.At(track, "S1", new[] { 105.5, 0, 0 }), () => bound.Add((string[])fromA.Clone()))
            && bound.Count == 2 && bound[1][1] == "a" && bound[1][2] == "5.5", "release near end a binds from end a");

        foreach (var (input, expectedChanged, expectedEnd) in new[] {
            (new[] { "S0ys", "", "" }, true, "a"), (new[] { "S0", "  ", "12" }, true, "a"),
            (new[] { "S0ys", "b", "12" }, false, "b"), (new[] { "", "", "" }, false, ""),
            ((string[])null, false, (string)null), (new[] { "S1" }, false, (string)null)
        }) {
            Check(PadBindingWindow.DefaultEnd(input) == expectedChanged, "DefaultEnd");
            if (expectedEnd != null) Check(input?[1] == expectedEnd, "DefaultEnd end value");
        }

        var entered = new TrackLocation("S0ys", "b", 10);
        var stored = PadBindingWindow.StoredBinding(entered, true, 151.936);
        Check(stored?.Segment == "S0ys" && stored.End == "a" && Math.Abs(stored.Distance - 141.936) < 0.001, "pad normalizes End b to End a");
        Check(ReferenceEquals(PadBindingWindow.StoredBinding(entered, false, 151.936), entered), "marker binding keeps End b");
        Check(ReferenceEquals(PadBindingWindow.StoredBinding(entered, true, null), entered), "unloaded segment stays for refusal");
        Check(PadBindingWindow.StoredBinding(new TrackLocation("S0ys", "b", 200), true, 151.936)?.End == "b", "out-of-range distance stays for refusal");
        var fromAStored = new TrackLocation("S0ys", "a", 10);
        Check(ReferenceEquals(PadBindingWindow.StoredBinding(fromAStored, true, 151.936), fromAStored), "End a stays as entered");

        var dragFields = new[] { "S1", "a", "20.0004" };
        var calls = 0;
        Check(!PadBindingWindow.ReleasePad(dragFields, new[] { "S1", "a", "20" }, start, new TrackLocation("S1", "a", 20.0004), () => calls++)
            && calls == 0 && dragFields[2] == "20", "release at start restores fields and binds nothing");
        Check(!PadBindingWindow.ReleasePad(dragFields, null, start, null, () => calls++) && calls == 0 && dragFields[2] == "20", "release without move keeps fields");
        Console.WriteLine("PASS: pad binding window rules");
    }
}
