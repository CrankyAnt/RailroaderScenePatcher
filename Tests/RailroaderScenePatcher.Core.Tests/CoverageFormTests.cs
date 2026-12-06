// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using static CoverageKit;

static class CoverageFormTests {
    public static void Run() {
        NativeCircuitFillsBothEndsOfEveryRole();
        UnchangedNativeCircuitPreviewsAndAppliesNothing();
        ChangedEndOfANativeSpanWritesBothEndsOnTheirSegments();
        StoredCircuitAndAdditionFillTheForm();
        WorldPickFillsOneEndOnly();
        AdditionWithEndsOnTwoSegmentsIsWritten();
        IncompleteEndIsNamed();
        DetachedCircuitFillsTheMapsOwnSpans();
        Console.WriteLine("PASS: crossing coverage form reads, fills, picks and parses circuit and addition ends");
    }
    static bool ShowsP6idOwnSpans(CoverageFormFields form) =>
        Shows(form, 0, false, "Sother", "b", "210.123") && Shows(form, 0, true, "Snew", "a", "12.5")
        && Shows(form, 1, false, "Sother", "a", "190") && Shows(form, 1, true, "Sother", "a", "200")
        && Shows(form, 2, false, "Sother", "a", "190") && Shows(form, 2, true, "Sother", "a", "10");
    static double Single(double value) => (float)value;
    static Fixture TwoSegmentFixture() {
        var f = new Fixture();
        f.Retained.Spans[0].Range = new SpanRange(new TrackLocation("Sother", "b", Single(210.123456)), new TrackLocation("Snew", "a", Single(12.5)));
        return f;
    }
    static string[] EndValues(CoverageFormFields form, int role, bool to) => form.Values.Skip(CoverageFormFields.First(role, to)).Take(CoverageFormFields.PerEnd).ToArray();
    static bool Shows(CoverageFormFields form, int role, bool to, string segment, string end, string distance) =>
        EndValues(form, role, to).SequenceEqual(new[] { segment, end, distance });

