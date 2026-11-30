// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using RailroaderScenePatcher;

static class ReferenceReadoutTests {
    internal static void Run() {
        Expect("Segment seg-1 / end b / 12.346 m", ReferenceReadout.Location(new TrackLocation("seg-1", "B", 12.3456), ReferenceStatus.Observed));
        Expect("Segment z5w8si / end b / 78.668 m (missing)", ReferenceReadout.Location(new TrackLocation("z5w8si", "b", 78.668), ReferenceStatus.Missing));
        Expect("Segment S8e0 / end a / 12.5 to 21 m", ReferenceReadout.Range(new TrackLocation("S8e0", "a", 12.5), ReferenceStatus.Observed, new TrackLocation("S8e0", "a", 21), ReferenceStatus.Observed));
        Expect("Segment S8e0 / end a / 12.5 m to Segment S8e0 / end b / 21 m (unverified)", ReferenceReadout.Range(new TrackLocation("S8e0", "a", 12.5), ReferenceStatus.Observed, new TrackLocation("S8e0", "b", 21), ReferenceStatus.Unverified));
        Expect("Track node 1w7ewv (ambiguous)", ReferenceReadout.Id(ReferenceKind.Node, "1w7ewv", ReferenceStatus.Ambiguous));
        Expect("Track segment Six2yxtlo", ReferenceReadout.Id(ReferenceKind.Segment, "Six2yxtlo", ReferenceStatus.Observed));
        Expect("cjwp8g (missing)", ReferenceReadout.Id(ReferenceKind.Segment, "cjwp8g", ReferenceStatus.Missing, captionNamesKind: true));
        Expect("Span ID Pabc", ReferenceReadout.Id(ReferenceKind.Span, "Pabc", ReferenceStatus.Observed));
        Expect("Circuit at Track 1 Island (unverified)", ReferenceReadout.Circuit("Pabc", ReferenceStatus.Unverified, "Track 1 Island"));
        Expect("Circuit at Track 1 Island (World/Roads/Track 1 Island)", ReferenceReadout.Circuit("Pabc", ReferenceStatus.Observed, "Track 1 Island", "World/Roads/Track 1 Island"));
        Expect("Marker ID Mg6m (unverified)", ReferenceReadout.Id(ReferenceKind.Marker, "Mg6m", ReferenceStatus.Unverified));
        Expect("World/Roads/Crossbuck [Track.TrackMarker] (pad marker ID Mbvm) (ambiguous)",
            ReferenceReadout.Target(new TargetIdentity("World", "Roads/Crossbuck", "Track.TrackMarker", padMarkerId: "Mbvm"), ReferenceStatus.Ambiguous));
        Expect("None", ReferenceReadout.Id(ReferenceKind.Span, null, ReferenceStatus.Observed));
        Expect("Unknown", ReferenceReadout.Location(null, ReferenceStatus.Unverified));
        Expect("Detached", ReferenceReadout.Binding(MarkerBinding.Detached, ReferenceStatus.Observed));
        Expect("Segment Unknown / end a / 1 m (unverified)",
            ObservedReference.MarkerRegistrations(new[] { new MarkerRegistration("S1", new TrackLocation(null, "a", 1), true) }, null).First().Display());
        Expect("Registration bucket: S1",
            Read(ObservedReference.MarkerRegistrations(new[] { new MarkerRegistration("S1", new TrackLocation(null, "a", 1), true) }, null).Skip(1).First()));
        Expect("None", ObservedReference.MarkerRegistrations(Array.Empty<MarkerRegistration>(), null).Single().Display());
        Expect("Unknown", ObservedReference.MarkerRegistrations(null, null).Single().Display());
        DisabledYardLimitKeepsItsBindingAndTheOtherMarkersRegistration();
        ShortDependenciesUseTheRecordedHierarchy();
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
        Expect("Stored track binding: Segment z5w8si / end b / 78.668 m (missing)", Read(entry.DependencyReferences[0]));
        Expect("Registered track location: Segment S8e0 / end b / 113.109 m", Read(entry.DependencyReferences[1]));
        Expect("Registration owner: BushnellWhittier-MapManager/World/Signs/Speed - Fontana South Curve (3) [Track.TrackMarker]", Read(entry.DependencyReferences[2]));
        Expect("Segment z5w8si / end b / 78.668 m (unverified)", entry.DependencyReferences[0].Display(stale: true));
        Expect("Segment z5w8si / end b / 78.668 m (unverified)", Scan(null).DependencyReferences[0].Display());
        Expect("references", entry.Difference(Scan(new HashSet<string>(graph) { "z5w8si" })));
        Expect("Mg6m", entry.MarkerId);
        Expect("z5w8si", entry.BoundSegmentIds.Single());
        if (!entry.DuplicateMarkerId || !entry.MatchesItself("Mg6m") || entry.Problems.Count != 0)
            throw new Exception("The disabled holder remains searchable by its raw marker ID, with duplicate repair available.");
    }

    static string Read(ObservedReference reference) => reference.Caption + ": " + reference.Display();

    static void ShortDependenciesUseTheRecordedHierarchy() {
        var root = new TargetIdentity("Map", "World/Crossing", "UnityEngine.Transform");
        var lamp = new TargetIdentity("Map", "World/Crossing/Lamp [old]", "UnityEngine.Light");
        var sibling = new TargetIdentity("Map", "World/Crossing (1)", "Track.TrackMarker");
        var rows = new[] { new HierarchyReference(lamp, "Component ", componentState: ""), new HierarchyReference(sibling, "Referenced by ", field: "owner") };
        var shortLines = HierarchyReference.Describe(rows, root, shortForm: true, stale: false).ToArray();
        Expect("Referenced by Map/World/Crossing (1) [Track.TrackMarker].owner", shortLines[0]);
        Expect("Lamp [old]: Light", shortLines[1]);
        var longLines = HierarchyReference.Describe(rows, root, shortForm: false, stale: true).ToArray();
        Expect("Component Map/World/Crossing/Lamp [old] [UnityEngine.Light] (unverified)", longLines[0]);
    }

    static void Expect(string expected, string actual) {
        if (actual != expected) throw new Exception($"Expected '{expected}', got '{actual}'");
    }
}
