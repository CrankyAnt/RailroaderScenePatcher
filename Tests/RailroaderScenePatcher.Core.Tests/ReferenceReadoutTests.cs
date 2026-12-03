// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ReferenceReadoutTests {
    internal static void Run() {
        DisabledYardLimitKeepsItsBindingAndTheOtherMarkersRegistration();
        CheckRepairRoutes();
        BrokenBindingsOfferAnEnabledGuidedTask();
    }

    static void BrokenBindingsOfferAnEnabledGuidedTask() {
        foreach (var holder in new[] {
            ("Milepost", "T-83", "Helpers.MilePost", MilepostScene.Structure),
            (SceneFamilies.TrackMarker, "Speed board", "Track.TrackMarker", TrackMarkerScene.Structure),
            (SceneFamilies.CrossingPad, "Crossing pad", "Track.TrackMarker", CrossingPadScene.Structure)
        }) {
            var (family, name, component, structure) = holder;
            var binding = new TrackLocation("Sfgr", "a", 65.229);
            var need = family == SceneFamilies.CrossingPad ? BindingNeed.Required : BindingNeed.Optional;
            var problem = BindingRules.MarkerProblem(need, enabled: true, segment: binding.Segment, resolves: false);
            var entry = new SceneObservation(new object(), new TargetIdentity("Map", "World/" + name, component, structure),
                family, true, Array.Empty<double>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), "Track binding", markerLocation: binding, problemDetails: new[] { problem });
            if (!CommandBand.OffersBindingRepair(entry.ProblemDetails))
                throw new Exception(name + " has a broken binding and should show the guided repair.");
            var block = GuidedTaskState.BindingTaskBlock(entry, () => CommandBand.NoBindingReason(entry));
            if (block != null) throw new Exception(name + " guided repair is disabled: " + block);
        }
    }

    static void CheckRepairRoutes() {
        var construction = new InspectionProblem("Choose a replacement.", InspectionProblemKind.ConstructionSegments);
        var binding = new InspectionProblem("Choose a replacement.", InspectionProblemKind.MarkerBinding);
        var span = new InspectionProblem("Choose a replacement.", InspectionProblemKind.SpanBinding);
        var detection = new InspectionProblem("Choose a replacement.", InspectionProblemKind.CrossingDetection);
        var unrelated = new InspectionProblem("Track binding and construction segment are mentioned here.");
        if (!CommandBand.OffersConstructionRepair(new[] { construction }) || CommandBand.OffersBindingRepair(new[] { construction }))
            throw new Exception("Only the construction repair applies to a missing construction segment.");
        if (!CommandBand.OffersBindingRepair(new[] { binding }) || !CommandBand.OffersBindingRepair(new[] { span }))
            throw new Exception("A marker binding or span endpoint problem offers the track binding repair.");
        if (CommandBand.OffersBindingRepair(new[] { detection, unrelated }) || CommandBand.OffersConstructionRepair(new[] { binding, detection, unrelated }))
            throw new Exception("Detection and unrelated problems do not offer either repair.");
        var starter = BindingRules.MarkerProblem(BindingNeed.ReadAnyway, enabled: false, segment: "Sgone", resolves: false);
        SceneObservation Observe(bool enabled, string inspectionOnly = null) =>
            new SceneObservation(new object(), new TargetIdentity("Map", "World/Marker", "Track.TrackMarker"),
                "Generic track marker", enabled, Array.Empty<double>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), "Track binding", inspectionOnly: inspectionOnly, problemDetails: new[] { construction, starter });
        if (Observe(false).ProblemDetails.Single().Kind != InspectionProblemKind.MarkerBinding
            || !CommandBand.OffersConstructionRepair(Observe(true).ProblemDetails)
            || Observe(true, "Inspection only").ProblemDetails.Count != 0)
            throw new Exception("The disabled observation keeps the starter binding problem and inspection-only observations offer no repair.");
    }

    static void DisabledYardLimitKeepsItsBindingAndTheOtherMarkersRegistration() {
        const string scene = "BushnellWhittier-MapManager";
        var yard = new TargetIdentity(scene, "World/Large Scenery/Bryson/Bryson Signs/Yard Limit", "Track.TrackMarker");
        var fontana = new TargetIdentity(scene, "World/Signs/Speed - Fontana South Curve (3)", "Track.TrackMarker");
        var handle = new object();
        var stored = new TrackLocation("z5w8si", "b", 78.668);
        var registered = new MarkerRegistration("S8e0", new TrackLocation("S8e0", "b", 113.109), false, new object(), ownerIdentity: fontana);
        var graph = new HashSet<string>(StringComparer.Ordinal) { "S8e0" };
        SceneObservation Scan(ISet<string> ids) {
            var rows = ObservedReference.MarkerRegistrations(new[] { registered }, ids).ToArray();
            return new SceneObservation(handle, yard, "Generic track marker", false, Array.Empty<double>(), Array.Empty<double>(),
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Track binding",
                markerId: "Mg6m", markerLocation: stored, duplicateMarkerId: true, connectionReferences: rows,
                dependencyReferences: new[] { ObservedReference.StoredMarkerBinding(stored, ids) }.Concat(rows));
        }
        var entry = Scan(graph);
        if (entry.DependencyReferences[0].Status != ReferenceStatus.Missing) throw new Exception("Stored binding is missing");
        if (entry.DependencyReferences[1].Status != ReferenceStatus.Observed) throw new Exception("Registered location is observed");
        if (entry.Difference(Scan(new HashSet<string>(graph) { "z5w8si" })) != "references") throw new Exception("Reference status change reports references difference");
        if (entry.MarkerId != "Mg6m" || entry.BoundSegmentIds.Single() != "z5w8si") throw new Exception("Marker ID and bound segment ID preserved");
        if (!entry.DuplicateMarkerId || !entry.MatchesItself("Mg6m") || entry.Problems.Count != 0)
            throw new Exception("The disabled holder remains searchable by its raw marker ID, with duplicate repair available.");
    }
}
