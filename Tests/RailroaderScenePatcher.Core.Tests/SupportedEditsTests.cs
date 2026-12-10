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

static class SupportedEditsTests {
    static SceneObservation Entry(string family, string structure, string operations, string path = "World/X",
        string component = "UnityEngine.Transform", IEnumerable<string> bindings = null, IEnumerable<string> dependencies = null,
        string groupPath = null, string holderPath = null, BridgeKind bridge = BridgeKind.None, bool active = true,
        string only = null, object handle = null, IEnumerable<ObservedReference> references = null, Refusal refusal = null, GroundMaskHolders groundMask = null,
        string groupMove = null, IEnumerable<string> readers = null) =>
        new SceneObservation(handle ?? new object(), new TargetIdentity("scene", path, component, structure), family, active,
            new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 }, BindingLines.Of(bindings ?? Array.Empty<string>()), dependencies ?? Array.Empty<string>(),
            Array.Empty<string>(), only ?? operations, new SceneObservationDetails {
                InspectionOnly = only, GroupPath = groupPath, HolderPath = holderPath, Bridge = bridge, ConnectionReferences = references, Refusal = refusal,
                GroundMask = groundMask, GroupMoveRefusal = groupMove, SetupReaders = readers
            });

    static string Signature(SceneObservation entry, SupportedEdits.Live live = null) {
        var edits = SupportedEdits.Of(entry, live);
        return "+" + String.Join(",", edits.Where(e => e.Reason == null).Select(e => e.Key))
            + "|-" + String.Join(",", edits.Where(e => e.Reason != null).Select(e => e.Key + "=" + e.Code));
    }

    public static void Run() {
        CrossingControllerOffersTheWholeMoveAndItsConnections();
        EveryBaseMapObjectListsItsEdits();
        FictionalObjectsListTheirEdits();
        WhatTheWorldAddsChangesTheList();
        ModeAlignmentAndBindingHoldersHoldAcrossBaseMap();
        PatternRefusalsPropagateTypedCodes();
        AnAbsentSceneBlocksEveryEdit();
        LiveRefusalsPropagateTypedCodes();
        GroupsThatCantMoveAsAWholeHaveNoPlacementModes();
        EditsWithoutARealRiskAreOffered();
        EachRealRiskRefusalHasAnOfferedCounterpart();
        Console.WriteLine("PASS: supported edits");
    }

    // Edits that were refused without a real risk (#241): the shared rule set now offers them.
    static void EditsWithoutARealRiskAreOffered() {
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations, readers: new[] { StarterPlacements.ReaderPrefix + "Kitchen: 3 cars" });
        foreach (var (name, entry, live, key) in new (string, SceneObservation, SupportedEdits.Live, string)[] {
            ("road bridge", Entry(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.GroupOperations, bridge: BridgeKind.Road), null, SupportedEdits.Follow),
            ("road bridge part", Entry(SceneObjectRules.ChildFamily, ChildObjects.Structure, ObjectOperations.PartOperations, groupPath: "World/G", bridge: BridgeKind.Road), null, SupportedEdits.Follow),
            ("crossbuck", Entry(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.CrossbuckOperations), null, SupportedEdits.Follow),
            ("milepost", Entry("Milepost", MilepostScene.Structure, "Edits"), null, SupportedEdits.Follow),
            ("location sign", Entry("Location sign", LocationSigns.Structure, "Edits"), null, SupportedEdits.Follow),
            ("bridge", Entry("Bridge", BridgeScene.Structure, "Edits"), null, SupportedEdits.Follow),
            ("station map icon", Entry("Station map icon", StationMapIconRules.Structure, "Edits"), null, SupportedEdits.Follow),
            ("spawn point", Entry("Spawn point", SpawnPoints.Structure, "Edits"), null, SupportedEdits.Follow),
            ("mast", Entry(ExistingEquipmentScene.MastFamily, ExistingEquipmentScene.MastStructure, ObjectOperations.MastOperations), null, SupportedEdits.Follow),
            ("bell rotation", Entry(ExistingEquipmentScene.BellFamily, ExistingEquipmentScene.BellStructure, ObjectOperations.BellOperations), null, SupportedEdits.Rotate),
            ("bell following", Entry(ExistingEquipmentScene.BellFamily, ExistingEquipmentScene.BellStructure, ObjectOperations.BellOperations), null, SupportedEdits.Follow),
            ("crossing controller", Entry("Grade crossing controller", CrossingCoverageScene.Structure, ObjectOperations.CrossingControllerOperations), null, SupportedEdits.Follow),
            ("crossing object", Entry(CrossingObjectScene.Family, CrossingObjectScene.Structure, ObjectOperations.CrossingObjectOperations), null, SupportedEdits.Follow),
            ("starter move", starter, null, SupportedEdits.Move), ("starter rotation", starter, null, SupportedEdits.Rotate),
            ("starter following", starter, null, SupportedEdits.Follow), ("starter activity", starter, new SupportedEdits.Live { Enabled = true }, SupportedEdits.Activity),
        }) Check(SupportedEdits.Of(entry, live).Single(e => e.Key == key).Reason == null, name + " offers " + key);
    }

    // Each refusal that stays names its real risk and is paired with an object of the same kind where the edit is offered.
    static void EachRealRiskRefusalHasAnOfferedCounterpart() {
        var scenery = Entry(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.GroupOperations);
        var mast = Entry(ExistingEquipmentScene.MastFamily, ExistingEquipmentScene.MastStructure, ObjectOperations.MastOperations);
        var crossbuck = Entry(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.CrossbuckOperations);
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, ObjectOperations.MarkerOperations, active: false);
        foreach (var (name, refused, refusedLive, offered, offeredLive, key, code) in new (string, SceneObservation, SupportedEdits.Live, SceneObservation, SupportedEdits.Live, string, RefusalCode)[] {
            ("group holding track markers", scenery, new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.MarkerActivity, SceneObjectRules.MarkerActivityRefusal) }, scenery, null, SupportedEdits.Activity, RefusalCode.MarkerActivity),
            ("crossing controller", Entry("Grade crossing controller", CrossingCoverageScene.Structure, ObjectOperations.CrossingControllerOperations), null, mast, null, SupportedEdits.Activity, RefusalCode.CrossingNoActivity),
            ("crossing object", Entry(CrossingObjectScene.Family, CrossingObjectScene.Structure, ObjectOperations.CrossingObjectOperations), null, crossbuck, null, SupportedEdits.Activity, RefusalCode.CrossingObjectActivity),
            ("culler-switched mast", mast, new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.Camera, EditReasons.Camera) }, mast, null, SupportedEdits.Activity, RefusalCode.Camera),
            ("group-driven marker enable", Entry("Generic track marker", TrackMarkerScene.Structure, ObjectOperations.MarkerOperations, bindings: new[] { "Activity follows track group G1" }, active: false), null, marker, null, SupportedEdits.Activity, RefusalCode.GroupEnable),
        }) {
            var edit = SupportedEdits.Of(refused, refusedLive).Single(e => e.Key == key);
            Check(edit.Code == code && !String.IsNullOrEmpty(edit.Reason) && SupportedEdits.Of(offered, offeredLive).Single(e => e.Key == key).Reason == null, name + ": " + key + " refused with " + code + ", offered on its counterpart");
        }
    }

    static void GroupsThatCantMoveAsAWholeHaveNoPlacementModes() {
        const string station = "World/Large Scenery/Alarka Jct/Alarka Jct Station", depot = "World/Large Scenery/Alarka/Alarka Depot";
        var map = new BaseMapFixture(new[] {
            new BaseMapObject { Listed = false, Path = station + "/Station Agent", Components = new[] { "Model.StationAgent", "UnityEngine.BoxCollider" }, At = new[] { 1733.0, 1473 } },
            new BaseMapObject { Listed = false, Path = depot + "/Construction", Components = new[] { SceneObjectRules.ConstructionController }, At = new[] { 4180.0, -3133 } },
        });
        var plain = new BaseMapFixture();
        foreach (var (path, code) in new[] { (station, RefusalCode.StationClickSpots), (depot, RefusalCode.ConstructionController) }) {
            var verdict = map.Verdicts.Single(v => v.Path == path);
            Check(verdict.Disposition == GroupDisposition.InspectionOnly && verdict.ReasonIsSentence
                && plain.Verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.Group, path + " inspection-only");
            var o = map.Objects.First(m => m.Listed && m.Path == path);
            var refusal = ObjectOperations.GroupInspectionOnlyRefusal(verdict, o.Family);
            var entry = Entry(o.Family, null, refusal?.Detail, path, only: refusal?.Detail, refusal: refusal, groupMove: ObjectOperations.GroupMoveRefusal(verdict));
            Check(SupportedEdits.Of(entry, new SupportedEdits.Live { Present = true, Enabled = true }).All(e => e.Code == code)
                && SupportedEdits.WholeMoveRefusal(entry) != null && SupportedEdits.PlacementModes(entry).Count == 0, path + " blocks with " + code);
        }
        var group = plain.Objects.First(m => m.Listed && m.Path == station);
        var listed = Entry(group.Family, SceneObjects.Structure, ObjectOperations.GroupOperations, station);
        Check(SupportedEdits.WholeMoveRefusal(listed) == null
            && SupportedEdits.PlacementModes(listed).SequenceEqual(new[] { SupportedEdits.NumericMode, SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode }), "Listed group modes");
        var noFamilyRefusal = ObjectOperations.InspectionOnlyRefusal("Unrecognised family", false);
        var noFamily = Entry("Unrecognised family", null, noFamilyRefusal?.Detail, only: noFamilyRefusal?.Detail, refusal: noFamilyRefusal);
        Check(noFamilyRefusal?.Code == RefusalCode.Family && SupportedEdits.WholeMoveRefusal(noFamily) == null && SupportedEdits.PlacementModes(noFamily).Count == 4, "Inspection-only family modes");
        var worded = Entry(group.Family, null, "x", station, only: ObjectOperations.NotEditableAsGroupPrefix + "Reason.");
        var typed = Entry(group.Family, null, "x", station, only: "Any wording.", groupMove: "Any reason.");
        Check(SupportedEdits.WholeMoveRefusal(worded) == null && SupportedEdits.PlacementModes(worded).Count == 4
            && SupportedEdits.WholeMoveRefusal(typed) == "Any reason." && SupportedEdits.PlacementModes(typed).Count == 0, "Placement modes follow the typed group refusal, not its wording");
    }

    static void LiveRefusalsPropagateTypedCodes() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits");
        foreach (var problem in new[] { GameSwitchActivity.ProgressionMembersRefusalDetail, GameSwitchActivity.MapFeatureMembersRefusalDetail, GameSwitchActivity.UnsharedRefusalDetail })
            Check(SupportedEdits.Of(board, new SupportedEdits.Live { DisableProblem = problem }).Single(e => e.Key == SupportedEdits.Activity).Code == problem.Code, "Disable code " + problem.Code);

        var bell = Entry("Crossing bell", ExistingEquipmentScene.BellStructure, ObjectOperations.BellOperations, active: false);
        var bellEdits = SupportedEdits.Of(bell, new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.GameBuild, "missing") });
        Check(bellEdits.Single(e => e.Key == SupportedEdits.Move).Reason == null && bellEdits.Single(e => e.Key == SupportedEdits.Rotate).Reason == null
            && bellEdits.Single(e => e.Key == SupportedEdits.Follow).Reason == null && bellEdits.Single(e => e.Key == SupportedEdits.Activity).Code == RefusalCode.GameBuild, "Bell limits");

        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, ObjectOperations.MarkerOperations);
        Check(SupportedEdits.Of(marker, new SupportedEdits.Live { MarkerIdReason = ReplacementMarkerIdState.MarkerIdUnavailableRefusal("Generic track marker", true, null, 0, false) })
            .Single(e => e.Key == SupportedEdits.MarkerId).Code == RefusalCode.CurrentId, "Unreadable marker ID");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations,
            readers: new[] { StarterPlacements.ReaderPrefix + "a", StarterPlacements.ReaderPrefix + "b" });
        Check(SupportedEdits.Of(starter).Single(e => e.Key == SupportedEdits.Wreck).Code == RefusalCode.SeveralReaders, "Several readers block wreck");
    }

    static void AnAbsentSceneBlocksEveryEdit() {
        foreach (var entry in new[] {
            Entry("Grade crossing controller", CrossingCoverageScene.Structure, "Coverage"),
            Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations),
            Entry(SceneFamilies.BridgeConstruction, ConstructionSceneryScene.Structure, ObjectOperations.ConstructionSceneryOperations),
        }) Check(SupportedEdits.Of(entry, new SupportedEdits.Live { Present = false }).All(e => e.Code == RefusalCode.Scene), "Absent scene blocks " + entry.Family);
    }

    static void PatternRefusalsPropagateTypedCodes() {
        var patch = Doc(SceneMod("move", "scene", "World/X", "UnityEngine.Transform", "", new[] { 1.0, 2, 3 }));
        foreach (var code in new[] {
            RefusalCode.Scene, RefusalCode.SharedPath, RefusalCode.Structure, RefusalCode.ParentInactive, RefusalCode.AttachedOutOfDate,
            RefusalCode.References, RefusalCode.State, RefusalCode.Members, RefusalCode.OnMilepost, RefusalCode.OnCrossingPad,
            RefusalCode.TrackGroupActivity, RefusalCode.OnGroup, RefusalCode.CrossingPad, RefusalCode.SpawnPoints, RefusalCode.MapIcon,
            RefusalCode.StationClickSpots, RefusalCode.ConstructionController, RefusalCode.WholeGroup, RefusalCode.Parts, RefusalCode.Groups,
            RefusalCode.ControllerDisabled,
        }) {
            var refusal = new Refusal(code, "detail");
            var entry = Entry("Location sign", null, ObjectOperations.NotEditable("detail"), handle: new Box(), refusal: refusal);
            var expected = EditReasons.Short(refusal);
            Check(SupportedEdits.Of(entry).All(e => e.Code == code && e.Reason != null) && ObjectOperations.InspectorEditBlock(false, entry) == expected, "Code " + code);
            var feedback = new EditFeedback();
            var scene = new Scene { Observations = () => new[] { entry }, BeforeCapture = () => throw new RefusalException(refusal) };
            scene.Objects[entry.Identity.Path] = new List<object> { entry.Handle };
            var inventory = new SceneInventory(scene); inventory.Refresh();
            feedback.Run("Placement", "Move", null, inventory, entry, _ => new PatchEngine(scene).Apply(patch).Outcomes["move"]);
            Check(feedback.Messages.Count == 1 && feedback.Messages[0].Text.Contains(expected), "Engine propagates " + code);
        }
        Check(SupportedEdits.Of(Entry("Location sign", null, null)).All(e => e.Code == RefusalCode.State), "Null operations -> State");
        var noFamilyRefusal = ObjectOperations.InspectionOnlyRefusal("Unrecognised family", false);
        Check(SupportedEdits.Of(Entry("Unrecognised family", null, noFamilyRefusal?.Detail, refusal: noFamilyRefusal)).All(e => e.Code == RefusalCode.Family), "Unrecognised family -> Family");
        var custom = new Refusal(RefusalCode.Other, "custom detail");
        Check(EditReasons.Text(custom.Code) == null && EditReasons.Short(custom) == EditReasons.Structure && EditReasons.Message(custom.Code, custom.Detail) == "custom detail", "Custom refusal fallback");
    }

    static void WhatTheWorldAddsChangesTheList() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits of this family");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations, readers: new[] { StarterPlacements.ReaderPrefix + "Kitchen: 3 cars" });
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, ObjectOperations.MarkerOperations);
        foreach (var (entry, live, key, code) in new (SceneObservation, SupportedEdits.Live, string, RefusalCode)[] {
            (board, new SupportedEdits.Live { Enabled = false }, SupportedEdits.Activity, RefusalCode.None),
            (Entry("Generic track marker", TrackMarkerScene.Structure, "Edits of this family", bindings: new[] { "Activity follows track group G1" }, active: false), null, SupportedEdits.Activity, RefusalCode.GroupEnable),
            (Entry(ExistingEquipmentScene.MastFamily, ExistingEquipmentScene.MastStructure, ObjectOperations.MastOperations), new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.Camera, EditReasons.Camera) }, SupportedEdits.Activity, RefusalCode.Camera),
            (board, new SupportedEdits.Live { DisableProblem = GameSwitchActivity.UnsharedRefusalDetail }, SupportedEdits.Activity, RefusalCode.SharedActivity),
            (board, new SupportedEdits.Live { Enabled = false, DisableProblem = GameSwitchActivity.UnsharedRefusalDetail }, SupportedEdits.Activity, RefusalCode.None),
            (starter, null, SupportedEdits.Wreck, RefusalCode.None),
            (starter, new SupportedEdits.Live { StartersError = "missing" }, SupportedEdits.Wreck, RefusalCode.Setups),
            (marker, new SupportedEdits.Live { MarkerIdReason = ReplacementMarkerIdState.MarkerIdUnavailableRefusal("Generic track marker", true, "id", 0, false) }, SupportedEdits.MarkerId, RefusalCode.UniqueId),
        }) {
            var edit = SupportedEdits.Of(entry, live).Single(e => e.Key == key);
            Check(code == RefusalCode.None ? edit.Reason == null : edit.Code == code, key + " -> " + code);
        }

        Check(SupportedEdits.Of(marker, new SupportedEdits.Live { Present = false }).All(e => e.Code == RefusalCode.Scene), "Absent object");
        var swingRefusal = new Refusal(RefusalCode.SpawnPoints, ObjectOperations.NotYetSupported("groups that hold a spawn point"));
        Check(SupportedEdits.Of(Entry(SceneObjectRules.Family, null, null, only: swingRefusal.Detail, refusal: swingRefusal)).All(e => e.Code == RefusalCode.SpawnPoints), "Spawn points refusal");
        var refusedPad = Entry("Crossing pad marker", null, ObjectOperations.NotEditable("Missing script"), refusal: new Refusal(RefusalCode.Structure, "Missing script"));
        Check(SupportedEdits.Of(refusedPad).All(e => e.Code == RefusalCode.Structure) && SupportedEdits.Of(refusedPad).Any(e => e.Key == SupportedEdits.Binding), "Refused pad");
        var part = Entry(SceneObjectRules.ChildFamily, ChildObjects.Structure, ObjectOperations.PartOperations, groupPath: "World/G");
        Check(Signature(part) == Expected["rail bridge"], "Rail bridge part");
        Check(!SupportedEdits.Of(Entry(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.GroupOperations, bindings: new[] { "Marker segment: Abc" })).Any(e => e.Key == SupportedEdits.Binding), "No spurious binding edit");
        var unread = Entry("Generic track marker", null, ObjectOperations.NotEditable("scan error"), refusal: new Refusal(RefusalCode.References, "scan error"));
        Check(SupportedEdits.Of(unread).All(e => e.Code == RefusalCode.References) && SupportedEdits.Of(unread).Any(e => e.Key == SupportedEdits.Binding), "Unreadable marker");
        foreach (var family in new[] { "Generic track marker", "Milepost", "Crossing pad marker" })
            Check(SupportedEdits.Of(Entry(family, null, ObjectOperations.NotEditable("no track location"))).Single(e => e.Key == SupportedEdits.Binding).Code == RefusalCode.Structure, family + " refused binding");
    }

    static void ModeAlignmentAndBindingHoldersHoldAcrossBaseMap() {
        var map = new BaseMapFixture();
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var o in map.Objects.Where(o => o.Listed)) {
            var (entry, live, _, _) = Listed(map, o, verdicts);
            var edits = SupportedEdits.Of(entry, live);
            Check(edits.Any(e => e.Key == SupportedEdits.Binding) == (o.Family == "Generic track marker" || o.Family == "Milepost" || o.Family == "Crossing pad marker"), o.Path + " binding holder");
            foreach (var mode in new[] { SupportedEdits.NumericMode, SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode })
                Check((SupportedEdits.ModeReason(edits, mode) == null) == edits.Any(e => e.Key == (mode == SupportedEdits.FollowMode ? SupportedEdits.Follow : SupportedEdits.Move) && e.Reason == null), o.Path + " " + mode);
        }
    }

    const string Placed = "Move,Rotate,Follow a track,Activity";
    static readonly Dictionary<string, string> Expected = new Dictionary<string, string> {
        ["scenery"] = "+" + Placed + ",Duplicate|-", ["rail bridge"] = "+" + Placed + ",Duplicate|-", ["road bridge"] = "+" + Placed + ",Duplicate|-",
        ["construction root"] = "+" + Placed + ",Set construction segments,Duplicate|-", ["marker"] = "+" + Placed + ",Set track binding,Set replacement marker ID,Duplicate|-",
        ["pad"] = "+Activity,Set track binding,Set pad length,Set replacement marker ID,Duplicate|-Move=PadFollowsTrack,Rotate=PadFollowsTrack,Follow a track=PadFollowsTrack",
        ["milepost"] = "+" + Placed + ",Set track binding,Set replacement marker ID,Duplicate|-", ["mast"] = "+" + Placed + ",Duplicate|-",
        ["bell"] = "+" + Placed + "|-Duplicate=Other",
        ["crossing controller"] = "+Move,Rotate,Follow a track,Edit crossing coverage,Set crossing bell sound,Duplicate|-Activity=CrossingNoActivity",
        ["construction controller"] = "+Move,Rotate,Follow a track,Set construction segments|-Activity=ControllerNoActivity,Duplicate=Other",
        ["starter"] = "+" + Placed + ",Set track location,Set replacement marker ID|-Set whether the cars start derailed=NoReader,Duplicate=Other",
        ["detection span"] = "+|-Move=Crossing,Rotate=Crossing,Follow a track=Crossing,Activity=Crossing,Duplicate=Crossing",
        ["marker group"] = "+Move,Rotate,Follow a track,Duplicate|-Activity=MarkerActivity",
        ["refused marker"] = "+|-Move=Structure,Rotate=Structure,Follow a track=Structure,Activity=Structure,Set track binding=Structure,Duplicate=Structure",
    };

    static (SceneObservation Entry, SupportedEdits.Live Live, string Expected, string Class) Listed(BaseMapFixture map, BaseMapObject o, IReadOnlyDictionary<string, SceneObjectVerdict> verdicts) {
        var parent = o.Path.Substring(0, o.Path.LastIndexOf('/'));
        if (map.Objects.Count(other => other.Listed && other.Path == o.Path && other.Family == o.Family) > 1) Accepted(o);
        var references = new List<ObservedReference>();
        string operations = "Edits of this family", only = null, holder = null, cls;
        Refusal refusal = null, activity = null;
        var bridge = BridgeKind.None;
        if (o.TopSceneObject || o.ChildObject) {
            var root = o.TopSceneObject ? o.Path : map.Objects.Where(r => r.TopSceneObject && o.Path.StartsWith(r.Path + "/", StringComparison.Ordinal)).OrderByDescending(r => r.Path.Length).FirstOrDefault()?.Path;
            verdicts.TryGetValue(root ?? "", out var verdict);
            bridge = verdict?.Bridge ?? BridgeKind.None;
            if (o.TopSceneObject && o.Structure == null && verdict?.Disposition == GroupDisposition.Group) o.Structure = SceneObjects.Structure;
            if (o.TopSceneObject && o.Structure == null) { refusal = ObjectOperations.GroupInspectionOnlyRefusal(verdict, o.Family); only = refusal?.Detail; cls = "inspection-only group"; }
            else if (o.TopSceneObject && o.Components.Contains(SceneObjectRules.ConstructionController)) { references.Add(ObservedReference.ForId("Construction segment", ReferenceKind.Segment, "s1", ReferenceStatus.Observed, isBinding: true)); cls = "construction root"; }
            else if (o.TopSceneObject && verdict?.HoldsTrackMarkers == true) { activity = new Refusal(RefusalCode.MarkerActivity, SceneObjectRules.MarkerActivityRefusal); cls = "marker group"; }
            else cls = bridge == BridgeKind.Rail ? "rail bridge" : bridge == BridgeKind.Road ? "road bridge" : "scenery";
        } else if (o.Family == "Track span") {
            holder = map.Objects.Any(c => c.Listed && c.Path == parent && c.Structure == CrossingCoverageScene.Structure) ? parent : null;
            if (holder != null) { operations = ObjectOperations.DetectionSpanOperations; refusal = new Refusal(RefusalCode.Crossing, ObjectOperations.DetectionSpanOperations); cls = "detection span"; }
            else { operations = null; refusal = ObjectOperations.SpanInspectionOnlyRefusal(false); only = refusal?.Detail; cls = "track span"; }
        } else if (o.Structure == null && SupportedEdits.HoldsBinding(o.Family)) {
            operations = ObjectOperations.NotEditable("the marker adapter refused this marker"); refusal = new Refusal(RefusalCode.Structure, "the marker adapter refused this marker"); cls = "refused marker";
        } else cls = o.Structure == TrackMarkerScene.Structure ? "marker" : o.Structure == CrossingPadScene.Structure ? "pad" : o.Structure == MilepostScene.Structure ? "milepost"
            : o.Structure == ExistingEquipmentScene.MastStructure ? "mast" : o.Structure == ExistingEquipmentScene.BellStructure ? "bell" : o.Structure == CrossingCoverageScene.Structure ? "crossing controller"
            : o.Structure == ConstructionSceneryScene.Structure ? "construction controller" : o.Structure == StarterPlacementScene.Structure ? "starter"
            : o.Structure == LocationSigns.Structure || o.Structure == BridgeScene.Structure || o.Structure == StationMapIconRules.Structure || o.Structure == SpawnPoints.Structure ? "scenery" : "unknown " + o.Family + " " + o.Structure;
        var entry = Entry(o.Family, o.Structure, operations, o.Path, groupPath: o.ChildObject ? parent : null, holderPath: holder, bridge: o.TopSceneObject ? bridge : BridgeKind.None, only: only, references: references, refusal: refusal);
        Expected.TryGetValue(cls, out var text);
        return (entry, activity != null ? new SupportedEdits.Live { ActivitySwitched = activity } : null, text, cls);
    }

    static List<string> Mismatches(BaseMapFixture map, IEnumerable<BaseMapObject> objects, Dictionary<string, int> classes) {
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var o in objects.Where(o => o.Listed)) {
            var (entry, live, expected, cls) = Listed(map, o, verdicts);
            classes[cls] = classes.TryGetValue(cls, out var n) ? n + 1 : 1;
            var shown = Signature(entry, live);
            if (shown != expected) wrong.Add(o.Path + " (" + cls + "): " + shown);
        }
        return wrong;
    }

    static void EveryBaseMapObjectListsItsEdits() {
        var map = new BaseMapFixture(); var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, map.Objects, classes);
        Check(wrong.Count == 0 && classes.Keys.All(cls => !cls.StartsWith("unknown", StringComparison.Ordinal)), "Base-map edits: " + String.Join(" || ", wrong.Take(6)));
        foreach (var cls in new[] { "scenery", "rail bridge", "road bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller", "construction controller", "starter", "detection span", "marker group", "refused marker" })
            Check(classes.ContainsKey(cls), "Base-game map has " + cls);
    }

    static readonly Dictionary<string, string> Structures = new Dictionary<string, string> {
        ["Generic track marker"] = TrackMarkerScene.Structure, ["Location sign"] = LocationSigns.Structure, ["Milepost"] = MilepostScene.Structure, ["Crossing pad marker"] = CrossingPadScene.Structure,
        ["Grade crossing controller"] = CrossingCoverageScene.Structure, ["Crossing mast"] = ExistingEquipmentScene.MastStructure, ["Crossing bell"] = ExistingEquipmentScene.BellStructure,
        ["Spawn point"] = SpawnPoints.Structure, ["Station map icon"] = StationMapIconRules.Structure, ["Bridge"] = BridgeScene.Structure,
    };
    static BaseMapObject Accepted(BaseMapObject o) { if (o.Structure == null && o.Family != null && Structures.TryGetValue(o.Family, out var s)) o.Structure = s; return o; }

    static void FictionalObjectsListTheirEdits() {
        var fiction = SceneClassificationTests.Fictions().Select(Accepted).Concat(new[] {
            new BaseMapObject { Listed = true, Path = "World/Large Scenery/Judson/Judson Bridge", Family = "Bridge", Structure = BridgeScene.Structure, Components = new[] { "UnityEngine.MeshCollider" }, At = new[] { -9210.0, -3210 } },
            new BaseMapObject { Listed = true, Path = "World/Roads Hewitt/Grade Crossing - Main St/Bell", Family = "Crossing bell", Structure = ExistingEquipmentScene.BellStructure, Components = new[] { "Track.Crossings.CrossingBell" }, At = new[] { -13812.0, -8182 } },
        }).ToArray();
        var map = new BaseMapFixture(fiction); var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, fiction, classes);
        Check(wrong.Count == 0, "Fictional edits: " + String.Join(" || ", wrong.Take(6)));
        foreach (var cls in new[] { "scenery", "road bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller" })
            Check(classes.ContainsKey(cls), "Fictional has " + cls);
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var path in new[] { "World/Roads Judson/Crossing Unprotected - Mill Road/Sign-Crossing0 (1)", "World/Roads Judson/Crossing Unprotected - Mill Road/Crossing Pad", "World/Mile Posts/M-12",
            "World/Map Labels/Station Icons/Judson Station", "World/POIs/Judson", "World/Large Scenery/Judson/Judson Bridge", "World/Signs/Whistle Post - Judson", "World/Roads Hewitt/Hewitt Road Bridge 30m" }) {
            var o = fiction.First(f => f.Path == path);
            var (entry, live, expected, cls) = Listed(map, o, verdicts);
            var mask = new GroundMaskHolders(true, new[] { o.Name }, true, o.TopSceneObject || o.ChildObject, o.TopSceneObject);
            var masked = Entry(entry.Family, entry.Identity.Structure, entry.Operations, entry.Identity.Path, bindings: entry.OtherBindings.Select(binding => binding.Line), readers: entry.SetupReaders, groupPath: entry.GroupPath, holderPath: entry.HolderPath, bridge: entry.Bridge,
                dependencies: new[] { mask.Dependency }, groundMask: mask);
            Check(masked.GroundMask != null && Signature(masked, live) == expected, path + " (" + cls + ")");
        }
        var crossbuck = fiction.First(f => f.Path.EndsWith("Sign-Crossing0 (1)", StringComparison.Ordinal));
        Check(verdicts.TryGetValue(crossbuck.Path, out var verdict) && verdict.Crossbuck && Listed(map, crossbuck, verdicts).Expected.StartsWith("+Move,", StringComparison.Ordinal), "Fictional crossbuck");
    }

    static void CrossingControllerOffersTheWholeMoveAndItsConnections() {
        var controller = Entry("Grade crossing controller", CrossingCoverageScene.Structure, ObjectOperations.CrossingControllerOperations, component: CrossingCoverageScene.ComponentType);
        var edits = SupportedEdits.Of(controller);
        Check(Signature(controller) == Expected["crossing controller"] && SupportedEdits.ModeReason(edits, SupportedEdits.FollowMode) == null, "Controller signature and Follow");
        foreach (var mode in new[] { SupportedEdits.NumericMode, SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode }) Check(SupportedEdits.ModeReason(edits, mode) == null, "Controller " + mode);
        var blocked = SupportedEdits.Of(controller, new SupportedEdits.Live { WholeMoveReason = new Refusal(RefusalCode.GameBuild) });
        foreach (var key in new[] { SupportedEdits.Move, SupportedEdits.Rotate, SupportedEdits.Follow }) Check(blocked.Single(e => e.Key == key).Code == RefusalCode.GameBuild, key + " GameBuild");
        foreach (var mode in new[] { SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode }) Check(SupportedEdits.ModeBlock(blocked, mode, true) != null, mode + " blocked");
        Check(SupportedEdits.ModeBlock(blocked, SupportedEdits.NumericMode, true) == null && SupportedEdits.ModeReason(blocked, SupportedEdits.NumericMode) != null, "Numeric keeps reason");
    }
}

static class EditEntries {
    public static SceneObservation Of(string family, string? structure, string? operations, BridgeKind bridge = BridgeKind.None, Refusal refusal = null) =>
        new SceneObservation(new object(), new TargetIdentity("scene", "World/Edit", "UnityEngine.Transform", structure), family, true, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(), new string[0], new string[0], operations, new SceneObservationDetails { Bridge = bridge, Refusal = refusal });
}
