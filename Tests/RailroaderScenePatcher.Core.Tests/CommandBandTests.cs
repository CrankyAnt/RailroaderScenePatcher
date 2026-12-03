// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class CommandBandTests {
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void Run() {
        CommandsAreDisabledOnlyForTheirOwnReason();
        OwnSaveKeepsTheDefinitionsCurrent();
        CoreEditingRulesAndGatesHold();
        APendingWorldChoiceKeepsItsClickFromTheGamesClickTargets();
        AStandingGizmoYieldsWorldInputToNativePointerTools();
        PendingEditsBlockNativeBoxSelection();
        APadGizmoBlocksTheWorldOnlyDuringABindingEdit();
        ThePatcherWindowIsBuiltOnceItsInputIsAvailableAgain();
        ShownDefinitionsTrackOwnWrites();
        AClickOnTheInspectedRowClearsTheInspection();
        ClearActivityNeedsAnActivityValue();
        AClosedPanelCancelsTheWaitingRequest();
        InputWaitsForTheEditAndItsTerrain();
        InputAlreadySubmittedWhenBusyIsReported();
        QueuingGizmoSetupKeepsTheConnectionsPreview();
        NumericPlacementLeavesWorldInputBlockedOnlyDuringAnEdit();
        GroupVerdictsClassifyEditability();
        CoverageApplyWaitsForChangedPreview();
        Console.WriteLine("PASS: command band gates, state machines, and request queue");
    }

    static void CoverageApplyWaitsForChangedPreview() {
        Check(CommandBand.CoverageApplyBlock(false, false) != null && CommandBand.CoverageApplyBlock(false, true) != null
            && CommandBand.CoverageApplyBlock(true, false) == null && CommandBand.CoverageApplyBlock(true, true) != null,
            "Apply is inactive before a preview and after a preview that changes nothing");
    }

    static void GroupVerdictsClassifyEditability() {
        SceneObjectVerdict Verdict(string name, Node part) =>
            SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node(name, part, new Node("Shell").Solid())))))
                .Single(v => v.Path == "World/Large Scenery/Town/" + name);
        const string family = "Scene object";
        var markers = Verdict("Signs", new Node("Yard Limit").With("Track.TrackMarker").Solid().Family());
        Check(CommandBand.GroupInspectionOnlyRefusal(markers, family) == null, "A group that holds track markers is editable");
        var mapIcon = CommandBand.GroupInspectionOnlyRefusal(Verdict("Depot Icon", new Node("Icon").With("UI.Map.MapIcon")), family);
        Check(mapIcon != null && mapIcon.Code == RefusalCode.MapIcon, "A group with a map icon is refused with MapIcon");
        var spawn = CommandBand.GroupInspectionOnlyRefusal(Verdict("Alarka Spawn", new Node("Spawn").With("Character.SpawnPoint")), family);
        Check(spawn != null && spawn.Code == RefusalCode.SpawnPoints, "A group with a spawn point is refused with SpawnPoints");
        var bridge = Verdict("Almond Road Bridge", new Node("Deck").Solid());
        Check(CommandBand.GroupInspectionOnlyRefusal(bridge, family) == null, "A road bridge is editable");
        Check(CommandBand.GroupInspectionOnlyRefusal(Verdict("Platform", new Node("Deck").Solid()), family) == null, "A listed group is not inspection only");
        var unknown = CommandBand.GroupInspectionOnlyRefusal(null, family);
        Check(unknown != null && unknown.Code == RefusalCode.Family, "A group without a verdict is refused");
        var crossbuck = SceneObjectRules.Classify(new Node("World", new Node("Roads Bryson", new Node("Crossing Unprotected",
            new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family(), new Node("Sign-Crossing0 (1)", new Node("LOD0").Solid()).With("Helpers.Culling.RendererCuller")))))
            .Single(v => v.Path.EndsWith("Sign-Crossing0 (1)", StringComparison.Ordinal));
        Check(crossbuck.Crossbuck && CommandBand.GroupInspectionOnlyRefusal(crossbuck, family) == null, "A crossbuck is editable");
    }

    static void QueuingGizmoSetupKeepsTheConnectionsPreview() {
        Check(!CommandBand.ClearsConnectionsPreviewOnQueue(CommandBand.GizmoPlace), "Queuing gizmo setup must preserve a prepared Connections preview");
        Check(CommandBand.ClearsConnectionsPreviewOnQueue("Placement"), "Queuing a placement edit invalidates a prepared Connections preview");
    }

    static void NumericPlacementLeavesWorldInputBlockedOnlyDuringAnEdit() {
        var current = new[] { "8", "2", "3", "0", "90", "0" };
        var unchanged = new[] { "8.00", "2", "3", "-0", "90", "0" };
        var draft = new[] { "9", "2", "3", "0", "90", "0" };
        Check(CommandBand.NumericEditBlocksWorld(true, unchanged, current), "A focused numeric field blocks native editing before a value changes");
        Check(!CommandBand.NumericEditBlocksWorld(false, unchanged, current), "Leaving an unchanged numeric field restores native world input");
        Check(CommandBand.NumericEditBlocksWorld(false, draft, current), "Leaving a changed numeric field keeps the edit open until Apply or Read");
    }

    static void CommandsAreDisabledOnlyForTheirOwnReason() {
        Check(CommandBand.SelectInWorld(true, false) == null, "Select in world is enabled without a pending choice");
        Check(CommandBand.SelectInWorld(true, true) != null, "Select in world is disabled while a world choice is pending");
        Check(CommandBand.SelectInWorld(false, false) != null, "Select in world is disabled when world selection is unavailable");
        Check(CommandBand.Focus(true) == null && CommandBand.CopyId(true) == null, "Focus and Copy ID are enabled for an inspected object");
        Check(CommandBand.Focus(false) != null && CommandBand.CopyId(false) != null, "Focus and Copy ID require an inspected object");
        Check(CommandBand.CopyId(true, "protected") == "protected" && CommandBand.CopyId(false, "protected") != "protected",
            "Copy ID surfaces a file refusal only when an object is inspected");
        Check(CommandBand.Clear(true, false) == null && CommandBand.Clear(false, true) == null && CommandBand.Clear(true, true) == null && CommandBand.Clear(false, false) != null,
            "Clear is enabled only for an inspected object or pending world choice");
        foreach (var row in new[] {
            new object[] { false, false, false, false, false, false, CommandBand.EscapeStep.None, "with nothing pending leaves the inspection alone" },
            new object[] { false, true, true, true, true, true, CommandBand.EscapeStep.CloseList, "closes the list before cancelling anything" },
            new object[] { false, false, true, true, true, true, CommandBand.EscapeStep.CancelDrag, "cancels a drag before a pending choice" },
            new object[] { false, false, true, false, true, true, CommandBand.EscapeStep.CancelChoice, "cancels a pending choice before a gizmo" },
            new object[] { false, false, false, false, true, true, CommandBand.EscapeStep.CancelGizmo, "cancels a standing gizmo before a prepared snap" },
            new object[] { false, false, false, false, false, true, CommandBand.EscapeStep.CancelSnap, "cancels a prepared snap" },
            new object[] { true, true, true, true, true, true, CommandBand.EscapeStep.None, "leaves everything alone when a field has focus" } })
            Check(CommandBand.Escape((bool)row[0], (bool)row[1], (bool)row[2], (bool)row[3], (bool)row[4], (bool)row[5]) == (CommandBand.EscapeStep)row[6], "Escape " + row[7]);
        foreach (var row in new[] { new[] { 100, 100, 1 }, new[] { 101, 100, 1 }, new[] { 102, 100, 1 }, new[] { 103, 100, 0 }, new[] { 100, -1, 0 }, new[] { 1, -1, 0 }, new[] { 500, 100, 0 } })
            Check(CommandBand.FieldHasFocus(row[0], row[1]) == (row[2] == 1), "FieldHasFocus mismatch for frame " + row[0]);
        Check(CommandBand.FocusFrames == 2, "The focus counts for two frames after it was last seen");
        for (var state = 0; state < 32; state++)
            Check(CommandBand.Escape(true, (state & 1) != 0, (state & 2) != 0, (state & 4) != 0, (state & 8) != 0, (state & 16) != 0) == CommandBand.EscapeStep.None, "Escape with the caret in a field cancels nothing: " + state);
        foreach (var row in new[] {
            new object[] { true, true, false, true },
            new object[] { true, false, true, true },
            new object[] { true, false, false, false },
            new object[] { false, true, true, false },
            new object[] { false, false, true, false },
            new object[] { false, true, false, false } })
            Check(CommandBand.HidesTooltip((bool)row[0], (bool)row[1], (bool)row[2]) == (bool)row[3], "HidesTooltip state mismatch");
    }

    static void OwnSaveKeepsTheDefinitionsCurrent() {
        LoadedMod Loaded(string id, string json, string error = null) =>
            new LoadedMod(new PatchSource(id, id, "1.0"), json, null, true, error);
        const string before = "{\"modifications\":{}}", written = "{\"modifications\":{\"board\":{\"active\":false}}}", outside = "{\"modifications\":{\"board\":{\"active\":true}}}";
        var definitions = new SuppliedDefinitions();
        Check(definitions.Stale, "Before the first refresh the definitions are not read");
        definitions.Read(new[] { Loaded("pack", before) });
        definitions.Compare(new[] { Loaded("pack", before) });
        Check(!definitions.Stale, "After a refresh the unchanged scene patch file is current");
        definitions.Written("pack", written);
        definitions.Compare(new[] { Loaded("pack", written) });
        Check(!definitions.Stale, "The patcher's own Save keeps the definitions current");
        definitions.Compare(new[] { Loaded("pack", written) });
        Check(!definitions.Stale, "and they stay current on every later comparison");
        definitions.Compare(new[] { Loaded("pack", outside) });
        Check(definitions.Stale, "A scene patch file changed outside scene patch editing marks the definitions stale");
        definitions.Compare(new[] { Loaded("pack", written) });
        Check(definitions.Stale, "Changing the file back does not clear it: only a refresh does");
        definitions.Read(new[] { Loaded("pack", outside) });
        Check(!definitions.Stale, "Refresh returns Current");
        const string keyed = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"a\":{\"active\":false,\"dependsOn\":[\"b\",\"c\"],\"x\":12},\"b\":{\"active\":true}}}";
        const string reordered = "{\n  \"modifications\": {\n    \"b\": { \"active\": true },\n    \"a\": { \"x\": 12.0, \"dependsOn\": [\"c\", \"b\"], \"active\": false }\n  },\n  \"sourceMap\": { \"mapId\": \"map\" },\n  \"formatVersion\": 1\n}\n";
        var form = new SuppliedDefinitions();
        form.Read(new[] { Loaded("pack", keyed) });
        form.Compare(new[] { Loaded("pack", reordered) });
        Check(!form.Stale, "A reordered and re-spaced scene patch file with another number literal is not reported as changed");
        form.Compare(new[] { Loaded("pack", keyed) });
        Check(!form.Stale, "and neither is the first form when it returns");
        form.Compare(new[] { Loaded("pack", reordered.Replace("12.0", "13")) });
        Check(form.Stale, "A changed value in the reordered scene patch file marks the definitions stale");
        form.Read(new[] { Loaded("pack", keyed) });
        form.Compare(new[] { Loaded("pack", keyed.Replace("[\"b\",\"c\"]", "[\"b\",\"b\",\"c\"]")) });
        Check(form.Stale, "A repeated dependency is other content");
        form.Read(new[] { Loaded("pack", "{broken") });
        form.Compare(new[] { Loaded("pack", "{broken") });
        Check(!form.Stale, "The same unparseable text is unchanged");
        form.Compare(new[] { Loaded("pack", "{ broken") });
        Check(form.Stale, "Another unparseable text marks them stale");
        var fresh = new SuppliedDefinitions();
        fresh.Read(new LoadedMod[0]);
        fresh.Written("pack", written);
        fresh.Compare(new[] { Loaded("pack", written) });
        Check(!fresh.Stale, "A scene patch file the patcher's own Save created is current");
        fresh.Compare(new[] { Loaded("pack", written), Loaded("other", before) });
        Check(fresh.Stale, "A scene patch file that appears from elsewhere marks them stale");
        definitions.Compare(new[] { Loaded("pack", null, "Cannot read scene patch file") });
        Check(definitions.Stale, "An unreadable scene patch file marks them stale");
        definitions.Read(new[] { Loaded("pack", outside) });
        definitions.Compare(new LoadedMod[0]);
        Check(definitions.Stale, "A removed scene patch file marks them stale");
        definitions.Read(new[] { Loaded("pack", before) });
        definitions.Compare(new[] { Loaded("pack", outside) });
        definitions.Written("pack", written);
        definitions.Compare(new[] { Loaded("pack", written) });
        Check(definitions.Stale, "A Save after an outside change leaves the definitions stale until Refresh");
        definitions.Read(new[] { Loaded("pack", before) });
        definitions.Reset();
        Check(definitions.Stale, "After a reset the definitions are not read");
        definitions.Written("pack", written);
        definitions.Compare(new[] { Loaded("pack", written) });
        Check(definitions.Stale, "A write does not stand in for the refresh a new load attempt needs");
        var messages = new EditFeedback();
        messages.Report("Placement", "Placement completed."); messages.Follow("Terrain output", "Terrain output complete.");
        messages.Clear();
        Check(messages.Messages.Count == 0 && messages.Result == "", "A new load attempt starts without messages");
    }

    static void CoreEditingRulesAndGatesHold() {
        Check(CommandBand.CandidateDetailsReason(0) != null && CommandBand.CandidateDetailsReason(1) == null && CommandBand.CandidateDetailsReason(3) == null,
            "The details of a world choice open only once something was clicked");
        // Privacy: file paths never expose local drive roots.
        Check(CommandBand.ShownPath(@"D:\Games\Railroader\Mods\MyMap\Data\scene-patches.json", @"D:\Games\Railroader") == "Mods/MyMap/Data/scene-patches.json"
            && CommandBand.ShownPath(@"C:\Work\ModDev\MyMap\Data\scene-patches.json", @"D:\Games\Railroader") == "MyMap/Data/scene-patches.json"
            && CommandBand.ShownPath("/home/user/mods/MyMap/Data/scene-patches.json", null) == "MyMap/Data/scene-patches.json"
            && CommandBand.ShownPath(@"C:\Work\scene-patches.json", @"D:\Games\Railroader") == "scene-patches.json" && CommandBand.ShownPath(null, null) == null,
            "A shown path starts at the game folder or at the mod's folder");
        var tabs = new[] { "object", "placement", "connections", "changes" };
        Check(CommandBand.ClosesHelp("object", "placement", tabs) && !CommandBand.ClosesHelp("placement", "placement", tabs), "A tab's help closes on a switch to another tab");
        Check(!CommandBand.ClosesHelp("outliner", "placement", tabs) && !CommandBand.ClosesHelp("main", "changes", tabs) && !CommandBand.ClosesHelp(null, "object", tabs), "The outliner's and the window's help stay through a tab switch");
        Check(HierarchyDependencies.IsRuntimeComponent("Helpers.Animation.PlayableGraphAnimatorAdapter") && !HierarchyDependencies.IsRuntimeComponent("RollingStock.Controls.KeyValueBoolAnimator")
            && !HierarchyDependencies.IsRuntimeComponent("UnityEngine.Animator") && !HierarchyDependencies.IsRuntimeComponent(null), "Runtime-added animator adapter is filtered out");
        Check(CommandBand.Followed(null) == null, "An object that follows nothing has no followed element");
        var onSegment = CommandBand.Followed(new TrackFollowing(TrackAnchor.At(new TrackLocation("S12", "a", 3.5)), new double[3], new double[] { 0, 0, 0, 1 }));
        Check(onSegment.Kind == SelectionKind.TrackSegment && onSegment.Identifier == "S12", "A location anchor marks its segment");
        var onNode = CommandBand.Followed(new TrackFollowing(TrackAnchor.Endpoint("N7"), new double[3], new double[] { 0, 0, 0, 1 }));
        Check(onNode.Kind == SelectionKind.TrackNode && onNode.Identifier == "N7", "An endpoint anchor marks its node");
        foreach (var row in new[] {
            new object[] { new[] { "4387.212", "528.6", "0" }, new[] { "4387.212", "528.6", "0" }, true },
            new object[] { new[] { " 4387.2120 ", "528.60", "-0" }, new[] { "4387.212", "528.6", "0" }, true },
            new object[] { new[] { "4387.213", "528.6", "0" }, new[] { "4387.212", "528.6", "0" }, false },
            new object[] { new[] { "x", "a", "7.5" }, new[] { "X", "A", "7.50" }, true },
            new object[] { new[] { "S378", "A", "7.5" }, new[] { "S377", "A", "7.5" }, false },
            new object[] { new[] { "", "A", "" }, new[] { "", "A", "" }, true },
            new object[] { new[] { "1" }, new[] { "1", "2" }, false }, new object[] { new[] { "1" }, null, false } })
            Check(CommandBand.SameFields((string[])row[0], (string[])row[1]) == (bool)row[2], "SameFields mismatch");
        Check(!CommandBand.SameFields(new[] { "s377", "A", "7.5" }, new[] { "S377", "A", "7.5" }, CommandBand.BindingIds)
            && CommandBand.SameFields(new[] { "S377", "a", "7.5" }, new[] { "S377", "A", "7.5" }, CommandBand.BindingIds),
            "Segment IDs are case-sensitive while end letters are case-insensitive");
        // Crossing detection problems do not offer track-binding guided repair.
        var track = new FakeDetectionTrack().Segment("S1", 40.5).Segment("S2", 200).Segment("S3", 100);
        var segments = new HashSet<string>(track.Segments.Keys, StringComparer.Ordinal);
        TrackLocation At(string segment, double distance) => new TrackLocation(segment, "a", distance);
        DetectionSpan[] Circuit(string first) => new[] { new DetectionSpan("PA", At("S2", 50), At(first, 50)), new DetectionSpan("PI", At("S2", 50), At("S2", 70)), new DetectionSpan("PB", At("S2", 70), At("S3", 50)) };
        var native = CircuitSpanChecks.Findings(0, "PI", Circuit("S1"), segments, track, null).ProblemDetails;
        var addition = CircuitSpanChecks.Findings(0, DetectionAddition.Key("mod", "north"), Circuit("S1"), segments, track, null).ProblemDetails;
        var unresolved = CircuitSpanChecks.Findings(0, "PI", Circuit("Sgone"), segments, track, null).ProblemDetails;
        Check(native.Count == 1 && addition.Count == 1 && unresolved.Count == 1, "Each circuit has one detection problem");
        foreach (var problem in native.Concat(addition).Concat(unresolved))
            Check(problem.Kind == InspectionProblemKind.CrossingDetection && !CommandBand.OffersBindingRepair(new[] { problem }),
                "A crossing detection problem offers no track-binding guided task");
        var broken = BindingRules.MarkerProblem(BindingNeed.Optional, true, "S9", false);
        Check(CommandBand.OffersBindingRepair(new[] { broken }) && CommandBand.OffersBindingRepair(new[] { native[0], broken }),
            "A binding problem still offers the track-binding guided task");
        Check(CommandBand.Entered("528.405", 528.405334, out var kept) && kept == 528.405334, "An untouched field keeps the exact value");
        Check(CommandBand.Entered("5598.405", 5598.40552, out var recorded, shown: 5598.40536) && recorded == 5598.40552,
            "Showing the observed coordinate leaves an untouched equipment field at its exact recorded value");
        Check(CommandBand.Entered(" 528.41 ", 528.405334, out var typed) && typed == 528.41, "A changed field gives the entered number");
        Check(CommandBand.Entered("0", 1.13392689E-05, out var tiny) && tiny == 1.13392689E-05, "A field that shows 0 for a tiny value keeps the tiny value");
        Check(!CommandBand.Entered("abc", 1, out _) && !CommandBand.Entered("", 1, out _), "Text that is no number is refused");
        var why = new Refusal(RefusalCode.Family, CommandBand.NotYetSupported("the Milepost family"));
        foreach (var mode in new[] { CommandBand.NumericMode, CommandBand.GizmoMode, CommandBand.SnapMode, CommandBand.FollowMode }) {
            Check(SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Generic track marker", TrackMarkerScene.Structure, "Fixed placement")), mode, true) == null, "Mode " + mode + " is open for an editable marker");
            Check(SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Crossing pad marker", CrossingPadScene.Structure, "x")), mode, false) != null, "Mode " + mode + " is blocked for a pad");
            Check((SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Milepost", null, why.Detail, refusal: why)), mode, true) == null) == (mode == CommandBand.NumericMode), "Only Numeric stays open for an uneditable family");
        }
        Check(CommandBand.ShowsCurrentRelations(false) && !CommandBand.ShowsCurrentRelations(true), "A confirmed target that is not yet used hides prior relations");
        Check(CommandBand.PlacementMode(true) == CommandBand.FollowMode && CommandBand.PlacementMode(false) == CommandBand.NumericMode, "An object that follows a track opens in Follow, any other in Numeric");
    }

    static void APendingWorldChoiceKeepsItsClickFromTheGamesClickTargets() {
        Check(!CommandBand.BlocksPickable(false, true, false, false), "Without a choice, edit, shielding label or gizmo the click reaches the game");
        Check(CommandBand.BlocksPickable(false, true, true, false) && CommandBand.BlocksPickable(false, true, false, true), "An open edit and a shielding world label still block the click");
        Check(CommandBand.BlocksPickable(true, false, false, false) && CommandBand.BlocksPickable(true, true, false, false), "A shown gizmo still blocks hover and click");
    }

    static void AStandingGizmoYieldsWorldInputToNativePointerTools() {
        Check(CommandBand.GizmoBlocksWorld(true, false, false), "A standing gizmo blocks normal native world clicks");
        Check(!CommandBand.GizmoBlocksWorld(true, false, true), "A standing gizmo yields the world click to a native pointer tool");
        Check(CommandBand.GizmoBlocksWorld(false, true, true), "An active pad binding edit still blocks native world clicks");
    }

    static void PendingEditsBlockNativeBoxSelection() {
        Check(!CommandBand.BlocksBoxSelect(false, false, false), "Box can select while the gizmos are idle and no edit is pending");
        Check(CommandBand.BlocksBoxSelect(true, false, false), "A pending edit blocks Box even when the group gizmo is standing");
        Check(CommandBand.BlocksBoxSelect(false, true, false), "A group gizmo drag blocks Box");
        Check(CommandBand.BlocksBoxSelect(false, false, true), "A pad binding edit blocks Box");

        var editOpen = false;
        var dragging = true;
        var selections = 0;
        void SetLock(bool open) => CommandBand.SetBoxEditLock(ref editOpen, open, () => dragging = false);
        void UpdateBox(bool pressed, bool held) {
            if (CommandBand.BlocksBoxSelect(editOpen, false, false)) return;
            if (pressed) dragging = true;
            if (dragging && !held) {
                dragging = false;
                selections++;
            }
        }

        SetLock(true);
        Check(!dragging, "Starting an edit cancels an active Box drag immediately");
        UpdateBox(false, false);
        UpdateBox(true, true);
        Check(!dragging && selections == 0, "Box can neither complete nor start a drag during an edit");
        SetLock(false);
        UpdateBox(false, false);
        Check(selections == 0, "Unlocking cannot commit the Box drag released during the edit");
        UpdateBox(true, true);
        UpdateBox(false, false);
        Check(selections == 1, "A fresh Box drag can select after the edit");
    }

    static void APadGizmoBlocksTheWorldOnlyDuringABindingEdit() {
        var standing = CommandBand.PadGizmoBlocks(false, false, false);
        Check(!standing && !CommandBand.BlocksPickable(standing, true, false, false) && !CommandBand.BlocksPickable(standing, false, false, false),
            "A standing pad gizmo leaves the game's hover and clicks alone");
        foreach (var edit in new[] { CommandBand.PadGizmoBlocks(true, false, false), CommandBand.PadGizmoBlocks(false, true, false), CommandBand.PadGizmoBlocks(false, false, true) })
            Check(edit && CommandBand.BlocksPickable(edit, true, false, false) && CommandBand.BlocksPickable(edit, false, false, false),
                "A handle under the pointer, a drag or a focused binding field blocks hover and click");
    }

    static void ThePatcherWindowIsBuiltOnceItsInputIsAvailableAgain() {
        Check(!CommandBand.BuildsPresentation(false, false, false), "No window is built while its input is unavailable");
        Check(CommandBand.BuildsPresentation(false, true, false), "The window is built as soon as the input is available again");
        Check(!CommandBand.BuildsPresentation(true, true, false), "A standing window is not built again");
        Check(!CommandBand.BuildsPresentation(false, true, true), "A build that failed for this map editor is not retried every frame");
    }

    static void ShownDefinitionsTrackOwnWrites() {
        LoadedMod Loaded(string json) => new LoadedMod(new PatchSource("pack", "pack", "1.0"), json, null, true, null);
        var definitions = new SuppliedDefinitions();
        definitions.Written("pack", "{}");
        Check(!definitions.ShownOutdated, "Before the first read there is nothing shown to follow a write");
        definitions.Read(new[] { Loaded("{\"modifications\":{}}") });
        Check(!definitions.ShownOutdated, "A refresh shows what it read");
        definitions.Written("pack", "{\"modifications\":{\"place-bryson-depot\":{}}}");
        Check(definitions.ShownOutdated && !definitions.Stale, "The patcher's own Save keeps definitions current and marks shown definitions outdated");
        definitions.Shown();
        Check(!definitions.ShownOutdated, "Once read again the shown supplied definitions follow the saved file");
        definitions.Written("pack", "{}");
        definitions.Reset();
        Check(!definitions.ShownOutdated, "A new load attempt starts over");
    }

    static void AClickOnTheInspectedRowClearsTheInspection() {
        object inspected = new object(), other = new object();
        Check(CommandBand.ClearsInspection(inspected, inspected), "A click on the inspected row clears the inspection");
        Check(!CommandBand.ClearsInspection(inspected, other), "A click on another row inspects that row");
        Check(!CommandBand.ClearsInspection(null, other) && !CommandBand.ClearsInspection(null, null), "With nothing inspected a click inspects");
    }

    static void ClearActivityNeedsAnActivityValue() {
        Check(CommandBand.ClearActivityReason(true) == null, "With an activity value Clear activity is enabled");
        Check(CommandBand.ClearActivityReason(false) != null, "Without an activity value Clear activity is disabled");
    }

    static void InputWaitsForTheEditAndItsTerrain() {
        var feedback = new EditFeedback();
        var queue = new RequestQueue(feedback);
        var writes = 0;
        queue.Enqueue("Placement", "Move", () => {
            Check(queue.Busy, "Input stays locked while the edit runs");
            writes++;
            queue.WaitForTerrain();
            queue.WaitForRefresh();
        });
        Check(queue.Busy && queue.Pending, "Input is locked while the edit waits for a scene check");
        queue.Run();
        Check(queue.Busy && !queue.Pending && writes == 1, "The terrain wait keeps input locked after the edit runs");
        queue.ObserveTerrain(true);
        Check(queue.Busy, "A frame with outstanding terrain cannot take input");
        queue.ObserveTerrain(false);
        Check(queue.Busy, "The window does not take input on the old controls while it is still reading the new values");
        queue.Refreshed();
        Check(!queue.Busy, "Input resumes after the terrain and window values are ready");
        queue.Enqueue("Placement", "Move again", () => writes++);
        Check(queue.Cancel("you cancelled before the edit ran") && !queue.Busy && writes == 1,
            "Cancel unlocks the window and drops the waiting edit");
    }

    static void InputAlreadySubmittedWhenBusyIsReported() {
        var feedback = new EditFeedback();
        var queue = new RequestQueue(feedback);
        queue.Enqueue("Track binding", "Set distance to 20", () => {
            feedback.Refuse("Track binding", "Set distance to 20", "the track segment is unavailable");
            queue.WaitForTerrain();
        });
        Check(queue.RefuseBusyInput("Track binding", "diag", "Track binding to S377"), "A second submission cannot enter the queue");
        queue.Run();
        queue.ObserveTerrain(true);
        queue.ShowBusyRefusals();
        Check(feedback.Messages.Count == 1, "The second submission waits for the result of the edit already in progress");
        queue.ObserveTerrain(false);
        queue.ShowBusyRefusals();
        Check(feedback.Messages.Count == 2 && feedback.Messages.Any(m => m.Text.Contains("Track binding to S377"))
            && feedback.Messages.Any(m => m.Text.Contains("the track segment is unavailable", StringComparison.OrdinalIgnoreCase)),
            "Both the earlier refusal and the deferred busy refusal are surfaced after busy ends");
    }

    static void AClosedPanelCancelsTheWaitingRequest() {
        var feedback = new EditFeedback(); var ran = 0;
        var queue = new RequestQueue(feedback);
        Check(!queue.Pending && queue.Place == null && !queue.Cancel("closed"), "Nothing waits at first, and cancelling nothing reports nothing");
        Check(feedback.Messages.Count == 0, "No refusal without a request");
        queue.Enqueue("Activity", "Disable", () => ran++);
        Check(queue.Pending && queue.Place == "Activity", "A request waits under its action group");
        Check(queue.Cancel("closed") && !queue.Pending && queue.Place == null, "Closing the panel cancels it");
        Check(ran == 0 && feedback.Messages.Count == 1 && feedback.Place == "Activity", "The cancelled request did not run and left its refusal");
        queue.Run();
        Check(ran == 0, "Running after the cancellation runs nothing");
        queue.Enqueue("Crossing coverage", "Coverage preview", () => ran++);
        var refused = false;
        try { queue.Enqueue("Activity", "Enable", () => ran += 10); } catch (InvalidOperationException) { refused = true; }
        Check(refused, "A second request is not taken while one waits");
        queue.Run(); queue.Run();
        Check(ran == 1 && !queue.Pending, "A waiting request runs once");
        queue.Enqueue("Crossing coverage", "Coverage preview", () => ran++);
        queue.Cancel("left");
        Check(ran == 1 && feedback.Messages.Count == 1, "Leaving the native map editor cancels a preview too");
        var board = new object(); var other = new object();
        feedback.Inspecting(board);
        feedback.Report("Activity", "Disable completed.");
        queue.Enqueue("Activity", "Enable", () => ran++);
        Check(queue.Release("cleared") && !queue.Pending, "Clearing the inspection cancels the waiting request");
        Check(ran == 1 && feedback.Messages.Count == 1, "Only the refusal is left after the inspection was cleared");
        feedback.Inspecting(null);
        Check(feedback.Messages.Count == 1, "The refusal stays while nothing is inspected");
        feedback.Inspecting(board);
        Check(feedback.Messages.Count == 0, "The refusal goes when an object is inspected again");
        feedback.Report("Activity", "Disable completed.");
        Check(!queue.Release("cleared") && feedback.Messages.Count == 0, "A cleared inspection without a request leaves no message");
        feedback.Inspecting(other);
        feedback.Report("Activity", "Enable completed.");
        Check(feedback.Messages.Count == 1, "Messages work as before for the next object");
        var steps = new List<string>();
        queue.Enqueue("Activity", "Disable", () => ran++);
        Check(queue.ReleaseInspection(true, () => steps.Add("cancel choice"), () => steps.Add("restore"), "cleared"), "A waiting request is reported as cancelled");
        Check(steps.SequenceEqual(new[] { "cancel choice", "restore" }), "A pending world choice is cancelled before the rest is restored");
        Check(ran == 1 && feedback.Messages.Count == 1, "The refusal is reported after the choice was cancelled");
        feedback.View("object/0"); feedback.View("placement/1"); feedback.HistoryMoved();
        Check(feedback.Messages.Count == 1 && feedback.Messages[0].Kept, "The refusal stays readable until the next inspection");
        feedback.Inspecting(board);
        Check(feedback.Messages.Count == 0, "The next inspection ends it");
        steps.Clear();
        Check(!queue.ReleaseInspection(true, () => steps.Add("cancel choice"), () => steps.Add("restore"), "unused") && steps.SequenceEqual(new[] { "cancel choice", "restore" }) && feedback.Messages.Count == 0,
            "Clear cancels a pending world choice also when nothing is inspected");
        steps.Clear();
        Check(!queue.ReleaseInspection(false, () => steps.Add("cancel choice"), () => steps.Add("restore"), "unused") && steps.SequenceEqual(new[] { "restore" }) && feedback.Messages.Count == 0,
            "Without a pending choice or a request, only the restore runs and nothing is reported");
    }
}
