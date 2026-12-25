// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using static CoverageKit;

static class CrossingInspectionTests
{
    static FakeDetectionTrack DetectionTrack(FakeCrossingWorld world)
    {
        var track = new FakeDetectionTrack();
        foreach (var segment in world.Segments.Where(s => s.Value.Count == 1))
            track.Segment(segment.Key, segment.Value[0]);
        return track;
    }

    static Tuple<int, CircuitKey?, DetectionSpan[]>[] Circuits(FakeCrossingWorld world, FakeCrossing crossing) =>
        world
            .Circuits(crossing)
            .Select(
                (set, index) =>
                {
                    var spans = world.Spans(set);
                    var key = CircuitKey.Of(world.SpanId(spans[1]), world.AdditionKey(set));
                    return Tuple.Create(
                        index,
                        key,
                        spans
                            .Select(s => new DetectionSpan(world.SpanId(s), world.Range(s).From, world.Range(s).To))
                            .ToArray()
                    );
                }
            )
            .ToArray();

    static DetectionFindings[] Judge(
        FakeCrossingWorld world,
        FakeCrossing crossing,
        string? structure,
        string? coverageRefusal,
        IDetectionTrack track
    )
    {
        if (!CircuitSpanChecks.Judges(true, structure, Refusal.Custom(coverageRefusal), null, out var refusal))
            return Array.Empty<DetectionFindings>();
        var segments = new HashSet<string>(world.Segments.Keys, StringComparer.Ordinal);
        return Circuits(world, crossing)
            .Select(c =>
                CircuitSpanChecks.Findings(c.Item1, c.Item2, c.Item3, segments, track, refusal, lastDetecting: false)
            )
            .ToArray();
    }

    public static void Run()
    {
        NonEditableControllerHasNoCoverageAndListsDetectionAsInformation();
        InspectionChangesNoObjectPatchDataOrHistory();
        Console.WriteLine("PASS: crossing inspection of non-editable controllers and inspection without mutation");
    }

    static (int Circuit, CircuitRole Role, DetectionFaultKind Kind, string? Span, double? Length)[] Faults(
        IEnumerable<DetectionFindings> findings
    ) =>
        findings
            .SelectMany(x => x.Faults)
            .Select(x => (x.Circuit, x.Role, x.Kind, x.SpanId, x.SegmentLength))
            .ToArray();

    static readonly (int, CircuitRole, DetectionFaultKind, string?, double?) ShortTrack = (
        1,
        CircuitRole.ApproachA,
        DetectionFaultKind.UpperEndOutsideSegment,
        "Pdlh",
        380
    );

    static void NonEditableControllerHasNoCoverageAndListsDetectionAsInformation()
    {
        const string reason = "Missing script on the crossing object";
        var (f, session, mapEditor, _) = Session();
        f.Crossing.Pattern = reason;
        f.World.Segments["Sother"] = new List<double> { 380 };
        var track = DetectionTrack(f.World);
        var pipr = f.Rerouted.Spans[1];
        track.NoRoutes.Add(FakeDetectionTrack.Key(f.World.Range(pipr).From, f.World.Range(pipr).To));
        var identity = new TargetIdentity(Crossing.Scene, Crossing.Path, Crossing.Component, null);
        foreach (var target in new[] { identity, Crossing })
        {
            string? coverageError = null;
            try
            {
                session.Coverage(target);
            }
            catch (Exception e)
            {
                coverageError = e.Message;
            }
            Assert(coverageError == reason, "Coverage read refuses with pattern reason: " + coverageError);
            var preview = session.PreviewCoverage(target, "Pipr", Selected());
            var addition = session.PreviewAddition(target, "siding", Extra());
            Assert(
                preview.Error != null
                    && preview.Error.Contains(reason)
                    && preview.Lines.Count == 0
                    && addition.Error != null
                    && addition.Error.Contains(reason)
                    && addition.Lines.Count == 0,
                "Previews refuse with pattern reason"
            );
            Assert(
                session.Cover(target, "Pipr", Selected()).Failure == FailureKind.Refused
                    && session.AddDetection(target, "siding", Extra()).Failure == FailureKind.Refused,
                "Coverage edits refused"
            );
        }
        Assert(
            f.World.Mutations == 0
                && f.Native
                && mapEditor.UndoGroups.Count == 0
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Refused edits change nothing"
        );
        var findings = Judge(f.World, f.Crossing, identity.Structure, reason, track);
        Assert(
            findings.Length == 2
                && findings.All(x => x.Problems.Count == 0 && x.Notes.Count == 0)
                && findings.All(x => x.Information.Count == 1)
                && Faults(findings)
                    .SequenceEqual(
                        new[] { (0, CircuitRole.Island, DetectionFaultKind.NoRoute, "Pipr", (double?)null), ShortTrack }
                    ),
            "Faults listed as non-repairable information"
        );
    }

