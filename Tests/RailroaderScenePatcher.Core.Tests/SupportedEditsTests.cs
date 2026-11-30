// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher;
using RailroaderScenePatcher.Core;

// Supported edits on the Object tab, at the inventory presentation seam: the edits an inventory entry's controls offer,
// and for each edit that is not available the reason its control's tooltip gives.
static class SupportedEditsTests {
    static void Check(bool value, string message) { if (!value) throw new Exception("Supported edits: " + message); }

    static SceneObservation Entry(string family, string structure, string operations, string path = "World/X", string component = "UnityEngine.Transform", IEnumerable<string> bindings = null,
        IEnumerable<string> dependencies = null, string groupPath = null, string holderPath = null, BridgeKind bridge = BridgeKind.None, bool active = true, string only = null, object handle = null,
        IEnumerable<ObservedReference> references = null) =>
        new SceneObservation(handle ?? new object(), new TargetIdentity("scene", path, component, structure), family, active, new[] { 0.0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            bindings ?? new string[0], dependencies ?? new string[0], new string[0], only ?? operations, inspectionOnly: only, groupPath: groupPath, holderPath: holderPath, bridge: bridge,
            connectionReferences: references);

    static string Shown(SceneObservation entry, SupportedEdits.Live live = null) {
        var edits = SupportedEdits.Of(entry, live);
        foreach (var edit in edits.Where(e => e.Reason != null)) {
            Check(edit.Reason.Length <= 45, "reason length: " + edit.Reason);
            Check(CommandBand.Tooltip("Description.", edit.Reason) == edit.Reason + ".", "tooltip sentence: " + edit.Reason);
            foreach (var available in edits.Where(e => e.Reason == null))
                Check(edit.Reason.IndexOf(available.Name, StringComparison.OrdinalIgnoreCase) < 0, "reason repeats available edit: " + edit.Reason);
        }
        return String.Join(" | ", SupportedEdits.Lines(edits));
    }

    public static void Run() {
        CrossingControllerOffersTheWholeMoveAndItsConnections();
        EveryBaseMapObjectListsItsEdits();
        FictionalObjectsListTheirEdits();
        WhatTheWorldAddsChangesTheList();
        EachReasonIsItsControlsTooltip();
        PatternRefusalsUseTheirShortReason();
        EveryPatternRefusalNamesItsReason();
        AnAbsentSceneBlocksEveryEdit();
        LiveReasonsStayShortAndMatchTheirControls();
        GroupsThatCantMoveAsAWholeSayWhyOnThePlacementTab();
        ASpreadGroupShowsThePlacementReasonAndKeepsActivity();
        Console.WriteLine("PASS: supported edits");
    }

    static void ASpreadGroupShowsThePlacementReasonAndKeepsActivity() {
        var group = Entry(SceneObjectRules.Family, SceneObjects.Structure, CommandBand.GroupOperations, "World/Signs");
        var live = new SupportedEdits.Live { WholeMoveReason = WholeMoveDistance.Reason };
        var edits = SupportedEdits.Of(group, live);
        var move = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
        Check(move == "Moving parts are over 373 meters apart" && SupportedEdits.ReasonOf(edits, SupportedEdits.Rotate) == move &&
            SupportedEdits.ReasonOf(edits, SupportedEdits.Follow) == move, "All whole placement edits share the distance reason");
        Check(SupportedEdits.ReasonOf(edits, SupportedEdits.Activity) == null, "A distance refusal leaves activity available");
        Check(SupportedEdits.WholeMoveRefusal(group, move) == "Two moving parts are more than 373 meters apart." &&
            SupportedEdits.PlacementModes(group, move).Count == 0, "The Placement tab gives the distance reason and offers no whole-move modes");
    }

    // A group that holds a station click spot, or a construction controller outside a rail bridge, can't be moved as a
    // whole. The base map holds neither, so each kind is a real base-map group with that object added below it: Alarka
    // Jct Station with a station click spot, Alarka Depot with a construction controller. Each lists no edit, and its
    // Placement tab gives the whole reason why it can't be moved as a whole instead of placement modes and actions.
    static void GroupsThatCantMoveAsAWholeSayWhyOnThePlacementTab() {
        const string station = "World/Large Scenery/Alarka Jct/Alarka Jct Station", depot = "World/Large Scenery/Alarka/Alarka Depot";
        var map = new BaseMapFixture(new[] {
            new BaseMapObject { Listed = false, Path = station + "/Station Agent", Components = new[] { "Model.StationAgent", "UnityEngine.BoxCollider" }, At = new[] { 1733.0, 1473 } },
            new BaseMapObject { Listed = false, Path = depot + "/Construction", Components = new[] { SceneObjectRules.ConstructionController }, At = new[] { 4180.0, -3133 } },
        });
        var plain = new BaseMapFixture();
        foreach (var (path, reason, shortReason) in new[] {
            (station, SceneObjectRules.StationAgentReason, "Contains a station click spot"),
            (depot, SceneObjectRules.ConstructionOutsideBridge, "It has a construction controller"),
        }) {
            var verdict = map.Verdicts.Single(v => v.Path == path);
            Check(verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Reason == reason && verdict.ReasonIsSentence, path + " is inspection only with its settled reason: " + verdict.Reason);
            Check(plain.Verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.Group, path + " is a listed group without the added object");
            Check(reason.StartsWith("This group can't be moved as a whole because it contains ", StringComparison.Ordinal), "the reason says why the group can't be moved as a whole: " + reason);
            // The entry as the native inventory lists an inspection-only top scene object: no structure, and its
            // inspection-only line as its operations.
            var o = map.Objects.First(m => m.Listed && m.Path == path);
            var only = CommandBand.GroupInspectionOnly(verdict, o.Family);
            var entry = Entry(o.Family, null, only, path, only: only);
            var edits = SupportedEdits.Of(entry, new SupportedEdits.Live { Present = true, Enabled = true });
            Check(Shown(entry, new SupportedEdits.Live { Present = true, Enabled = true }) == "Unavailable: | • " + shortReason + ": " + Placed, path + " lists no edit: " + Shown(entry));
            // The Placement tab: the reason as text, and no placement mode or action that would do nothing.
            Check(SupportedEdits.WholeMoveRefusal(entry) == reason, path + ": the Placement tab gives the whole reason: " + SupportedEdits.WholeMoveRefusal(entry));
            Check(SupportedEdits.PlacementModes(entry).Count == 0, path + ": the Placement tab offers no placement mode");
            Check(SupportedEdits.ReasonOf(edits, SupportedEdits.Move) == shortReason, path + ": the placement values carry the short reason");
        }
        // Other objects keep their placement modes: a listed group, and an object of a family without edits, whose
        // Numeric mode shows its placement with the other modes inactive.
        var group = plain.Objects.First(m => m.Listed && m.Path == station);
        var listed = Entry(group.Family, SceneObjects.Structure, CommandBand.GroupOperations, station);
        Check(SupportedEdits.WholeMoveRefusal(listed) == null && SupportedEdits.PlacementModes(listed).SequenceEqual(new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode }), "a listed group keeps its placement modes");
        var noFamily = Entry("Unrecognised family", null, CommandBand.InspectionOnly("Unrecognised family", false), only: CommandBand.InspectionOnly("Unrecognised family", false));
        Check(SupportedEdits.WholeMoveRefusal(noFamily) == null && SupportedEdits.PlacementModes(noFamily).Count == 4, "an inspection-only family keeps its modes");
    }

