// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Duplicate at the Scene Patcher window: the blank object window of a mod object that does not exist yet, with Place
// and Cancel, and the placing click. The pointer is recorded input: each frame holds the button that went down, the
// screen point and whether a window is under the pointer. The adapter fake gives the left clicks on the world and the
// map point under a screen point.
static class DuplicateTests {
    // One recorded frame: Button is 0 for left, 1 for right, 2 for middle and -1 for none.
    sealed class Frame { public int Button = -1; public double X, Y; public bool OverWindow; }
    // The adapter over recorded input: only a left click that is on no window is a world click, and only a screen point
    // below the horizon has ground under it.
    sealed class RecordedPointer : IPlacingPointer {
        public Frame Now = new Frame();
        public const double Horizon = 300;
        public double[] WorldClick => Now.Button == 0 && !Now.OverWindow ? new[] { Now.X, Now.Y } : null;
        public double[] Pointer => Now.OverWindow ? null : new[] { Now.X, Now.Y };
        public double[] MapPoint(double[] click) => click[1] < Horizon ? null : new[] { 4000 + click[0], 12, 5000 + click[1] };
    }
    static readonly BaseMapFixture Map = new BaseMapFixture();
    static SceneObservation Row(string path, string family = null) {
        var rows = Map.Observations(out _);
        return rows.First(r => r.Identity.Path == path && (family == null || r.Family == family));
    }

    static void TheCrossingNodeIsDuplicatedWithoutASelectedRow() {
        Assert(DuplicateState.Inactive(null, null, null, sourceExists: true, checkPending: false) == null, "Duplicate is active on a crossing node whose crossing exists");
        foreach (var (own, blocked, locked, exists, pending, expected) in new (string, string, string, bool, bool, string)[] {
            (null, null, null, false, false, null),
            ("Own reason.", "Blocked.", "Locked.", false, true, "Own reason."),
            (null, "Blocked.", "Locked.", false, true, "Blocked."),
            (null, null, "Locked.", false, true, "Locked."),
            (null, null, null, true, true, null),
        }) {
            var reason = DuplicateState.Inactive(own, blocked, locked, exists, pending);
            Assert(reason != null && (expected == null || reason.StartsWith(expected, StringComparison.Ordinal)), "Inactive reason priority holds: " + reason);
        }
    }