    static void DetachedCircuitFillsTheMapsOwnSpans() {
        var (f, session, _, _) = Session(fixture: TwoSegmentFixture());
        Assert(session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied && f.Crossing.Circuits.Count == 1 && !f.Crossing.Circuits.Contains(f.Retained), "P6id detached");
        var detached = session.Coverage(Crossing)["P6id"];
        Assert(detached.Kind == CircuitKind.Detached && detached.CurrentRanges == null, "Detached circuit has no active ranges");
        var form = new CoverageFormFields(); form.Read(detached);
        Assert(ShowsP6idOwnSpans(form), "Detached circuit form fills map spans");
        Assert((bool)Only(session)["relationships"]["crossingCoverage"]["circuits"]["P6id"]["detach"], "Detach recorded in file");
        var value = form.Parse(false, out var problem);
        Assert(value != null && value.Kind == CircuitKind.Tracks, "Filled form parses as tracks: " + problem);
        var preview = session.PreviewCoverage(Crossing, "P6id", value);
        Assert(preview.Error == null && !preview.Unchanged, "Preview shows change for re-attaching detached circuit");
        var outcome = session.Cover(Crossing, "P6id", value);
        Assert(outcome.Applied && !outcome.Unchanged, "Unchanged form applies");
        var circuit = Only(session)["relationships"]["crossingCoverage"]["circuits"]["P6id"];
        Assert(circuit["detach"] == null && (string)circuit["approachA"]["from"]["segment"] == "Sother" && (string)circuit["approachA"]["from"]["end"] == "b" && (double)circuit["approachA"]["from"]["distance"] == Single(210.123456)
            && (string)circuit["approachA"]["to"]["segment"] == "Snew" && (double)circuit["approachA"]["to"]["distance"] == Single(12.5)
            && (double)circuit["island"]["from"]["distance"] == 190 && (double)circuit["island"]["to"]["distance"] == 200
            && (double)circuit["approachB"]["from"]["distance"] == 190 && (double)circuit["approachB"]["to"]["distance"] == 10, "File stores map spans as selected tracks");
        var stored = session.Coverage(Crossing)["P6id"];
        Assert(stored.Kind == CircuitKind.Tracks && f.Crossing.Circuits.Count == 2 && ReferenceEquals(f.Crossing.Circuits[1], f.Retained) && f.Retained.Spans.All(s => s.Owned)
            && f.World.Detects(f.Crossing, "Sother", 195) && f.World.Detects(f.Crossing, "Sother", 100), "Controller evaluates owned spans again");
        var reopened = new CoverageFormFields(); reopened.Read(stored);
        Assert(ShowsP6idOwnSpans(reopened), "Reopened form shows stored spans");
        Assert(session.Cover(Crossing, "P6id", null).Applied && f.Native && session.Coverage(Crossing)["P6id"].Kind == CircuitKind.Native, "Clear returns native detection");
        Assert(session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied && session.Cover(Crossing, "P6id", null).Applied && f.Native && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Clear straight from detach restores native");
    }

    static void NativeCircuitFillsBothEndsOfEveryRole() {
        var (f, session, _, _) = Session(fixture: TwoSegmentFixture());
        var native = session.Coverage(Crossing)["P6id"];
        Assert(native.Kind == CircuitKind.Native && native.SpanRanges != null, "Native circuit carries span ranges");
        var form = new CoverageFormFields(); form.Read(native);
        Assert(ShowsP6idOwnSpans(form), "Form fills all role ends");
        form.Read(CircuitCoverage.Detached); Assert(form.Values.All(v => v == "" || v == "a"), "File-only detach starts empty");
        form.Read(null); Assert(form.Values.All(v => v == "" || v == "a"), "New addition starts empty");
        Assert(f.World.Mutations == 0, "Reading form mutates nothing");
    }

    static void UnchangedNativeCircuitPreviewsAndAppliesNothing() {
        var (f, session, mapEditor, _) = Session(fixture: TwoSegmentFixture());
        var form = new CoverageFormFields();
        form.Read(session.Coverage(Crossing)["P6id"]);
        var value = form.Parse(false, out var problem);
        Assert(value != null && problem == null && value.Ranges[0].From.Segment == "Sother" && value.Ranges[0].From.End == "b" && value.Ranges[0].From.Distance == Single(210.123456), "Filled form keeps exact distance precision");
        var preview = session.PreviewCoverage(Crossing, "P6id", value);
        Assert(preview.Error == null && preview.Unchanged, "Unchanged circuit preview reports unchanged");
        var clear = session.PreviewCoverage(Crossing, "P6id", null);
        Assert(clear.Error == null && clear.Unchanged && clear.Ranges == null, "Clear preview unchanged when unset");
        var outcome = session.Cover(Crossing, "P6id", value);
        Assert(outcome.Applied && outcome.Unchanged && f.World.Mutations == 0 && f.Native && mapEditor.UndoGroups.Count == 0 && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Apply without change mutates nothing");
    }

    static void ChangedEndOfANativeSpanWritesBothEndsOnTheirSegments() {
        var (f, session, _, _) = Session(fixture: TwoSegmentFixture());
        var form = new CoverageFormFields();
        form.Read(session.Coverage(Crossing)["P6id"]);
        form.Values[CoverageFormFields.First(0, true) + 2] = "40";
        var value = form.Parse(false, out _);
        var preview = session.PreviewCoverage(Crossing, "P6id", value);
        Assert(preview.Error == null && !preview.Unchanged && preview.Ranges != null && preview.Lines.Any(l => l.Contains("210.123") && l.Contains("40")), "Preview formats changed span");
        Assert(session.Cover(Crossing, "P6id", value).Applied, "Changed end applies");
        var approach = Only(session)["relationships"]["crossingCoverage"]["circuits"]["P6id"]["approachA"];
        Assert((string)approach["from"]["segment"] == "Sother" && (string)approach["from"]["end"] == "b" && (double)approach["from"]["distance"] == Single(210.123456)
            && (string)approach["to"]["segment"] == "Snew" && (double)approach["to"]["distance"] == 40, "File writes both ends on their segments");
        var applied = f.Retained.Spans[0];
        Assert(applied.Owned && applied.Range.From.Segment == "Sother" && applied.Range.To.Segment == "Snew", "Owned span spans both segments");
        var stored = new CoverageFormFields(); stored.Read(session.Coverage(Crossing)["P6id"]);
        Assert(Shows(stored, 0, false, "Sother", "b", "210.123") && Shows(stored, 0, true, "Snew", "a", "40"), "Reopened form shows stored ends");
        var unchanged = session.PreviewCoverage(Crossing, "P6id", stored.Parse(false, out _));
        Assert(unchanged.Unchanged && unchanged.Ranges == null && session.Cover(Crossing, "P6id", stored.Parse(false, out _)).Unchanged, "Stored circuit re-parsed is unchanged");
    }

    static void StoredCircuitAndAdditionFillTheForm() {
        var (_, session, _, _) = Session();
        Assert(session.Cover(Crossing, "Pipr", Selected()).Applied && session.AddDetection(Crossing, "siding", Extra("Sspur")).Applied, "Circuit and addition stored");
        var coverage = session.Coverage(Crossing);
        var form = new CoverageFormFields();
        form.Read(coverage["Pipr"]);
        Assert(Shows(form, 0, false, "Snew", "a", "308") && Shows(form, 0, true, "Snew", "a", "550") && Shows(form, 2, true, "Snew", "a", "50"), "Form reads stored circuit");
        form.Read(coverage.Circuits.Single(c => c.Value.Kind == CircuitKind.Added).Value);
        Assert(Shows(form, 1, false, "Sspur", "a", "292") && Shows(form, 1, true, "Sspur", "a", "308"), "Form reads stored addition");
    }

    static void WorldPickFillsOneEndOnly() {
        var (_, session, _, _) = Session(fixture: TwoSegmentFixture());
        var form = new CoverageFormFields();
        form.Read(session.Coverage(Crossing)["P6id"]);
        var before = form.Values.ToArray();
        form.Pick(1, true, new TrackLocation("Sspur", "a", 77.25));
        var changed = Enumerable.Range(0, CoverageFormFields.Count).Where(i => form.Values[i] != before[i]).ToArray();
        Assert(Shows(form, 1, true, "Sspur", "a", "77.25") && changed.All(i => i >= CoverageFormFields.First(1, true) && i < CoverageFormFields.First(1, true) + CoverageFormFields.PerEnd), "Pick updates target end only");
        var picked = form.Parse(false, out _);
        Assert(picked.Ranges[1].From.Segment == "Sother" && picked.Ranges[1].To.Segment == "Sspur" && picked.Ranges[1].To.Distance == 77.25, "Picked end parses");
        before = form.Values.ToArray();
        form.PickSegment(2, false, "Snew");
        Assert(form.Values[CoverageFormFields.First(2, false)] == "Snew" && Enumerable.Range(0, CoverageFormFields.Count).Count(i => form.Values[i] != before[i]) == 1, "Segment-only pick updates one field");
    }

    static void AdditionWithEndsOnTwoSegmentsIsWritten() {
        var (_, session, _, _) = Session();
        var form = new CoverageFormFields(); form.Read(null);
        void End(int role, bool to, string segment, string distance) { var i = CoverageFormFields.First(role, to); form.Values[i] = segment; form.Values[i + 1] = "a"; form.Values[i + 2] = distance; }
        End(0, false, "Snew", "308"); End(0, true, "Sspur", "100");
        End(1, false, "Snew", "292"); End(1, true, "Snew", "308");
        End(2, false, "Snew", "292"); End(2, true, "Snew", "50");
        var value = form.Parse(true, out var problem);
        Assert(value != null && value.Kind == CircuitKind.Added && session.PreviewAddition(Crossing, "branch", value).Error == null, "Addition parses and previews: " + problem);
        Assert(session.AddDetection(Crossing, "branch", value).Applied, "Addition applies");
        var approach = Only(session)["relationships"]["crossingCoverage"]["additions"]["branch"]["approachA"];
        Assert((string)approach["from"]["segment"] == "Snew" && (string)approach["to"]["segment"] == "Sspur" && (double)approach["to"]["distance"] == 100, "File writes two-segment addition");
    }

    static void IncompleteEndIsNamed() {
        foreach (var (role, to, offset, bad, endName) in new[] {
            (2, true, 0, "", "Approach B To"),
            (0, false, 2, "nearby", "Approach A From"),
            (0, false, 1, "c", "Approach A From")
        }) {
            var form = new CoverageFormFields();
            form.Read(CircuitCoverage.Tracks(R("Snew", 308, 550), R("Snew", 292, 308), R("Snew", 292, 50)));
            form.Values[CoverageFormFields.First(role, to) + offset] = bad;
            Assert(form.Parse(false, out var problem) == null && problem != null && problem.Contains(endName), "Refusal names invalid end " + endName + ": " + problem);
        }
    }
}
