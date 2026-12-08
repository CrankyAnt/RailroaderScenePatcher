// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class CommandBandTests {
    internal static void Run() {
        CommandEnablementAndEscape();
        OwnSaveAndShownDefinitionsTrackWrites();
        CoreEditingRulesAndGatesHold();
        WorldInputAndWindowGates();
        GroupVerdictsClassifyEditability();
        RequestQueueLifecycleAndBusyRefusals();
        FullWindowRecordProtectsSavedBounds();
        Console.WriteLine("PASS: command band gates, state machines, and request queue");
    }

    static void CommandEnablementAndEscape() {
        Check(InspectorActions.SelectInWorld(true, false) == null && InspectorActions.SelectInWorld(true, true) != null && InspectorActions.SelectInWorld(false, false) != null, "SelectInWorld");
        Check(InspectorActions.Focus(true) == null && InspectorActions.CopyId(true) == null && InspectorActions.Focus(false) != null && InspectorActions.CopyId(false) != null, "Focus/CopyId");
        Check(InspectorActions.CopyId(true, "protected") == "protected" && InspectorActions.CopyId(false, "protected") != "protected", "CopyId refusal");
        Check(InspectorActions.Clear(true, false) == null && InspectorActions.Clear(false, true) == null && InspectorActions.Clear(true, true) == null && InspectorActions.Clear(false, false) != null, "Clear");
        Check(InspectorActions.ClearActivityReason(true) == null && InspectorActions.ClearActivityReason(false) != null, "ClearActivity");
        Check(InspectorActions.CoverageApplyBlock(false, false) != null && InspectorActions.CoverageApplyBlock(false, true) != null
            && InspectorActions.CoverageApplyBlock(true, false) == null && InspectorActions.CoverageApplyBlock(true, true) != null, "CoverageApply");
        Check(!RequestQueue.ClearsConnectionsPreviewOnQueue(EditFeedback.GizmoPlace) && RequestQueue.ClearsConnectionsPreviewOnQueue("Placement"), "ClearsConnectionsPreviewOnQueue");

        object inspected = new object(), other = new object();
        Check(WindowInput.ClearsInspection(inspected, inspected) && !WindowInput.ClearsInspection(inspected, other)
            && !WindowInput.ClearsInspection(null, other) && !WindowInput.ClearsInspection(null, null), "ClearsInspection");

        foreach (var (list, choice, drag, gizmo, snap, expected) in new[] {
            (false, false, false, false, false, WindowInput.EscapeStep.None), (true, true, true, true, true, WindowInput.EscapeStep.CloseList),
            (false, true, true, true, true, WindowInput.EscapeStep.CancelDrag), (false, true, false, true, true, WindowInput.EscapeStep.CancelChoice),
            (false, false, false, true, true, WindowInput.EscapeStep.CancelGizmo), (false, false, false, false, true, WindowInput.EscapeStep.CancelSnap),
        }) Check(WindowInput.Escape(false, list, choice, drag, gizmo, snap) == expected, "Escape -> " + expected);
        for (var s = 0; s < 32; s++)
            Check(WindowInput.Escape(true, (s & 1) != 0, (s & 2) != 0, (s & 4) != 0, (s & 8) != 0, (s & 16) != 0) == WindowInput.EscapeStep.None, "Focused field blocks Escape: " + s);

        Check(WindowInput.FocusFrames == 2, "FocusFrames");
        foreach (var (frame, last, expected) in new[] { (100, 100, true), (101, 100, true), (102, 100, true), (103, 100, false), (100, -1, false), (1, -1, false), (500, 100, false) })
            Check(WindowInput.FieldHasFocus(frame, last) == expected, "FieldHasFocus");
        foreach (var (a, b, c, expected) in new[] { (true, true, false, true), (true, false, true, true), (true, false, false, false), (false, true, true, false), (false, false, true, false), (false, true, false, false) })
            Check(WindowInput.HidesTooltip(a, b, c) == expected, "HidesTooltip");
    }

    static void OwnSaveAndShownDefinitionsTrackWrites() {
        LoadedMod Loaded(string id, string json, string error = null) => new LoadedMod(new PatchSource(id, id, "1.0"), json, null, true, error);
        const string before = "{\"modifications\":{}}", written = "{\"modifications\":{\"board\":{\"active\":false}}}", outside = "{\"modifications\":{\"board\":{\"active\":true}}}";
        var d = new SuppliedDefinitions();
        Check(d.Stale, "Unread definitions stale");
        d.Read(new[] { Loaded("pack", before) }); d.Compare(new[] { Loaded("pack", before) }); Check(!d.Stale, "Refresh current");
        d.Written("pack", written); d.Compare(new[] { Loaded("pack", written) }); Check(!d.Stale, "Own save current");
        d.Compare(new[] { Loaded("pack", written) }); Check(!d.Stale, "Repeated compare current");
        d.Compare(new[] { Loaded("pack", outside) }); Check(d.Stale, "Outside change stale");
        d.Compare(new[] { Loaded("pack", written) }); Check(d.Stale, "Reverting without refresh stays stale");
        d.Read(new[] { Loaded("pack", outside) }); Check(!d.Stale, "Refresh clears stale");

        const string keyed = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"a\":{\"active\":false,\"dependsOn\":[\"b\",\"c\"],\"x\":12},\"b\":{\"active\":true}}}";
        const string reordered = "{\n  \"modifications\": {\n    \"b\": { \"active\": true },\n    \"a\": { \"x\": 12.0, \"dependsOn\": [\"c\", \"b\"], \"active\": false }\n  },\n  \"sourceMap\": { \"mapId\": \"map\" },\n  \"formatVersion\": 1\n}\n";
        var form = new SuppliedDefinitions();
        form.Read(new[] { Loaded("pack", keyed) }); form.Compare(new[] { Loaded("pack", reordered) }); Check(!form.Stale, "Canonical JSON ignored");
        form.Compare(new[] { Loaded("pack", keyed) }); Check(!form.Stale, "Original form current");
        form.Compare(new[] { Loaded("pack", reordered.Replace("12.0", "13")) }); Check(form.Stale, "Value change stale");
        form.Read(new[] { Loaded("pack", keyed) }); form.Compare(new[] { Loaded("pack", keyed.Replace("[\"b\",\"c\"]", "[\"b\",\"b\",\"c\"]")) }); Check(form.Stale, "Repeated dep stale");
        form.Read(new[] { Loaded("pack", "{broken") }); form.Compare(new[] { Loaded("pack", "{broken") }); Check(!form.Stale, "Same invalid text current");
        form.Compare(new[] { Loaded("pack", "{ broken") }); Check(form.Stale, "Different invalid text stale");

        var fresh = new SuppliedDefinitions();
        fresh.Read(Array.Empty<LoadedMod>()); fresh.Written("pack", written);
        fresh.Compare(new[] { Loaded("pack", written) }); Check(!fresh.Stale, "Save-created file current");
        fresh.Compare(new[] { Loaded("pack", written), Loaded("other", before) }); Check(fresh.Stale, "Extra file stale");

        d.Compare(new[] { Loaded("pack", null, "Cannot read") }); Check(d.Stale, "Unreadable file stale");
        d.Read(new[] { Loaded("pack", outside) }); d.Compare(Array.Empty<LoadedMod>()); Check(d.Stale, "Removed file stale");
        d.Read(new[] { Loaded("pack", before) }); d.Compare(new[] { Loaded("pack", outside) });
        d.Written("pack", written); d.Compare(new[] { Loaded("pack", written) }); Check(d.Stale, "Save after outside change stays stale");
        d.Read(new[] { Loaded("pack", before) }); d.Reset(); Check(d.Stale, "Reset marks stale");
        d.Written("pack", written); d.Compare(new[] { Loaded("pack", written) }); Check(d.Stale, "Write after reset stays stale");

        var shown = new SuppliedDefinitions();
        shown.Written("pack", "{}"); Check(!shown.ShownOutdated, "Nothing shown before read");
        shown.Read(new[] { Loaded("pack", before) }); Check(!shown.ShownOutdated, "Read matches shown");
        shown.Written("pack", "{\"modifications\":{\"place-bryson-depot\":{}}}"); Check(shown.ShownOutdated && !shown.Stale, "Save marks shown outdated");
        shown.Shown(); Check(!shown.ShownOutdated, "Shown clears outdated");
        shown.Written("pack", "{}"); shown.Reset(); Check(!shown.ShownOutdated, "Reset clears shown outdated");

        var messages = new EditFeedback();
        messages.Report("Placement", "done", StatusTone.Plain); messages.Follow("Terrain output", "done", StatusTone.Plain); messages.Clear();
        Check(messages.Messages.Count == 0 && messages.Result == "", "Clear empties messages");
    }

    static void CoreEditingRulesAndGatesHold() {
        Check(InspectorActions.CandidateDetailsReason(0) != null && InspectorActions.CandidateDetailsReason(1) == null && InspectorActions.CandidateDetailsReason(3) == null, "CandidateDetailsReason");
        foreach (var (full, root, expected) in new (string, string, string)[] {
            (@"D:\Games\Railroader\Mods\MyMap\Data\scene-patches.json", @"D:\Games\Railroader", "Mods/MyMap/Data/scene-patches.json"),
            (@"C:\Work\ModDev\MyMap\Data\scene-patches.json", @"D:\Games\Railroader", "MyMap/Data/scene-patches.json"),
            ("/home/user/mods/MyMap/Data/scene-patches.json", null, "MyMap/Data/scene-patches.json"),
            (@"C:\Work\scene-patches.json", @"D:\Games\Railroader", "scene-patches.json"), (null, null, null),
        }) Check(FilePanelState.ShownPath(full, root) == expected, "ShownPath");

        var tabs = new[] { "object", "placement", "connections", "changes" };
        Check(WindowInput.ClosesHelp("object", "placement", tabs) && !WindowInput.ClosesHelp("placement", "placement", tabs)
            && !WindowInput.ClosesHelp("outliner", "placement", tabs) && !WindowInput.ClosesHelp("main", "changes", tabs) && !WindowInput.ClosesHelp(null, "object", tabs), "ClosesHelp");
        Check(HierarchyDependencies.IsRuntimeComponent("Helpers.Animation.PlayableGraphAnimatorAdapter")
            && !HierarchyDependencies.IsRuntimeComponent("RollingStock.Controls.KeyValueBoolAnimator")
            && !HierarchyDependencies.IsRuntimeComponent("UnityEngine.Animator") && !HierarchyDependencies.IsRuntimeComponent(null), "IsRuntimeComponent");

        var onSeg = FollowingPlacement.Followed(new FollowingPlacement(FollowAnchor.At(new TrackLocation("S12", "a", 3.5)), new double[3], new double[] { 0, 0, 0, 1 }));
        var onNode = FollowingPlacement.Followed(new FollowingPlacement(FollowAnchor.Endpoint("N7"), new double[3], new double[] { 0, 0, 0, 1 }));
        Check(FollowingPlacement.Followed(null) == null && onSeg?.Kind == SelectionKind.TrackSegment && onSeg.Identifier == "S12"
            && onNode?.Kind == SelectionKind.TrackNode && onNode.Identifier == "N7", "Followed");

        foreach (var (a, b, expected) in new (string[], string[], bool)[] {
            (new[] { "4387.212", "528.6", "0" }, new[] { "4387.212", "528.6", "0" }, true), (new[] { " 4387.2120 ", "528.60", "-0" }, new[] { "4387.212", "528.6", "0" }, true),
            (new[] { "4387.213", "528.6", "0" }, new[] { "4387.212", "528.6", "0" }, false), (new[] { "x", "a", "7.5" }, new[] { "X", "A", "7.50" }, true),
            (new[] { "S378", "A", "7.5" }, new[] { "S377", "A", "7.5" }, false), (new[] { "", "A", "" }, new[] { "", "A", "" }, true),
            (new[] { "1" }, new[] { "1", "2" }, false), (new[] { "1" }, null, false),
        }) Check(EnteredEditValues.SameFields(a, b) == expected, "SameFields");
        Check(!EnteredEditValues.SameFields(new[] { "s377", "A", "7.5" }, new[] { "S377", "A", "7.5" }, EnteredEditValues.BindingIds)
            && EnteredEditValues.SameFields(new[] { "S377", "a", "7.5" }, new[] { "S377", "A", "7.5" }, EnteredEditValues.BindingIds), "BindingIds case rules");

        var track = new FakeDetectionTrack().Segment("S1", 40.5).Segment("S2", 200).Segment("S3", 100);
        var segments = new HashSet<string>(track.Segments.Keys, StringComparer.Ordinal);
        DetectionSpan[] Circuit(string first) => new[] {
            new DetectionSpan("PA", new TrackLocation("S2", "a", 50), new TrackLocation(first, "a", 50)),
            new DetectionSpan("PI", new TrackLocation("S2", "a", 50), new TrackLocation("S2", "a", 70)),
            new DetectionSpan("PB", new TrackLocation("S2", "a", 70), new TrackLocation("S3", "a", 50)),
        };
        var detProblems = new[] {
            CircuitSpanChecks.Findings(0, "PI", Circuit("S1"), segments, track, null).ProblemDetails,
            CircuitSpanChecks.Findings(0, DetectionAddition.Key("mod", "north"), Circuit("S1"), segments, track, null).ProblemDetails,
            CircuitSpanChecks.Findings(0, "PI", Circuit("Sgone"), segments, track, null).ProblemDetails,
        };
        var broken = BindingRules.MarkerProblem(BindingNeed.Optional, true, "S9", false);
        Check(detProblems.All(p => p.Count == 1 && p[0].Kind == InspectionProblemKind.CrossingDetection && !GuidedTaskState.OffersBindingRepair(p))
            && GuidedTaskState.OffersBindingRepair(new[] { broken }) && GuidedTaskState.OffersBindingRepair(new[] { detProblems[0][0], broken }), "Crossing detection vs binding repair");

        Check(EnteredEditValues.Entered("528.405", 528.405334, out var kept) && kept == 528.405334
            && EnteredEditValues.Entered("5598.405", 5598.40552, out var rec, shown: 5598.40536) && rec == 5598.40552
            && EnteredEditValues.Entered(" 528.41 ", 528.405334, out var typed) && typed == 528.41
            && EnteredEditValues.Entered("0", 1.13392689E-05, out var tiny) && tiny == 1.13392689E-05
            && !EnteredEditValues.Entered("abc", 1, out _) && !EnteredEditValues.Entered("", 1, out _), "Entered number parsing");

        var why = new Refusal(RefusalCode.Family, ObjectOperations.NotYetSupported("the Milepost family"));
        foreach (var mode in new[] { SupportedEdits.NumericMode, SupportedEdits.GizmoMode, SupportedEdits.SnapMode, SupportedEdits.FollowMode })
            Check(SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Generic track marker", TrackMarkerScene.Structure, "Fixed placement")), mode, true) == null
                && SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Crossing pad marker", CrossingPadScene.Structure, "x")), mode, false) != null
                && (SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of("Milepost", null, why.Detail, refusal: why)), mode, true) == null) == (mode == SupportedEdits.NumericMode),
                "ModeBlock for mode " + mode);
        Check(SelectionOffers.ShowsCurrentRelations(false) && !SelectionOffers.ShowsCurrentRelations(true)
            && SupportedEdits.PlacementMode(true) == SupportedEdits.FollowMode && SupportedEdits.PlacementMode(false) == SupportedEdits.NumericMode, "Relations and PlacementMode");
    }

    static void WorldInputAndWindowGates() {
        var current = new[] { "8", "2", "3", "0", "90", "0" }; var unchanged = new[] { "8.00", "2", "3", "-0", "90", "0" }; var draft = new[] { "9", "2", "3", "0", "90", "0" };
        Check(WindowInput.NumericEditBlocksWorld(true, unchanged, current) && !WindowInput.NumericEditBlocksWorld(false, unchanged, current)
            && WindowInput.NumericEditBlocksWorld(false, draft, current), "NumericEditBlocksWorld");
        foreach (var (gizmo, choice, edit, shield, expected) in new[] { (false, true, false, false, false), (false, true, true, false, true), (false, true, false, true, true), (true, false, false, false, true), (true, true, false, false, true) })
            Check(WindowInput.BlocksPickable(gizmo, choice, edit, shield) == expected, "BlocksPickable");
        Check(WindowInput.GizmoBlocksWorld(true, false, false) && !WindowInput.GizmoBlocksWorld(true, false, true) && WindowInput.GizmoBlocksWorld(false, true, true), "GizmoBlocksWorld");

        var standing = PadBindingWindow.PadGizmoBlocks(false, false, false);
        Check(!standing && !WindowInput.BlocksPickable(standing, true, false, false) && !WindowInput.BlocksPickable(standing, false, false, false), "Standing pad gizmo");
        foreach (var edit in new[] { PadBindingWindow.PadGizmoBlocks(true, false, false), PadBindingWindow.PadGizmoBlocks(false, true, false), PadBindingWindow.PadGizmoBlocks(false, false, true) })
            Check(edit && WindowInput.BlocksPickable(edit, true, false, false) && WindowInput.BlocksPickable(edit, false, false, false), "Active pad gizmo");

        Check(!WindowInput.BlocksBoxSelect(false, false, false) && WindowInput.BlocksBoxSelect(true, false, false)
            && WindowInput.BlocksBoxSelect(false, true, false) && WindowInput.BlocksBoxSelect(false, false, true), "BlocksBoxSelect");
        bool editOpen = false, dragging = true; int selections = 0;
        void UpdateBox(bool pressed, bool held) { if (WindowInput.BlocksBoxSelect(editOpen, false, false)) return; if (pressed) dragging = true; if (dragging && !held) { dragging = false; selections++; } }
        WindowInput.SetBoxEditLock(ref editOpen, true, () => dragging = false);
        Check(!dragging, "Edit lock cancels active box drag");
        UpdateBox(false, false); UpdateBox(true, true); Check(!dragging && selections == 0, "Box blocked during edit");
        WindowInput.SetBoxEditLock(ref editOpen, false, () => dragging = false);
        UpdateBox(false, false); Check(selections == 0, "Unlock does not commit prior drag");
        UpdateBox(true, true); UpdateBox(false, false); Check(selections == 1, "Fresh box drag succeeds");
        Check(!WindowInput.BuildsPresentation(false, false, false) && WindowInput.BuildsPresentation(false, true, false)
            && !WindowInput.BuildsPresentation(true, true, false) && !WindowInput.BuildsPresentation(false, true, true), "BuildsPresentation");
    }

    static void GroupVerdictsClassifyEditability() {
        SceneObjectVerdict Verdict(string name, Node part) =>
            SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node(name, part, new Node("Shell").Solid())))))
                .Single(v => v.Path == "World/Large Scenery/Town/" + name);
        const string family = "Scene object";
        Check(ObjectOperations.GroupInspectionOnlyRefusal(Verdict("Signs", new Node("Yard Limit").With("Track.TrackMarker").Solid().Family()), family) == null
            && ObjectOperations.GroupInspectionOnlyRefusal(Verdict("Depot Icon", new Node("Icon").With("UI.Map.MapIcon")), family)?.Code == RefusalCode.MapIcon
            && ObjectOperations.GroupInspectionOnlyRefusal(Verdict("Alarka Spawn", new Node("Spawn").With("Character.SpawnPoint")), family)?.Code == RefusalCode.SpawnPoints
            && ObjectOperations.GroupInspectionOnlyRefusal(Verdict("Almond Road Bridge", new Node("Deck").Solid()), family) == null
            && ObjectOperations.GroupInspectionOnlyRefusal(Verdict("Platform", new Node("Deck").Solid()), family) == null
            && ObjectOperations.GroupInspectionOnlyRefusal(null, family)?.Code == RefusalCode.Family, "GroupInspectionOnlyRefusal");
        var crossbuck = SceneObjectRules.Classify(new Node("World", new Node("Roads Bryson", new Node("Crossing Unprotected",
            new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family(),
            new Node("Sign-Crossing0 (1)", new Node("LOD0").Solid()).With("Helpers.Culling.RendererCuller")))))
            .Single(v => v.Path.EndsWith("Sign-Crossing0 (1)", StringComparison.Ordinal));
        Check(crossbuck.Crossbuck && ObjectOperations.GroupInspectionOnlyRefusal(crossbuck, family) == null, "Crossbuck editable");
    }

    static void RequestQueueLifecycleAndBusyRefusals() {
        var feedback = new EditFeedback(); var queue = new RequestQueue(feedback); var writes = 0;
        queue.Enqueue("Placement", "Move", () => { Check(queue.Busy, "Busy while running"); writes++; queue.WaitForTerrain(); queue.WaitForRefresh(); });
        Check(queue.Busy && queue.Pending, "Busy and pending");
        queue.Run(); Check(queue.Busy && !queue.Pending && writes == 1, "Waiting terrain");
        queue.ObserveTerrain(true); Check(queue.Busy, "Outstanding terrain busy");
        queue.ObserveTerrain(false); Check(queue.Busy, "Pending refresh busy");
        queue.Refreshed(); Check(!queue.Busy, "Refresh clears busy");
        queue.Enqueue("Placement", "Move again", () => writes++);
        Check(queue.Cancel("cancelled") && !queue.Busy && writes == 1, "Cancel drops pending request");

        // The action and the reason are this test's own inputs; the check is that each refusal keeps its own, whatever the wording around them.
        const string busyAction = "377 busy action", editReason = "377 edit reason";
        feedback = new EditFeedback(); queue = new RequestQueue(feedback);
        queue.Enqueue("Track binding", "Set distance to 20", () => { feedback.Refuse("Track binding", "Set distance to 20", editReason); queue.WaitForTerrain(); });
        Check(queue.RefuseBusyInput("Track binding", busyAction), "Busy submission deferred");
        queue.Run(); queue.ObserveTerrain(true); queue.ShowBusyRefusals(); Check(feedback.Messages.Count == 1, "Deferred refusal waits for busy end");
        queue.ObserveTerrain(false); queue.ShowBusyRefusals();
        Check(feedback.Messages.Count == 2 && feedback.Messages.All(m => m.Source == "Track binding")
            && feedback.Messages.Count(m => m.Text.Contains(busyAction)) == 1 && feedback.Messages.Count(m => m.Text.Contains(editReason)) == 1, "Both refusals surfaced");

        feedback = new EditFeedback(); queue = new RequestQueue(feedback); var ran = 0;
        Check(!queue.Pending && queue.Place == null && !queue.Cancel("closed") && feedback.Messages.Count == 0, "Empty queue cancel");
        queue.Enqueue("Activity", "Disable", () => ran++);
        Check(queue.Pending && queue.Place == "Activity" && queue.Cancel("closed") && !queue.Pending && queue.Place == null && ran == 0 && feedback.Messages.Count == 1 && feedback.Place == "Activity", "Cancel pending");
        queue.Run(); Check(ran == 0, "Cancelled never runs");

        queue.Enqueue("Crossing coverage", "Coverage preview", () => ran++);
        var threw = false; try { queue.Enqueue("Activity", "Enable", () => ran += 10); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "Rejects second pending request");
        queue.Run(); queue.Run(); Check(ran == 1 && !queue.Pending, "Queued request runs once");
        queue.Enqueue("Crossing coverage", "Coverage preview", () => ran++); queue.Cancel("left");
        Check(ran == 1 && feedback.Messages.Count == 1, "Leaving cancels preview");

        object board = new object(), other = new object();
        feedback.Inspecting(board); feedback.Report("Activity", "done", StatusTone.Plain);
        queue.Enqueue("Activity", "Enable", () => ran++);
        Check(queue.Release("cleared") && !queue.Pending && ran == 1 && feedback.Messages.Count == 1, "Release cancels waiting request");
        feedback.Inspecting(null); Check(feedback.Messages.Count == 1, "Refusal stays when cleared");
        feedback.Inspecting(board); Check(feedback.Messages.Count == 0, "Next inspection clears refusal");
        feedback.Report("Activity", "done", StatusTone.Plain); Check(!queue.Release("cleared") && feedback.Messages.Count == 0, "Release without request clears");
        feedback.Inspecting(other); feedback.Report("Activity", "done", StatusTone.Plain); Check(feedback.Messages.Count == 1, "Messages resume");

        var steps = new List<string>();
        queue.Enqueue("Activity", "Disable", () => ran++);
        Check(queue.ReleaseInspection(true, () => steps.Add("choice"), () => steps.Add("restore"), "cleared")
            && steps.SequenceEqual(new[] { "choice", "restore" }) && ran == 1 && feedback.Messages.Count == 1, "ReleaseInspection order");
        feedback.View("object/0"); feedback.View("placement/1"); feedback.HistoryMoved();
        Check(feedback.Messages.Count == 1 && feedback.Messages[0].Kept, "Kept refusal survives view/history");
        feedback.Inspecting(board); Check(feedback.Messages.Count == 0, "Next inspection clears kept refusal");
        steps.Clear(); Check(!queue.ReleaseInspection(true, () => steps.Add("choice"), () => steps.Add("restore"), "unused") && steps.SequenceEqual(new[] { "choice", "restore" }) && feedback.Messages.Count == 0, "Cancel choice alone");
        steps.Clear(); Check(!queue.ReleaseInspection(false, () => steps.Add("choice"), () => steps.Add("restore"), "unused") && steps.SequenceEqual(new[] { "restore" }) && feedback.Messages.Count == 0, "Restore alone");
    }

    static void FullWindowRecordProtectsSavedBounds() {
        var record = new FullWindowRecord();
        Check(record.Rewrite("compact") == null, "Without a kept record nothing is written");
        record.Keep("full");
        Check(record.Rewrite("compact") == "full", "A record changed while compact is written back");
        Check(record.Rewrite("full") == null, "An unchanged record is not written again");
        record.Keep(null);
        Check(record.Rewrite("compact") == null, "An unreadable record is not written");
    }
}
