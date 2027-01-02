// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class MarkerGroupTests
{
    const string SceneName = "BushnellWhittier",
        Group = "World/Large Scenery/Bryson/Bryson Signs";
    const string SpeedPath = Group + "/Speed Sign (2)",
        YardPath = Group + "/Yard Limit",
        Yard1Path = Group + "/Yard Limit (1)";
    static readonly string[] SignGroups =
    {
        Group,
        "World/Large Scenery/Ela/Signs",
        "World/Large Scenery/Sylva/Sylva Signs",
    };
    static readonly double[] Identity =  { 0, 0, 0, 1 },
        Quarter = Turn.Yaw(90),
        Home =  { 4400, 10, 5345 },
        Shifted =  { 4412, 11, 5350 };

    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;

    static TargetIdentity GroupId() =>
        new TargetIdentity(SceneName, Group, SceneObjects.ComponentType, SceneObjects.Structure);

    static TargetIdentity MarkerId(string path) =>
        new TargetIdentity(SceneName, path, "Track.TrackMarker", TrackMarkerScene.Structure);

    static string Move(string id, double[] position, double[]? rotation = null) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\""
        + SceneName
        + "\",\"path\":\""
        + Group
        + "\",\"component\":\""
        + SceneObjects.ComponentType
        + "\",\"structure\":\""
        + SceneObjects.Structure
        + "\"}"
        + ",\"placement\":{\"mode\":\"fixed\",\"position\":["
        + String.Join(",", position.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))
        + "],\"rotation\":["
        + String.Join(",", (rotation ?? Identity).Select(v => v.ToString("R", CultureInfo.InvariantCulture)))
        + "]},\"dependsOn\":[]}";

    sealed class Groups : FakeGroupWorld
    {
        public readonly Dictionary<FakeGroup, List<FakeMarker>> MarkersBelow =
            new Dictionary<FakeGroup, List<FakeMarker>>();

        public override object? MarkerGroup(object target) =>
            MarkersBelow
                .Where(pair => target is FakeMarker marker && pair.Value.Contains(marker))
                .Select(pair => (object)pair.Key)
                .FirstOrDefault();

        public override Placement? MarkerParentPlacement(object target) =>
            MarkerGroup(target) is { } group ? PlacementOf(group) : null;

        public override IReadOnlyList<double> Anchor(object target) =>
            target is FakeMarker ? PlacementOf(target).Position : base.Anchor(target);

        public override Placement PlacementOf(object target) =>
            target is FakeMarker m
                ? new Placement(new[] { m.Position[0] + Origin, m.Position[1], m.Position[2] }, m.Rotation)
                : NotNull(Observe(target).Root.Placement);

        public override void SetPartPlacement(object target, Placement placement)
        {
            if (!(target is FakeMarker m))
            {
                base.SetPartPlacement(target, placement);
                return;
            }
            m.Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] };
            m.Rotation = placement.Rotation;
        }

        public override bool Below(object? target, object above) =>
            target is FakeMarker m
                ? above is FakeGroup g && MarkersBelow.TryGetValue(g, out var ms) && ms.Contains(m)
                : base.Below(target, above);

        public override bool Alive(object handle) =>
            handle is FakeMarker m ? MarkersBelow.Values.Any(ms => ms.Contains(m)) : base.Alive(handle);

        public override void SetPlacement(object target, Placement placement)
        {
            var group = (FakeGroup)target;
            var placedBefore = Observe(group).Root.Placement;
            base.SetPlacement(target, placement);
            var placedAfter = Observe(group).Root.Placement;
            if (!MarkersBelow.TryGetValue(group, out var markers))
                return;
            var before = NotNull(placedBefore);
            var undo = Turn.Inverse(before.Rotation);
            foreach (var marker in markers)
            {
                var after = NotNull(placedAfter);
                var offset = Turn.Rotate(
                    undo,
                    new[]
                    {
                        marker.Position[0] + Origin - before.Position[0],
                        marker.Position[1] - before.Position[1],
                        marker.Position[2] - before.Position[2],
                    }
                );
                var turned = Turn.Rotate(after.Rotation, offset);
                marker.Position = new[]
                {
                    after.Position[0] + turned[0] - Origin,
                    after.Position[1] + turned[1],
                    after.Position[2] + turned[2],
                };
                marker.Rotation = Turn.Multiply(after.Rotation, Turn.Multiply(undo, marker.Rotation));
            }
        }
    }

    sealed class Fixture : IDisposable
    {
        public readonly BaseMapFixture Map = new BaseMapFixture();
        public readonly Groups World = new Groups();
        public readonly FakeMarkerWorld Markers = new FakeMarkerWorld();
        public readonly FakeGroup Signs = new FakeGroup { RootCulling = null };
        public readonly FakePart Post;
        public readonly FakeMarker Speed,
            Yard,
            Yard1;
        public readonly PatchEngine Engine;
        public readonly SceneCapabilities Scene;
        public readonly TrackPlacedObjects Placed = new TrackPlacedObjects();
        public readonly FakeTrackScene Tracks = new FakeTrackScene();

        public Fixture()
        {
            World.GroupVerdicts = Map
                .Verdicts.Where(v => v.Path != null)
                .GroupBy(v => v.Path)
                .ToDictionary(g => g.Key, g => g.First());
            Signs.Position = new[] { Home[0] - World.Origin, Home[1], Home[2] };
            Signs.Parts.Clear();
            Signs.Cullers.Clear();
            Post = Signs.Add(new FakePart { Id = "Sign Post#1", Offset = new[] { 2.0, 0, -1 } });
            Speed = Marker(SpeedPath, "Mspd", "S9sc", "a", 120, new[] { 92.0, 0, 39 }, Turn.Yaw(30));
            Yard = Marker(YardPath, "Myrd", "Sjdl", "b", 38.6, new[] { 56.0, 0, 24 }, Identity);
            Yard1 = Marker(Yard1Path, "Myr1", "S9sc", "b", 10, new[] { -50.0, 0, -38 }, Turn.Yaw(-15));
            World.Objects[Group] = new List<object> { Signs };
            World.MarkersBelow[Signs] = new List<FakeMarker> { Speed, Yard, Yard1 };
            World.SetActive(Signs, true);
            World.Mutations = 0;
            Markers.Mutations = 0;
            Scene = Capabilities();
            Engine = new PatchEngine(Scene);
        }

        FakeMarker Marker(
            string path,
            string id,
            string segment,
            string end,
            double distance,
            double[] offset,
            double[] rotation
        )
        {
            var marker = new FakeMarker
            {
                Id = id,
                Segment = segment,
                End = end,
                Distance = distance,
                Position = new[]
                {
                    Signs.Position[0] + offset[0],
                    Signs.Position[1] + offset[1],
                    Signs.Position[2] + offset[2],
                },
                Rotation = rotation,
            };
            Markers.Objects[path] = new List<object> { marker };
            Markers.Load(marker);
            Markers.Relative(marker);
            return marker;
        }

        public SceneCapabilities Capabilities()
        {
            var scene = new SceneCapabilities(() => World.Maps) { Tracks = Tracks };
            var holds = new PartHolds();
            scene.Add(new SceneObjects(World, holds: holds, placed: Placed));
            var markers = new TrackMarkerScene(Markers, Capability.Unchecked, placed: Placed);
            markers.UseGroups(World, holds);
            scene.Add(markers);
            return scene;
        }

        public double[] Root() => NotNull(World.Observe(Signs).Root.Placement).Position;

        public double[] At(FakeMarker marker) => Markers.Position(marker);

        public string Bindings() =>
            String.Join(
                "; ",
                new[] { Speed, Yard, Yard1 }.Select(m =>
                    m.Id
                    + "="
                    + m.Segment
                    + "|"
                    + m.End
                    + "|"
                    + m.Distance.ToString("R", CultureInfo.InvariantCulture)
                    + " registered "
                    + String.Join(
                        ",",
                        Markers
                            .Registrations(m)
                            .Select(r =>
                                r.Bucket
                                + "|"
                                + r.ObservedLocation.End
                                + "|"
                                + r.ObservedLocation.Distance.ToString("R", CultureInfo.InvariantCulture)
                            )
                    )
                    + " cache "
                    + m.CachedGroup
                )
            );

        public bool Together(double[] root, double degrees = 0, FakeMarker? except = null)
        {
            var turn = Turn.Yaw(degrees);
            bool Stands(IReadOnlyList<double> at, IReadOnlyList<double> facing, double[] offset, double[] rotation)
            {
                var t = Turn.Rotate(turn, offset);
                return Near(at, new[] { root[0] + t[0], root[1] + t[1], root[2] + t[2] })
                    && SameTurn(facing, Turn.Multiply(turn, rotation));
            }
            return Stands(
                    NotNull(World.ObservePart(Post).Part.Placement).Position,
                    NotNull(World.ObservePart(Post).Part.Placement).Rotation,
                    new[] { 2.0, 0, -1 },
                    Identity
                )
                && (except == Speed || Stands(At(Speed), Speed.Rotation, new[] { 92.0, 0, 39 }, Turn.Yaw(30)))
                && (except == Yard || Stands(At(Yard), Yard.Rotation, new[] { 56.0, 0, 24 }, Identity))
                && (except == Yard1 || Stands(At(Yard1), Yard1.Rotation, new[] { -50.0, 0, -38 }, Turn.Yaw(-15)));
        }

        public PatchEditingSession Session(out Store store, out NativeMapEditor editor)
        {
            store = new Store();
            editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            return session;
        }

        public void Dispose() => World.Dispose();
    }

    static void AGroupDependencyKeepsTheNumbersOfTheMarker()
    {
        const string literal = "4451.000";
        var f = new Fixture();
        var text = Doc(
            SceneMod(
                    "speed",
                    SceneName,
                    SpeedPath,
                    "Track.TrackMarker",
                    TrackMarkerScene.Structure,
                    new[] { 4451.0, 11, 5256 }
                )
                .Replace("[4451,", "[" + literal + ",")
        );
        f.Engine.Apply(text, "author/pack");
        var store = new Store { Patch = text };
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
        editor.Session = session;
        JToken? Dependencies() =>
            JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]?["speed"]?["dependsOn"];
        Assert(
            session.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied
                && NotNull(Dependencies()).HasValues
                && NotNull(session.ScenePatchFileText).Contains(literal),
            "Adding the group dependency keeps the number as written"
        );
        Assert(
            session.Remove(GroupId()).Applied
                && !NotNull(Dependencies()).HasValues
                && NotNull(session.ScenePatchFileText).Contains(literal),
            "Removing the group dependency keeps the number as written"
        );
    }

    static void EveryVariantOfAMarkerWaitsForEveryVariantOfItsGroup()
    {
        ModFeature yard = new ModFeature("yard"),
            depot = new ModFeature("depot");
        double[] first =  { 4451, 11, 5256 },
            second =  { 4461, 11, 5256 };
        static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);
        var f = new Fixture();
        var session = f.Session(out _, out var editor);
        var (group, marker) = (GroupId(), MarkerId(SpeedPath));
        Done(session.Edit(marker, new Placement(first, Identity), null), "Move the marker");
        Done(session.AddModFeature(marker, yard), "Marker with the yard");
        Done(session.AddModFeature(marker, depot), "Marker with the depot");
        Done(session.Edit(marker, new Placement(second, Identity), null), "Move the marker for the depot");
        var before = session.ScenePatchFileText;
        Done(session.Edit(group, new Placement(Shifted, Identity), null), "Move the group");
        Done(session.AddModFeature(group, yard), "Group with the yard");
        Done(session.AddModFeature(group, depot), "Group with the depot");
        Done(session.Edit(group, new Placement(Home, Turn.Yaw(20)), null), "Turn the group for the depot");
        string[] Waiting() =>
            NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                .PropertyValues()
                .Where(item => NotNull(item["dependsOn"]).HasValues)
                .Select(item => NotNull((string?)item.SelectToken("modFeatures[0].setting")))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        Assert(Waiting().Length == 2, "Both variants of the marker wait for the group");
        foreach (var on in new[] { yard, depot })
        {
            Done(session.ChooseModFeatures(group, new[] { on }), "Show the group");
            Done(session.ChooseModFeatures(marker, new[] { on }), "Show the marker");
            using var playing = new Fixture();
            var played = RuntimeRuns.InPlay(playing.Engine, session.ScenePatchFileText, on);
            Assert(
                played.Outcomes.Count == 2
                    && played.Outcomes.Values.All(outcome => outcome.Applied)
                    && Near(playing.At(playing.Speed), f.At(f.Speed))
                    && SameTurn(playing.Speed.Rotation, f.Speed.Rotation),
                "In play the marker stands in the moved group as the map editor shows it for " + on.Setting
            );
        }
        Done(session.RemoveModFeatures(group, new[] { depot }), "The group leaves the depot");
        Assert(Waiting().Length == 2, "The marker still waits while a variant moves the group");
        var moved = session.ScenePatchFileText;
        Done(session.Remove(group), "Remove the group's modification");
        Assert(
            Waiting().Length == 0 && session.ScenePatchFileText == before,
            "No variant of the marker waits any more"
        );
        editor.Undo();
        Assert(session.ScenePatchFileText == moved, "Undo lets both wait again");
    }

    static void AMarkerKeepsItsPlaceWhenTheChangeOfItsGroupStaysOut()
    {
        double[] place = { 4451, 11, 5256 };
        var f = new Fixture();
        var session = f.Session(out _, out _);
        var group = GroupId();
        var edits = new[]
        {
            session.Edit(MarkerId(SpeedPath), new Placement(place, Identity), null),
            session.Edit(group, new Placement(Shifted, Identity), null),
            session.AddModFeature(group, new ModFeature("yard")),
        };
        Assert(edits.All(edit => edit.Applied), "The marker moves, and then its group for the yard");
        using var playing = new Fixture();
        var played = RuntimeRuns.InPlay(playing.Engine, session.ScenePatchFileText);
        Assert(
            played.Outcomes.Count == 1
                && played.Outcomes.Values.All(outcome => outcome.Applied)
                && Near(playing.At(playing.Speed), place),
            "Without the yard the marker stands where the modder put it"
        );
    }

    static void AHandWrittenGroupModificationChangesOnlyTheGroup()
    {
        foreach (
            var (line, modified) in new (string Line, bool Modified)[]
            {
                ("group modified", true),
                ("nothing in file", false),
            }
        )
        {
            var f = new Fixture();
            var doc = modified ? Doc(Move("by-hand", Shifted)) : null;
            if (modified)
                Assert(
                    f.Engine.Apply(NotNull(doc), "author/pack").Outcomes["by-hand"].Applied && f.Together(Shifted),
                    line + ": hand-written group modification applies"
                );
            var store = new Store { Patch = doc };
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            Assert(
                session.IsChanged(GroupId()) == modified && !session.IsChanged(MarkerId(YardPath)),
                line + ": the file changes only the group"
            );
            Assert(
                editor.Save() == null && store.Patch == doc && store.PatchWrites == 0,
                line + ": Save writes nothing"
            );
        }
        RemovingThePartTogetherWithTheGroupsModification();
        AFailedRemovalTogetherChangesNothing();
    }

    static void RemovingThePartTogetherWithTheGroupsModification()
    {
        foreach (
            var (line, withGroup, partOwn) in new (string Line, bool WithGroup, bool PartOwn)[]
            {
                ("part and group", true, true),
                ("group only", true, false),
                ("part only", false, true),
            }
        )
        {
            var f = new Fixture();
            var doc = Doc(Move("by-hand", Shifted));
            Assert(
                f.Engine.Apply(doc, "author/pack").Outcomes["by-hand"].Applied,
                line + ": hand-written group modification applies"
            );
            var store = new Store { Patch = doc };
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            if (partOwn)
                Assert(
                    session.Edit(MarkerId(YardPath), new Placement(new[] { 4470.0, 11, 5380 }, Identity), null).Applied,
                    line + ": part edit"
                );
            Assert(
                session.Edit(MarkerId(SpeedPath), null, false).Applied && editor.Save() == null,
                line + ": other edit and save"
            );
            JObject Modifications() => NotNull((JObject?)JObject.Parse(NotNull(store.Patch))["modifications"]);
            JToken? EntryFor(string path) =>
                Modifications()
                    .Properties()
                    .Select(p => p.Value)
                    .SingleOrDefault(v => (string?)NotNull(v["target"])["path"] == path);
            var other = NotNull(EntryFor(SpeedPath)).DeepClone();
            var targets = withGroup ? new[] { MarkerId(YardPath), GroupId() } : new[] { MarkerId(YardPath) };
            var before = Modifications().Count;
            bool Removed() =>
                EntryFor(YardPath) == null
                && (EntryFor(Group) == null) == withGroup
                && JToken.DeepEquals(EntryFor(SpeedPath), other)
                && Modifications().Count == before - (partOwn ? 1 : 0) - (withGroup ? 1 : 0);
            Assert(
                session.RemoveTogether(targets, null).Applied && editor.Save() == null && Removed(),
                line + ": saved file keeps only the other modifications"
            );
            Assert(
                !session.IsChanged(MarkerId(YardPath)) && session.IsChanged(GroupId()) == !withGroup,
                line + ": the part shows no change; a group left out keeps its own"
            );
            if (!withGroup)
                continue;
            editor.Undo();
            Assert(
                session.IsChanged(GroupId()) && session.IsChanged(MarkerId(YardPath)) == partOwn,
                line + ": one Undo restores both modifications"
            );
            editor.Redo();
            Assert(
                !session.IsChanged(GroupId())
                    && !session.IsChanged(MarkerId(YardPath))
                    && editor.Save() == null
                    && Removed(),
                line + ": Redo removes both again and Save matches"
            );
        }
    }

    static void AFailedRemovalTogetherChangesNothing()
    {
        foreach (
            var (line, choice) in new (string Line, EmptyFileChoice? Choice)[]
            {
                ("no empty-file question", null),
                ("empty-file question", EmptyFileChoice.Remove),
            }
        )
        {
            var f = new Fixture();
            var doc = Doc(Move("by-hand", Shifted));
            Assert(
                f.Engine.Apply(doc, "author/pack").Outcomes["by-hand"].Applied,
                line + ": hand-written group modification applies"
            );
            var store = new Store { Patch = doc };
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            Assert(
                session.Edit(MarkerId(YardPath), new Placement(new[] { 4470.0, 11, 5380 }, Identity), null).Applied
                    && editor.Save() == null,
                line + ": part edit and save"
            );
            editor = new NativeMapEditor();
            session = new PatchEditingSession(f.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            var saved = store.Patch;
            var steps = editor.UndoGroups.Count;
            var writes = store.PatchWrites;
            var targets = new[] { MarkerId(YardPath), GroupId() };
            Assert(
                choice == null || session.CleanupForRemoval(targets) != null,
                line + ": removing both empties the file"
            );
            f.World.Objects.Remove(Group);
            var outcome = session.RemoveTogether(targets, null, choice);
            Assert(!outcome.Applied && outcome.Error != null, line + ": the removal fails at the group");
            Assert(
                session.IsChanged(MarkerId(YardPath))
                    && session.IsChanged(GroupId())
                    && editor.UndoGroups.Count == steps,
                line + ": the part's removal is undone and no Undo step remains"
            );
            Assert(
                editor.Save() == null
                    && store.Patch == saved
                    && store.PatchWrites == writes
                    && !session.HasPendingEmptyFileCleanup,
                line + ": the file stays as it was"
            );
            var outside = JObject.Parse(saved);
            var part = NotNull((JObject?)outside["modifications"])
                .Properties()
                .Single(p => (string?)NotNull(p.Value["target"])["path"] == YardPath);
            NotNull(NotNull(part.Value["placement"])["position"])[0] = 4471.0;
            store.Patch = outside.ToString();
            session.CheckFileVersion();
            Assert(
                session.OpenImport().Applied
                    && NotNull(session.Import).Conflicts.Count == 0
                    && NotNull(session.Import).Changes.Count == 1,
                line
                    + ": an outside change to the part imports without a conflict, so the failed removal left no edit step"
            );
        }
    }

    const string Bound =
        "Mspd=S9sc|a|120 registered S9sc|a|120 cache ela; Myrd=Sjdl|b|38.6 registered Sjdl|b|38.6 cache alarka; Myr1=S9sc|b|10 registered S9sc|b|10 cache ela";

    static void UndoRestoresTheMarkerDependenciesOfTheFile()
    {
        foreach (
            var (line, all, recorded) in new (string Line, bool All, bool Recorded)[]
            {
                ("remove all, without group dependency", true, false),
                ("remove all, with group dependency", true, true),
                ("remove group, without group dependency", false, false),
            }
        )
        {
            var f = new Fixture();
            var session = f.Session(out var store, out var editor);
            Assert(
                session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied
                    && session
                        .Edit(MarkerId(SpeedPath), new Placement(new[] { 4451.0, 11, 5256 }, Turn.Yaw(120)), null)
                        .Applied
                    && editor.Save() == null,
                line + ": fixture edits"
            );
            var root = JObject.Parse(NotNull(store.Patch));
            if (!recorded)
                foreach (var entry in NotNull((JObject?)root["modifications"]).Properties())
                    entry.Value["dependsOn"] = new JArray();
            var text = root.ToString();
            var g = new Fixture();
            Assert(g.Engine.Apply(text, "author/pack").Outcomes.Values.All(o => o.Applied), line + ": file applies");
            var loadedStore = new Store { Patch = text };
            var history = new NativeMapEditor();
            var loaded = new PatchEditingSession(g.Engine, history, loadedStore, LoadedMod.PatcherId, "author/pack");
            history.Session = loaded;
            bool FileUnsaved() => loaded.Outstanding(false).Contains(SaveItem.PatchFile);
            Assert(
                !FileUnsaved()
                    && (
                        all
                            ? loaded.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(loaded))
                            : loaded.Remove(GroupId())
                    ).Applied
                    && FileUnsaved(),
                line + ": removal is unsaved"
            );
            history.Undo();
            Assert(!FileUnsaved(), line + ": Undo restores the saved file content");
            history.Redo();
            Assert(FileUnsaved(), line + ": Redo removes again");
            history.Undo();
            Assert(
                !FileUnsaved() && ScenePatchFile.SameContent(loaded.ScenePatchFileText, text),
                line + ": second Undo restores the saved file content"
            );
        }
    }

    static void UndoKeepsAMarkerImportedAfterTheGroupEdit()
    {
        const string Following =
            "{\"mode\":\"following\",\"anchor\":{\"type\":\"track\",\"segment\":\"Sitz\",\"end\":\"a\",\"distance\":0},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}";
        static void TrackPose(Fixture fixture) =>
            fixture.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 4420.16, 529, 5015.7 }, Identity);
        foreach (
            var (line, change, markerState) in new (
                string Line,
                Action<JObject> Change,
                Func<Fixture, bool> MarkerState
            )[]
            {
                (
                    "fixed position changed",
                    entry => NotNull(NotNull(entry["placement"])["position"])[0] = 4463.0,
                    fixture => fixture.Speed.Active
                ),
                (
                    "changed to following placement",
                    entry => entry["placement"] = JObject.Parse(Following),
                    fixture => fixture.Speed.Active && fixture.Placed.Contains(fixture.Speed)
                ),
                (
                    "changed to an activity-only entry",
                    entry =>
                    {
                        entry.Remove("placement");
                        entry["active"] = false;
                    },
                    fixture => !fixture.Speed.Active
                ),
            }
        )
        {
            var f = new Fixture();
            var first = f.Session(out var firstStore, out var firstEditor);
            Assert(
                first.Edit(MarkerId(SpeedPath), new Placement(new[] { 4451.0, 11, 5256 }, Turn.Yaw(120)), null).Applied
                    && firstEditor.Save() == null,
                line + ": fixed marker saved"
            );
            var g = new Fixture();
            TrackPose(g);
            Assert(
                g.Engine.Apply(NotNull(firstStore.Patch), "author/pack").Outcomes.Values.All(o => o.Applied),
                line + ": file applies"
            );
            var store = new Store { Patch = firstStore.Patch };
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(g.Engine, history, store, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            static JObject Modifications(string? text) =>
                NotNull((JObject?)JObject.Parse(NotNull(text))["modifications"]);
            static JProperty EntryFor(string? text, string path) =>
                Modifications(text).Properties().Single(p => (string?)NotNull(p.Value["target"])["path"] == path);
            static bool DependsOn(JProperty entry, string key) =>
                NotNull((JArray?)entry.Value["dependsOn"]).Values<string>().Contains(key);
            Assert(
                session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied && history.Save() == null,
                line + ": the group edit is saved"
            );
            var groupKey = EntryFor(store.Patch, Group).Name;
            Assert(
                DependsOn(EntryFor(store.Patch, SpeedPath), groupKey),
                line + ": the group edit adds the group dependency to the marker"
            );

            var outside = JObject.Parse(NotNull(store.Patch));
            change(
                (JObject)
                    NotNull((JObject?)outside["modifications"])
                        .Properties()
                        .Single(p => (string?)NotNull(p.Value["target"])["path"] == SpeedPath)
                        .Value
            );
            store.Patch = outside.ToString();
            session.CheckFileVersion();
            Assert(
                session.OpenImport().Applied
                    && NotNull(session.Import).Conflicts.Count == 0
                    && session.ApplyImport().Applied
                    && markerState(g),
                line + ": the outside marker change imports"
            );
            var imported = (JObject)EntryFor(session.ScenePatchFileText, SpeedPath).Value.DeepClone();
            Assert(
                DependsOn(EntryFor(session.ScenePatchFileText, SpeedPath), groupKey),
                line + ": the imported marker keeps the group dependency"
            );

            bool WorldMatchesSavedFile()
            {
                using var reloaded = new Fixture();
                TrackPose(reloaded);
                return reloaded.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                    && markerState(reloaded)
                    && markerState(g)
                    && Near(reloaded.At(reloaded.Speed), g.At(g.Speed))
                    && Near(reloaded.Root(), g.Root());
            }
            bool KeepsImportedMarker(bool grouped)
            {
                var entry = EntryFor(session.ScenePatchFileText, SpeedPath);
                var expected = (JObject)imported.DeepClone();
                if (!grouped)
                    expected["dependsOn"] = new JArray(
                        NotNull((JArray?)expected["dependsOn"]).Values<string>().Where(d => d != groupKey)
                    );
                var actual = entry.Value.DeepClone();
                if (expected["placement"]?["lastPlace"] == null)
                    (actual["placement"] as JObject)?.Remove("lastPlace");
                return JToken.DeepEquals(actual, expected) && DependsOn(entry, groupKey) == grouped;
            }
            history.Undo();
            Assert(
                Modifications(session.ScenePatchFileText).Property(groupKey) == null
                    && KeepsImportedMarker(grouped: false),
                line + ": Undo removes the group edit and keeps the imported marker"
            );
            Assert(
                history.Save() == null
                    && ScenePatchFile.SameContent(store.Patch, session.ScenePatchFileText)
                    && WorldMatchesSavedFile(),
                line + ": Save after Undo writes a file whose marker applies on reload"
            );
            history.Redo();
            Assert(
                Modifications(session.ScenePatchFileText).Property(groupKey) != null
                    && KeepsImportedMarker(grouped: true),
                line + ": Redo restores the group edit and the imported marker exactly"
            );
            Assert(
                history.Save() == null
                    && ScenePatchFile.SameContent(store.Patch, session.ScenePatchFileText)
                    && WorldMatchesSavedFile(),
                line + ": Save after Redo writes a file whose marker applies on reload"
            );
            history.Undo();
            Assert(KeepsImportedMarker(grouped: false), line + ": a second Undo replays the imported marker exactly");
        }
    }

    static void HistoryRefusesToRemoveTheGroupAnImportedMarkerNames()
    {
        const string Imported = "yard-limit-off";
        static JObject Modifications(string? text) => NotNull((JObject?)JObject.Parse(NotNull(text))["modifications"]);
        foreach (
            var (line, redo) in new (string Line, bool Redo)[]
            {
                ("Undo of the group edit", false),
                ("Redo of the group removal", true),
            }
        )
        {
            var f = new Fixture();
            var session = f.Session(out var store, out var history);
            Assert(
                session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied && history.Save() == null,
                line + ": the group edit is saved"
            );
            var groupKey = Modifications(store.Patch).Properties().Single().Name;
            if (redo)
            {
                Assert(session.Remove(GroupId()).Applied, line + ": the group modification is removed");
                history.Undo();
            }
            void Step()
            {
                if (redo)
                    history.Redo();
                else
                    history.Undo();
            }
            void ImportMarker(string what, params string[] dependsOn)
            {
                var outside = JObject.Parse(NotNull(store.Patch));
                NotNull((JObject?)outside["modifications"])[Imported] = new JObject
                {
                    ["target"] = new JObject
                    {
                        ["scene"] = SceneName,
                        ["path"] = YardPath,
                        ["component"] = "Track.TrackMarker",
                        ["structure"] = TrackMarkerScene.Structure,
                    },
                    ["active"] = false,
                    ["dependsOn"] = new JArray(dependsOn.Cast<object>().ToArray()),
                };
                store.Patch = outside.ToString();
                session.CheckFileVersion();
                Assert(
                    session.OpenImport().Applied
                        && NotNull(session.Import).Conflicts.Count == 0
                        && session.ApplyImport().Applied
                        && !f.Yard.Active,
                    line + ": " + what
                );
            }
            bool EveryEntryAppliesOnReload()
            {
                using var reloaded = new Fixture();
                return reloaded.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                    && !reloaded.Yard.Active;
            }
            ImportMarker("Import adds a marker that names the group in dependsOn", groupKey);
            var text = session.ScenePatchFileText;
            var undoSteps = history.UndoGroups.Count;
            var redoSteps = history.RedoGroups.Count;
            Step();
            Assert(
                history.Refusal != null
                    && history.Refusal.Contains(Imported)
                    && history.UndoGroups.Count == undoSteps
                    && history.RedoGroups.Count == redoSteps,
                line + ": the step is refused, names the dependent marker and stays in place"
            );
            Assert(
                ScenePatchFile.SameContent(session.ScenePatchFileText, text)
                    && session.IncompleteOperation == null
                    && Near(f.Root(), Shifted)
                    && !f.Yard.Active,
                line + ": the refused step changes neither the file nor the world"
            );
            Assert(
                history.Save() == null && ScenePatchFile.SameContent(store.Patch, text) && EveryEntryAppliesOnReload(),
                line + ": Save after the refusal writes a file whose entries all apply on reload"
            );
            ImportMarker("Import removes the group dependency");
            Step();
            Assert(
                history.Refusal == null
                    && Modifications(session.ScenePatchFileText).Property(groupKey) == null
                    && Modifications(session.ScenePatchFileText).Property(Imported) != null
                    && Near(f.Root(), Home)
                    && !f.Yard.Active,
                line + ": the step removes the group modification once nothing names it"
            );
            Assert(
                history.Save() == null
                    && ScenePatchFile.SameContent(store.Patch, session.ScenePatchFileText)
                    && EveryEntryAppliesOnReload(),
                line + ": Save after the step writes a file whose entries all apply on reload"
            );
        }
    }

    internal static void Run()
    {
        UndoRestoresTheMarkerDependenciesOfTheFile();
        UndoKeepsAMarkerImportedAfterTheGroupEdit();
        HistoryRefusesToRemoveTheGroupAnImportedMarkerNames();
        TurningAboutTheGroupMiddleKeepsBindings();
        SpeedSignGroupsAreGroupsOfTheFamily();
        MovingTheGroupMovesItsMarkersAndPartsTogether();
        EachMarkerKeepsItsTrackBinding();
        RotatingTheGroupTurnsItsPartsAboutTheGroup();
        HistorySaveReloadAndRemoval();
        AGroupDependencyKeepsTheNumbersOfTheMarker();
        FixedMarkerPlacementSurvivesSaveAndReload();
        AnInactiveMarkerKeepsItsOwnOrbit();
        AMarkerStaysEditableInItsOwnFamily();
        ARailBridgeHoldingAMarkerStaysAGroup();
        TheGroupsActivityStaysRefused();
        AMarkerThatFollowsItsTrackStaysOnItsTrackPoint();
        AHandWrittenGroupModificationChangesOnlyTheGroup();
        EveryVariantOfAMarkerWaitsForEveryVariantOfItsGroup();
        AMarkerKeepsItsPlaceWhenTheChangeOfItsGroupStaysOut();
        Console.WriteLine("PASS: marker groups");
    }

    static void TurningAboutTheGroupMiddleKeepsBindings()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        var anchor = FollowAnchor.At(new TrackLocation("Sitz", "a", 0));
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(f.At(f.Yard), Identity);
        Assert(
            session.Follow(MarkerId(YardPath), anchor).Applied && f.Placed.Contains(f.Yard),
            "yard limit follows track"
        );
        var trackPoint = f.At(f.Yard);
        var bindings = f.Bindings();
        var move = GizmoDrag.Turned(new Placement(Home, Identity), Quarter, new WorldPoint(4421, 10, 5345.5));
        Assert(
            session.Edit(GroupId(), move, null).Applied
                && Near(f.Root(), new[] { 4420.5, 10, 5366.5 })
                && Near(f.At(f.Speed), new[] { 4459.5, 10, 5274.5 })
                && Near(f.At(f.Yard1), new[] { 4382.5, 10, 5416.5 })
                && Near(f.At(f.Yard), trackPoint)
                && f.Bindings() == bindings,
            "turn carries non-following signs keeping track-following marker and bindings"
        );
        Assert(editor.Save() == null, "Save writes turn");
        var saved = NotNull(
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"])
                .Children<JProperty>()
                .Single(item => (string?)NotNull(item.Value["target"])["structure"] == SceneObjects.Structure)
                .Value["placement"]
        );
        Assert(
            (string?)saved["mode"] == "fixed"
                && Near(NotNull(saved["position"]).Values<double>().ToArray<double>(), new[] { 4420.5, 10, 5366.5 }),
            "root pose saved as fixed placement"
        );
    }

    static void SpeedSignGroupsAreGroupsOfTheFamily()
    {
        var map = new BaseMapFixture();
        foreach (var path in SignGroups)
        {
            var verdict = map.Verdicts.FirstOrDefault(v => v.Path == path);
            Assert(
                verdict != null && verdict.Disposition == GroupDisposition.Group && verdict.Reason == null,
                path + " is Group"
            );
        }
        var parts = SceneObjectRules.Parts(map.Verdicts);
        foreach (
            var path in new[]
            {
                SpeedPath,
                YardPath,
                Yard1Path,
                "World/Large Scenery/Ela/Signs/Station Sign",
                "World/Large Scenery/Sylva/Sylva Signs/Yard Limit Trackside",
            }
        )
        {
            var part = parts.FirstOrDefault(p => p.Path == path);
            Assert(part != null && part.Disposition == PartDisposition.ExistingFamily, path + " stays ExistingFamily");
        }
        Assert(
            !SceneObjectRules.Exclusions.Any(e => e.Component == "Track.TrackMarker"),
            "track marker no longer excludes group"
        );
        bool HoldsPad(IHierarchyNode node) =>
            node.Components.Contains(SceneObjectRules.PadBuilder) || node.Children.Any(HoldsPad);
        Assert(
            !map
                .Verdicts.Where(v => v.Disposition == GroupDisposition.Group && !v.Crossbuck)
                .Any(v => HoldsPad(v.Node)),
            "no moved group holds a crossing pad"
        );
    }

    static void MovingTheGroupMovesItsMarkersAndPartsTogether()
    {
        var f = new Fixture();
        Assert(f.Together(Home), "starts at home");
        for (var i = 0; i < 2; i++)
            Assert(
                f.Engine.Apply(Doc(Move("move", Shifted))).Outcomes["move"].Applied
                    && Near(f.Root(), Shifted)
                    && f.Together(Shifted),
                "group move converges: " + i
            );
    }

    static void EachMarkerKeepsItsTrackBinding()
    {
        var f = new Fixture();
        Assert(
            f.Bindings() == Bound
                && f.Engine.Apply(Doc(Move("move", Shifted, Quarter))).Outcomes["move"].Applied
                && f.Bindings() == Bound
                && f.Markers.Mutations == 0,
            "group move preserves bindings without marker writes"
        );
        foreach (var path in new[] { SpeedPath, YardPath, Yard1Path })
        {
            var state = f.Scene.Read(f.Scene.Resolve(MarkerId(path)).Single());
            Assert(state.Marker != null && state.Marker.Location != null, path + " keeps binding");
        }
    }

    static void RotatingTheGroupTurnsItsPartsAboutTheGroup()
    {
        var f = new Fixture();
        Assert(
            f.Engine.Apply(Doc(Move("turn", Home, Quarter))).Outcomes["turn"].Applied
                && Near(f.Root(), Home)
                && f.Together(Home, 90)
                && f.Bindings() == Bound,
            "quarter turn keeps bindings"
        );
    }

    static void HistorySaveReloadAndRemoval()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        Assert(
            session.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied
                && session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied,
            "move and rotate apply"
        );
        editor.Undo();
        Assert(f.Together(Shifted), "Undo rotation");
        editor.Undo();
        Assert(Near(f.Root(), Home) && f.Together(Home), "Undo move");
        editor.Redo();
        editor.Redo();
        Assert(f.Together(Shifted, 90) && f.Bindings() == Bound, "Redo both");
        Assert(editor.Save() == null, "Save succeeds");
        var item = (JObject)
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value;
        Assert(
            (string?)NotNull(item["target"])["structure"] == SceneObjects.Structure
                && (string?)NotNull(item["target"])["path"] == Group
                && (string?)NotNull(item["placement"])["mode"] == "fixed"
                && item["relationships"] == null
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), Shifted),
            "file records group placement only"
        );
        var fresh = new Fixture();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && fresh.Together(Shifted, 90)
                && fresh.Bindings() == Bound,
            "reload reproduces layout and bindings"
        );
        Assert(
            new PatchEngine(fresh.Capabilities())
                .Apply(NotNull(store.Patch), "author/pack")
                .Outcomes.Values.All(o => o.Applied) && fresh.Together(Shifted, 90),
            "repeat load keeps layout"
        );
        Assert(
            session.Remove(GroupId()).Applied && Near(f.Root(), Home) && f.Together(Home) && f.Bindings() == Bound,
            "Remove restores home layout"
        );
    }

    static void FixedMarkerPlacementSurvivesSaveAndReload()
    {
        foreach (var partFirst in new[] { true, false })
        {
            var f = new Fixture();
            var session = f.Session(out var store, out var editor);
            var marker = MarkerId(SpeedPath);
            var atHome = new Placement(new[] { 4494.0, 10, 5384 }, Turn.Yaw(30));
            var afterMove = new Placement(new[] { 4451.0, 11, 5256 }, Turn.Yaw(120));
            if (partFirst)
                Assert(session.Edit(marker, atHome, null).Applied, "part first");
            Assert(session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied, "group move");
            if (!partFirst)
                Assert(session.Edit(marker, afterMove, null).Applied, "part second");
            Assert(
                Near(f.At(f.Speed), afterMove.Position)
                    && SameTurn(f.Speed.Rotation, afterMove.Rotation)
                    && f.Together(Shifted, 90, f.Speed)
                    && editor.Save() == null,
                "placements apply and save"
            );
            var modifications = NotNull((JObject?)JObject.Parse(NotNull(store.Patch))["modifications"]);
            var speed = modifications
                .Properties()
                .Single(p => (string?)NotNull(p.Value["target"])["path"] == SpeedPath);
            var group = modifications.Properties().Single(p => (string?)NotNull(p.Value["target"])["path"] == Group);

            var fresh = new Fixture();
            var reload = fresh.Engine.Apply(NotNull(store.Patch), "author/pack");
            Assert(
                reload.Error == null
                    && reload.Outcomes.Values.All(o => o.Applied)
                    && Near(fresh.At(fresh.Speed), afterMove.Position)
                    && SameTurn(fresh.Speed.Rotation, afterMove.Rotation)
                    && fresh.Together(Shifted, 90, fresh.Speed)
                    && fresh.Bindings() == Bound
                    && Near(
                        NotNull(NotNull(speed.Value["placement"])["position"]).Values<double>().ToArray<double>(),
                        atHome.Position
                    )
                    && NotNull(speed.Value["dependsOn"]).Values<string>().SequenceEqual(new[] { group.Name }),
                "reload restores sign relative to moved group"
            );
            var unscheduled = (JObject)speed.Value.DeepClone();
            unscheduled["dependsOn"] = new JArray();
            var separate = new Fixture();
            Assert(
                separate.Engine.Apply(Doc("\"marker\":" + unscheduled), "author/sign").Outcomes["marker"].Applied
                    && separate.Engine.Apply(Doc("\"group\":" + group.Value), "author/group").Outcomes["group"].Applied
                    && Near(separate.At(separate.Speed), afterMove.Position)
                    && SameTurn(separate.Speed.Rotation, afterMove.Rotation),
                "separate files keep relative placement"
            );
            Assert(
                session.Remove(GroupId()).Applied && Near(f.At(f.Speed), atHome.Position),
                "Remove group keeps sign placement"
            );
            editor.Undo();
            Assert(Near(f.At(f.Speed), afterMove.Position), "Undo restores group move");
        }
    }

    static void AnInactiveMarkerKeepsItsOwnOrbit()
    {
        Fixture WithInactiveYard()
        {
            var f = new Fixture();
            f.Markers.SetActive(f.Yard, false);
            f.Yard.Position[0] = 4457.21923828125 - f.World.Origin;
            f.Yard.Position[2] = 5368.79345703125;
            return f;
        }
        var f = WithInactiveYard();
        var session = f.Session(out var store, out var editor);
        Assert(
            session.Edit(MarkerId(SpeedPath), new Placement(new[] { 4494.0, 10, 5384 }, Turn.Yaw(30)), null).Applied
                && session.Edit(GroupId(), new Placement(new[] { 4405.0, 10, 5345 }, Identity), null).Applied
                && session.Edit(GroupId(), new Placement(new[] { 4405.0, 10, 5345 }, Quarter), null).Applied,
            "edits apply"
        );
        var expected = new[] { 4428.79345703125, 10, 5287.78076171875 };
        Assert(
            !f.Yard.Active
                && Near(f.At(f.Yard), expected)
                && SameTurn(f.Yard.Rotation, Quarter)
                && editor.Save() == null,
            "inactive marker orbits and saves"
        );
        var fresh = WithInactiveYard();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && !fresh.Yard.Active
                && Near(fresh.At(fresh.Yard), expected)
                && SameTurn(fresh.Yard.Rotation, Quarter),
            "reload retains inactive orbit"
        );
    }

    static void AMarkerStaysEditableInItsOwnFamily()
    {
        var f = new Fixture();
        var session = f.Session(out _, out _);
        Assert(session.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied, "group moves");
        var at = f.At(f.Yard);
        Assert(
            session.Bind(MarkerId(YardPath), MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))).Applied
                && f.Yard.Segment == "Sjdl"
                && f.Yard.End == "a"
                && f.Yard.Distance == 12
                && Near(f.At(f.Yard), at)
                && Near(f.Root(), Shifted)
                && f.Speed.Distance == 120
                && f.Yard1.Distance == 10,
            "marker rebind leaves group and siblings"
        );
    }

    static void ARailBridgeHoldingAMarkerStaysAGroup()
    {
        var deck = new Node("Deck").Solid();
        var marker = new Node("Speed Sign").With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();
        var root = new Node("Bridge 9", deck, marker).With(
            SceneObjectRules.RendererCuller,
            SceneObjectRules.ConstructionController
        );
        root.ConstructionTargets = new[] { deck };
        var bridge = new Node("World", Node.Scenery(new Node("Town", root)));
        var verdict = SceneObjectRules.Classify(bridge).Single(v => v.Path == "World/Large Scenery/Town/Bridge 9");
        Assert(
            verdict.Disposition == GroupDisposition.Group && verdict.Bridge == BridgeKind.Rail,
            "a rail bridge holding a marker stays a group"
        );
    }

    static void TheGroupsActivityStaysRefused()
    {
        var map = new BaseMapFixture();
        foreach (var path in SignGroups)
            Assert(map.Verdicts.First(v => v.Path == path).HoldsTrackMarkers, path + " holds markers");
        Assert(
            !map.Verdicts.Any(v =>
                v.Disposition == GroupDisposition.Group && v.HoldsTrackMarkers && !SignGroups.Contains(v.Path)
            )
                && map.Verdicts.Any(v => v.Disposition == GroupDisposition.Group && !v.HoldsTrackMarkers)
                && SceneObjectRules.HoldsTrackMarker(
                    new Node("Frame", new Node("Speed Sign").With("Track.TrackMarker").Solid().Family()).Solid()
                )
                && !SceneObjectRules.HoldsTrackMarker(new Node("Post").Solid()),
            "HoldsTrackMarker classification"
        );
        foreach (var active in new[] { false, true })
        {
            var f = new Fixture();
            var result = f
                .Engine.Apply(
                    Doc(
                        Move("activity", Shifted)
                            .Replace(",\"dependsOn\"", ",\"active\":" + (active ? "true" : "false") + ",\"dependsOn\"")
                    )
                )
                .Outcomes["activity"];
            Assert(
                !result.Applied
                    && result.Failure == FailureKind.Refused
                    && Near(f.Root(), Home)
                    && f.Together(Home)
                    && f.Signs.Active
                    && f.Bindings() == Bound
                    && f.World.Mutations == 0
                    && f.Markers.Mutations == 0,
                "activity " + active + " refused"
            );
        }
        var g = new Fixture();
        var session = g.Session(out var store, out _);
        var disable = session.Edit(GroupId(), null, false);
        Assert(
            !disable.Applied
                && disable.Failure == FailureKind.Refused
                && g.Signs.Active
                && g.Bindings() == Bound
                && store.Patch == null,
            "window Disable refused"
        );
        Assert(
            session.Edit(GroupId(), new Placement(Shifted, Identity), null).Applied && g.Signs.Active,
            "move without activity applies"
        );
    }

    static void AMarkerThatFollowsItsTrackStaysOnItsTrackPoint()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        var anchor = FollowAnchor.At(new TrackLocation("Sitz", "a", 0));
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 3920.16, 529, 5015.7 }, Identity);
        Assert(session.Follow(MarkerId(YardPath), anchor).Applied && f.Placed.Contains(f.Yard), "yard limit follows");
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 4420.16, 529, 5015.7 }, Identity);
        Assert(session.ReconcileFollowingAndPads().Single().Value.Applied, "reconciles 500m move");
        var onTrack = f.At(f.Yard);
        var facing = (double[])f.Yard.Rotation.Clone();
        Assert(
            session.Edit(GroupId(), new Placement(Shifted, Quarter), null).Applied
                && Near(f.Root(), Shifted)
                && f.Together(Shifted, 90, f.Yard)
                && Near(f.At(f.Yard), onTrack)
                && SameTurn(f.Yard.Rotation, facing)
                && f.Bindings() == Bound,
            "group moves around track-following yard limit"
        );
        editor.Undo();
        Assert(Near(f.Root(), Home) && f.Together(Home, 0, f.Yard) && Near(f.At(f.Yard), onTrack), "Undo group move");
        editor.Redo();
        Assert(
            f.Together(Shifted, 90, f.Yard) && Near(f.At(f.Yard), onTrack) && editor.Save() == null,
            "Redo and Save"
        );
        var modifications = NotNull(JObject.Parse(NotNull(store.Patch))["modifications"])
            .Children<JProperty>()
            .ToArray();
        foreach (var order in new[] { modifications, modifications.Reverse().ToArray() })
        {
            var fresh = new Fixture();
            fresh.Tracks.Poses["Sitz|a|0"] = f.Tracks.Poses["Sitz|a|0"];
            var reordered = new JObject(
                new JProperty("formatVersion", 1),
                new JProperty("sourceMap", new JObject(new JProperty("mapId", "map"))),
                new JProperty(
                    "modifications",
                    new JObject(order.Select(p => new JProperty(p.Name, p.Value.DeepClone())))
                )
            );
            var reload = fresh.Engine.Apply(reordered.ToString(), "author/pack");
            Assert(
                reload.Error == null
                    && reload.Outcomes.Values.All(o => o.Applied)
                    && fresh.Together(Shifted, 90, fresh.Yard)
                    && Near(fresh.At(fresh.Yard), onTrack)
                    && fresh.Placed.Contains(fresh.Yard),
                "reload in either key order"
            );
        }
        f.Tracks.Poses["Sitz|a|0"] = new TrackPose(new[] { 4430.16, 529, 5015.7 }, Identity);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(f.At(f.Yard), new[] { onTrack[0] + 10, onTrack[1], onTrack[2] })
                && f.Together(Shifted, 90, f.Yard),
            "later track move carries yard limit"
        );
        Assert(
            session.StopFollowing(MarkerId(YardPath)).Applied && !f.Placed.Contains(f.Yard),
            "StopFollowing releases track hold"
        );
        var standing = f.At(f.Yard);
        editor.Undo();
        Assert(f.Placed.Contains(f.Yard) && Near(f.At(f.Yard), standing), "Undo StopFollowing");
    }
}
