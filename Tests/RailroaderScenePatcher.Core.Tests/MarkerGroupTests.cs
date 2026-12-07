// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class MarkerGroupTests {
    const string SceneName = "BushnellWhittier", Group = "World/Large Scenery/Bryson/Bryson Signs";
    const string SpeedPath = Group + "/Speed Sign (2)", YardPath = Group + "/Yard Limit", Yard1Path = Group + "/Yard Limit (1)";
    static readonly string[] SignGroups = { Group, "World/Large Scenery/Ela/Signs", "World/Large Scenery/Sylva/Sylva Signs" };
    static readonly double[] Identity = { 0, 0, 0, 1 }, Quarter = Turn.Yaw(90), Home = { 4400, 10, 5345 }, Shifted = { 4412, 11, 5350 };
    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) => Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;
    static TargetIdentity GroupId() => new TargetIdentity(SceneName, Group, SceneObjects.ComponentType, SceneObjects.Structure);
    static TargetIdentity MarkerId(string path) => new TargetIdentity(SceneName, path, "Track.TrackMarker", TrackMarkerScene.Structure);
    static string Move(string id, double[] position, double[] rotation = null) =>
        "\"" + id + "\":{\"target\":{\"scene\":\"" + SceneName + "\",\"path\":\"" + Group + "\",\"component\":\"" + SceneObjects.ComponentType + "\",\"structure\":\"" + SceneObjects.Structure + "\"}" +
        ",\"placement\":{\"mode\":\"fixed\",\"position\":[" + String.Join(",", position.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "],\"rotation\":[" + String.Join(",", (rotation ?? Identity).Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]},\"dependsOn\":[]}";

    sealed class Groups : FakeGroupWorld {
        public readonly Dictionary<FakeGroup, List<FakeMarker>> MarkersBelow = new Dictionary<FakeGroup, List<FakeMarker>>();
        public override object MarkerGroup(object target) => MarkersBelow.FirstOrDefault(pair => pair.Value.Contains(target as FakeMarker)).Key;
        public override Placement MarkerParentPlacement(object target) => PlacementOf(MarkerGroup(target));
        public override IReadOnlyList<double> Anchor(object target) => target is FakeMarker ? PlacementOf(target).Position : base.Anchor(target);
        public override Placement PlacementOf(object target) => target is FakeMarker m
            ? new Placement(new[] { m.Position[0] + Origin, m.Position[1], m.Position[2] }, m.Rotation) : Observe(target).Root.Placement;
        public override void SetPartPlacement(object target, Placement placement) {
            if (!(target is FakeMarker m)) { base.SetPartPlacement(target, placement); return; }
            m.Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] }; m.Rotation = placement.Rotation;
        }
        public override bool Below(object target, object above) => target is FakeMarker m ? above is FakeGroup g && MarkersBelow.TryGetValue(g, out var ms) && ms.Contains(m) : base.Below(target, above);
        public override bool Alive(object handle) => handle is FakeMarker m ? MarkersBelow.Values.Any(ms => ms.Contains(m)) : base.Alive(handle);
        public override void SetPlacement(object target, Placement placement) {
            var group = (FakeGroup)target;
            var before = Observe(group).Root.Placement;
            base.SetPlacement(target, placement);
            var after = Observe(group).Root.Placement;
            if (!MarkersBelow.TryGetValue(group, out var markers)) return;
            var undo = Turn.Inverse(before.Rotation);
            foreach (var marker in markers) {
                var offset = Turn.Rotate(undo, new[] { marker.Position[0] + Origin - before.Position[0], marker.Position[1] - before.Position[1], marker.Position[2] - before.Position[2] });
                var turned = Turn.Rotate(after.Rotation, offset);
                marker.Position = new[] { after.Position[0] + turned[0] - Origin, after.Position[1] + turned[1], after.Position[2] + turned[2] };
                marker.Rotation = Turn.Multiply(after.Rotation, Turn.Multiply(undo, marker.Rotation));
            }
        }
    }

    sealed class Fixture {
        public readonly BaseMapFixture Map = new BaseMapFixture();
        public readonly Groups World = new Groups();
        public readonly FakeMarkerWorld Markers = new FakeMarkerWorld();
        public readonly FakeGroup Signs = new FakeGroup { RootCulling = null };
        public readonly FakePart Post;
        public readonly FakeMarker Speed, Yard, Yard1;
        public readonly PatchEngine Engine;
        public readonly SceneCapabilities Scene;
        public readonly TrackPlacedObjects Placed = new TrackPlacedObjects();
        public readonly TrackScene Tracks = new TrackScene();
        public Fixture() {
            World.GroupVerdicts = Map.Verdicts.Where(v => v.Path != null).GroupBy(v => v.Path).ToDictionary(g => g.Key, g => g.First());
            Signs.Position = new[] { Home[0] - World.Origin, Home[1], Home[2] };
            Signs.Parts.Clear(); Signs.Cullers.Clear();
            Post = Signs.Add(new FakePart { Id = "Sign Post#1", Offset = new[] { 2.0, 0, -1 } });
            Speed = Marker(SpeedPath, "Mspd", "S9sc", "a", 120, new[] { 92.0, 0, 39 }, Turn.Yaw(30));
            Yard = Marker(YardPath, "Myrd", "Sjdl", "b", 38.6, new[] { 56.0, 0, 24 }, Identity);
            Yard1 = Marker(Yard1Path, "Myr1", "S9sc", "b", 10, new[] { -50.0, 0, -38 }, Turn.Yaw(-15));
            World.Objects[Group] = new List<object> { Signs };
            World.MarkersBelow[Signs] = new List<FakeMarker> { Speed, Yard, Yard1 };
            World.SetActive(Signs, true); World.Mutations = 0; Markers.Mutations = 0;
            Scene = Capabilities(); Engine = new PatchEngine(Scene);
        }
        FakeMarker Marker(string path, string id, string segment, string end, double distance, double[] offset, double[] rotation) {
            var marker = new FakeMarker { Id = id, Segment = segment, End = end, Distance = distance, Position = new[] { Signs.Position[0] + offset[0], Signs.Position[1] + offset[1], Signs.Position[2] + offset[2] }, Rotation = rotation };
            Markers.Objects[path] = new List<object> { marker }; Markers.Load(marker); Markers.Relative(marker);
            return marker;
        }
        public SceneCapabilities Capabilities() {
            var scene = new SceneCapabilities(() => World.Maps) { Tracks = Tracks };
            var holds = new PartHolds();
            scene.Add(new SceneObjects(World, holds: holds, placed: Placed));
            var markers = new TrackMarkerScene(Markers, Capability.Unchecked, placed: Placed);
            markers.UseGroups(World, holds); scene.Add(markers);
            return scene;
        }
        public double[] Root() => World.Observe(Signs).Root.Placement.Position;
        public double[] At(FakeMarker marker) => Markers.Position(marker);
        public string Bindings() => String.Join("; ", new[] { Speed, Yard, Yard1 }.Select(m => m.Id + "=" + m.Segment + "|" + m.End + "|" + m.Distance.ToString("R", CultureInfo.InvariantCulture)
            + " registered " + String.Join(",", Markers.Registrations(m).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance.ToString("R", CultureInfo.InvariantCulture))) + " cache " + m.CachedGroup));
        public bool Together(double[] root, double degrees = 0, FakeMarker except = null) {
            var turn = Turn.Yaw(degrees);
            bool Stands(IReadOnlyList<double> at, IReadOnlyList<double> facing, double[] offset, double[] rotation) {
                var t = Turn.Rotate(turn, offset);
                return Near(at, new[] { root[0] + t[0], root[1] + t[1], root[2] + t[2] }) && SameTurn(facing, Turn.Multiply(turn, rotation));
            }
            return Stands(World.ObservePart(Post).Part.Placement.Position, World.ObservePart(Post).Part.Placement.Rotation, new[] { 2.0, 0, -1 }, Identity)
                && (except == Speed || Stands(At(Speed), Speed.Rotation, new[] { 92.0, 0, 39 }, Turn.Yaw(30)))
                && (except == Yard || Stands(At(Yard), Yard.Rotation, new[] { 56.0, 0, 24 }, Identity))
                && (except == Yard1 || Stands(At(Yard1), Yard1.Rotation, new[] { -50.0, 0, -38 }, Turn.Yaw(-15)));
        }
        public PatchEditingSession Session(out Store store, out NativeMapEditor editor) {
            store = new Store(); editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            return session;
        }
    }
    // The group range dissolves Bryson Signs: Yard Limit stays in range, Yard Limit (1) and Speed Sign (2) split off.
    static SceneObservation SignRow(TargetIdentity id, string family, bool separate) => new SceneObservation(new object(), id, family, true,
        new double[] { 0, 0, 0 }, Identity, new string[0], new string[0], new string[0], "Placement",
        new SceneObservationDetails { SeparatePart = separate, SeparateFrom = separate ? Group : null });
    static List<SceneObservation> SignRows(bool dissolved) => new List<SceneObservation> {
        SignRow(GroupId(), SceneObjectRules.Family, false), SignRow(MarkerId(YardPath), SceneFamilies.TrackMarker, false),
        SignRow(MarkerId(Yard1Path), SceneFamilies.TrackMarker, dissolved), SignRow(MarkerId(SpeedPath), SceneFamilies.TrackMarker, true) };
    // A hand-written group modification still applies, and the part left in range carries it: Changed and on its Changes tab.
    // A part of a kept group stays Unchanged, but its Changes tab names the group's modification that moved it (#38 item 338 C9).
    // Dissolving is never a change: without a group modification the parts stay unchanged and Save writes nothing.
    // variant | group dissolved | file holds a group modification
    const string ShownTable = @"