    static void InspectionChangesNoObjectPatchDataOrHistory()
    {
        var (f, session, mapEditor, store) = Session();
        Assert(
            session.Cover(Crossing, "Pipr", Selected()).Applied
                && session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied,
            "Edits apply"
        );
        mapEditor.Undo();
        Assert(
            mapEditor.UndoGroups.Count == 1 && mapEditor.RedoGroups.Count == 1 && f.Crossing.Circuits.Count == 2,
            "History holds undo and redo"
        );
        f.World.Segments["Sother"] = new List<double> { 380 };
        string Scene() =>
            String.Join(
                ";",
                f.World.Objects.SelectMany(o =>
                    o.Value.Cast<FakeCrossing>()
                        .Select(c =>
                            o.Key
                            + "@"
                            + String.Join(",", c.Position)
                            + "/"
                            + String.Join(",", c.Rotation)
                            + ":"
                            + String.Join(
                                "+",
                                c.Circuits.Select(set =>
                                    (set.Addition?.ToString() ?? "")
                                    + "["
                                    + String.Join(
                                        ",",
                                        set.Spans.Select(s =>
                                            s.Id + "=" + s.Range.From + ">" + s.Range.To + (s.Destroyed ? "!" : "")
                                        )
                                    )
                                    + "]"
                                )
                            )
                        )
                )
            )
            + "#"
            + String.Join(
                ",",
                f.World.Graph.OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => g.Key + "=" + g.Value.Range.From + ">" + g.Value.Range.To)
            )
            + "#"
            + String.Join(
                ",",
                f.World.Segments.OrderBy(s => s.Key, StringComparer.Ordinal)
                    .Select(s => s.Key + "=" + String.Join("/", s.Value))
            );
        var scene = Scene();
        var circuits = f.Crossing.Circuits.ToArray();
        var spans = circuits.SelectMany(c => c.Spans).ToArray();
        var mutations = f.World.Mutations;
        var created = f.World.Created;
        var file = session.ScenePatchFileText;
        var saved = store.Patch;
        var info = store.Info;
        var undo = mapEditor.UndoGroups.ToArray();
        var redo = mapEditor.RedoGroups.ToArray();
        var changeCount = mapEditor.ChangeCount;
        var changes = session.Changes(Crossing).ToArray();
        var incomplete = session.IncompleteOperation;
        for (var pass = 0; pass < 2; pass++)
        {
            var coverage = session.Coverage(Crossing);
            Assert(
                coverage[CircuitKey.Native("Pipr")]?.Kind == CircuitKind.Tracks
                    && coverage[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Native,
                "Inspection reads coverage"
            );
            f.Scene.CoveredSegments(f.Crossing);
            _ = new FakeCrossingInspection(f.World).Discover().ToArray();
            var findings = Judge(
                f.World,
                f.Crossing,
                CrossingCoverageScene.Structure,
                null,
                new DetectionRouteCache(DetectionTrack(f.World))
            );
            Assert(
                findings.SelectMany(x => x.Problems).Count() == 1
                    && Faults(findings).SequenceEqual(new[] { ShortTrack }),
                "Every inspection lists the same detection problem"
            );
        }
        Assert(
            Scene() == scene
                && f.Crossing.Circuits.SequenceEqual(circuits)
                && f.Crossing.Circuits.SelectMany(c => c.Spans).SequenceEqual(spans)
                && f.World.Mutations == mutations
                && f.World.Created == created
                && session.ScenePatchFileText == file
                && store.Patch == saved
                && store.Info == info
                && mapEditor.UndoGroups.SequenceEqual(undo)
                && mapEditor.RedoGroups.SequenceEqual(redo)
                && mapEditor.ChangeCount == changeCount
                && session.Changes(Crossing).SequenceEqual(changes)
                && session.IncompleteOperation == incomplete,
            "Inspection mutates no scene, file, or history"
        );
        mapEditor.Redo();
        Assert(f.Crossing.Circuits.Count == 1 && f.NewRouteDetectsBothWays, "Redo still works after inspection");
    }
}