    static void TheHeadingNamesTheSelectedCrossingNode() {
        const string path = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)";
        Assert(DuplicateState.EmptyHeading("Crossing Unprotected") == "Crossing Unprotected", "The heading names the selected crossing node");
        Assert(!String.IsNullOrEmpty(DuplicateState.EmptyHeading(null)) && DuplicateState.EmptyHeading(null) == DuplicateState.EmptyHeading(""), "Without a crossing node the heading falls back");
        Assert(DuplicateState.EmptyHeadingTooltip("Crossing Unprotected", path) == path, "The heading tooltip gives the crossing object's full path");
        Assert(DuplicateState.EmptyHeadingTooltip(null, path) == null && DuplicateState.EmptyHeadingTooltip("", null) == null, "No selection has no tooltip");
        Assert(DuplicateState.EmptyInstruction("Crossing Unprotected") == null, "A selected crossing node has no select instruction");
        Assert(DuplicateState.EmptyInstruction(null) == DuplicateState.SelectInstruction && DuplicateState.EmptyInstruction("") == DuplicateState.SelectInstruction, "Without a selection the select instruction shows");
    }
    internal static void Run() {
        DuplicateIsInactiveWhereItDoesNotApply();
        ContentsDescribeTheSource();
        TheBlankWindowHoldsNothingOfTheModObject();
        OnlyALeftClickOnTheWorldPlaces();
        EscReturnsAndCancelEnds();
        ARefusedClickReturnsToTheBlankWindow();
        TheGhostFollowsThePointerWhilePlacing();
        ReleaseAndEscRemoveTheGhost();
        TheClickPlacesAtTheGhost();
        ASeparatePartIsCopiedBesideItsGroup();
        SelectingAnotherObjectAsksFirst();
        TheCrossingNodeIsDuplicatedWithoutASelectedRow();
        TheHeadingNamesTheSelectedCrossingNode();
        TheGhostShowsWhatTheSourcesCullersSwitchedOff();
        ThePointerInstructionFitsAtEveryUiScale();
        Console.WriteLine("PASS: duplicate");
    }

    // #161/#164: the ghost of a protected crossing shows what its copy will show. The crossing controller's game-object
    // culler switches the masts and gates off while the source is out of view (Railroader 0.6.3,
    // GameObjectCuller.CullingSphereStateChanged), and the copy switches them on until its own culler decides
    // (ModObjectWorld), so the ghost shows them too. An object switched off otherwise stays out, and the source's own
    // activity does not count. Fictional hierarchy after the Grade Crossing - Bryson Everett of the base-game map fixture.
    sealed class Node { public string Name; public Node Parent; public bool Active = true; }
    static void TheGhostShowsWhatTheSourcesCullersSwitchedOff() {
        var crossing = new Node { Name = "Grade Crossing - Bryson Everett", Active = false };
        var signal = new Node { Name = "Signal 1", Parent = crossing, Active = false };
        var mast = new Node { Name = "Signal 1 mesh", Parent = signal };
        var gate = new Node { Name = "Gate 1", Parent = crossing, Active = false };
        var arm = new Node { Name = "Gate arm", Parent = gate };
        var spare = new Node { Name = "Spare light", Parent = crossing, Active = false };
        var lamp = new Node { Name = "Spare lamp", Parent = spare };
        var crossbuck = new Node { Name = "Crossbuck", Parent = crossing };
        var culled = new HashSet<Node> { signal, gate };
        bool Shown(Node node) => PlacingGhostRules.ShownWhenPlaced(node, crossing, n => n.Parent, n => n.Active, culled);
        Assert(Shown(mast) && Shown(arm), "The masts and gates the crossing's culler switched off stand in the ghost");
        Assert(!Shown(lamp), "An object switched off by no culler of the source stays out of the ghost");
        Assert(Shown(crossbuck) && Shown(crossing), "The source's own activity does not count");
        Assert(!PlacingGhostRules.ShownWhenPlaced(mast, crossing, n => n.Parent, n => n.Active, null), "Without the culler's list the switched-off mast stays out");
        Assert(PlacingGhostRules.ShownWhenPlaced(mast, null, n => n.Parent, n => n.Active, culled) == false, "Without a source nothing is shown");
    }

    // #153 game finding: "Left-click to place" beside the placing cross was cut off by its box. The test covers UI scales
    // 0.75 to 2 in steps of 0.05, the bounds CanvasSettingsApplicator allows (its maximum also depends on the screen
    // height), on three screen sizes. At each, the instruction scales with the UI as the game's pointer callout does, is
    // drawn on one line in a label at least as wide and tall as the measured text rounded up, and stays in its box. The
    // box stands where the game puts its callout: 12 and 4 units right of and below the pointer, clear of the cross,
    // and near the right or bottom edge moved back inside the screen without moving to the other side of the pointer.
    // The measure is fractional, as Unity's CalcSize is; a label exactly that wide would wrap the last word.
    static void ThePointerInstructionFitsAtEveryUiScale() {
        (double, double) Measure(int fontSize) => (fontSize * 0.5371 * DuplicateState.PointerInstruction.Length, fontSize * 1.1499);
        bool Overlaps(double[] a, double x, double y, double w, double h) => a[0] < x + w && x < a[0] + a[2] && a[1] < y + h && y < a[1] + a[3];
        foreach (var (width, height) in new[] { (2560.0, 1440.0), (1920.0, 1080.0), (1280.0, 720.0) })
            for (var step = 15; step <= 40; step++) {
                var scale = step * 0.05;
                var middle = new[] { width / 2, height / 2 };
                foreach (var pointer in new[] { middle, new[] { width - 2, height - 2 }, new[] { 2.0, 2 } }) {
                    var mark = DuplicateState.PointerMark(pointer, scale, Measure, width, height);
                    var text = Measure(mark.FontSize);
                    var at = scale.ToString("0.00") + " at " + pointer[0] + "," + pointer[1] + " on " + width + "x" + height;
                    Assert(mark.FontSize == (int)Math.Round(DuplicateState.PointerFontSize * scale), "The font scales with the UI: " + mark.FontSize + " at " + at);
                    Assert(mark.Label[2] >= Math.Ceiling(text.Item1) && mark.Label[3] >= Math.Ceiling(text.Item2), "The whole instruction fits its label on one line at " + at);
                    Assert(mark.Box[0] <= mark.Label[0] && mark.Box[1] <= mark.Label[1] && mark.Box[0] + mark.Box[2] >= mark.Label[0] + mark.Label[2] && mark.Box[1] + mark.Box[3] >= mark.Label[1] + mark.Label[3],
                        "The box holds the whole label at " + at);
                    Assert(mark.Box[0] >= 0 && mark.Box[1] >= 0 && mark.Box[0] + mark.Box[2] <= width && mark.Box[1] + mark.Box[3] <= height, "The box stays on the screen at " + at);
                    if (pointer == middle) {
                        Assert(mark.Box[0] == pointer[0] + 12 * scale && mark.Box[1] == pointer[1] + 4 * scale, "The box stands at the game's callout offset at " + at);
                        double g = mark.CrossGap, a = mark.CrossArm, t = mark.CrossThickness, px = pointer[0], py = pointer[1];
                        var arms = new[] { (px - g - a, py - t / 2, a, t), (px + g, py - t / 2, a, t), (px - t / 2, py - g - a, t, a), (px - t / 2, py + g, t, a) };
                        Assert(!arms.Any(r => Overlaps(mark.Box, r.Item1, r.Item2, r.Item3, r.Item4)), "The box stands clear of the cross at " + at);
                    } else if (pointer[0] > middle[0]) {
                        Assert(mark.Box[0] + mark.Box[2] == width && mark.Box[1] + mark.Box[3] == height, "Near the right and bottom edges the box is moved back to them at " + at);
                        Assert(mark.Box[0] < pointer[0] && mark.Box[0] + mark.Box[2] > pointer[0], "The box doesn't move to the other side of the pointer at " + at);
                    }
                }
            }
    }

    static void DuplicateIsInactiveWhereItDoesNotApply() {
        var rows = Map.Observations(out _);
        var station = Row(ModObjectTests.Station);
        var part = Row(ModObjectTests.Station + "/Mask");
        var road = Row("World/Large Scenery/Almond/Almond Road Bridge");
        var ela = Row("World/Large Scenery/Ela/Ela Bridge");
        Assert(part.GroupPath == ModObjectTests.Station && road.Bridge == BridgeKind.Road && ela.Family == SceneFamilies.Bridge, "Fixture roles hold");
        Assert(Row("World/Signs/Loc: Alarka").Family == SceneFamilies.LocationSign, "Location sign family holds");
        foreach (var path in new[] { "World/Large Scenery/Almond Bridge", "World/Large Scenery/Bryson/Bridge 1" })
            Assert(Row(path).Bridge == BridgeKind.Rail, "Rail bridge family holds: " + path);
        foreach (var (row, families, expected) in new (SceneObservation, string[], string)[] {
            (station, new[] { SceneFamilies.SceneObject, SceneFamilies.ChildObject }, null),
            (rows.First(r => r.Family == SceneFamilies.StationMapIcon), new[] { SceneFamilies.StationMapIcon }, null),
            (rows.First(r => r.Family == SceneFamilies.StarterPlacement), null, DuplicateState.StarterMarker),
            (part, null, null),
            (rows.First(r => r.Family == SceneFamilies.TrackMarker && r.Identity.Structure == TrackMarkerScene.Structure), new[] { SceneFamilies.TrackMarker }, null),
            (rows.First(r => r.Family == SceneFamilies.Milepost && r.Identity.Structure == MilepostScene.Structure), new[] { SceneFamilies.Milepost }, null),
            (rows.First(r => r.Family == SceneFamilies.CrossingPad && r.Identity.Structure == CrossingPadScene.Structure), null, null),
            (station, new[] { SceneFamilies.SceneObject, SceneFamilies.TrackMarker }, DuplicateState.HeldMarkers),
            (Row("World/Signs/Loc: Alarka"), new[] { SceneFamilies.LocationSign }, null),
            (road, new[] { SceneFamilies.SceneObject, SceneFamilies.ChildObject }, null),
            (Row("World/Large Scenery/Almond Bridge"), new[] { SceneFamilies.SceneObject, SceneFamilies.ChildObject }, null),
            (Row("World/Large Scenery/Bryson/Bridge 1"), new[] { SceneFamilies.SceneObject, SceneFamilies.ChildObject }, null),
            (ela, new[] { SceneFamilies.Bridge }, null),
            (Row("World/Large Scenery/Ela/Ela Bridge Scenery"), null, DuplicateState.ConstructionController),
            (Row("World/Mile Posts/T-45.1 Origin"), new[] { SceneFamilies.Milepost }, null),
            (Row("World/POIs/Alarka"), new[] { SceneFamilies.SpawnPoint }, null),
            (null, null, null),
        }) {
            Assert(DuplicateState.Reason(row, families) == expected, "Duplicate reason matches for " + (row == null ? "<null>" : row.Identity.Path));
            // Supported edits list Duplicate once for every family, with the same rule and reason.
            if (row == null) continue;
            var listed = SupportedEdits.Of(row, new SupportedEdits.Live { DuplicateReason = DuplicateState.ReasonRefusal(row, families) }).Where(edit => edit.Key == DuplicateState.Label).ToArray();
            Assert(listed.Length == 1 && listed[0].Reason == expected, "Supported edits list Duplicate with its reason for " + row.Identity.Path);
        }

        var shared = rows.FirstOrDefault(r => r.Family == SceneFamilies.TrackMarker && r.Identity.Structure == null && r.GroupPath == null);
        Assert(shared == null || DuplicateState.Reason(shared, null) == ObjectOperations.EditReason(shared), "Uneditable marker is not duplicated");
        var only = rows.FirstOrDefault(r => r.InspectionOnly != null);
        Assert(only == null || DuplicateState.Reason(only, null) == (only.Refusal == null ? DuplicateState.InspectionOnly : EditReasons.Shown(only.Refusal)), "Inspection-only object is not duplicated");
    }

    static void ContentsDescribeTheSource() {
        const string crossing = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
        Assert(DuplicateState.ContentsNotices(Row(crossing)).Count() == 2, "A whole crossing's contents explain excluded props and detection");
    }

    sealed class Window {
        public readonly ModObjectTests.Loaded World = new ModObjectTests.Loaded();
        public readonly PatchEditingSession Session;
        public readonly DuplicateState State = new DuplicateState();
        public readonly RecordedPointer Pointer = new RecordedPointer();
        public readonly SceneObservation Source;
        public int Clicks;
        public Window() {
            Session = ModObjectTests.Session(World, out _, out _);
            Source = new SceneObservation(World.Building, ModObjectTests.Id(ModObjectTests.Station), SceneFamilies.SceneObject, true, new[] { 1733.0, 9, 1473 }, Turn.Yaw(90), Array.Empty<ObservedBinding>(), new string[0], new string[0], "Placement");
        }
        public int Modifications => ((JObject)JObject.Parse(Session.ScenePatchFileText)["modifications"]).Count;
        // One frame of the window with the recorded input.
        public TargetIdentity Play(Frame frame) {
            Pointer.Now = frame;
            return State.Tick(Pointer, (source, placement) => { Clicks++; return Session.PlaceModObject(source.Identity, placement, null, DuplicateState.GroupOf(source)); });
        }
    }

    static void TheBlankWindowHoldsNothingOfTheModObject() {
        var window = new Window();
        Assert(!window.State.Open && window.State.Instruction == null, "No blank window is open before Duplicate");
        window.State.Begin(window.Source);
        Assert(window.State.Step == DuplicateStep.Blank && ReferenceEquals(window.State.Source, window.Source), "Duplicate opens the blank object window for the source");
        Assert(DuplicateState.Title(window.State.Source).Contains("Alarka Jct Station"), "The title names the duplicated source");
        Assert(window.State.Instruction == DuplicateState.BlankInstruction && window.State.Actions.SequenceEqual(new[] { DuplicateState.PlaceLabel, DuplicateState.CancelLabel }), "The blank window says what to do and offers Place");
        Assert(window.Modifications == 0 && window.World.World.Objects.Count == 1 && !window.Session.IsDirty(false), "The unplaced mod object has no object and no entry in the scene patch file");
        window.State.Begin(Row(ModObjectTests.Station + "/Mask"));
        Assert(ReferenceEquals(window.State.Source, window.Source), "The open blank window keeps its source");
    }

    static void OnlyALeftClickOnTheWorldPlaces() {
        var window = new Window();
        window.State.Begin(window.Source);
        Assert(window.Play(new Frame { Button = 0, X = 100, Y = 400 }) == null && window.Clicks == 0 && window.Modifications == 0, "A click before Place places nothing");
        window.State.Place();
        Assert(window.State.Step == DuplicateStep.Placing && window.State.Instruction == DuplicateState.PlacingInstruction && window.State.Actions[0] == DuplicateState.ReleaseLabel, "Place shows the left-click instruction and offers Release");
        foreach (var frame in new[] { new Frame(), new Frame { Button = 1, X = 100, Y = 400 }, new Frame { Button = 2, X = 100, Y = 400 }, new Frame { Button = 0, X = 100, Y = 400, OverWindow = true } })
            Assert(window.Play(frame) == null && window.Clicks == 0 && window.State.Step == DuplicateStep.Placing, "Only a left click on the world places");
        Assert(window.Play(new Frame { Button = 0, X = 100, Y = 200 }) == null && window.Clicks == 0 && window.State.Step == DuplicateStep.Placing && window.State.Message == DuplicateState.NoGround, "A click where no ground is places nothing and says so");
        Assert(window.Modifications == 0 && window.World.ModObject == null, "Before the placing click nothing exists");
        var placed = window.Play(new Frame { Button = 0, X = 493, Y = 415 });
        Assert(placed != null && placed.Path == ModObjectTests.Made && window.Clicks == 1, "The first left click on the ground places the mod object");
        var made = window.World.ModObject;
        Assert(made != null && Near(window.World.At(made), new[] { 4493.0, 12, 5415 }), "It stands at the world point of the click");
        Assert(made.Rotation.Zip(Turn.Yaw(90), (a, b) => Math.Abs(a - b)).All(d => d < 0.000001), "It has the source's rotation");
        Assert(!window.State.Open && window.Modifications == 1 && window.Session.Changes(placed).Count == 0, "The blank window ended with the saved placement and no change delta");
        Assert(window.Play(new Frame { Button = 0, X = 600, Y = 500 }) == null && window.Clicks == 1 && window.Modifications == 1, "A later click places nothing more");
    }

    static void EscReturnsAndCancelEnds() {
        var window = new Window();
        window.State.Begin(window.Source);
        Assert(!window.State.Release(), "Esc in the blank window is not taken");
        window.State.Place();
        Assert(window.State.Release() && window.State.Step == DuplicateStep.Blank && window.State.Actions[0] == DuplicateState.PlaceLabel, "Esc while placing returns to the blank window");
        Assert(window.Play(new Frame { Button = 0, X = 493, Y = 415 }) == null && window.Modifications == 0, "After Esc a click places nothing");
        window.State.Place();
        var source = window.State.Cancel();
        Assert(ReferenceEquals(source, window.Source) && !window.State.Open && window.State.Source == null, "Cancel ends the duplicate and returns the source object");
        Assert(window.Modifications == 0 && window.World.ModObject == null && !window.Session.IsDirty(false), "Cancel adds nothing");
        window.State.Begin(window.Source); window.State.Place();
        window.State.End();
        Assert(!window.State.Open && window.Play(new Frame { Button = 0, X = 493, Y = 415 }) == null && window.Modifications == 0, "Closing the window or reloading removes the unplaced mod object");
    }

    static void ARefusedClickReturnsToTheBlankWindow() {
        var window = new Window();
        window.World.World.ThrowAfterPlacement = true;
        window.State.Begin(window.Source); window.State.Place();
        Assert(window.Play(new Frame { Button = 0, X = 493, Y = 415 }) == null && window.Clicks == 1, "The refused click places nothing");
        Assert(window.State.Step == DuplicateStep.Blank && !String.IsNullOrEmpty(window.State.Message) && window.Modifications == 0 && window.World.ModObject == null, "The blank window shows the reason");
    }

    static void TheGhostFollowsThePointerWhilePlacing() {
        var window = new Window();
        window.State.Begin(window.Source);
        window.Play(new Frame { X = 100, Y = 400 });
        Assert(window.State.Ghost == null, "The blank window shows no ghost");
        window.State.Place();
        window.Play(new Frame { X = 100, Y = 400 });
        Assert(Near(window.State.Ghost, new[] { 4100.0, 12, 5400 }), "The ghost stands under the pointer");
        window.Play(new Frame { X = 250, Y = 380 });
        Assert(Near(window.State.Ghost, new[] { 4250.0, 12, 5380 }), "The ghost follows the pointer");
        window.Play(new Frame { X = 250, Y = 380, OverWindow = true });
        Assert(window.State.Ghost == null, "Over a window the ghost is hidden");
        window.Play(new Frame { X = 250, Y = 200 });
        Assert(window.State.Ghost == null, "Where no ground is the ghost is hidden");
        window.Play(new Frame { Button = 1, X = 300, Y = 450 });
        Assert(Near(window.State.Ghost, new[] { 4300.0, 12, 5450 }) && window.State.Step == DuplicateStep.Placing, "A camera move keeps the ghost on the pointer");
        Assert(window.Modifications == 0 && window.World.ModObject == null, "The ghost is no mod object");
    }

    static void ReleaseAndEscRemoveTheGhost() {
        foreach (var esc in new[] { false, true }) {
            var window = new Window();
            window.State.Begin(window.Source);
            Assert(window.State.Actions.SequenceEqual(new[] { DuplicateState.PlaceLabel, DuplicateState.CancelLabel }), "The blank window offers Place and Cancel");
            window.State.Place();
            Assert(window.State.Actions.SequenceEqual(new[] { DuplicateState.ReleaseLabel, DuplicateState.CancelLabel }), "While placing the window offers Release and Cancel");
            window.Play(new Frame { X = 100, Y = 400 });
            Assert(window.State.Ghost != null && window.State.Release(), "Release/Esc is taken while placing");
            Assert(window.State.Ghost == null && window.State.Step == DuplicateStep.Blank && window.State.Instruction == DuplicateState.BlankInstruction, "Release/Esc removes the ghost and returns to the blank window");
            Assert(window.State.Actions.SequenceEqual(new[] { DuplicateState.PlaceLabel, DuplicateState.CancelLabel }), "The blank window offers Place and Cancel again");
            window.Play(new Frame { X = 150, Y = 420 });
            Assert(window.State.Ghost == null && window.Play(new Frame { Button = 0, X = 150, Y = 420 }) == null, "Afterward no ghost follows and a click places nothing");
            Assert(window.Modifications == 0 && window.World.ModObject == null && !window.Session.IsDirty(false), "No mod object was created");
        }
        Assert(!String.IsNullOrEmpty(DuplicateState.ReleaseLabel) && !String.IsNullOrEmpty(DuplicateState.ReleaseTip), "Release has its label and tooltip");
    }

    static void TheClickPlacesAtTheGhost() {
        var window = new Window();
        window.State.Begin(window.Source); window.State.Place();
        window.Play(new Frame { X = 100, Y = 400 });
        window.Play(new Frame { X = 320, Y = 470 });
        var ghost = window.State.Ghost;
        var placed = window.Play(new Frame { Button = 0, X = 320, Y = 470 });
        Assert(placed != null && window.Clicks == 1 && Near(window.World.At(window.World.ModObject), ghost), "One left click places the mod object at the ghost");
        Assert(window.State.Ghost == null && !window.State.Open, "The ghost goes with the placing");
        window.Play(new Frame { Button = 0, X = 330, Y = 480 });
        Assert(window.Clicks == 1 && window.Modifications == 1, "It is placed once");
    }

    // #38 item 338 B7: a part moved beyond its group's range is a separate part, and its row names no group (GroupPath),
    // only the group it came from (SeparateFrom). Its copy still stands beside that group as a scene object, like the copy
    // of a part that moves with its group; without the group the copy was built inside the group and never resolved.
    static void ASeparatePartIsCopiedBesideItsGroup() {
        var window = new Window();
        var part = window.World.Building.Parts[0];
        foreach (var (separate, name) in new[] { (false, "A part of its group"), (true, "A separate part") }) {
            var before = window.Modifications;
            var source = new SceneObservation(part, ModObjectTests.PartId(ModObjectTests.Part), SceneFamilies.ChildObject, true, new[] { 1733.0, 9, 1473 }, Turn.Yaw(90),
                Array.Empty<ObservedBinding>(), new string[0], new string[0], "Placement",
                new SceneObservationDetails { GroupPath = separate ? null : ModObjectTests.Station, SeparatePart = separate, SeparateFrom = separate ? ModObjectTests.Station : null });
            window.State.Begin(source); window.State.Place();
            var placed = window.Play(new Frame { Button = 0, X = 320, Y = 470 });
            Assert(placed != null && window.State.Message == null && window.Modifications == before + 1, name + " is copied: " + window.State.Message);
            Assert(placed != null && ModObjects.ParentOf(placed.Path) == ModObjects.ParentOf(ModObjectTests.Station) && placed.Structure == SceneObjects.Structure,
                name + "'s copy stands beside the group as a scene object: " + placed?.Path);
        }
    }

    static void SelectingAnotherObjectAsksFirst() {
        var other = Row(ModObjectTests.Station + "/Mask");
        var idle = new DuplicateState();
        Assert(!idle.AskBeforeSelecting(other) && idle.Selecting == null, "Without an open duplicate a selection asks nothing");
        foreach (var placing in new[] { false, true }) {
            var window = new Window();
            window.State.Begin(window.Source);
            if (placing) { window.State.Place(); window.Play(new Frame { X = 100, Y = 400 }); }
            Assert(window.State.AskBeforeSelecting(other), "Selecting another object asks first");
            Assert(ReferenceEquals(window.State.Selecting, other) && window.State.Open && ReferenceEquals(window.State.Source, window.Source), "The duplicate stays open while asking");
            Assert(window.State.Ghost == null && window.State.Step == DuplicateStep.Blank, "The ghost leaves the pointer while asking");
            Assert(window.Play(new Frame { Button = 0, X = 100, Y = 400 }) == null && window.Clicks == 0, "A click while asking places nothing");
            window.State.KeepDuplicate();
            Assert(window.State.Selecting == null && window.State.Open && window.State.Step == DuplicateStep.Blank && ReferenceEquals(window.State.Source, window.Source), "Declining keeps the duplicate");
            Assert(window.Modifications == 0, "Declining adds nothing");
            window.State.Place();
            window.Play(new Frame { X = 120, Y = 410 });
            Assert(window.State.Ghost != null && window.State.AskBeforeSelecting(other), "After declining Place puts the ghost on the pointer and asks again");
            var chosen = window.State.CancelForSelection();
            Assert(ReferenceEquals(chosen, other) && !window.State.Open && window.State.Selecting == null && window.State.Ghost == null, "Confirming cancels the duplicate and gives the selected object");
            Assert(window.Modifications == 0 && window.World.ModObject == null && !window.Session.IsDirty(false), "Confirming adds nothing");
        }
        var question = DuplicateState.SelectQuestion(Row(ModObjectTests.Station), "Bryson Depot");
        Assert(question.Contains("Alarka Jct Station") && question.Contains("Bryson Depot"), "The question names both objects");
    }
}