dissolved, group modified   | yes | yes
kept group, group modified  | no  | yes
dissolved, nothing in file  | yes | no";
    static void AHandWrittenModificationOfADissolvedGroupShowsOnItsPart() {
        foreach (var line in ShownTable.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0)) {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            bool dissolved = cells[1] == "yes", modified = cells[2] == "yes";
            var f = new Fixture();
            var doc = modified ? Doc(Move("by-hand", Shifted)) : null;
            if (modified) Assert(f.Engine.Apply(doc, "author/pack").Outcomes["by-hand"].Applied && f.Together(Shifted), line + ": hand-written group modification applies");
            var store = new Store { Patch = doc }; var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            var entries = SignRows(dissolved);
            SceneObservation group = entries[0], yard = entries[1], speed = entries[3];
            Assert(session.IsChanged(GroupId()) == modified && !session.IsChanged(yard.Identity), line + ": the file changes only the group");
            Assert(GroupChanges.IsChanged(session, entries, yard) == (dissolved && modified), line + ": the part left in range shows as Changed");
            var lines = GroupChanges.ChangeLines(session, entries, yard);
            Assert(lines.Count == (modified ? session.Readout.Lines(GroupId()).Count : 0) && lines.Count != (modified ? 0 : 1) && lines.All(l => l.StartsWith("By the modification of the group Bryson Signs: ", StringComparison.Ordinal)),
                line + ": the Changes tab lists the group modification");
            Assert(GroupChanges.ChangeLines(session, entries, speed).Count == 0, line + ": a split-off part lists no group modification");
            Assert(!GroupChanges.IsChanged(session, entries, speed) && GroupChanges.IsChanged(session, entries, group) == modified, line + ": a split-off part keeps no group modification");
            Assert((ObjectGroups.GroupPathOf(entries, yard) == null) == dissolved && ObjectGroups.GameGroupPathOf(entries, yard) == Group, line + ": the part left in range shows no group but keeps its game group");
            Assert(editor.Save() == null && store.Patch == doc && store.PatchWrites == 0, line + ": Save writes nothing");
            OutlinerGrouping.InvalidatePlaces();
        }
        RemoveOnThePartTakesTheDissolvedGroupsModification();
        AFailedRemovalOnThePartChangesNothing();
    }
    // Remove modification on the part left in range removes the hand-written modification of its dissolved group,
    // as one Undo step; a kept group keeps its modification. Other modifications stay as they are in the saved file.
    // variant | group dissolved | part has its own modification
    const string RemovalTable = @"
