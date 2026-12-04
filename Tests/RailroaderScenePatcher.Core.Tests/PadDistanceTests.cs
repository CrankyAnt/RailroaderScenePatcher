// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;

// Straight segments along the map x axis, each from its start: the point of a segment nearest to a map position is
// its start plus the position's x offset, clamped to the segment. A segment ID may be missing or loaded twice.
sealed class FakeSegmentGeometry : ISegmentGeometry {
    public readonly Dictionary<string, List<double>> Lengths = new Dictionary<string, List<double>>();
    public readonly Dictionary<string, double> Starts = new Dictionary<string, double>();
    public void Line(string segment, double start, double length) { Lengths[segment] = new List<double> { length }; Starts[segment] = start; }
    public IReadOnlyList<double> SegmentLengths(string segment) => Lengths.TryGetValue(segment, out var found) ? found : new List<double>();
    public double DistanceFromA(string segment, double[] position) => Math.Max(0, Math.Min(Lengths[segment][0], position[0] - Starts[segment]));
}

static class PadDistanceTests {
    static bool Is(TrackLocation loc, string segment, string end, double distance) =>
        loc != null && loc.Segment == segment && loc.End == end && Math.Abs(loc.Distance - distance) < 1e-9;
    static FakeSegmentGeometry Track() { var t = new FakeSegmentGeometry(); t.Line("S1", 100, 130.945); return t; }

    internal static void Run() {
        var track = Track();
        // S1 runs from x 100 (end a) to x 230.945 (end b); crossing pads always bind from end a.
        foreach (var (x, y, z, dist, label) in new[] {
            (112.5, 4.0, -3.0, 12.5, "on segment near a"), (220.945, 0.0, 0.0, 120.945, "on segment near b"),
            (50.0, 0.0, 0.0, 0.0, "clamped before a"), (400.0, 0.0, 0.0, 130.945, "clamped past b"),
            (112.34567, 0.0, 0.0, 12.346, "rounded to 3 decimals")
        }) Check(Is(PadDistance.At(track, "S1", new[] { x, y, z }), "S1", "a", dist), label);

        track.Lengths["Twice"] = new List<double> { 10, 12 }; track.Starts["Twice"] = 0;
        foreach (var segment in new[] { "Gone", "Twice" }) {
            var refused = false;
            try { PadDistance.At(track, segment, new[] { 1.0, 0, 0 }); }
            catch (InvalidOperationException e) { refused = e.Message.Contains(segment); }
            Check(refused, segment + " refusal names the segment");
        }
        Check(PadDistance.Length(track, "S1") == 130.945 && PadDistance.Length(track, "Gone") == null
            && PadDistance.Length(track, "Twice") == null && PadDistance.Length(track, " ") == null, "only one loaded segment has a length");

        foreach (var (seg, entered, expSeg, expEnd, expDist, label) in new[] {
            ("S1", new TrackLocation("S1", "b", 20), "S1", "b", 20.0, "valid entered location"),
            ("S1", new TrackLocation("S1", "b", 200), "S1", "a", 65.4725, "distance past segment uses middle"),
            ("S1", (TrackLocation)null, "S1", "a", 65.4725, "null location uses middle"),
            (" S1 ", new TrackLocation("S1", "c", 2), "S1", "a", 65.4725, "invalid end uses middle and trims segment"),
            ("Gone", (TrackLocation)null, (string)null, (string)null, 0.0, "missing segment has no start"),
            ("", (TrackLocation)null, (string)null, (string)null, 0.0, "blank segment has no start")
        }) {
            var start = PadDistance.Start(track, seg, entered);
            Check(expSeg == null ? start == null : Is(start, expSeg, expEnd, expDist), label);
        }

        foreach (var (dist, expDist) in new[] { (30.0, 100.945), (0.0, 130.945), (130.945, 0.0), (12.34567, 118.599) })
            Check(Is(PadDistance.FromEndA(new TrackLocation("S1", "b", dist), 130.945), "S1", "a", expDist), "FromEndA for b/" + dist);
        var fromA = new TrackLocation("S1", "a", 7);
        Check(ReferenceEquals(PadDistance.FromEndA(fromA, 130.945), fromA), "end a location stays as entered");
        Console.WriteLine("PASS: pad distance from end a from a point on the segment, clamping, start location, end b stored from end a, and refusals");
    }
}