    static void LiveReasonsStayShortAndMatchTheirControls() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits");
        foreach (var pair in new[] {
            (GameSwitchActivity.ProgressionMembersRefusal, "Progression data can't be read"),
            (GameSwitchActivity.MapFeatureMembersRefusal, "Map feature data can't be read"),
            (GameSwitchActivity.UnsharedRefusal, "Progression or a map feature controls it"),
        }) Check(Shown(board, new SupportedEdits.Live { DisableProblem = pair.Item1 }) == "Available: Move, Rotate, Follow a track | Unavailable: | • " + pair.Item2 + ": Disable", "live activity reason: " + pair.Item2);
        var bell = Entry("Crossing bell", ExistingEquipmentScene.BellStructure, CommandBand.BellOperations, active: false);
        Check(Shown(bell, new SupportedEdits.Live { ActivitySwitched = "This game build cannot reconfigure the bell when it is enabled again: missing method" })
            == "Available: Move | Unavailable: | • A bell's sound has no direction: Rotate | • Uses fixed placement: Follow a track | • Not supported on this game build: Enable", "bell build limit");
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, CommandBand.MarkerOperations);
        Check(Shown(marker, new SupportedEdits.Live { MarkerIdReason = CommandBand.MarkerIdUnavailable("Generic track marker", true, null, 0, false) })
            == "Available: Move, Rotate, Follow a track, Disable, Set track binding | Unavailable: | • Its current ID can't be read: Set replacement marker ID", "unreadable marker ID");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations,
            bindings: new[] { StarterPlacements.ReaderPrefix + new string('a', 1000), StarterPlacements.ReaderPrefix + new string('b', 1000) });
        Check(Shown(starter) == "Available: Set track location | Unavailable: | • Has no effect on where cars start: " + Placed + " | " + NoReplacementId + " | • Several new-game car placements use it: Set Start derailed", "several readers do not expand the reason");
        Check(CommandBand.Tooltip("Binding.", CommandBand.NoBindingReason(board)) == "Only markers, mileposts and pads use bindings.", "binding fallback tooltip");
    }

    static void AnAbsentSceneBlocksEveryEdit() {
        foreach (var entry in new[] {
            Entry("Grade crossing controller", CrossingCoverageScene.Structure, "Coverage"),
            Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations),
            Entry(CommandBand.ConstructionSceneryFamily, ConstructionSceneryScene.Structure, CommandBand.ConstructionSceneryOperations),
        }) {
            var edits = SupportedEdits.Of(entry, new SupportedEdits.Live { Present = false });
            Check(edits.All(e => e.Reason == "Its scene isn't loaded"), "an absent " + entry.Family + " blocks connections too");
            Check(SupportedEdits.Lines(edits).Count == 2, "all absent-object edits share one bullet");
        }
    }

    static void PatternRefusalsUseTheirShortReason() {
        var cases = new Dictionary<string, string> {
            ["The board's scene is not loaded"] = "Its scene isn't loaded",
            ["2 objects share this hierarchy path, so a scene patch file cannot name this one"] = "This path doesn't identify one object",
            ["This object has no implemented bridge-placement capability"] = "Its structure isn't supported",
            ["The crossing controller's scene isn't loaded"] = "Its scene isn't loaded",
            ["The board's parents must be active"] = "Its parent object must be active",
            ["Editing this board would leave one of its attached objects out of date: " + new string('x', 1000)] = "Its attached object is out of date",
            ["The board's renderer culler must be present and enabled"] = "Its structure isn't supported",
            ["The board must carry exactly one enabled circle map mask"] = "Its structure isn't supported",
            ["the marker reference scan failed: " + new string('x', 1000)] = "Its marker references can't be read",
            ["The direct-reference scan is unavailable; other holders of this marker are unknown"] = "Its marker references can't be read",
            ["Crossing pad editing is unavailable"] = "Its state can't be read",
            ["The game's scene spawn point type is unavailable."] = "Required game support is unavailable",
            ["The game's construction controller is unavailable."] = "Required game support is unavailable",
            ["The game's ground mask members are unavailable, so you can't move, enable, or disable this group or its parts."] = "Required game support is unavailable",
            ["Construction scenery entries unavailable"] = "Required game support is unavailable",
            ["Missing script on the pad object"] = "Its structure isn't supported",
            ["The pad builder has no mesh container or mesh profile; native generation cannot produce its geometry"] = "Its structure isn't supported",
            ["Use the milepost's own settings to edit it"] = "Edit it on its milepost",
            ["Edit this marker through its crossing pad"] = "Edit it on its crossing pad",
            ["The pad's activity follows a track group; the crossing-pad operation does not support group-driven activity"] = "Its track group controls its activity",
            ["Only the Ela Bridge Scenery construction controller has construction segments of its own. For another rail bridge, set the construction segments on its group."] = "Edit it on its group",
            [SceneObjectRules.CrossingPadReason] = "Edit its crossing pad separately",
            [SceneObjectRules.SpawnPointReason] = "Edit its spawn points one by one",
            [SceneObjectRules.MapIconReason] = "Edit its map icon separately",
            [SceneObjectRules.StationAgentReason] = "Contains a station click spot",
            [SceneObjectRules.ConstructionOutsideBridge] = "It has a construction controller",
            [SceneObjectRules.TopObjectRefusal] = "Edit the whole group instead",
            [SceneObjectRules.CullerOnlyRefusal] = "Edit its parts directly",
            [SceneObjectRules.GroupHolderRefusal] = "Edit its groups instead",
            ["its crossing controller is disabled, so its bell cannot work"] = "Its crossing controller is disabled",
        };
        foreach (var pair in cases) {
            var operations = CommandBand.NotEditable(pair.Key);
            var entry = Entry("Location sign", null, operations, handle: new Box());
            var edits = SupportedEdits.Of(entry);
            Check(Shown(entry) == "Unavailable: | • " + pair.Value + ": Move, Rotate, Follow a track, Disable", "pattern refusal: " + pair.Key);
            Check(CommandBand.InspectorEditBlock(false, operations) == pair.Value, "footer reason equals listed reason");
            foreach (var edit in edits) Check(CommandBand.Tooltip("Description.", edit.Reason) == pair.Value + ".", "disabled tooltip equals short reason");
            var feedback = new EditFeedback();
            feedback.Refuse("Placement", "Move", pair.Key);
            Check(feedback.Messages[0].Text == "Move refused. " + pair.Value + ".", "refusal message uses the same short reason");
            var scene = new Scene { Observations = () => new[] { entry }, BeforeCapture = () => throw new InvalidOperationException(pair.Key) };
            scene.Objects[entry.Identity.Path] = new List<object> { entry.Handle };
            var inventory = new SceneInventory(scene);
            inventory.Refresh();
            const string patch = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"World/X\",\"component\":\"UnityEngine.Transform\"},\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}}}";
            feedback.Run("Placement", "Move", null, inventory, entry, _ => new PatchEngine(scene).Apply(patch).Outcomes["move"]);
            Check(feedback.Messages[0].Text.StartsWith("Move refused. " + pair.Value + ".", StringComparison.Ordinal), "engine refusal uses the same displayed reason: " + feedback.Messages[0].Text);
            Check(pair.Value.Length <= 45, "reason remains within 45 characters with long source values");
        }
        var noState = Entry("Location sign", null, null);
        Check(Shown(noState) == "Unavailable: | • Its state can't be read: Move, Rotate, Follow a track, Disable", "an empty operations list names the unread state");
        var noFamily = Entry("Unrecognised family", null, CommandBand.InspectionOnly("Unrecognised family", false));
        Check(Shown(noFamily) == "Unavailable: | • This family has no supported edits: Move, Rotate, Follow a track, Disable", "an inspection-only family has no edit");
        var values = new EditFeedback();
        values.Refuse("Placement", "Move", "Enter a finite number.");
        Check(values.Messages[0].Text == "Move refused. Enter a finite number.", "a value correction keeps its own text");
    }

    // Every refusal text that an inventory pattern check can return, read from the methods that write them, is named by a
    // rule of EditReasons. A changed refusal text then fails here instead of falling back to "Its structure isn't
    // supported" unseen. A literal that is only a joined fragment of a refusal is checked with the text it is joined to.
    static readonly (string File, string Method)[] PatternProducers = {
        ("Src/RailroaderScenePatcher.Core/Boards.cs", "Refusal"),
        ("Src/RailroaderScenePatcher/BridgeWorld.cs", "PatternProblem"),
        ("Src/RailroaderScenePatcher/TrackMarkerWorld.cs", "Problem"),
        ("Src/RailroaderScenePatcher/CrossingPadWorld.cs", "PadProblem"),
        ("Src/RailroaderScenePatcher/MilepostWorld.cs", "MilepostProblem"),
        ("Src/RailroaderScenePatcher/StarterPlacementWorld.cs", "PatternProblem"),
        ("Src/RailroaderScenePatcher/CrossingDeviceWorld.cs", "MastProblem"),
        ("Src/RailroaderScenePatcher/CrossingDeviceWorld.cs", "BellProblem"),
        ("Src/RailroaderScenePatcher/SpawnPointWorld.cs", "Problem"),
        ("Src/RailroaderScenePatcher/MapIconWorld.cs", "Problem"),
        ("Src/RailroaderScenePatcher/CrossingCoverageWorld.cs", "Problem"),
        ("Src/RailroaderScenePatcher/ConstructionSegmentWorld.cs", "Refusal"),
        ("Src/RailroaderScenePatcher/GroupWorld.cs", "Problem"),
        ("Src/RailroaderScenePatcher/GroupWorld.cs", "PartProblem"),
        ("Src/RailroaderScenePatcher/GroupWorld.cs", "PileProblem"),
        ("Src/RailroaderScenePatcher/GroupWorld.cs", "MaskProblem"),
        ("Src/RailroaderScenePatcher/GroupWorld.cs", "ConstructionProblem"),
        ("Src/RailroaderScenePatcher/MarkerPattern.cs", "Refusal"),
        ("Src/RailroaderScenePatcher.Core/Bindings.cs", "Refusal(object target, Func"),
    };
    static string Root([System.Runtime.CompilerServices.CallerFilePath] string path = "") => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), "..", ".."));
    // The text of a method's body: from its declaration to the end of its braces, or of its expression body.
    static string Body(string source, string method) {
        var declaration = System.Text.RegularExpressions.Regex.Match(source, @"\bstring " + System.Text.RegularExpressions.Regex.Escape(method.Contains("(") ? method : method + "("));
        Check(declaration.Success, "the refusal producer " + method + " exists");
        var start = declaration.Index;
        int depth = 0, i = source.IndexOf(')', start);
        for (; i < source.Length; i++) {
            var c = source[i];
            if (c == '"') { i++; while (source[i] != '"') { if (source[i] == '\\') i++; i++; } continue; }
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0) break;
            else if (c == ';' && depth == 0) break;
        }
        return source.Substring(start, i - start + 1);
    }
    // Each text a body can return: a string literal, or a chain of literals joined by + with every other operand read as "x".
    static IEnumerable<string> Texts(string body) {
        int Literal(int at) { var i = at + 1; while (body[i] != '"') { if (body[i] == '\\') i++; i++; } return i + 1; }
        int Skip(int at) { while (at < body.Length && Char.IsWhiteSpace(body[at])) at++; return at; }
        bool Joined(int at) => at < body.Length && body[at] == '+' && body[at + 1] != '+' && body[at + 1] != '=';
        // The end of one operand that is no literal: the next + , ; ? : or a closing parenthesis at its own depth.
        int Operand(int at) {
            for (var depth = 0; at < body.Length; at++) {
                var c = body[at];
                if (c == '"') { at = Literal(at) - 1; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') { if (depth-- == 0) return at; }
                else if (depth == 0 && (c == '+' || c == ',' || c == ';' || c == '?' || c == ':')) return at;
            }
            return at;
        }
        for (var i = 0; i < body.Length; i++) {
            if (body[i] != '"' || i > 0 && (Char.IsLetterOrDigit(body[i - 1]) || body[i - 1] == '@' || body[i - 1] == '$')) continue;
            var before = i - 1; while (before >= 0 && Char.IsWhiteSpace(body[before])) before--;
            var end = Literal(i);
            if (before >= 0 && body[before] == '+') { i = end - 1; continue; }
            var text = body.Substring(i + 1, end - i - 2);
            var next = Skip(end);
            while (Joined(next)) {
                next = Skip(next + 1);
                if (body[next] == '"') { var close = Literal(next); text += body.Substring(next + 1, close - next - 2); next = Skip(close); }
                else { text += "x"; next = Skip(Operand(next)); }
            }
            i = end - 1;
            if (text.Contains(" ")) yield return text;
        }
    }
    internal static IEnumerable<string> PatternRefusalTexts() {
        var root = Root();
        foreach (var (file, method) in PatternProducers)
            foreach (var text in Texts(Body(System.IO.File.ReadAllText(System.IO.Path.Combine(root, file)), method)))
                yield return file.Substring(file.LastIndexOf('/') + 1) + "|" + method + "|" + text;
    }
    static void EveryPatternRefusalNamesItsReason() {
        var texts = PatternRefusalTexts().ToArray();
        Check(texts.Length > 60, "the producers' refusal texts are read: " + texts.Length);
        var unnamed = texts.Where(found => EditReasons.Matched(found.Substring(found.LastIndexOf('|') + 1)) == null).ToArray();
        Check(unnamed.Length == 0, unnamed.Length + " pattern refusals have no rule in EditReasons: " + String.Join(" || ", unnamed));
        // The texts that constants hold, and the inventory's own refusals.
        foreach (var text in new[] { SceneObjectRules.CrossingPadReason, SceneObjectRules.SpawnPointReason, SceneObjectRules.MapIconReason, SceneObjectRules.StationAgentReason,
            SceneObjectRules.ConstructionOutsideBridge, SceneObjectRules.TopObjectRefusal, SceneObjectRules.CullerOnlyRefusal, SceneObjectRules.GroupHolderRefusal,
            GameSwitchActivity.ProgressionMembersRefusal, GameSwitchActivity.MapFeatureMembersRefusal, GameSwitchActivity.UnsharedRefusal,
            CommandBand.SharedPath(2), CommandBand.NotYetSupported("track markers of type Ctc"), CommandBand.InspectionOnly("Unrecognised family", false),
            "Generic track marker editing is unavailable", "Crossing pad editing is unavailable", "Milepost editing is unavailable", "Scene spawn point editing is unavailable.",
            "Existing crossing equipment editing is unavailable", "Crossing coverage editing is unavailable", "the marker reference scan failed: error",
            "this gate does not stand on a light object, so it is not part of a mast" })
            Check(EditReasons.Matched(text) != null, "a rule names the reason of: " + text);
        // An unknown refusal text has no rule: Short falls back to the structure reason, and this check would catch it.
        Check(EditReasons.Matched("A refusal text that no rule knows") == null && EditReasons.Short("A refusal text that no rule knows") == EditReasons.Structure, "an unknown refusal has no rule");
    }

    // The loaded world's facts that the entry does not hold change the edits and their reasons as they change the controls.
    static void WhatTheWorldAddsChangesTheList() {
        var board = Entry("Location sign", LocationSigns.Structure, "Edits of this family");
        Check(Shown(board, new SupportedEdits.Live { Enabled = false }) == "Available: Move, Rotate, Follow a track, Enable", "an inactive object offers Enable");
        var follower = Entry("Generic track marker", TrackMarkerScene.Structure, "Edits of this family", bindings: new[] { "Activity follows track group G1" }, active: false);
        Check(Shown(follower) == "Available: Move, Rotate, Follow a track, Set track binding, Set replacement marker ID | Unavailable: | • Clear activity restores track group control: Enable", "an inactive group follower takes Clear activity");
        var mast = Entry(ExistingEquipmentScene.MastFamily, ExistingEquipmentScene.MastStructure, CommandBand.MastOperations);
        Check(Shown(mast, new SupportedEdits.Live { ActivitySwitched = CommandBand.EquipmentSwitched }) == "Available: Move, Rotate | Unavailable: | " + NoFollowEquipment + " | • The game switches it by camera distance: Disable", "camera-switched equipment takes no activity setting");
        Check(Shown(board, new SupportedEdits.Live { DisableProblem = GameSwitchActivity.UnsharedRefusal }) == "Available: Move, Rotate, Follow a track | Unavailable: | • Progression or a map feature controls it: Disable"
            && Shown(board, new SupportedEdits.Live { Enabled = false, DisableProblem = GameSwitchActivity.UnsharedRefusal }) == "Available: Move, Rotate, Follow a track, Enable", "the disable problem holds back Disable only");
        var starter = Entry(StarterPlacements.Family, StarterPlacementScene.Structure, StarterPlacements.Operations, bindings: new[] { StarterPlacements.ReaderPrefix + "Kitchen: 3 cars" });
        Check(Shown(starter) == "Available: Set track location, Set Start derailed | Unavailable: | • Has no effect on where cars start: " + Placed + " | " + NoReplacementId, "one reader offers Start derailed");
        Check(Shown(starter, new SupportedEdits.Live { StartersError = "the setups are missing" }).EndsWith("• The new-game setups can't be read: Set Start derailed", StringComparison.Ordinal), "unreadable setups hold back Start derailed");
        var marker = Entry("Generic track marker", TrackMarkerScene.Structure, CommandBand.MarkerOperations);
        Check(Shown(marker, new SupportedEdits.Live { MarkerIdReason = CommandBand.MarkerIdUnavailable("Generic track marker", true, new string('x', 1000), 0, false) })
            == "Available: Move, Rotate, Follow a track, Disable, Set track binding | Unavailable: | • No other object uses its marker ID: Set replacement marker ID", "a unique marker ID is not a placeholder in the reason");
        Check(Shown(marker, new SupportedEdits.Live { Present = false }) == "Unavailable: | • Its scene isn't loaded: " + Placed + ", Set track binding, Set replacement marker ID", "an absent object has no available edit");
        var added = Entry(SceneFamilies.AddedEquipment, null, CommandBand.AddedEquipmentOperations("Signal 1 (added)"));
        Check(Shown(added) == "Unavailable: | • Edit it on its crossing controller: " + Placed, "added equipment points to its crossing controller");
        var swing = Entry(SceneObjectRules.Family, null, null, only: CommandBand.NotYetSupported("groups that hold a spawn point"));
        Check(Shown(swing) == "Unavailable: | • Edit its spawn points one by one: " + Placed, "spawn points are edited one by one");
        var refusedPad = Entry("Crossing pad marker", null, CommandBand.NotEditable("Missing script on the pad object"));
        Check(Shown(refusedPad) == "Unavailable: | • Its structure isn't supported: " + Placed + ", Set track binding", "a refused pad groups its unavailable edits");
        var part = Entry(SceneObjectRules.ChildFamily, ChildObjects.Structure, CommandBand.PartOperations, groupPath: "World/G");
        Check(Shown(part, new SupportedEdits.Live { Bridge = BridgeKind.Rail }) == Expected["rail bridge"], "a bridge part uses fixed placement");
        var signGroup = Entry(SceneObjectRules.Family, SceneObjects.Structure, CommandBand.GroupOperations, bindings: new[] { "Marker segment: Abc" });
        Check(!Shown(signGroup).Contains(SupportedEdits.Binding), "binding lines do not invent a binding edit");
        var unreadMarker = Entry("Generic track marker", null, CommandBand.NotEditable("the marker reference scan failed: scan error"));
        Check(Shown(unreadMarker) == "Unavailable: | • Its marker references can't be read: " + Placed + ", Set track binding", "an unreadable Generic marker keeps its binding edit with its reason");
        foreach (var family in new[] { "Generic track marker", "Milepost", "Crossing pad marker" }) {
            var refused = Entry(family, null, CommandBand.NotEditable("the marker has no track location"));
            Check(SupportedEdits.ReasonOf(SupportedEdits.Of(refused), SupportedEdits.Binding) == "Its structure isn't supported", "a refused binding has its object's reason");
        }
    }

    // Every base-map object's disabled tooltip is its listed short reason with a final full stop.
    static void EachReasonIsItsControlsTooltip() {
        var map = new BaseMapFixture();
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var o in map.Objects.Where(o => o.Listed)) {
            var (entry, live, _, _) = Listed(map, o, verdicts);
            var edits = SupportedEdits.Of(entry, live);
            var lines = SupportedEdits.Lines(edits);
            Check(lines.Count != 0 && lines.All(line => line.StartsWith("Available: ", StringComparison.Ordinal) || line == "Unavailable:" || line.StartsWith("• ", StringComparison.Ordinal)), o.Path + ": only available edits, heading and bullets");
            Check(edits.Any(e => e.Key == SupportedEdits.Binding) == (o.Family == "Generic track marker" || o.Family == "Milepost" || o.Family == "Crossing pad marker"), o.Path + ": only binding holders offer the binding edit");
            Check(lines.Count(line => line == "Unavailable:") == (edits.Any(e => e.Reason != null) ? 1 : 0), o.Path + ": one unavailable heading");
            Check(lines.Count(line => line.StartsWith("• ", StringComparison.Ordinal)) == edits.Where(e => e.Reason != null).Select(e => e.Reason).Distinct().Count(), o.Path + ": one bullet per distinct reason");
            foreach (var edit in edits.Where(e => e.Reason != null)) {
                var tooltip = CommandBand.Tooltip("What the control does.", edit.Reason);
                Check(tooltip == edit.Reason + "." && edit.Reason.Length <= 45 && !edit.Reason.EndsWith(".", StringComparison.Ordinal), o.Path + ": short reason equals tooltip sentence for " + edit.Name);
                var bullet = lines.Single(line => line.StartsWith("• " + edit.Reason + ": ", StringComparison.Ordinal));
                Check(bullet.Substring(edit.Reason.Length + 4).Split(new[] { ", " }, StringSplitOptions.None).Contains(edit.Name), o.Path + ": bullet covers " + edit.Name);
                foreach (var available in edits.Where(e => e.Reason == null))
                    Check(edit.Reason.IndexOf(available.Name, StringComparison.OrdinalIgnoreCase) < 0, o.Path + ": reason does not repeat available edit " + available.Name);
            }
            foreach (var mode in new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode }) {
                var reason = SupportedEdits.ModeReason(edits, mode);
                var name = mode == CommandBand.FollowMode ? SupportedEdits.Follow : SupportedEdits.Move;
                Check((reason == null) == edits.Any(e => e.Name == name && e.Reason == null), o.Path + ": placement mode follows its listed edit");
            }
        }
    }

    // The explicit expected Supported edits of each kind of object, in the window's words.
    const string Placed = "Move, Rotate, Follow a track, Disable";
    const string NoReplacementId = "• Only the Generic track marker family: Set replacement marker ID";
    const string NoFollowEquipment = "• Uses fixed placement: Follow a track";
    const string RailNoFollow = "Unavailable: | " + NoFollowEquipment;
    static readonly Dictionary<string, string> Expected = new Dictionary<string, string> {
        ["scenery"] = "Available: " + Placed,
        ["rail bridge"] = "Available: Move, Rotate, Disable | " + RailNoFollow,
        ["road bridge"] = "Available: Move, Rotate, Disable | " + RailNoFollow,
        ["construction root"] = "Available: Move, Rotate, Disable, Set construction segments | " + RailNoFollow,
        ["marker"] = "Available: " + Placed + ", Set track binding, Set replacement marker ID",
        ["pad"] = "Available: Disable, Set track binding, Set pad length | Unavailable: | • Placed by its track binding: Move, Rotate, Follow a track | " + NoReplacementId,
        ["milepost"] = "Available: Move, Rotate, Disable, Set track binding | " + RailNoFollow + " | " + NoReplacementId,
        ["mast"] = "Available: Move, Rotate, Disable | " + RailNoFollow,
        ["bell"] = "Available: Move, Disable | Unavailable: | • A bell's sound has no direction: Rotate | " + NoFollowEquipment,
        ["crossing controller"] = "Available: Move, Rotate, Edit crossing coverage, Edit crossing equipment, Set crossing bell sound | Unavailable: | " + NoFollowEquipment + " | • Its activity can't be edited: Disable",
        ["construction controller"] = "Available: Set construction segments | Unavailable: | • Its placement has no effect in the game: Move, Rotate, Follow a track | • The game needs it to show bridge parts: Disable",
        ["starter"] = "Available: Set track location | Unavailable: | • Has no effect on where cars start: " + Placed
            + " | " + NoReplacementId + " | • No new-game car placement uses it: Set Start derailed",
        ["detection span"] = "Unavailable: | • Edit it on its crossing controller: " + Placed,
        ["marker group"] = "Available: Move, Rotate, Follow a track | Unavailable: | • Its activity can't be edited: Disable",
        ["refused marker"] = "Unavailable: | • Its structure isn't supported: " + Placed + ", Set track binding",
    };

    // A base-map fixture object as the inventory lists it: its family and structure, which an object that shares its
    // path gets as any other object of its family since a key names it, a detection span's controller, a group's bridge kind and a rail bridge's construction segments.
    // The class names the expected list it is checked against.
    static (SceneObservation Entry, SupportedEdits.Live Live, string Expected, string Class) Listed(BaseMapFixture map, BaseMapObject o, IReadOnlyDictionary<string, SceneObjectVerdict> verdicts) {
        var parent = o.Path.Substring(0, o.Path.LastIndexOf('/'));
        var holders = map.Objects.Count(other => other.Listed && other.Path == o.Path && other.Family == o.Family);
        // The inventory dump refused the objects that share a path; a key now names each of them.
        if (holders > 1) Accepted(o);
        var references = new List<ObservedReference>();
        string operations = "Edits of this family", only = null, holder = null, cls, activity = null;
        var bridge = BridgeKind.None;
        if (o.TopSceneObject || o.ChildObject) {
            var root = o.TopSceneObject ? o.Path : map.Objects.Where(r => r.TopSceneObject && o.Path.StartsWith(r.Path + "/", StringComparison.Ordinal)).OrderByDescending(r => r.Path.Length).FirstOrDefault()?.Path;
            verdicts.TryGetValue(root ?? "", out var verdict);
            bridge = verdict?.Bridge ?? BridgeKind.None;
            // The dump listed the sign groups that hold track markers for inspection only; the group rule now accepts them.
            if (o.TopSceneObject && o.Structure == null && verdict?.Disposition == GroupDisposition.Group) o.Structure = SceneObjects.Structure;
            if (o.TopSceneObject && o.Structure == null) { only = CommandBand.GroupInspectionOnly(verdict, o.Family); cls = "inspection-only group"; }
            else if (o.TopSceneObject && o.Components.Contains(SceneObjectRules.ConstructionController)) {
                references.Add(ObservedReference.ForId("Construction segment", ReferenceKind.Segment, "s1", ReferenceStatus.Observed, isBinding: true));
                cls = "construction root";
            }
            // A group that holds track markers moves as a whole, but its activity is refused, as the layout reads it from the group world.
            else if (o.TopSceneObject && verdict?.HoldsTrackMarkers == true) { activity = SceneObjectRules.MarkerActivityRefusal; cls = "marker group"; }
            else cls = bridge == BridgeKind.Rail ? "rail bridge" : bridge == BridgeKind.Road ? "road bridge" : "scenery";
        } else if (o.Family == "Track span") {
            holder = map.Objects.Any(c => c.Listed && c.Path == parent && c.Structure == CrossingCoverageScene.Structure) ? parent : null;
            operations = holder != null ? CommandBand.DetectionSpanOperations : null; only = holder == null ? CommandBand.SpanInspectionOnly(false) : null; cls = holder != null ? "detection span" : "track span";
        } else if (o.Structure == null && CommandBand.HoldsMarker(o.Family)) {
            operations = CommandBand.NotEditable("the marker adapter refused this marker"); cls = "refused marker";
        } else cls = o.Structure == TrackMarkerScene.Structure ? "marker" : o.Structure == CrossingPadScene.Structure ? "pad" : o.Structure == MilepostScene.Structure ? "milepost"
            : o.Structure == ExistingEquipmentScene.MastStructure ? "mast" : o.Structure == ExistingEquipmentScene.BellStructure ? "bell" : o.Structure == CrossingCoverageScene.Structure ? "crossing controller"
            : o.Structure == ConstructionSceneryScene.Structure ? "construction controller" : o.Structure == StarterPlacementScene.Structure ? "starter"
            : o.Structure == LocationSigns.Structure || o.Structure == BridgeScene.Structure || o.Structure == StationMapIconRules.Structure || o.Structure == SpawnPoints.Structure ? "scenery" : "unknown " + o.Family + " " + o.Structure;
        var entry = Entry(o.Family, o.Structure, operations, o.Path, groupPath: o.ChildObject ? parent : null, holderPath: holder,
            bridge: o.TopSceneObject ? bridge : BridgeKind.None, only: only, references: references);
        var expected = Expected.TryGetValue(cls, out var text) ? text : null;
        return (entry, o.ChildObject ? new SupportedEdits.Live { Bridge = bridge } : activity != null ? new SupportedEdits.Live { ActivitySwitched = activity } : null, expected, cls);
    }
    static List<string> Mismatches(BaseMapFixture map, IEnumerable<BaseMapObject> objects, Dictionary<string, int> classes) {
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var o in objects.Where(o => o.Listed)) {
            var (entry, live, expected, cls) = Listed(map, o, verdicts);
            classes[cls] = classes.TryGetValue(cls, out var n) ? n + 1 : 1;
            var shown = Shown(entry, live);
            if (shown != expected) wrong.Add(o.Path + " (" + cls + "): " + shown);
        }
        return wrong;
    }

    // Every listed object of the base map, the parts of its scene objects with child objects included, against the expected list of its kind.
    static void EveryBaseMapObjectListsItsEdits() {
        var map = new BaseMapFixture();
        var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, map.Objects, classes);
        Check(wrong.Count == 0, wrong.Count + " base-map objects list other edits than expected: " + String.Join(" || ", wrong.Take(6)));
        Check(classes.Keys.All(cls => !cls.StartsWith("unknown", StringComparison.Ordinal)), "every base-map object has an expected list: " + String.Join(", ", classes.Keys));
        foreach (var cls in new[] { "scenery", "rail bridge", "road bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller", "construction controller", "starter", "detection span", "marker group", "refused marker" })
            Check(classes.ContainsKey(cls), "the base map holds a " + cls + ": " + String.Join(", ", classes.Select(pair => pair.Key + " " + pair.Value)));
    }

    // The structure the inventory gives an object of a supported family that it accepts, for the fictional objects,
    // which are built the game's way.
    static readonly Dictionary<string, string> Structures = new Dictionary<string, string> {
        ["Generic track marker"] = TrackMarkerScene.Structure, ["Location sign"] = LocationSigns.Structure, ["Milepost"] = MilepostScene.Structure, ["Crossing pad marker"] = CrossingPadScene.Structure,
        ["Grade crossing controller"] = CrossingCoverageScene.Structure, ["Crossing mast"] = ExistingEquipmentScene.MastStructure, ["Crossing bell"] = ExistingEquipmentScene.BellStructure,
        ["Spawn point"] = SpawnPoints.Structure, ["Station map icon"] = StationMapIconRules.Structure, ["Bridge"] = BridgeScene.Structure,
    };
    static BaseMapObject Accepted(BaseMapObject o) { if (o.Structure == null && o.Family != null && Structures.TryGetValue(o.Family, out var structure)) o.Structure = structure; return o; }

    // Each fictional object of the scene classification test, and objects of every family that holds a ground mask that
    // flattens the ground, lists what its controls offer: a mask no longer holds back Move.
    static void FictionalObjectsListTheirEdits() {
        var fiction = SceneClassificationTests.Fictions().Select(Accepted).Concat(new[] {
            new BaseMapObject { Listed = true, Path = "World/Large Scenery/Judson/Judson Bridge", Family = "Bridge", Structure = BridgeScene.Structure, Components = new[] { "UnityEngine.MeshCollider" }, At = new[] { -9210.0, -3210 } },
            new BaseMapObject { Listed = true, Path = "World/Roads Hewitt/Grade Crossing - Main St/Bell", Family = "Crossing bell", Structure = ExistingEquipmentScene.BellStructure, Components = new[] { "Track.Crossings.CrossingBell" }, At = new[] { -13812.0, -8182 } },
        }).ToArray();
        var map = new BaseMapFixture(fiction);
        var classes = new Dictionary<string, int>();
        var wrong = Mismatches(map, fiction, classes);
        Check(wrong.Count == 0, wrong.Count + " fictional objects list other edits than expected: " + String.Join(" || ", wrong.Take(6)));
        foreach (var cls in new[] { "scenery", "road bridge", "marker", "pad", "milepost", "mast", "bell", "crossing controller" })
            Check(classes.ContainsKey(cls), "the fictional objects hold a " + cls + ": " + String.Join(", ", classes.Select(pair => pair.Key + " " + pair.Value)));
        // A ground mask that flattens the ground, held by the object itself or by a part below it.
        var verdicts = map.Verdicts.GroupBy(v => v.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var holders = new[] { "World/Roads Judson/Crossing Unprotected - Mill Road/Sign-Crossing0 (1)", "World/Roads Judson/Crossing Unprotected - Mill Road/Crossing Pad", "World/Mile Posts/M-12",
            "World/Map Labels/Station Icons/Judson Station", "World/POIs/Judson", "World/Large Scenery/Judson/Judson Bridge", "World/Signs/Whistle Post - Judson", "World/Roads Hewitt/Hewitt Road Bridge 30m" };
        foreach (var path in holders) {
            var o = fiction.First(f => f.Path == path);
            var (entry, live, expected, cls) = Listed(map, o, verdicts);
            var masked = Entry(entry.Family, entry.Identity.Structure, entry.Operations, entry.Identity.Path, bindings: entry.Bindings, groupPath: entry.GroupPath, holderPath: entry.HolderPath, bridge: entry.Bridge,
                dependencies: new[] { CommandBand.GroundMaskDependency(true, new[] { o.Name }, true, o.TopSceneObject || o.ChildObject, o.TopSceneObject) });
            Check(CommandBand.HoldsGroundMask(masked.Dependencies) && Shown(masked, live) == expected, path + " (" + cls + ") with a flattening ground mask lists what its controls offer: " + Shown(masked, live));
        }
        // The crossbuck lists Move.
        var crossbuck = fiction.First(f => f.Path.EndsWith("Sign-Crossing0 (1)", StringComparison.Ordinal));
        Check(verdicts.TryGetValue(crossbuck.Path, out var verdict) && verdict.Crossbuck, "the fictional crossbuck is a crossbuck group");
        Check(Listed(map, crossbuck, verdicts).Expected.StartsWith("Available: Move,", StringComparison.Ordinal), "a crossbuck lists Move");
    }

    // A crossing controller's placement moves its grade-crossing setup as a whole, at a fixed placement: Numeric, Gizmo
    // and Snap are offered, Follow is not, and no Enabled control is offered; its crossing coverage is.
    static void CrossingControllerOffersTheWholeMoveAndItsConnections() {
        var controller = Entry("Grade crossing controller", CrossingCoverageScene.Structure, CommandBand.CrossingControllerOperations, component: CrossingCoverageScene.ComponentType);
        var edits = SupportedEdits.Of(controller);
        const string reason = "Its activity can't be edited";
        Check(Shown(controller) == "Available: Move, Rotate, Edit crossing coverage, Edit crossing equipment, Set crossing bell sound | Unavailable: | " + NoFollowEquipment + " | • " + reason + ": Disable",
            "a crossing controller: " + Shown(controller));
        foreach (var mode in new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode })
            Check(SupportedEdits.ModeReason(edits, mode) == null, "placement mode " + mode + " of a crossing controller is offered: " + SupportedEdits.ModeReason(edits, mode));
        Check(SupportedEdits.ModeReason(edits, CommandBand.FollowMode) == "Uses fixed placement", "Follow of a crossing controller is refused with its reason: " + SupportedEdits.ModeReason(edits, CommandBand.FollowMode));
        Check(CommandBand.Tooltip("Disable this object.", SupportedEdits.ReasonOf(edits, SupportedEdits.Activity)) == reason + ".", "its Disable tooltip gives its reason");
        // On a game build without the whole move, Move, Rotate and Follow are unavailable with that reason: Gizmo, Snap
        // and Follow are closed, and Numeric stays open to show the placement, its fields carrying the reason.
        var unsupported = new SupportedEdits.Live { WholeMoveReason = EditReasons.GameBuild };
        Check(Shown(controller, unsupported) == "Available: Edit crossing coverage, Edit crossing equipment, Set crossing bell sound | Unavailable: | • Not supported on this game build: Move, Rotate, Follow a track | • " + reason + ": Disable",
            "a crossing controller without the whole move: " + Shown(controller, unsupported));
        var blocked = SupportedEdits.Of(controller, unsupported);
        foreach (var mode in new[] { CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode })
            Check(SupportedEdits.ModeBlock(blocked, mode, true) == "Not supported on this game build", "placement mode " + mode + " is closed without the whole move: " + SupportedEdits.ModeBlock(blocked, mode, true));
        Check(SupportedEdits.ModeBlock(blocked, CommandBand.NumericMode, true) == null && SupportedEdits.ModeReason(blocked, CommandBand.NumericMode) == "Not supported on this game build", "Numeric stays open and its fields carry the reason");
        // Its lights, gates and bells are an edit of their own, unavailable with the reason the session gives when they cannot be read.
        var unread = new SupportedEdits.Live { EquipmentReason = "the crossing's equipment could not be read" };
        Check(Shown(controller, unread) == "Available: Move, Rotate, Edit crossing coverage, Set crossing bell sound | Unavailable: | " + NoFollowEquipment + " | • " + reason + ": Disable | • Its lights, gates and bells can't be read: Edit crossing equipment",
            "a crossing controller whose equipment cannot be read: " + Shown(controller, unread));
    }
}
// An object's entry for the Supported edits model, for the tests of one family's controls: its family, its structure,
// its refusal text and its group's bridge kind.
static class EditEntries {
    public static SceneObservation Of(string family, string structure, string operations, BridgeKind bridge = BridgeKind.None) =>
        new SceneObservation(new object(), new TargetIdentity("scene", "World/Edit", "UnityEngine.Transform", structure), family, true, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            new string[0], new string[0], new string[0], operations, bridge: bridge);
}
