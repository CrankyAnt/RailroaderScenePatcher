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

static class ObjectProblemsTests
{
    static readonly double[] Zero = new double[3];
    static readonly double[] Upright = { 0, 0, 0, 1 };

    static SceneObservation Entry(
        string? structure,
        FamilyId family = FamilyId.TrackMarker,
        bool enabled = true,
        bool duplicateMarkerId = false,
        string? markerIdNote = null,
        TrackLocation? markerLocation = null
    ) =>
        new SceneObservation(
            new object(),
            new TargetIdentity("s", "obj", "c", structure),
            family,
            enabled,
            Zero,
            Upright,
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "place",
            new SceneObservationDetails
            {
                Enabled = enabled,
                DuplicateMarkerId = duplicateMarkerId,
                MarkerIdNote = markerIdNote,
                MarkerLocation = markerLocation,
            }
        );

    static InspectionProblem Problem(InspectionProblemKind kind, string text) => new InspectionProblem(text, kind);

    public static void Run()
    {
        EachProblemMapsToItsRepairAndPrerequisite();
        RepairedMarkerBindingEnrichesFullTextAndDropsDuplicateLine();
        Console.WriteLine("PASS: object problems");
    }

    static void EachProblemMapsToItsRepairAndPrerequisite()
    {
        var cases = new (
            string Name,
            SceneObservation Entry,
            InspectionProblem[] Problems,
            bool? HoldsSegments,
            (InspectionProblemKind Kind, ProblemRepair Repair, ProblemRepair RequiresFirst)[] Expected
        )[]
        {
            (
                "track marker broken binding",
                Entry(TrackMarkerScene.Structure),
                new[] { Problem(InspectionProblemKind.MarkerBinding, "missing segment") },
                null,
                new[] { (InspectionProblemKind.MarkerBinding, ProblemRepair.TrackBinding, ProblemRepair.None) }
            ),
            (
                "track marker distance off track",
                Entry(TrackMarkerScene.Structure),
                new[] { Problem(InspectionProblemKind.MarkerDistance, "beyond segment end") },
                null,
                new[] { (InspectionProblemKind.MarkerDistance, ProblemRepair.TrackBinding, ProblemRepair.None) }
            ),
            (
                "track marker lost follow anchor",
                Entry(TrackMarkerScene.Structure),
                new[] { Problem(InspectionProblemKind.FollowAnchor, "lost anchor") },
                null,
                new[] { (InspectionProblemKind.FollowAnchor, ProblemRepair.FollowAnchor, ProblemRepair.None) }
            ),
            (
                "active track marker duplicate ID alone",
                Entry(TrackMarkerScene.Structure, duplicateMarkerId: true),
                new[] { Problem(InspectionProblemKind.DuplicateMarkerId, "shared ID") },
                null,
                new[] { (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None) }
            ),
            (
                "inactive track marker duplicate ID alone",
                Entry(TrackMarkerScene.Structure, enabled: false, duplicateMarkerId: true, markerIdNote: "shared note"),
                Array.Empty<InspectionProblem>(),
                null,
                new[] { (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None) }
            ),
            (
                "active track marker duplicate ID blocks binding and follow repairs and stands first",
                Entry(TrackMarkerScene.Structure, duplicateMarkerId: true),
                new[]
                {
                    Problem(InspectionProblemKind.MarkerBinding, "missing segment"),
                    Problem(InspectionProblemKind.DuplicateMarkerId, "shared ID"),
                    Problem(InspectionProblemKind.FollowAnchor, "lost anchor"),
                },
                null,
                new[]
                {
                    (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None),
                    (InspectionProblemKind.MarkerBinding, ProblemRepair.TrackBinding, ProblemRepair.DuplicateMarkerId),
                    (InspectionProblemKind.FollowAnchor, ProblemRepair.FollowAnchor, ProblemRepair.DuplicateMarkerId),
                }
            ),
            (
                "inactive track marker duplicate ID synthesizes first and blocks follow repair",
                Entry(TrackMarkerScene.Structure, enabled: false, duplicateMarkerId: true, markerIdNote: "shared note"),
                new[] { Problem(InspectionProblemKind.FollowAnchor, "lost anchor") },
                null,
                new[]
                {
                    (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None),
                    (InspectionProblemKind.FollowAnchor, ProblemRepair.FollowAnchor, ProblemRepair.DuplicateMarkerId),
                }
            ),
            (
                "milepost duplicate ID blocks marker distance repair",
                Entry(MilepostScene.Structure, FamilyId.Milepost, duplicateMarkerId: true),
                new[]
                {
                    Problem(InspectionProblemKind.MarkerDistance, "too far"),
                    Problem(InspectionProblemKind.DuplicateMarkerId, "shared ID"),
                },
                null,
                new[]
                {
                    (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None),
                    (InspectionProblemKind.MarkerDistance, ProblemRepair.TrackBinding, ProblemRepair.DuplicateMarkerId),
                }
            ),
            (
                "crossing pad geometry alone",
                Entry(CrossingPadScene.Structure, FamilyId.CrossingPad),
                new[] { Problem(InspectionProblemKind.PadGeometry, "cannot rebuild pad") },
                null,
                new[] { (InspectionProblemKind.PadGeometry, ProblemRepair.TrackBinding, ProblemRepair.None) }
            ),
            (
                "crossing pad duplicate ID blocks pad geometry repair",
                Entry(CrossingPadScene.Structure, FamilyId.CrossingPad, duplicateMarkerId: true),
                new[]
                {
                    Problem(InspectionProblemKind.PadGeometry, "cannot rebuild pad"),
                    Problem(InspectionProblemKind.DuplicateMarkerId, "shared ID"),
                },
                null,
                new[]
                {
                    (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None),
                    (InspectionProblemKind.PadGeometry, ProblemRepair.TrackBinding, ProblemRepair.DuplicateMarkerId),
                }
            ),
            (
                "crossing pad cannot repair follow anchor",
                Entry(CrossingPadScene.Structure, FamilyId.CrossingPad),
                new[] { Problem(InspectionProblemKind.FollowAnchor, "lost anchor") },
                null,
                new[] { (InspectionProblemKind.FollowAnchor, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "starter placement marker cut alone",
                Entry(StarterPlacementScene.Structure, FamilyId.StarterPlacement),
                new[] { Problem(InspectionProblemKind.StarterCut, "cut does not fit") },
                null,
                new[] { (InspectionProblemKind.StarterCut, ProblemRepair.StarterLocation, ProblemRepair.None) }
            ),
            (
                "starter placement marker missing binding alone",
                Entry(StarterPlacementScene.Structure, FamilyId.StarterPlacement),
                new[] { Problem(InspectionProblemKind.MarkerBinding, "missing segment") },
                null,
                new[] { (InspectionProblemKind.MarkerBinding, ProblemRepair.StarterLocation, ProblemRepair.None) }
            ),
            (
                "starter placement marker duplicate ID blocks starter cut repair",
                Entry(StarterPlacementScene.Structure, FamilyId.StarterPlacement, duplicateMarkerId: true),
                new[]
                {
                    Problem(InspectionProblemKind.StarterCut, "cut does not fit"),
                    Problem(InspectionProblemKind.DuplicateMarkerId, "shared ID"),
                },
                null,
                new[]
                {
                    (InspectionProblemKind.DuplicateMarkerId, ProblemRepair.DuplicateMarkerId, ProblemRepair.None),
                    (InspectionProblemKind.StarterCut, ProblemRepair.StarterLocation, ProblemRepair.DuplicateMarkerId),
                }
            ),
            (
                "construction controller segments and follow are independent",
                Entry(ConstructionSceneryScene.Structure, FamilyId.BridgeConstruction),
                new[]
                {
                    Problem(InspectionProblemKind.ConstructionSegments, "missing segment"),
                    Problem(InspectionProblemKind.FollowAnchor, "lost anchor"),
                },
                null,
                new[]
                {
                    (
                        InspectionProblemKind.ConstructionSegments,
                        ProblemRepair.ConstructionSegments,
                        ProblemRepair.None
                    ),
                    (InspectionProblemKind.FollowAnchor, ProblemRepair.FollowAnchor, ProblemRepair.None),
                }
            ),
            (
                "rail bridge holding construction segments repairs them",
                Entry(SceneObjects.Structure, FamilyId.SceneObject),
                new[] { Problem(InspectionProblemKind.ConstructionSegments, "missing segment") },
                true,
                new[]
                {
                    (
                        InspectionProblemKind.ConstructionSegments,
                        ProblemRepair.ConstructionSegments,
                        ProblemRepair.None
                    ),
                }
            ),
            (
                "scene object without construction segments has no construction repair",
                Entry(SceneObjects.Structure, FamilyId.SceneObject),
                new[] { Problem(InspectionProblemKind.ConstructionSegments, "missing segment") },
                false,
                new[] { (InspectionProblemKind.ConstructionSegments, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "crossing controller detection and follow are independent",
                Entry(CrossingCoverageScene.Structure, FamilyId.CrossingController),
                new[]
                {
                    Problem(InspectionProblemKind.CrossingDetection, "circuit lost track"),
                    Problem(InspectionProblemKind.FollowAnchor, "lost anchor"),
                },
                null,
                new[]
                {
                    (InspectionProblemKind.CrossingDetection, ProblemRepair.CrossingCoverage, ProblemRepair.None),
                    (InspectionProblemKind.FollowAnchor, ProblemRepair.FollowAnchor, ProblemRepair.None),
                }
            ),
            (
                "crossing mast has no coverage repair",
                Entry(ExistingEquipmentScene.MastStructure, FamilyId.CrossingMast),
                new[] { Problem(InspectionProblemKind.CrossingDetection, "missing span") },
                null,
                new[] { (InspectionProblemKind.CrossingDetection, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "track span binding has no direct repair",
                Entry(null, FamilyId.TrackSpan),
                new[] { Problem(InspectionProblemKind.SpanBinding, "lower end missing") },
                null,
                new[] { (InspectionProblemKind.SpanBinding, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "refused modification has no single-tab repair",
                Entry(TrackMarkerScene.Structure),
                new[] { Problem(InspectionProblemKind.Modification, "Modification refused.") },
                null,
                new[] { (InspectionProblemKind.Modification, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "unrepairable other problem has no repair",
                Entry(ConstructionSceneryScene.Structure, FamilyId.BridgeConstruction),
                new[] { Problem(InspectionProblemKind.Other, "Missing object controlled by track construction") },
                null,
                new[] { (InspectionProblemKind.Other, ProblemRepair.None, ProblemRepair.None) }
            ),
            (
                "inspection-only object with duplicate marker ID and binding offers no repairs",
                Entry(null, FamilyId.TrackMarker, duplicateMarkerId: true),
                new[] { Problem(InspectionProblemKind.MarkerBinding, "missing segment") },
                null,
                new[] { (InspectionProblemKind.MarkerBinding, ProblemRepair.None, ProblemRepair.None) }
            ),
        };

        foreach (var (name, entry, problems, holdsSegments, expected) in cases)
        {
            var actual = ObjectProblems.List(entry, problems, holdsConstructionSegments: holdsSegments);
            var got = actual.Select(item => (item.Kind, item.Repair, item.RequiresFirst)).ToArray();
            Assert(
                got.SequenceEqual(expected),
                name + ": got [" + String.Join(", ", got) + "], expected [" + String.Join(", ", expected) + "]"
            );
            foreach (var item in actual)
            {
                Assert(!String.IsNullOrWhiteSpace(item.ShortLine), name + ": short line present");
                Assert(!String.IsNullOrWhiteSpace(item.FullText), name + ": full text present");
                Assert(item.CanRepair == (item.Repair != ProblemRepair.None), name + ": CanRepair matches Repair");
                Assert(
                    !item.CanRepair || !String.IsNullOrWhiteSpace(item.RepairTip),
                    name + ": repairable problem has repair tip"
                );
                Assert(
                    (item.RequiresFirst == ProblemRepair.None) == (item.PrerequisiteReason == null),
                    name + ": prerequisite reason matches RequiresFirst"
                );
            }
        }
    }

    static void RepairedMarkerBindingEnrichesFullTextAndDropsDuplicateLine()
    {
        var entry = Entry(
            TrackMarkerScene.Structure,
            duplicateMarkerId: false,
            markerLocation: new TrackLocation("Smissing", "a", 5)
        );
        var actual = ObjectProblems.List(
            entry,
            new[] { Problem(InspectionProblemKind.MarkerBinding, "Marker has a broken binding.") },
            repairedMarkerId: "Mdup"
        );
        Assert(
            actual.Count == 1
                && actual[0].Kind == InspectionProblemKind.MarkerBinding
                && actual[0].Repair == ProblemRepair.TrackBinding
                && actual[0].RequiresFirst == ProblemRepair.None
                && actual[0].FullText.Contains("Mdup")
                && actual[0].FullText.Contains("Smissing"),
            "After duplicate ID repair, only binding remains with enriched full text and unlocked repair"
        );
    }
}