dissolved, part and group | yes | yes
dissolved, group only     | yes | no
kept group                | no  | yes";
    static void RemoveOnThePartTakesTheDissolvedGroupsModification() {
        foreach (var line in RemovalTable.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0)) {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            bool dissolved = cells[1] == "yes", partOwn = cells[2] == "yes";
            var f = new Fixture();
            var doc = Doc(Move("by-hand", Shifted));
            Assert(f.Engine.Apply(doc, "author/pack").Outcomes["by-hand"].Applied, line + ": hand-written group modification applies");
            var store = new Store { Patch = doc }; var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            if (partOwn) Assert(session.Placements.Edit(MarkerId(YardPath), new Placement(new[] { 4470.0, 11, 5380 }, Identity), null).Applied, line + ": part edit");
            Assert(session.Placements.Edit(MarkerId(SpeedPath), null, false).Applied && editor.Save() == null, line + ": other edit and save");
            JObject Modifications() => (JObject)JObject.Parse(store.Patch)["modifications"];
            JToken EntryFor(string path) => Modifications().Properties().Select(p => p.Value).SingleOrDefault(v => (string)v["target"]["path"] == path);
            var other = EntryFor(SpeedPath).DeepClone();
            var entries = SignRows(dissolved); var yard = entries[1];
            var targets = GroupChanges.ChangeTargets(entries, yard);
            OutlinerGrouping.InvalidatePlaces();
            Assert(targets.Count == (dissolved ? 2 : 1), line + ": removal targets");
            var before = Modifications().Count;
            bool Removed() => EntryFor(YardPath) == null && (EntryFor(Group) == null) == dissolved && JToken.DeepEquals(EntryFor(SpeedPath), other)
                && Modifications().Count == before - (partOwn ? 1 : 0) - (dissolved ? 1 : 0);
            Assert(session.Cleanup.RemoveTogether(targets, null).Applied && editor.Save() == null && Removed(), line + ": saved file keeps only the other modifications");
            Assert(!session.IsChanged(MarkerId(YardPath)) && session.IsChanged(GroupId()) == !dissolved, line + ": the part shows no change; a kept group keeps its own");
            if (!dissolved) continue;
            editor.Undo();
            Assert(session.IsChanged(GroupId()) && session.IsChanged(MarkerId(YardPath)) == partOwn, line + ": one Undo restores both modifications");
            editor.Redo();
            Assert(!session.IsChanged(GroupId()) && !session.IsChanged(MarkerId(YardPath)) && editor.Save() == null && Removed(), line + ": Redo removes both again and Save matches");
        }
    }
    // The group removal fails after the part's removal: the part's removal is undone, no Undo step remains and the file is unchanged.
    // variant | empty-file choice
    const string FailedRemovalTable = @"
