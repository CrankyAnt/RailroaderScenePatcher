// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ReferenceReadoutTests {
    static SceneObservation Obs(string path, string comp, string family, string structure = null, bool enabled = true,
        string only = null, string markerId = null, TrackLocation loc = null, bool dup = false,
        IEnumerable<ObservedReference> conns = null, IEnumerable<ObservedReference> deps = null, IEnumerable<InspectionProblem> problems = null) =>
        new SceneObservation(new object(), new TargetIdentity("Map", path, comp, structure), family, enabled,
            Array.Empty<double>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
            "Track binding", new SceneObservationDetails {
                InspectionOnly = only, MarkerId = markerId, MarkerLocation = loc, DuplicateMarkerId = dup,
                ConnectionReferences = conns, DependencyReferences = deps, ProblemDetails = problems
            });

    internal static void Run() {
        var binding = new TrackLocation("Sfgr", "a", 65.229);
        foreach (var (family, name, comp, structure) in new[] {
            ("Milepost", "T-83", "Helpers.MilePost", MilepostScene.Structure),
            (SceneFamilies.TrackMarker, "Speed board", "Track.TrackMarker", TrackMarkerScene.Structure),
            (SceneFamilies.CrossingPad, "Crossing pad", "Track.TrackMarker", CrossingPadScene.Structure)
        }) {
            var need = family == SceneFamilies.CrossingPad ? BindingNeed.Required : BindingNeed.Optional;
            var entry = Obs("World/" + name, comp, family, structure, loc: binding,
                problems: new[] { BindingRules.MarkerProblem(need, true, binding.Segment, false) });
            Check(CommandBand.OffersBindingRepair(entry.ProblemDetails)
                && GuidedTaskState.BindingTaskBlock(entry, () => CommandBand.NoBindingReason(entry)) == null, name + " offers enabled repair");
        }

        var construction = new InspectionProblem("x", InspectionProblemKind.ConstructionSegments);
        foreach (var (kind, expConst, expBind) in new[] {
            (InspectionProblemKind.ConstructionSegments, true, false), (InspectionProblemKind.MarkerBinding, false, true),
            (InspectionProblemKind.SpanBinding, false, true), (InspectionProblemKind.CrossingDetection, false, false),
            (InspectionProblemKind.Other, false, false),
        }) {
            var p = new[] { new InspectionProblem("x", kind) };
            Check(CommandBand.OffersConstructionRepair(p) == expConst && CommandBand.OffersBindingRepair(p) == expBind, "Route " + kind);
        }
        var starter = BindingRules.MarkerProblem(BindingNeed.ReadAnyway, false, "Sgone", false);
        SceneObservation Make(bool enabled, string only = null) =>
            Obs("World/Marker", "Track.TrackMarker", "Generic track marker", enabled: enabled, only: only, problems: new[] { construction, starter });
        Check(Make(false).ProblemDetails.Single().Kind == InspectionProblemKind.MarkerBinding
            && CommandBand.OffersConstructionRepair(Make(true).ProblemDetails)
            && Make(true, "Inspection only").ProblemDetails.Count == 0, "Disabled starter / inspection-only routes");

        const string scene = "BushnellWhittier-MapManager";
        var fontana = new TargetIdentity(scene, "World/Signs/Speed - Fontana South Curve (3)", "Track.TrackMarker");
        var stored = new TrackLocation("z5w8si", "b", 78.668);
        var reg = new MarkerRegistration("S8e0", new TrackLocation("S8e0", "b", 113.109), false, new object(), ownerIdentity: fontana);
        var graph = new HashSet<string>(StringComparer.Ordinal) { "S8e0" };
        SceneObservation Scan(ISet<string> ids) {
            var rows = ObservedReference.MarkerRegistrations(new[] { reg }, ids).ToArray();
            return new SceneObservation(new object(), new TargetIdentity(scene, "World/Large Scenery/Bryson/Bryson Signs/Yard Limit", "Track.TrackMarker"),
                "Generic track marker", false, Array.Empty<double>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                "Track binding", new SceneObservationDetails {
                    MarkerId = "Mg6m", MarkerLocation = stored, DuplicateMarkerId = true, ConnectionReferences = rows,
                    DependencyReferences = new[] { ObservedReference.StoredMarkerBinding(stored, ids) }.Concat(rows)
                });
        }
        var yard = Scan(graph);
        Check(yard.DependencyReferences[0].Status == ReferenceStatus.Missing && yard.DependencyReferences[1].Status == ReferenceStatus.Observed
            && yard.Difference(Scan(new HashSet<string>(graph) { "z5w8si" })) == "references"
            && yard.MarkerId == "Mg6m" && yard.BoundSegmentIds.Single() == "z5w8si"
            && yard.DuplicateMarkerId && yard.MatchesItself("Mg6m") && yard.Problems.Count == 0, "Disabled yard limit keeps binding and registration");
    }
}
