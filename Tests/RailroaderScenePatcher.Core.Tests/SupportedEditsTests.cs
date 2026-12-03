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

// Supported edits capability and refusal-code matrix across base-map, fictional, and live-world entries.
static class SupportedEditsTests {
    static void Check(bool value, string message) { if (!value) throw new Exception("Supported edits: " + message); }

    static SceneObservation Entry(string family, string structure, string operations, string path = "World/X", string component = "UnityEngine.Transform", IEnumerable<string> bindings = null,
        IEnumerable<string> dependencies = null, string groupPath = null, string holderPath = null, BridgeKind bridge = BridgeKind.None, bool active = true, string only = null, object handle = null,
        IEnumerable<ObservedReference> references = null, Refusal refusal = null) =>
        new SceneObservation(handle ?? new object(), new TargetIdentity("scene", path, component, structure), family, active, new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            bindings ?? new string[0], dependencies ?? new string[0], new string[0], only ?? operations, inspectionOnly: only, groupPath: groupPath, holderPath: holderPath, bridge: bridge,
            connectionReferences: references, refusal: refusal);

    static string Signature(SceneObservation entry, SupportedEdits.Live live = null) {
        var edits = SupportedEdits.Of(entry, live);
        var avail = String.Join(",", edits.Where(e => e.Reason == null).Select(e => e.Key));
        var unavail = String.Join(",", edits.Where(e => e.Reason != null).Select(e => e.Key + "=" + e.Code));
        return "+" + avail + "|-" + unavail;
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
        Console.WriteLine("PASS: supported edits");
    }