no empty-file question | none
empty-file question    | remove";
    static void AFailedRemovalOnThePartChangesNothing() {
        foreach (var line in FailedRemovalTable.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0)) {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            var choice = cells[1] == "remove" ? EmptyFileChoice.Remove : (EmptyFileChoice?)null;
            var f = new Fixture();
            var doc = Doc(Move("by-hand", Shifted));
            Assert(f.Engine.Apply(doc, "author/pack").Outcomes["by-hand"].Applied, line + ": hand-written group modification applies");
            var store = new Store { Patch = doc }; var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            Assert(session.Placements.Edit(MarkerId(YardPath), new Placement(new[] { 4470.0, 11, 5380 }, Identity), null).Applied && editor.Save() == null, line + ": part edit and save");
            // A fresh session over the saved file has recorded no steps, so the removal records the part's key anew.
            editor = new NativeMapEditor();
            session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            var saved = store.Patch; var steps = editor.UndoGroups.Count; var writes = store.PatchWrites;
            var stepKeys = session.Imports.SnapshotStepKeys().OrderBy(k => k, StringComparer.Ordinal).ToArray();
            var entries = SignRows(true);
            var targets = GroupChanges.ChangeTargets(entries, entries[1]);
            OutlinerGrouping.InvalidatePlaces();
            Assert(targets.Count == 2 && (choice == null || session.Cleanup.CleanupForRemoval(targets) != null), line + ": both modifications are removal targets");
            f.World.Objects.Remove(Group);
            var outcome = session.Cleanup.RemoveTogether(targets, null, choice);
            Assert(!outcome.Applied && outcome.Error != null, line + ": the removal fails at the group");
            Assert(session.IsChanged(MarkerId(YardPath)) && session.IsChanged(GroupId()) && editor.UndoGroups.Count == steps, line + ": the part's removal is undone and no Undo step remains");
            Assert(session.Imports.SnapshotStepKeys().OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(stepKeys), line + ": the recorded step keys are restored");
            Assert(editor.Save() == null && store.Patch == saved && store.PatchWrites == writes && !session.Cleanup.HasPendingEmptyFileCleanup, line + ": the file stays as it was");
        }
    }
    const string Bound = "Mspd=S9sc|a|120 registered S9sc|a|120 cache ela; Myrd=Sjdl|b|38.6 registered Sjdl|b|38.6 cache alarka; Myr1=S9sc|b|10 registered S9sc|b|10 cache ela";

    internal static void Run() {
        TurningAboutTheGroupMiddleKeepsBindings();
        ASeparatePartAndWhatLiesUnderItStayOutOfTheGroupMiddle();
        SpeedSignGroupsAreGroupsOfTheFamily();
        MovingTheGroupMovesItsMarkersAndPartsTogether();
        EachMarkerKeepsItsTrackBinding();
        RotatingTheGroupTurnsItsPartsAboutTheGroup();
        HistorySaveReloadAndRemoval();
        FixedMarkerPlacementSurvivesSaveAndReload();
        AnInactiveMarkerKeepsItsOwnOrbit();
        AMarkerStaysEditableInItsOwnFamily();
        AMarkerOnARailBridgeIsNoTrackOwnedComponent();
        TheGroupsActivityStaysRefused();
        AMarkerThatFollowsItsTrackStaysOnItsTrackPoint();
        AHandWrittenModificationOfADissolvedGroupShowsOnItsPart();
        Console.WriteLine("PASS: marker groups");
    }

    // A separate part leaves its group's move, middle and frame, and so does everything under it, even an object whose
    // own reading still says it is in the group range because it was taken before the part left. The middle of
    // Rhodo Station must not move towards a station sign set 500 m away as a separate part.
    static void ASeparatePartAndWhatLiesUnderItStayOutOfTheGroupMiddle() {
        WorldPoint P(double x, double z = 0) => new WorldPoint(x, 0, z);
        // Each chain runs from an object with geometry up to the group's top object (excluded).
        foreach (var (name, chain, separate) in new (string, bool?[], bool)[] {
            ("a part in the group", new bool?[] { false }, false),
            ("a model without a reading under a part in the group", new bool?[] { null, false }, false),
            ("nothing with a reading", new bool?[] { null, null }, false),
            ("a separate part", new bool?[] { true }, true),
            ("a model without a reading under a separate part", new bool?[] { null, true }, true),
            ("an object read as in range under a separate part", new bool?[] { false, true }, true),
            ("an object moved out under a part in the group", new bool?[] { true, false }, true),
        }) {
            Assert(GroupChecks.SeparateFromGroup(chain) == separate, name + (separate ? " is separate from its group" : " moves with its group"));
            (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) station = (P(0, 0), new[] { P(-10, -5), P(10, 5) }, true);
            (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) sign = (P(500, 0), new[] { P(499, -1), P(501, 1) }, !GroupChecks.SeparateFromGroup(chain));
            var middle = GroupMarkingGeometry.MovingGroupPiece(new[] { station, sign }).Center;
            Assert(separate ? Near(new[] { middle.X, middle.Z }, new[] { 0.0, 0 }) : middle.X > 200, name + ": the group middle is at " + middle.X + ", " + middle.Z);
        }
    }

    static void TurningAboutTheGroupMiddleKeepsBindings() {
        WorldPoint P(double x, double z = 0) => new WorldPoint(x, 0, z);
        var root = new Placement(new[] { 0.0, 0, 0 }, Identity);
        var bounds = new[] { P(4200, 5000), P(4200, 5004), P(4204, 5000), P(4204, 5004) };
        (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) first = (P(4200, 5000), bounds, true);
        (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) second = (P(4212, 5002), null, true);
        (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) stays = (P(4600), null, false);
        (WorldPoint Position, IReadOnlyList<WorldPoint> Bounds, bool Moves) separate = (P(9000), null, false);
        foreach (var row in new[] {
            (Parts: new[] { second }, Center: P(4212, 5002)),
            (Parts: new[] { first, second }, Center: P(4206, 5002)),
            (Parts: new[] { first, second, stays, separate }, Center: P(4206, 5002))
        }) {
            var middle = GroupMarkingGeometry.MovingGroupPiece(row.Parts).Center;
            Assert(Near(new[] { middle.X, middle.Y, middle.Z }, new[] { row.Center.X, row.Center.Y, row.Center.Z }), "marker uses moving parts only");
        }
        Assert(Near(GizmoDrag.Turned(new Placement(Home, Identity), Quarter).Position, Home), "single object turns at its position");
        var piece = GroupMarkingGeometry.MovingGroupPiece(new[] { first, second, stays, separate });
        var localMiddle = piece.Center;
        foreach (var distance in new[] { 70, 200, 600 }) {
            var marking = GroupMarkingGeometry.GroupFrame(piece, P(4206, 5002 - distance), (_, _) => 1,
                point => new ClipPoint((point.X - 4206) / 50, (point.Z - 5002) / 50, 0, 1), ScreenRect.FromEdges(0, 0, 1000, 1000));
            Assert(Near(new[] { marking.Marker.X, marking.Marker.Y, marking.Marker.Z }, new[] { 4206.0, 0, 5002 }), "middle constant at " + distance);
        }
        var turn = GizmoDrag.Turned(root, Quarter, localMiddle);
        var numeric = GizmoDrag.AtMiddle(turn, localMiddle);
        Assert(Near(turn.Position, new[] { -796.0, 0, 9208 }) && Near(numeric.Position, new[] { 4206.0, 0, 5002 })
            && Near(GizmoDrag.AtRoot(numeric, localMiddle).Position, new[] { -796.0, 0, 9208 }), "root orbits middle and numeric round-trips");

        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        var anchor = FollowAnchor.At(new TrackLocation("Sitz", "a", 0));
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(f.At(f.Yard), Identity);
        Assert(session.Placements.Follow(MarkerId(YardPath), anchor).Applied && f.Placed.Contains(f.Yard), "yard limit follows track");
        var trackPoint = f.At(f.Yard); var bindings = f.Bindings();
        var move = GizmoDrag.Turned(new Placement(Home, Identity), Quarter, new WorldPoint(4421, 10, 5345.5));
        Assert(session.Placements.Edit(GroupId(), move, null).Applied && Near(f.Root(), new[] { 4420.5, 10, 5366.5 })
            && Near(f.At(f.Speed), new[] { 4459.5, 10, 5274.5 }) && Near(f.At(f.Yard1), new[] { 4382.5, 10, 5416.5 })
            && Near(f.At(f.Yard), trackPoint) && f.Bindings() == bindings, "turn carries non-following signs keeping track-following marker and bindings");
        Assert(editor.Save() == null, "Save writes turn");
        var saved = JObject.Parse(store.Patch)["modifications"].Children<JProperty>()
            .Single(item => (string)item.Value["target"]["structure"] == SceneObjects.Structure).Value["placement"];
        Assert((string)saved["mode"] == "fixed" && Near(saved["position"].Values<double>().ToArray(), new[] { 4420.5, 10, 5366.5 }), "root pose saved as fixed placement");
    }

    static void SpeedSignGroupsAreGroupsOfTheFamily() {
        var map = new BaseMapFixture();
        foreach (var path in SignGroups) {
            var verdict = map.Verdicts.FirstOrDefault(v => v.Path == path);
            Assert(verdict != null && verdict.Disposition == GroupDisposition.Group && verdict.Reason == null, path + " is Group");
        }
        var parts = SceneObjectParts.Parts(map.Verdicts);
        foreach (var path in new[] { SpeedPath, YardPath, Yard1Path, "World/Large Scenery/Ela/Signs/Station Sign", "World/Large Scenery/Sylva/Sylva Signs/Yard Limit Trackside" }) {
            var part = parts.FirstOrDefault(p => p.Path == path);
            Assert(part != null && part.Disposition == PartDisposition.ExistingFamily, path + " stays ExistingFamily");
        }
        Assert(!SceneObjectRules.Exclusions.Any(e => e.Component == "Track.TrackMarker"), "track marker no longer excludes group");
        bool HoldsPad(IHierarchyNode node) => node.Components.Contains(SceneObjectRules.PadBuilder) || node.Children.Any(HoldsPad);
        Assert(!map.Verdicts.Where(v => v.Disposition == GroupDisposition.Group && !v.Crossbuck).Any(v => HoldsPad(v.Node)), "no moved group holds a crossing pad");
    }

    static void MovingTheGroupMovesItsMarkersAndPartsTogether() {
        var f = new Fixture();
        Assert(f.Together(Home), "starts at home");
        for (var i = 0; i < 2; i++)
            Assert(f.Engine.Apply(Doc(Move("move", Shifted))).Outcomes["move"].Applied && Near(f.Root(), Shifted) && f.Together(Shifted), "group move converges: " + i);
    }

    static void EachMarkerKeepsItsTrackBinding() {
        var f = new Fixture();
        Assert(f.Bindings() == Bound && f.Engine.Apply(Doc(Move("move", Shifted, Quarter))).Outcomes["move"].Applied
            && f.Bindings() == Bound && f.Markers.Mutations == 0, "group move preserves bindings without marker writes");
        foreach (var path in new[] { SpeedPath, YardPath, Yard1Path }) {
            var state = f.Scene.Read(f.Scene.Resolve(MarkerId(path)).Single());
            Assert(state.Marker != null && state.Marker.Location != null, path + " keeps binding");
        }
    }

    static void RotatingTheGroupTurnsItsPartsAboutTheGroup() {
        var f = new Fixture();
        Assert(f.Engine.Apply(Doc(Move("turn", Home, Quarter))).Outcomes["turn"].Applied
            && Near(f.Root(), Home) && f.Together(Home, 90) && f.Bindings() == Bound, "quarter turn keeps bindings");
    }

    static void HistorySaveReloadAndRemoval() {
        var f = new Fixture(); var session = f.Session(out var store, out var editor);
        Assert(session.Placements.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied && session.Placements.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied, "move and rotate apply");
        editor.Undo(); Assert(f.Together(Shifted), "Undo rotation");
        editor.Undo(); Assert(Near(f.Root(), Home) && f.Together(Home), "Undo move");
        editor.Redo(); editor.Redo(); Assert(f.Together(Shifted, 90) && f.Bindings() == Bound, "Redo both");
        Assert(editor.Save() == null, "Save succeeds");
        var item = (JObject)JObject.Parse(store.Patch)["modifications"].Children<JProperty>().Single().Value;
        Assert((string)item["target"]["structure"] == SceneObjects.Structure && (string)item["target"]["path"] == Group
            && (string)item["placement"]["mode"] == "fixed" && item["relationships"] == null && Near(item["placement"]["position"].Select(v => (double)v).ToArray(), Shifted), "file records group placement only");
        var fresh = new Fixture();
        Assert(fresh.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) && fresh.Together(Shifted, 90) && fresh.Bindings() == Bound, "reload reproduces layout and bindings");
        Assert(new PatchEngine(fresh.Capabilities()).Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) && fresh.Together(Shifted, 90), "repeat load keeps layout");
        Assert(session.Settings.Remove(GroupId()).Applied && Near(f.Root(), Home) && f.Together(Home) && f.Bindings() == Bound, "Remove restores home layout");
    }

    static void FixedMarkerPlacementSurvivesSaveAndReload() {
        foreach (var partFirst in new[] { true, false }) {
            var f = new Fixture(); var session = f.Session(out var store, out var editor);
            var marker = MarkerId(SpeedPath);
            var atHome = new Placement(new[] { 4494.0, 10, 5384 }, Turn.Yaw(30));
            var afterMove = new Placement(new[] { 4451.0, 11, 5256 }, Turn.Yaw(120));
            if (partFirst) Assert(session.Placements.Edit(marker, atHome, null).Applied, "part first");
            Assert(session.Placements.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied, "group move");
            if (!partFirst) Assert(session.Placements.Edit(marker, afterMove, null).Applied, "part second");
            Assert(Near(f.At(f.Speed), afterMove.Position) && SameTurn(f.Speed.Rotation, afterMove.Rotation)
                && f.Together(Shifted, 90, f.Speed) && editor.Save() == null, "placements apply and save");
            var modifications = (JObject)JObject.Parse(store.Patch)["modifications"];
            var speed = modifications.Properties().Single(p => (string)p.Value["target"]["path"] == SpeedPath);
            var group = modifications.Properties().Single(p => (string)p.Value["target"]["path"] == Group);

            var fresh = new Fixture();
            var reload = fresh.Engine.Apply(store.Patch, "author/pack");
            Assert(reload.Error == null && reload.Outcomes.Values.All(o => o.Applied)
                && Near(fresh.At(fresh.Speed), afterMove.Position) && SameTurn(fresh.Speed.Rotation, afterMove.Rotation)
                && fresh.Together(Shifted, 90, fresh.Speed) && fresh.Bindings() == Bound
                && Near(speed.Value["placement"]["position"].Values<double>().ToArray(), atHome.Position)
                && speed.Value["dependsOn"].Values<string>().SequenceEqual(new[] { group.Name }), "reload restores sign relative to moved group");
            var unscheduled = (JObject)speed.Value.DeepClone(); unscheduled["dependsOn"] = new JArray();
            var separate = new Fixture();
            Assert(separate.Engine.Apply(Doc("\"marker\":" + unscheduled), "author/sign").Outcomes["marker"].Applied
                && separate.Engine.Apply(Doc("\"group\":" + group.Value), "author/group").Outcomes["group"].Applied
                && Near(separate.At(separate.Speed), afterMove.Position) && SameTurn(separate.Speed.Rotation, afterMove.Rotation), "separate files keep relative placement");
            Assert(session.Settings.Remove(GroupId()).Applied && Near(f.At(f.Speed), atHome.Position), "Remove group keeps sign placement");
            editor.Undo(); Assert(Near(f.At(f.Speed), afterMove.Position), "Undo restores group move");
        }
    }

    static void AnInactiveMarkerKeepsItsOwnOrbit() {
        Fixture WithInactiveYard() {
            var f = new Fixture();
            f.Markers.SetActive(f.Yard, false);
            f.Yard.Position[0] = 4457.21923828125 - f.World.Origin; f.Yard.Position[2] = 5368.79345703125;
            return f;
        }
        var f = WithInactiveYard(); var session = f.Session(out var store, out var editor);
        Assert(session.Placements.Edit(MarkerId(SpeedPath), new Placement(new[] { 4494.0, 10, 5384 }, Turn.Yaw(30)), null).Applied
            && session.Placements.Edit(GroupId(), new Placement(new[] { 4405.0, 10, 5345 }, Identity), null).Applied
            && session.Placements.Edit(GroupId(), new Placement(new[] { 4405.0, 10, 5345 }, Quarter), null).Applied, "edits apply");
        var expected = new[] { 4428.79345703125, 10, 5287.78076171875 };
        Assert(!f.Yard.Active && Near(f.At(f.Yard), expected) && SameTurn(f.Yard.Rotation, Quarter) && editor.Save() == null, "inactive marker orbits and saves");
        var fresh = WithInactiveYard();
        Assert(fresh.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied)
            && !fresh.Yard.Active && Near(fresh.At(fresh.Yard), expected) && SameTurn(fresh.Yard.Rotation, Quarter), "reload retains inactive orbit");
    }

    static void AMarkerStaysEditableInItsOwnFamily() {
        var f = new Fixture(); var session = f.Session(out _, out _);
        Assert(session.Placements.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied, "group moves");
        var at = f.At(f.Yard);
        Assert(session.Settings.Bind(MarkerId(YardPath), MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied
            && f.Yard.Segment == "Sjdl" && f.Yard.End == "a" && f.Yard.Distance == 12 && Near(f.At(f.Yard), at)
            && Near(f.Root(), Shifted) && f.Speed.Distance == 120 && f.Yard1.Distance == 10, "marker rebind leaves group and siblings");
    }

    static void AMarkerOnARailBridgeIsNoTrackOwnedComponent() {
        var deck = new Node("Deck").Solid();
        var marker = new Node("Speed Sign").With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();
        var root = new Node("Bridge 9", deck, marker).With(SceneObjectRules.RendererCuller, SceneObjectRules.ConstructionController);
        root.ConstructionTargets = new[] { deck };
        var bridge = new Node("World", Node.Scenery(new Node("Town", root)));
        var verdict = SceneObjectRules.Classify(bridge).Single(v => v.Path == "World/Large Scenery/Town/Bridge 9");
        Assert(verdict.Disposition == GroupDisposition.Group && verdict.Bridge == BridgeKind.Rail
            && SceneObjectRefusals.TrackOwnedRefusal(new[] { "UnityEngine.MeshRenderer", "Track.TrackMarker", "Track.TrackRelativePosition", "Helpers.MilePost" }) == null
            && SceneObjectRefusals.TrackOwnedRefusal(new[] { "Track.TrackMarker", "Track.TrackSegment" }) != null
            && SceneObjectRefusals.TrackOwnedRefusal(new[] { "Track.TrackMarker", "Track.TrackCurveMeshBuilder" }) != null, "marker on rail bridge allowed; track segment/pad builder refused");
    }

    static void TheGroupsActivityStaysRefused() {
        var map = new BaseMapFixture();
        foreach (var path in SignGroups) Assert(map.Verdicts.First(v => v.Path == path).HoldsTrackMarkers, path + " holds markers");
        Assert(!map.Verdicts.Any(v => v.Disposition == GroupDisposition.Group && v.HoldsTrackMarkers && !SignGroups.Contains(v.Path))
            && map.Verdicts.Any(v => v.Disposition == GroupDisposition.Group && !v.HoldsTrackMarkers)
            && SceneObjectRules.HoldsTrackMarker(new Node("Frame", new Node("Speed Sign").With("Track.TrackMarker").Solid().Family()).Solid())
            && !SceneObjectRules.HoldsTrackMarker(new Node("Post").Solid()), "HoldsTrackMarker classification");
        foreach (var active in new[] { false, true }) {
            var f = new Fixture();
            var result = f.Engine.Apply(Doc(Move("activity", Shifted).Replace(",\"dependsOn\"", ",\"active\":" + (active ? "true" : "false") + ",\"dependsOn\""))).Outcomes["activity"];
            Assert(!result.Applied && result.Failure == FailureKind.Refused
                && Near(f.Root(), Home) && f.Together(Home) && f.Signs.Active && f.Bindings() == Bound && f.World.Mutations == 0 && f.Markers.Mutations == 0, "activity " + active + " refused");
        }
        var g = new Fixture(); var session = g.Session(out var store, out _);
        var disable = session.Placements.Edit(GroupId(), null, false);
        Assert(!disable.Applied && disable.Failure == FailureKind.Refused && g.Signs.Active && g.Bindings() == Bound && store.Patch == null, "window Disable refused");
        Assert(session.Placements.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied && g.Signs.Active, "move without activity applies");
    }

    static void AMarkerThatFollowsItsTrackStaysOnItsTrackPoint() {
        var f = new Fixture(); var session = f.Session(out var store, out var editor);
        var anchor = FollowAnchor.At(new TrackLocation("Sitz", "a", 0));
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 3920.16, 529, 5015.7 }, Identity);
        Assert(session.Placements.Follow(MarkerId(YardPath), anchor).Applied && f.Placed.Contains(f.Yard), "yard limit follows");
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 4420.16, 529, 5015.7 }, Identity);
        Assert(session.TrackReconciliation.Run().Single().Value.Applied, "reconciles 500m move");
        var onTrack = f.At(f.Yard); var facing = (double[])f.Yard.Rotation.Clone();
        Assert(session.Placements.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied && Near(f.Root(), Shifted) && f.Together(Shifted, 90, f.Yard)
            && Near(f.At(f.Yard), onTrack) && SameTurn(f.Yard.Rotation, facing) && f.Bindings() == Bound, "group moves around track-following yard limit");
        editor.Undo(); Assert(Near(f.Root(), Home) && f.Together(Home, 0, f.Yard) && Near(f.At(f.Yard), onTrack), "Undo group move");
        editor.Redo(); Assert(f.Together(Shifted, 90, f.Yard) && Near(f.At(f.Yard), onTrack) && editor.Save() == null, "Redo and Save");
        var modifications = JObject.Parse(store.Patch)["modifications"].Children<JProperty>().ToArray();
        foreach (var order in new[] { modifications, modifications.Reverse().ToArray() }) {
            var fresh = new Fixture(); fresh.Tracks.Poses["Sitz|a|0"] = f.Tracks.Poses["Sitz|a|0"];
            var reordered = new JObject(new JProperty("formatVersion", 1), new JProperty("sourceMap", new JObject(new JProperty("mapId", "map"))), new JProperty("modifications", new JObject(order.Select(p => new JProperty(p.Name, p.Value.DeepClone())))));
            var reload = fresh.Engine.Apply(reordered.ToString(), "author/pack");
            Assert(reload.Error == null && reload.Outcomes.Values.All(o => o.Applied) && fresh.Together(Shifted, 90, fresh.Yard) && Near(fresh.At(fresh.Yard), onTrack) && fresh.Placed.Contains(fresh.Yard), "reload in either key order");
        }
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 4430.16, 529, 5015.7 }, Identity);
        Assert(session.TrackReconciliation.Run().Single().Value.Applied && Near(f.At(f.Yard), new[] { onTrack[0] + 10, onTrack[1], onTrack[2] }) && f.Together(Shifted, 90, f.Yard), "later track move carries yard limit");
        Assert(session.Placements.StopFollowing(MarkerId(YardPath)).Applied && !f.Placed.Contains(f.Yard), "StopFollowing releases track hold");
        var standing = f.At(f.Yard);
        editor.Undo(); Assert(f.Placed.Contains(f.Yard) && Near(f.At(f.Yard), standing), "Undo StopFollowing");
    }
}