    static void GroupsThatCantMoveAsAWholeHaveNoPlacementModes() {
        const string station = "World/Large Scenery/Alarka Jct/Alarka Jct Station", depot = "World/Large Scenery/Alarka/Alarka Depot";
        var map = new BaseMapFixture(new[] {
            new BaseMapObject { Listed = false, Path = station + "/Station Agent", Components = new[] { "Model.StationAgent", "UnityEngine.BoxCollider" }, At = new[] { 1733.0, 1473 } },
            new BaseMapObject { Listed = false, Path = depot + "/Construction", Components = new[] { SceneObjectRules.ConstructionController }, At = new[] { 4180.0, -3133 } },
        });
        var plain = new BaseMapFixture();
        foreach (var (path, code) in new[] {
            (station, RefusalCode.StationClickSpots),
            (depot, RefusalCode.ConstructionController),
        }) {
            var verdict = map.Verdicts.Single(v => v.Path == path);
            Check(verdict.Disposition == GroupDisposition.InspectionOnly && verdict.ReasonIsSentence, path + " is inspection only");
            Check(plain.Verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.Group, path + " is a listed group without the added object");
            var o = map.Objects.First(m => m.Listed && m.Path == path);
            var onlyRefusal = CommandBand.GroupInspectionOnlyRefusal(verdict, o.Family);
            var entry = Entry(o.Family, null, onlyRefusal.Detail, path, only: onlyRefusal.Detail, refusal: onlyRefusal);
            var edits = SupportedEdits.Of(entry, new SupportedEdits.Live { Present = true, Enabled = true });
            Check(edits.All(e => e.Code == code), path + " blocks every edit with " + code);
            Check(SupportedEdits.WholeMoveRefusal(entry) != null && SupportedEdits.PlacementModes(entry).Count == 0, path + ": no placement modes");
        }
        var group = plain.Objects.First(m => m.Listed && m.Path == station);
        var listed = Entry(group.Family, SceneObjects.Structure, CommandBand.GroupOperations, station);
        Check(SupportedEdits.WholeMoveRefusal(listed) == null && SupportedEdits.PlacementModes(listed).SequenceEqual(new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode }), "a listed group keeps its placement modes");
        var noFamilyRefusal = CommandBand.InspectionOnlyRefusal("Unrecognised family", false);
        var noFamily = Entry("Unrecognised family", null, noFamilyRefusal.Detail, only: noFamilyRefusal.Detail, refusal: noFamilyRefusal);
        Check(SupportedEdits.WholeMoveRefusal(noFamily) == null && SupportedEdits.PlacementModes(noFamily).Count == 4, "an inspection-only family keeps its modes");
    }

    static void LiveRefusalsPropagateTypedCodes() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits");
        foreach (var problem in new[] { GameSwitchActivity.ProgressionMembersRefusalDetail, GameSwitchActivity.MapFeatureMembersRefusalDetail, GameSwitchActivity.UnsharedRefusalDetail })
            Check(SupportedEdits.Of(board, new SupportedEdits.Live { DisableProblem = problem }).Single(e => e.Key == SupportedEdits.Activity).Code == problem.Code, "live disable problem code: " + problem.Code);
        var bell = Entry("Crossing bell", ExistingEquipmentScene.BellStructure, CommandBand.BellOperations, active: false);
        var bellEdits = SupportedEdits.Of(bell, new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.GameBuild, "missing method") });
        Check(bellEdits.Single(e => e.Key == SupportedEdits.Move).Reason == null
            && bellEdits.Single(e => e.Key == SupportedEdits.Rotate).Code == RefusalCode.BellNoRotation
            && bellEdits.Single(e => e.Key == SupportedEdits.Follow).Code == RefusalCode.Fixed
            && bellEdits.Single(e => e.Key == SupportedEdits.Activity).Code == RefusalCode.GameBuild, "bell build limit");
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, CommandBand.MarkerOperations);
        Check(SupportedEdits.Of(marker, new SupportedEdits.Live { MarkerIdReason = CommandBand.MarkerIdUnavailableRefusal("Generic track marker", true, null, 0, false) })
            .Single(e => e.Key == SupportedEdits.MarkerId).Code == RefusalCode.CurrentId, "unreadable marker ID");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations,
            bindings: new[] { StarterPlacements.ReaderPrefix + "a", StarterPlacements.ReaderPrefix + "b" });
        Check(SupportedEdits.Of(starter).Single(e => e.Key == SupportedEdits.Wreck).Code == RefusalCode.SeveralReaders, "several readers block Start derailed");
    }

    static void AnAbsentSceneBlocksEveryEdit() {
        foreach (var entry in new[] {
            Entry("Grade crossing controller", CrossingCoverageScene.Structure, "Coverage"),
            Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations),
            Entry(SceneFamilies.BridgeConstruction, ConstructionSceneryScene.Structure, CommandBand.ConstructionSceneryOperations),
        }) {
            var edits = SupportedEdits.Of(entry, new SupportedEdits.Live { Present = false });
            Check(edits.All(e => e.Code == RefusalCode.Scene), "an absent " + entry.Family + " blocks every edit with RefusalCode.Scene");
        }
    }

    static void PatternRefusalsPropagateTypedCodes() {
        var codes = new[] {
            RefusalCode.Scene, RefusalCode.SharedPath, RefusalCode.Structure, RefusalCode.ParentInactive, RefusalCode.AttachedOutOfDate,
            RefusalCode.References, RefusalCode.State, RefusalCode.Members, RefusalCode.OnMilepost, RefusalCode.OnCrossingPad,
            RefusalCode.TrackGroupActivity, RefusalCode.OnGroup, RefusalCode.CrossingPad, RefusalCode.SpawnPoints, RefusalCode.MapIcon,
            RefusalCode.StationClickSpots, RefusalCode.ConstructionController, RefusalCode.WholeGroup, RefusalCode.Parts, RefusalCode.Groups,
            RefusalCode.ControllerDisabled,
        };
        foreach (var code in codes) {
            var refusal = new Refusal(code, "detail");
            var entry = Entry("Location sign", null, CommandBand.NotEditable("detail"), handle: new Box(), refusal: refusal);
            var edits = SupportedEdits.Of(entry);
            Check(edits.All(e => e.Code == code && e.Reason != null), "edits carry typed refusal code: " + code);
            var expected = EditReasons.Short(refusal);
            Check(CommandBand.InspectorEditBlock(false, entry) == expected, "footer reason matches EditReasons.Short for " + code);
            var feedback = new EditFeedback();
            var scene = new Scene { Observations = () => new[] { entry }, BeforeCapture = () => throw new RefusalException(refusal) };
            scene.Objects[entry.Identity.Path] = new List<object> { entry.Handle };
            var inventory = new SceneInventory(scene);
            inventory.Refresh();
            const string patch = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"World/X\",\"component\":\"UnityEngine.Transform\"},\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}}}";
            feedback.Run("Placement", "Move", null, inventory, entry, _ => new PatchEngine(scene).Apply(patch).Outcomes["move"]);
            Check(feedback.Messages.Count == 1 && feedback.Messages[0].Text.Contains(expected), "engine refusal propagates " + code);
        }
        var noState = Entry("Location sign", null, null);
        Check(SupportedEdits.Of(noState).All(e => e.Code == RefusalCode.State), "an empty operations list uses RefusalCode.State");
        var noFamilyRefusal = CommandBand.InspectionOnlyRefusal("Unrecognised family", false);
        var noFamily = Entry("Unrecognised family", null, noFamilyRefusal.Detail, refusal: noFamilyRefusal);
        Check(SupportedEdits.Of(noFamily).All(e => e.Code == RefusalCode.Family), "an inspection-only family uses RefusalCode.Family");
        var custom = Refusal.Custom("custom detail");
        Check(EditReasons.Text(custom.Code) == null && EditReasons.Short(custom) == EditReasons.Structure && EditReasons.Message(custom) == "custom detail", "a custom refusal falls back cleanly");
    }

    static void WhatTheWorldAddsChangesTheList() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits of this family");
        Check(SupportedEdits.Of(board, new SupportedEdits.Live { Enabled = false }).Single(e => e.Key == SupportedEdits.Activity).Reason == null, "an inactive object offers Enable");
        var follower = Entry("Generic track marker", TrackMarkerScene.Structure, "Edits of this family", bindings: new[] { "Activity follows track group G1" }, active: false);
        Check(SupportedEdits.Of(follower).Single(e => e.Key == SupportedEdits.Activity).Code == RefusalCode.GroupEnable, "an inactive group follower takes Clear activity");
        var mast = Entry(ExistingEquipmentScene.MastFamily, ExistingEquipmentScene.MastStructure, CommandBand.MastOperations);
        Check(SupportedEdits.Of(mast, new SupportedEdits.Live { ActivitySwitched = new Refusal(RefusalCode.Camera, CommandBand.EquipmentSwitched) })
            .Single(e => e.Key == SupportedEdits.Activity).Code == RefusalCode.Camera, "camera-switched equipment takes no activity setting");
        Check(SupportedEdits.Of(board, new SupportedEdits.Live { DisableProblem = GameSwitchActivity.UnsharedRefusalDetail }).Single(e => e.Key == SupportedEdits.Activity).Code == RefusalCode.SharedActivity
            && SupportedEdits.Of(board, new SupportedEdits.Live { Enabled = false, DisableProblem = GameSwitchActivity.UnsharedRefusalDetail }).Single(e => e.Key == SupportedEdits.Activity).Reason == null,
            "the disable problem holds back Disable only");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations, bindings: new[] { StarterPlacements.ReaderPrefix + "Kitchen: 3 cars" });
        Check(SupportedEdits.Of(starter).Single(e => e.Key == SupportedEdits.Wreck).Reason == null, "one reader offers Start derailed");
        Check(SupportedEdits.Of(starter, new SupportedEdits.Live { StartersError = "missing" }).Single(e => e.Key == SupportedEdits.Wreck).Code == RefusalCode.Setups, "unreadable setups hold back Start derailed");
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, CommandBand.MarkerOperations);
        Check(SupportedEdits.Of(marker, new SupportedEdits.Live { MarkerIdReason = CommandBand.MarkerIdUnavailableRefusal("Generic track marker", true, "id", 0, false) })
            .Single(e => e.Key == SupportedEdits.MarkerId).Code == RefusalCode.UniqueId, "unique marker ID blocks replacement");
        Check(SupportedEdits.Of(marker, new SupportedEdits.Live { Present = false }).All(e => e.Code == RefusalCode.Scene), "an absent object has no available edit");
        var swingRefusal = new Refusal(RefusalCode.SpawnPoints, CommandBand.NotYetSupported("groups that hold a spawn point"));
        var swing = Entry(SceneObjectRules.Family, null, null, only: swingRefusal.Detail, refusal: swingRefusal);
        Check(SupportedEdits.Of(swing).All(e => e.Code == RefusalCode.SpawnPoints), "spawn points group refused with SpawnPoints");
        var refusedPad = Entry("Crossing pad marker", null, CommandBand.NotEditable("Missing script"), refusal: new Refusal(RefusalCode.Structure, "Missing script"));
        Check(SupportedEdits.Of(refusedPad).All(e => e.Code == RefusalCode.Structure) && SupportedEdits.Of(refusedPad).Any(e => e.Key == SupportedEdits.Binding), "a refused pad blocks every edit including binding");
        var part = Entry(SceneObjectRules.ChildFamily, ChildObjects.Structure, CommandBand.PartOperations, groupPath: "World/G");
        Check(Signature(part, new SupportedEdits.Live { Bridge = BridgeKind.Rail }) == Expected["rail bridge"], "a rail bridge part can follow a track");
        var signGroup = Entry(SceneObjectRules.Family, SceneObjects.Structure, CommandBand.GroupOperations, bindings: new[] { "Marker segment: Abc" });
        Check(!SupportedEdits.Of(signGroup).Any(e => e.Key == SupportedEdits.Binding), "binding lines do not invent a binding edit");
        var unreadMarker = Entry("Generic track marker", null, CommandBand.NotEditable("scan error"), refusal: new Refusal(RefusalCode.References, "scan error"));
        Check(SupportedEdits.Of(unreadMarker).All(e => e.Code == RefusalCode.References) && SupportedEdits.Of(unreadMarker).Any(e => e.Key == SupportedEdits.Binding), "an unreadable marker keeps its binding edit with References refusal");
        foreach (var family in new[] { "Generic track marker", "Milepost", "Crossing pad marker" }) {
            var refused = Entry(family, null, CommandBand.NotEditable("no track location"));
            Check(SupportedEdits.Of(refused).Single(e => e.Key == SupportedEdits.Binding).Code == RefusalCode.Structure, "a refused binding has Structure refusal");
        }
    }

    static void ModeAlignmentAndBindingHoldersHoldAcrossBaseMap() {
        var map = new BaseMapFixture();
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var o in map.Objects.Where(o => o.Listed)) {
            var (entry, live, _, _) = Listed(map, o, verdicts);
            var edits = SupportedEdits.Of(entry, live);
            Check(edits.Any(e => e.Key == SupportedEdits.Binding) == (o.Family == "Generic track marker" || o.Family == "Milepost" || o.Family == "Crossing pad marker"), o.Path + ": only binding holders offer the binding edit");
            foreach (var mode in new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode }) {
                var reason = SupportedEdits.ModeReason(edits, mode);
                var key = mode == CommandBand.FollowMode ? SupportedEdits.Follow : SupportedEdits.Move;
                Check((reason == null) == edits.Any(e => e.Key == key && e.Reason == null), o.Path + ": placement mode follows its listed edit");
            }
        }
    }

    const string Placed = "Move,Rotate,Follow a track,Activity";
    static readonly Dictionary<string, string> Expected = new Dictionary<string, string> {
        ["scenery"] = "+" + Placed + "|-",
        ["rail bridge"] = "+" + Placed + "|-",
        ["fixed bridge"] = "+Move,Rotate,Activity|-Follow a track=Fixed",
        ["construction root"] = "+" + Placed + ",Set construction segments|-",
        ["marker"] = "+" + Placed + ",Set track binding,Set replacement marker ID|-",
        ["pad"] = "+Activity,Set track binding,Set pad length,Set replacement marker ID|-Move=PadFollowsTrack,Rotate=PadFollowsTrack,Follow a track=PadFollowsTrack",
        ["milepost"] = "+Move,Rotate,Activity,Set track binding,Set replacement marker ID|-Follow a track=Fixed",
        ["mast"] = "+Move,Rotate,Activity,Duplicate|-Follow a track=Fixed",
        ["bell"] = "+Move,Activity|-Rotate=BellNoRotation,Follow a track=Fixed",
        ["crossing controller"] = "+Move,Rotate,Edit crossing coverage,Set crossing bell sound,Duplicate|-Follow a track=Fixed,Activity=CrossingNoActivity",
        ["construction controller"] = "+Set construction segments|-Move=ControllerNoPlacement,Rotate=ControllerNoPlacement,Follow a track=ControllerNoPlacement,Activity=ControllerNoActivity",
        ["starter"] = "+Set track location,Set replacement marker ID|-Move=Starter,Rotate=Starter,Follow a track=Starter,Activity=Starter,Set Start derailed=NoReader",
        ["detection span"] = "+|-Move=Crossing,Rotate=Crossing,Follow a track=Crossing,Activity=Crossing",
        ["marker group"] = "+Move,Rotate,Follow a track|-Activity=CrossingNoActivity",
        ["refused marker"] = "+|-Move=Structure,Rotate=Structure,Follow a track=Structure,Activity=Structure,Set track binding=Structure",
    };

    static (SceneObservation Entry, SupportedEdits.Live Live, string Expected, string Class) Listed(BaseMapFixture map, BaseMapObject o, IReadOnlyDictionary<string, SceneObjectVerdict> verdicts) {
        var parent = o.Path.Substring(0, o.Path.LastIndexOf('/'));
        var holders = map.Objects.Count(other => other.Listed && other.Path == o.Path && other.Family == o.Family);
        if (holders > 1) Accepted(o);
        var references = new List<ObservedReference>();
        string operations = "Edits of this family", only = null, holder = null, cls;
        Refusal refusal = null, activity = null;
        var bridge = BridgeKind.None;
        if (o.TopSceneObject || o.ChildObject) {
            var root = o.TopSceneObject ? o.Path : map.Objects.Where(r => r.TopSceneObject && o.Path.StartsWith(r.Path + "/", StringComparison.Ordinal)).OrderByDescending(r => r.Path.Length).FirstOrDefault()?.Path;
            verdicts.TryGetValue(root ?? "", out var verdict);
            bridge = verdict?.Bridge ?? BridgeKind.None;
            if (o.TopSceneObject && o.Structure == null && verdict?.Disposition == GroupDisposition.Group) o.Structure = SceneObjects.Structure;
            if (o.TopSceneObject && o.Structure == null) { refusal = CommandBand.GroupInspectionOnlyRefusal(verdict, o.Family); only = refusal.Detail; cls = "inspection-only group"; }
            else if (o.TopSceneObject && o.Components.Contains(SceneObjectRules.ConstructionController)) {
                references.Add(ObservedReference.ForId("Construction segment", ReferenceKind.Segment, "s1", ReferenceStatus.Observed, isBinding: true));
                cls = "construction root";
            } else if (o.TopSceneObject && verdict?.HoldsTrackMarkers == true) { activity = new Refusal(RefusalCode.CrossingNoActivity, SceneObjectRules.MarkerActivityRefusal); cls = "marker group"; }
            else cls = bridge == BridgeKind.Rail ? "rail bridge" : bridge == BridgeKind.Road || bridge == BridgeKind.Plain ? "fixed bridge" : "scenery";
        } else if (o.Family == "Track span") {
            holder = map.Objects.Any(c => c.Listed && c.Path == parent && c.Structure == CrossingCoverageScene.Structure) ? parent : null;
            if (holder != null) { operations = CommandBand.DetectionSpanOperations; refusal = new Refusal(RefusalCode.Crossing, CommandBand.DetectionSpanOperations); cls = "detection span"; }
            else { operations = null; refusal = CommandBand.SpanInspectionOnlyRefusal(false); only = refusal.Detail; cls = "track span"; }
        } else if (o.Structure == null && SupportedEdits.HoldsBinding(o.Family)) {
            operations = CommandBand.NotEditable("the marker adapter refused this marker"); refusal = new Refusal(RefusalCode.Structure, "the marker adapter refused this marker"); cls = "refused marker";
        } else cls = o.Structure == TrackMarkerScene.Structure ? "marker" : o.Structure == CrossingPadScene.Structure ? "pad" : o.Structure == MilepostScene.Structure ? "milepost"
            : o.Structure == ExistingEquipmentScene.MastStructure ? "mast" : o.Structure == ExistingEquipmentScene.BellStructure ? "bell" : o.Structure == CrossingCoverageScene.Structure ? "crossing controller"
            : o.Structure == ConstructionSceneryScene.Structure ? "construction controller" : o.Structure == StarterPlacementScene.Structure ? "starter"
            : o.Structure == LocationSigns.Structure || o.Structure == BridgeScene.Structure || o.Structure == StationMapIconRules.Structure || o.Structure == SpawnPoints.Structure ? "scenery" : "unknown " + o.Family + " " + o.Structure;
        var entry = Entry(o.Family, o.Structure, operations, o.Path, groupPath: o.ChildObject ? parent : null, holderPath: holder,
            bridge: o.TopSceneObject ? bridge : BridgeKind.None, only: only, references: references, refusal: refusal);
        var expected = Expected.TryGetValue(cls, out var text) ? text : null;
        return (entry, o.ChildObject ? new SupportedEdits.Live { Bridge = bridge } : activity != null ? new SupportedEdits.Live { ActivitySwitched = activity } : null, expected, cls);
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
        var map = new BaseMapFixture();
        var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, map.Objects, classes);
        Check(wrong.Count == 0, wrong.Count + " base-map objects list other edits than expected: " + String.Join(" || ", wrong.Take(6)));
        Check(classes.Keys.All(cls => !cls.StartsWith("unknown", StringComparison.Ordinal)), "every base-map object has an expected list: " + String.Join(", ", classes.Keys));
        foreach (var cls in new[] { "scenery", "rail bridge", "fixed bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller", "construction controller", "starter", "detection span", "marker group", "refused marker" })
            Check(classes.ContainsKey(cls), "the base map holds a " + cls);
    }

    static readonly Dictionary<string, string> Structures = new Dictionary<string, string> {
        ["Generic track marker"] = TrackMarkerScene.Structure, ["Location sign"] = LocationSigns.Structure, ["Milepost"] = MilepostScene.Structure, ["Crossing pad marker"] = CrossingPadScene.Structure,
        ["Grade crossing controller"] = CrossingCoverageScene.Structure, ["Crossing mast"] = ExistingEquipmentScene.MastStructure, ["Crossing bell"] = ExistingEquipmentScene.BellStructure,
        ["Spawn point"] = SpawnPoints.Structure, ["Station map icon"] = StationMapIconRules.Structure, ["Bridge"] = BridgeScene.Structure,
    };
    static BaseMapObject Accepted(BaseMapObject o) { if (o.Structure == null && o.Family != null && Structures.TryGetValue(o.Family, out var structure)) o.Structure = structure; return o; }

    static void FictionalObjectsListTheirEdits() {
        var fiction = SceneClassificationTests.Fictions().Select(Accepted).Concat(new[] {
            new BaseMapObject { Listed = true, Path = "World/Large Scenery/Judson/Judson Bridge", Family = "Bridge", Structure = BridgeScene.Structure, Components = new[] { "UnityEngine.MeshCollider" }, At = new[] { -9210.0, -3210 } },
            new BaseMapObject { Listed = true, Path = "World/Roads Hewitt/Grade Crossing - Main St/Bell", Family = "Crossing bell", Structure = ExistingEquipmentScene.BellStructure, Components = new[] { "Track.Crossings.CrossingBell" }, At = new[] { -13812.0, -8182 } },
        }).ToArray();
        var map = new BaseMapFixture(fiction);
        var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, fiction, classes);
        Check(wrong.Count == 0, wrong.Count + " fictional objects list other edits than expected: " + String.Join(" || ", wrong.Take(6)));
        foreach (var cls in new[] { "scenery", "fixed bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller" })
            Check(classes.ContainsKey(cls), "the fictional objects hold a " + cls);
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var holders = new[] { "World/Roads Judson/Crossing Unprotected - Mill Road/Sign-Crossing0 (1)", "World/Roads Judson/Crossing Unprotected - Mill Road/Crossing Pad", "World/Mile Posts/M-12",
            "World/Map Labels/Station Icons/Judson Station", "World/POIs/Judson", "World/Large Scenery/Judson/Judson Bridge", "World/Signs/Whistle Post - Judson", "World/Roads Hewitt/Hewitt Road Bridge 30m" };
        foreach (var path in holders) {
            var o = fiction.First(f => f.Path == path);
            var (entry, live, expected, cls) = Listed(map, o, verdicts);
            var masked = Entry(entry.Family, entry.Identity.Structure, entry.Operations, entry.Identity.Path, bindings: entry.Bindings, groupPath: entry.GroupPath, holderPath: entry.HolderPath, bridge: entry.Bridge,
                dependencies: new[] { CommandBand.GroundMaskDependency(true, new[] { o.Name }, true, o.TopSceneObject || o.ChildObject, o.TopSceneObject) });
            Check(CommandBand.HoldsGroundMask(masked.Dependencies) && Signature(masked, live) == expected, path + " (" + cls + ") with a flattening ground mask lists its edits");
        }
        var crossbuck = fiction.First(f => f.Path.EndsWith("Sign-Crossing0 (1)", StringComparison.Ordinal));
        Check(verdicts.TryGetValue(crossbuck.Path, out var verdict) && verdict.Crossbuck, "the fictional crossbuck is a crossbuck group");
        Check(Listed(map, crossbuck, verdicts).Expected.StartsWith("+Move,", StringComparison.Ordinal), "a crossbuck lists Move");
    }

    static void CrossingControllerOffersTheWholeMoveAndItsConnections() {
        var controller = Entry("Grade crossing controller", CrossingCoverageScene.Structure, CommandBand.CrossingControllerOperations, component: CrossingCoverageScene.ComponentType);
        var edits = SupportedEdits.Of(controller);
        Check(Signature(controller) == Expected["crossing controller"], "a crossing controller signature");
        foreach (var mode in new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode })
            Check(SupportedEdits.ModeReason(edits, mode) == null, "placement mode " + mode + " is offered");
        Check(SupportedEdits.ModeReason(edits, CommandBand.FollowMode) != null, "Follow of a crossing controller is refused");
        var unsupported = new SupportedEdits.Live { WholeMoveReason = new Refusal(RefusalCode.GameBuild) };
        var blocked = SupportedEdits.Of(controller, unsupported);
        foreach (var key in new[] { SupportedEdits.Move, SupportedEdits.Rotate, SupportedEdits.Follow })
            Check(blocked.Single(e => e.Key == key).Code == RefusalCode.GameBuild, key + " blocked by GameBuild");
        foreach (var mode in new[] { CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode })
            Check(SupportedEdits.ModeBlock(blocked, mode, true) != null, "placement mode " + mode + " is closed without the whole move");
        Check(SupportedEdits.ModeBlock(blocked, CommandBand.NumericMode, true) == null && SupportedEdits.ModeReason(blocked, CommandBand.NumericMode) != null, "Numeric stays open and its fields carry the reason");
    }
}

static class EditEntries {
    public static SceneObservation Of(string family, string structure, string operations, BridgeKind bridge = BridgeKind.None, Refusal refusal = null) =>
        new SceneObservation(new object(), new TargetIdentity("scene", "World/Edit", "UnityEngine.Transform", structure), family, true, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            new string[0], new string[0], new string[0], operations, bridge: bridge, refusal: refusal);
}
