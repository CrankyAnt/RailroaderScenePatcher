// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ModObjectMarkerTests
{
    const string Scene = "BushnellWhittier",
        SignPath = "World/Large Scenery/Alarka Signs/Speed Sign",
        PostPath = "World/Mile Posts/T-47";
    const string MarkerComponent = "Track.TrackMarker",
        PostComponent = "Helpers.MilePost";
    const string FirstDraw = "SP_Maaaaaa",
        SecondDraw = "SP_Mbbbbbb",
        ThirdDraw = "SP_Mcccccc";
    static readonly double[] Upright = { 0, 0, 0, 1 };
    static readonly string[] FreeIdOnly = { "Mfree" };
    static readonly BaseMapFixture Map = new BaseMapFixture();

    static BaseMapObject Fixture(string path, FamilyId family)
    {
        var found = Map.Objects.Where(o => o.Listed && o.Path == path).ToArray();
        Assert(
            found.Length == 1 && found[0].FamilyId == family,
            "The base-game map fixture lists " + path + " once as a " + family
        );
        return found[0];
    }

    static Func<int, int> Draws()
    {
        var draw = 0;
        return n => (draw++ / ReplacementMarkerIds.GeneratedDraws) % n;
    }

    sealed class TrackLookup : FakeTrackPoses
    {
        public readonly List<(double[] At, TrackLocation Location)> Tracks = new List<(double[], TrackLocation)>();

        public override TrackLocation? TrackAt(double[] position) =>
            Tracks
                .Where(t => Math.Abs(t.At[0] - position[0]) < 25 && Math.Abs(t.At[2] - position[2]) < 25)
                .Select(t => t.Location)
                .FirstOrDefault();
    }

    sealed class Builder : ModObjectHost
    {
        readonly FakeMarkerWorld world;
        public readonly List<string?> BuiltWith = new List<string?>();
        public readonly List<object> BuiltFrom = new List<object>();
        public readonly Dictionary<FakeMarker, string> Builds = new Dictionary<FakeMarker, string>();
        public readonly List<KeyValuePair<string, FakeMarker>> Loaded = new List<KeyValuePair<string, FakeMarker>>();
        public bool KeepsOrigin;
        public override bool SupportsSources => true;

        public override string? BuildOf(object source) =>
            source is FakeMarker m && Builds.TryGetValue(m, out var build) ? build : null;

        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) =>
            Loaded.Where(p => BuildOf(p.Value) == build).Select(p => new SourceInstance(p.Key, p.Value)).ToArray();

        public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) =>
            Loaded.Select(p => new SourceInstance(p.Key, p.Value)).ToArray();

        public Builder(FakeMarkerWorld world)
        {
            this.world = world;
        }

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (world.Objects.TryGetValue(identity.Path, out var standing) && standing.Count != 0)
                throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeMarker)source;
            BuiltWith.Add(markerId);
            BuiltFrom.Add(source);
            var made = new FakeMarker
            {
                Id = markerId ?? from.Id,
                Segment = from.Segment,
                End = from.End,
                Distance = from.Distance,
                Position = new[] { placement.Position[0] - world.Origin, placement.Position[1], placement.Position[2] },
                Rotation = (double[])placement.Rotation.Clone(),
            };
            world.Objects[identity.Path] = new List<object> { made };
            if (world is FakeMilepostWorld posts)
            {
                var post = posts.Posts[from];
                var cleared =
                    !KeepsOrigin && ModObjects.NotCopied.Any(f => f.Key == PostComponent && f.Value == "origin");
                posts.Posts[made] = new FakeMilepostWorld.Post
                {
                    Prefix = post.Prefix,
                    Origin = post.Origin && !cleared,
                    Mileage = post.Mileage,
                    Text = post.Text,
                    Rendered = post.Rendered,
                };
                posts.Made.Add(made);
                if (from.Follows)
                    world.LoadFollower(made);
                else
                    world.Load(made);
            }
            else
                world.Load(made);
            world.Relative(made);
            return made;
        }

        public override void Remove(object modObject)
        {
            var made = (FakeMarker)modObject;
            world.SetActive(made, false);
            foreach (var pair in world.Objects.Where(p => p.Value.Contains(made)).ToArray())
                world.Objects.Remove(pair.Key);
        }
    }

    sealed class World : IDisposable
    {
        public readonly FakeMarkerWorld Markers;
        public readonly FakeMarker Source,
            Other;
        public readonly TrackLookup Lookup = new TrackLookup();
        public readonly Builder Builder;
        public readonly SceneCapabilities Scene;
        public readonly PatchEngine Engine;
        public readonly bool Milepost;
        public const string TwinPath = "World/Large Scenery/Alarka Signs/Speed Sign (2)",
            Build = "v1:3:speed-sign";
        public readonly FakeMarker Twin;

        public World(bool milepost, bool original = true)
        {
            Milepost = milepost;
            Markers = milepost ? new FakeMilepostWorld() : new FakeMarkerWorld();
            var fixture = milepost ? Fixture(PostPath, FamilyId.Milepost) : Fixture(SignPath, FamilyId.TrackMarker);
            Source = new FakeMarker
            {
                Id = SecondDraw,
                Segment = "Sjdl",
                End = "a",
                Distance = 10,
                Position = new[] { fixture.At[0] - Markers.Origin, 0, fixture.At[1] },
            };
            Other = new FakeMarker
            {
                Id = FirstDraw,
                Segment = "Nnew",
                End = "a",
                Distance = 5,
                Position = new double[] { 60, 1, 2 },
            };
            Twin = new FakeMarker
            {
                Id = "Mtwin",
                Segment = "Sjdl",
                End = "b",
                Distance = 30,
                Position = new double[] { 70, 1, 2 },
            };
            if (original)
                Markers.Objects[Path] = new List<object> { Source };
            Markers.Objects[TwinPath] = new List<object> { Twin };
            Markers.Objects["World/Large Scenery/Alarka Signs/Yard Limit"] = new List<object> { Other };
            if (Markers is FakeMilepostWorld posts)
                foreach (var m in new[] { Source, Twin })
                    posts.Posts[m] = new FakeMilepostWorld.Post
                    {
                        Mileage = 47,
                        Text = "47",
                        Rendered = "47",
                    };
            foreach (var m in (original ? new[] { Source, Other, Twin } : new[] { Other, Twin }))
            {
                Markers.Load(m);
                Markers.Relative(m);
            }
            NotNull(Markers.MapObjects).Add("water-tower-1");
            Scene = new SceneCapabilities(() => Markers.MapIds)
            {
                ModObjectWorld = Builder = new Builder(Markers),
                Tracks = Lookup,
            };
            Scene.Add(
                milepost
                    ? (SceneTargetHandler)
                        new MilepostScene(
                            (FakeMilepostWorld)Markers,
                            ((FakeMilepostWorld)Markers).Milepost,
                            Capability.Unchecked
                        )
                    : new TrackMarkerScene(Markers, Capability.Unchecked)
            );
            Engine = new PatchEngine(Scene);
            if (original)
            {
                Builder.Builds[Source] = Build;
                Builder.Loaded.Add(new KeyValuePair<string, FakeMarker>(Path, Source));
            }
            Builder.Builds[Twin] = Build;
            Builder.Loaded.Add(new KeyValuePair<string, FakeMarker>(TwinPath, Twin));
        }

        public FakeMarker? Standing(TargetIdentity made) =>
            Markers
                .Objects.Where(p => p.Key.EndsWith("/" + ModObjects.NameOf(made.Path), StringComparison.Ordinal))
                .SelectMany(p => p.Value)
                .Cast<FakeMarker>()
                .SingleOrDefault();

        public string Path => Milepost ? PostPath : SignPath;

        public TargetIdentity Id(string path) =>
            new TargetIdentity(
                Scene0,
                path,
                Milepost ? PostComponent : MarkerComponent,
                Milepost ? MilepostScene.Structure : TrackMarkerScene.Structure
            );

        const string Scene0 = ModObjectMarkerTests.Scene;

        public FakeMarker? Copy(TargetIdentity made) =>
            Markers.Objects.TryGetValue(made.Path, out var found) && found.Count == 1 ? (FakeMarker)found[0] : null;

        public string Own(FakeMarker m)
        {
            var own = Markers
                .Registrations(m)
                .Where(r => r.HoldsMarker)
                .Select(r => r.Bucket + "|" + r.ObservedLocation.End + "|" + r.ObservedLocation.Distance)
                .ToArray();
            return own.Length == 0 ? "none" : String.Join(",", own);
        }

        public PatchEditingSession Session(
            out Store store,
            out NativeMapEditor editor,
            string scenePatchFileKey = "author/pack"
        )
        {
            store = new Store();
            editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, scenePatchFileKey);
            editor.Session = session;
            return session;
        }

        public double[] BesideTrack => new[] { Source.Position[0] + Markers.Origin + 300, 0, Source.Position[2] };
        public double[] AwayFromTrack => new[] { Source.Position[0] + Markers.Origin + 900, 0, Source.Position[2] };

        public void LayTrack() => Lookup.Tracks.Add((BesideTrack, new TrackLocation("S9sc", "a", 20)));

        public void Dispose() => Scene.Dispose();
    }

    static JObject Item(PatchEditingSession session, TargetIdentity made) =>
        NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Properties()
            .Select(p => (JObject)p.Value)
            .Single(v => (string?)NotNull(v["target"])["path"] == made.Path);

    internal static void Run()
    {
        foreach (var milepost in new[] { false, true })
        {
            APlacedMarkerHoldsAMarkerIdOfItsOwn(milepost);
            APlacedMarkerTakesAGeneratedIdWithTheSpPrefix(milepost);
            APlacedMarkerBindsToTheTrackTheGameFinds(milepost);
            AMarkerWithoutATrackStaysUnbound(milepost);
            ACopyKeepsItsPlaceWithoutItsTrack(milepost);
            DetachRemovesTheBindingOfACopy(milepost);
            ClearBindingOnAnUnderlyingCopyReturnsToThatModsBinding(milepost);
            SetReplacementMarkerIdChangesTheModObjectsId(milepost);
            AMarkerBuiltFromAnIdenticalInstanceKeepsItsOwnIdAndBinding(milepost);
            EachFeatureInstanceHasAMarkerIdOfItsOwn(milepost);
        }
        ClearBindingIsRefusedOnACopiedPadOnly();
        AMarkerPartIsDuplicatedBesideItsGroup();
        ACopyOfAnOriginMilepostIsNoOrigin();
        AMarkerModObjectNeedsAFreeMarkerIdOfItsOwn();
        AMilepostOfTheMapTakesAReplacementId();
        Console.WriteLine("PASS: mod object markers");
    }

    static void EachFeatureInstanceHasAMarkerIdOfItsOwn(bool milepost)
    {
        foreach (var modObject in new[] { false, true })
        {
            var made = "World/Sign [mod object author:pack mod-object-sign]";
            string Target(string path) =>
                new JObject
                {
                    ["scene"] = Scene,
                    ["path"] = path,
                    ["component"] = milepost ? PostComponent : MarkerComponent,
                    ["structure"] = milepost ? MilepostScene.Structure : TrackMarkerScene.Structure,
                }.ToString(Newtonsoft.Json.Formatting.None);
            string Item(string key, string path, string more) =>
                "\"" + key + "\":{\"target\":" + Target(path) + more + ",\"dependsOn\":[]}";
            string Variant(string key, string path, string features, double x, string segment) =>
                Item(
                    modObject ? "mod-object-sign" + key : "sign" + key,
                    modObject ? made.Replace("World/Sign", path, StringComparison.Ordinal) : path,
                    (modObject ? ",\"source\":" + Target(path) + ",\"markerId\":\"Mcopy\"" : "")
                        + ",\"modFeatures\":["
                        + features
                        + "],\"placement\":"
                        + FixedPlacement(new[] { x, 0, 0 }, "[0,0,0,1]")
                        + ",\"relationships\":{\"trackMarker\":{\"segment\":\""
                        + segment
                        + "\",\"end\":\"a\",\"distance\":20}}"
                );
            (string[] Ids, string[] Tracks) Play(string? declared)
            {
                using var world = new World(milepost);
                var file = Doc(
                    Variant("", world.Path, FeatureInstanceTests.YardItem, 5000, "S9sc"),
                    Variant("-2", world.Path, FeatureInstanceTests.DepotItem, 6000, "Nnew")
                );
                var other = Doc(
                    Item(
                        "other",
                        World.TwinPath,
                        declared == null ? ",\"active\":true" : ",\"markerId\":\"" + declared + "\""
                    )
                );
                var results = new PatchRuntime(world.Engine, new TestDiagnostics(), "1.3.0", "game").ApplyLoaded(
                    new[]
                    {
                        RuntimeRuns
                            .Mod(new PatchSource("author/pack", null, "1.0"), file)
                            .Following(() =>
                                ModFeaturesOn.Of(new[] { FeatureInstanceTests.Yard, FeatureInstanceTests.Depot })
                            ),
                        RuntimeRuns.Mod(new PatchSource("other/pack", null, "1.0"), other),
                    },
                    null
                );
                Assert(
                    results.All(result => NotNull(result.Result).Outcomes.Values.All(outcome => outcome.Applied)),
                    Kind(milepost) + " applies at both places, beside another mod"
                );
                var standing = world
                    .Markers.Objects.Where(pair => pair.Key.StartsWith(world.Path, StringComparison.Ordinal))
                    .Where(pair => pair.Key != World.TwinPath)
                    .SelectMany(pair => pair.Value)
                    .Cast<FakeMarker>()
                    .ToArray();
                var all = world.Markers.Objects.Values.SelectMany(found => found).Cast<FakeMarker>().ToArray();
                Assert(
                    all.Select(marker => marker.Id).Distinct().Count() == all.Length,
                    Kind(milepost) + " has an ID that no other marker in the map has"
                );
                return (standing.Select(marker => marker.Id).ToArray(), standing.Select(world.Own).ToArray());
            }
            var (ids, tracks) = Play(null);
            Assert(
                ids.Length == (modObject ? 3 : 2)
                    && tracks.Contains("S9sc|a|20")
                    && tracks.Contains("Nnew|a|20")
                    && ids.Contains(modObject ? "Mcopy" : SecondDraw),
                Kind(milepost) + " is on the track of each mod feature: " + String.Join(" ", ids.Concat(tracks))
            );
            var generated = ids.Single(id => id.StartsWith("SP_M", StringComparison.Ordinal) && id != SecondDraw);
            Assert(Play(null).Ids.Contains(generated), "The next load gives the instance the same ID");
            Assert(
                !Play(generated).Ids.Contains(generated),
                "An ID that a mod later in the load order declares isn't taken"
            );
        }
    }

    static string Kind(bool milepost) => milepost ? "A milepost" : "A Generic track marker";

    static void APlacedMarkerTakesAGeneratedIdWithTheSpPrefix(bool milepost)
    {
        foreach (var seed in new[] { 1, 2, 3, 17, 404 })
        {
            var world = new World(milepost);
            world.LayTrack();
            var placed = world
                .Session(out _, out _)
                .PlaceModObject(
                    world.Id(world.Path),
                    new Placement(world.BesideTrack, Upright),
                    null,
                    null,
                    new Random(seed).Next
                );
            var id = placed.Applied ? world.Copy(NotNull(placed.Target))?.Id : null;
            Assert(
                id != null && System.Text.RegularExpressions.Regex.IsMatch(id, "^SP_M[a-z0-9]{6}$"),
                Kind(milepost)
                    + " copy with seed "
                    + seed
                    + " takes SP_ and a base-game style code: "
                    + id
                    + placed.Error
            );
        }
    }

    static void APlacedMarkerHoldsAMarkerIdOfItsOwn(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            world.Id(world.Path),
            new Placement(world.BesideTrack, Upright),
            null,
            null,
            Draws()
        );
        Assert(placed.Applied, Kind(milepost) + " placed: " + placed.Error);
        var item = Item(session, NotNull(placed.Target));
        var copy = world.Copy(NotNull(placed.Target));
        Assert(
            (string?)item[ReplacementMarkerIds.Member] == ThirdDraw
                && NotNull(copy).Id == ThirdDraw
                && world.Builder.BuiltWith.SequenceEqual(new[] { ThirdDraw }),
            "Copy holds first free generated ID"
        );
        Assert(
            world.Source.Id == SecondDraw
                && world.Own(world.Source) == "Sjdl|a|10"
                && world.Other.Id == FirstDraw
                && world.Own(world.Other) == "Nnew|a|5",
            "Source and other marker keep IDs and registrations"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(milepost);
        next.LayTrack();
        var result = next.Engine.Apply(NotNull(store.Patch), "author/pack");
        Assert(
            result.Outcomes.Values.Single().Applied
                && next.Copy(NotNull(placed.Target))?.Id == ThirdDraw
                && next.Own(next.Source) == "Sjdl|a|10",
            "Fresh load builds mod object with own ID"
        );
    }

    static void APlacedMarkerBindsToTheTrackTheGameFinds(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out _, out var editor);
        var placed = session.PlaceModObject(
            world.Id(world.Path),
            new Placement(world.BesideTrack, Upright),
            null,
            null,
            Draws()
        );
        var bound = Item(session, NotNull(placed.Target))["relationships"]?["trackMarker"];
        Assert(
            bound != null
                && (string?)bound["segment"] == "S9sc"
                && (string?)bound["end"] == "a"
                && (double)NotNull(bound["distance"]) == 20,
            Kind(milepost) + " binds to track at position"
        );
        var copy = NotNull(world.Copy(NotNull(placed.Target)));
        Assert(
            copy.Segment == "S9sc"
                && world.Own(copy) == "S9sc|a|20"
                && world.Markers.Position(copy)[0] == world.BesideTrack[0]
                && world.Own(world.Source) == "Sjdl|a|10",
            "Copy registers on destination track"
        );
        editor.Undo();
        Assert(
            world.Copy(NotNull(placed.Target)) == null && world.Own(world.Source) == "Sjdl|a|10",
            "Undo removes copy and keeps source registration"
        );
    }

    static void AMarkerWithoutATrackStaysUnbound(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out _, out _);
        var placed = session.PlaceModObject(
            world.Id(world.Path),
            new Placement(world.AwayFromTrack, Upright),
            null,
            null,
            Draws()
        );
        Assert(placed.Applied, Kind(milepost) + " placed away from track: " + placed.Error);
        var item = Item(session, NotNull(placed.Target));
        var copy = world.Copy(NotNull(placed.Target));
        Assert(
            item["relationships"]?["trackMarker"]?["detach"] is { Type: JTokenType.Boolean } detach
                && (bool)detach
                && NotNull(copy).Segment == null
                && world.Own(NotNull(copy)) == "none"
                && NotNull(copy).Id == ThirdDraw
                && world.Own(world.Source) == "Sjdl|a|10",
            "Unbound copy holds no binding or registration"
        );
    }

    static void ACopyKeepsItsPlaceWithoutItsTrack(bool milepost)
    {
        var repairs = new (string Name, bool Follows, Func<PatchEditingSession, TargetIdentity, Outcome> Repair)[]
        {
            ("other track", false, (s, id) => s.Bind(id, MarkerBinding.At(new TrackLocation("Nnew", "a", 40)))),
            ("Detach", false, (s, id) => s.Bind(id, MarkerBinding.Detached)),
            ("Follow other track", true, (s, id) => s.Follow(id, FollowAnchor.At(new TrackLocation("Nnew", "a", 40)))),
            ("Stop", true, (s, id) => s.StopFollowing(id)),
            ("other track while following", true, (s, id) =>
                s.Bind(id, MarkerBinding.At(new TrackLocation("Nnew", "a", 40)))
            ),
            ("Detach while following", true, (s, id) => s.Bind(id, MarkerBinding.Detached)),
        };
        foreach (var length in new double?[] { null, 10 })
        foreach (var (name, follows, repair) in repairs)
        {
            var when = Kind(milepost) + (length == null ? ", track gone, " : ", track too short, ") + name;
            var maker = new World(milepost);
            maker.LayTrack();
            maker.Lookup.DefaultPose = new TrackPose(new double[] { 5, 0, 5 }, Upright);
            var making = maker.Session(out var store, out var editor);
            var id = NotNull(
                making
                    .PlaceModObject(
                        maker.Id(maker.Path),
                        new Placement(maker.BesideTrack, Upright),
                        null,
                        null,
                        Draws()
                    )
                    .Target
            );
            if (follows)
                Assert(making.Follow(id, FollowAnchor.At(new TrackLocation("S9sc", "a", 20))).Applied, when);
            Assert(editor.Save() == null, when + " saves");

            var world = new World(milepost);
            world.Lookup.DefaultPose = maker.Lookup.DefaultPose;
            world.Lookup.Lengths = world.Markers.SegmentLengths;
            world.Markers.Segments["S9sc"] = length == null ? new List<double>() : new List<double> { length.Value };
            var lost = world.Markers.Segments["S9sc"];
            for (var load = 0; load < 3; load++)
            {
                if (load != 0)
                    world.Engine.Reenter();
                var outcome = world.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.Single();
                Assert(outcome.Applied, when + ", load " + load + ": " + outcome.Error);
                if (load != 1)
                    continue;
                var waiting = world.Session(out _, out _);
                world.Markers.Segments["S9sc"] = new List<double> { 300 };
                Assert(waiting.HasTrackUpdates, when + ": the copy waits for its track after a reload");
                _ = waiting.ReconcileFollowingAndPads();
                var own = world.Own(NotNull(world.Copy(id)));
                Assert(own == "S9sc|a|20", when + ", the track is back after a reload: " + own);
                world.Markers.Segments["S9sc"] = lost;
            }
            var copy = NotNull(world.Copy(id));
            void Stands(string step, string segment, string own) =>
                Assert(
                    ReferenceEquals(world.Copy(id), copy)
                        && world.Markers.Position(copy).SequenceEqual(maker.BesideTrack)
                        && (copy.Segment ?? "") == segment
                        && world.Own(copy) == own,
                    when + ", " + step + ": " + copy.Segment + ", " + world.Own(copy)
                );
            Stands("loaded", "S9sc", "none");
            Assert(world.Builder.BuiltFrom.Count == 1, when + " is built once");
            var next = new Store { Patch = store.Patch, Info = store.Info };
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(world.Engine, history, next, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            var repaired = repair(session, id);
            Assert(repaired.Applied, when + ": " + repaired.Error);
            var bound = name.StartsWith("other track", StringComparison.Ordinal);
            var detached = name.StartsWith("Detach", StringComparison.Ordinal);
            Stands(
                "repaired",
                bound ? "Nnew"
                    : detached ? ""
                    : "S9sc",
                bound ? "Nnew|a|40" : "none"
            );
            history.Undo();
            Stands("Undo", "S9sc", "none");
            Assert(session.Remove(id).Applied && world.Copy(id) == null, when + " is removed");
            history.Undo();
            copy = NotNull(world.Copy(id));
            Stands("Undo of the removal", "S9sc", "none");
            Assert(session.IncompleteOperation == null, when + ", Undo: " + session.IncompleteOperation);
        }
    }

    static void DetachRemovesTheBindingOfACopy(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out var store, out _);
        var made = NotNull(
            session
                .PlaceModObject(world.Id(world.Path), new Placement(world.BesideTrack, Upright), null, null, Draws())
                .Target
        );
        var refusal = session.ClearBindingRefusal(made);
        Assert(
            refusal?.Code == RefusalCode.AddedMarkerBinding,
            Kind(milepost) + " copy can't clear its binding: " + refusal
        );
        var detached = session.Bind(made, MarkerBinding.Detached);
        var copy = NotNull(world.Copy(made));
        Assert(
            detached.Applied
                && copy.Segment == null
                && world.Own(copy) == "none"
                && session.ClearBindingRefusal(made) != null,
            Kind(milepost) + " copy loses its binding: " + detached.Error
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(milepost);
        next.LayTrack();
        var outcome = next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.Single();
        copy = NotNull(next.Copy(made));
        Assert(
            outcome.Applied && copy.Segment == null,
            Kind(milepost) + " copy stays detached after a reload: " + outcome.Error
        );
        Assert(session.Bind(world.Id(world.Path), MarkerBinding.Detached).Applied, "Detach the original");
        Assert(session.ClearBindingRefusal(world.Id(world.Path)) == null, "The original can clear its binding");
    }

    static void ClearBindingOnAnUnderlyingCopyReturnsToThatModsBinding(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out var store, out _, LayeredMap.Underlying);
        var made = NotNull(
            session
                .PlaceModObject(world.Id(world.Path), new Placement(world.BesideTrack, Upright), null, null, Draws())
                .Target
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(milepost);
        next.LayTrack();
        var map = new LayeredMap(next.Scene, NotNull(store.Patch), Doc());
        var copy = NotNull(next.Copy(made));
        Assert(
            copy.Segment == "S9sc" && map.Session.ClearBindingRefusal(made)?.Code == RefusalCode.NoBindingToClear,
            "No binding to clear yet"
        );
        Assert(map.Session.Bind(made, MarkerBinding.Detached).Applied, "Detach an underlying mod's copy");
        Assert(copy.Segment == null && map.Session.ClearBindingRefusal(made) == null, "The binding can be cleared");
        Assert(
            map.Session.Bind(made, null).Applied && next.Own(copy) == "S9sc|a|20" && map.Entries.Count == 0,
            Kind(milepost) + " copy returns to the underlying mod's binding: " + next.Own(copy)
        );
    }

    static void ClearBindingIsRefusedOnACopiedPadOnly()
    {
        var root = ModObjects.Path("World/Pad", "author/pack", "copy");
        foreach (var (path, source, refused) in new[] { (root, true, true), (root + "/Pad", false, false) })
        {
            var pad = new TargetIdentity(Scene, path, MarkerComponent, CrossingPadScene.Structure);
            var map = new LayeredMap(
                UnderlyingModTests.PadWorld().Scene,
                null,
                Doc(
                    "\"m\":{\"target\":"
                        + LayeredMap.TargetJson(pad)
                        + (source ? ",\"source\":{}" : "")
                        + ",\"relationships\":{\"trackMarker\":{\"segment\":\"S9sc\",\"end\":\"a\",\"distance\":5}}"
                        + ",\"dependsOn\":[]}"
                )
            );
            var refusal = map.Session.ClearBindingRefusal(pad);
            Assert(
                refusal?.Code == (refused ? RefusalCode.AddedPadBinding : null),
                "Clear binding on the pad " + path + ": " + refusal
            );
        }
    }

    static void SetReplacementMarkerIdChangesTheModObjectsId(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out var store, out var editor);
        var placed = session.PlaceModObject(
            world.Id(world.Path),
            new Placement(world.BesideTrack, Upright),
            null,
            null,
            Draws()
        );
        var copy = world.Copy(NotNull(placed.Target));
        var set = session.SetMarkerId(NotNull(placed.Target), "Mnew1", null);
        Assert(
            set.Applied
                && NotNull(copy).Id == "Mnew1"
                && world.Own(NotNull(copy)) == "S9sc|a|20"
                && (string?)Item(session, NotNull(placed.Target))[ReplacementMarkerIds.Member] == "Mnew1",
            "Marker takes replacement ID and moves registration"
        );
        Assert(
            world.Own(world.Source) == "Sjdl|a|10" && world.Markers.Registrations(NotNull(copy)).Count == 1,
            "Source keeps registration and old ID is released"
        );
        foreach (var taken in new[] { FirstDraw, SecondDraw, "water-tower-1" })
        {
            var refused = session.SetMarkerId(NotNull(placed.Target), taken, null);
            Assert(
                !refused.Applied
                    && refused.Failure == FailureKind.Refused
                    && NotNull(refused.Error).Contains(taken)
                    && NotNull(copy).Id == "Mnew1",
                "Used ID refused: " + taken
            );
        }
        var cleared = session.SetMarkerId(NotNull(placed.Target), null, null);
        Assert(
            !cleared.Applied
                && cleared.Error == ModObjects.KeepsMarkerId
                && cleared.Failure == FailureKind.Refused
                && NotNull(copy).Id == "Mnew1",
            "Clearing marker ID refused"
        );
        editor.Undo();
        Assert(
            NotNull(copy).Id == ThirdDraw
                && world.Own(NotNull(copy)) == "S9sc|a|20"
                && (string?)Item(session, NotNull(placed.Target))[ReplacementMarkerIds.Member] == ThirdDraw,
            "Undo restores previous ID"
        );
        editor.Redo();
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(milepost);
        next.LayTrack();
        Assert(
            next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.Single().Applied
                && NotNull(next.Copy(NotNull(placed.Target))).Id == "Mnew1",
            "Fresh load uses updated ID"
        );
    }

    static void AMarkerModObjectNeedsAFreeMarkerIdOfItsOwn()
    {
        string MarkerDoc(string? id)
        {
            var made = ModObjects.Path(SignPath, "author/pack", "mod-object-sign");
            var target =
                "{\"scene\":\""
                + Scene
                + "\",\"path\":\"PATH\",\"component\":\""
                + MarkerComponent
                + "\",\"structure\":\""
                + TrackMarkerScene.Structure
                + "\"}";
            return Doc(
                "\"mod-object-sign\":{\"target\":"
                    + target.Replace("PATH", made)
                    + ",\"source\":"
                    + target.Replace("PATH", SignPath)
                    + (id == null ? "" : ",\"markerId\":\"" + id + "\"")
                    + ",\"placement\":"
                    + FixedPlacement(new[] { 1300.0, 0, 1177 }, "[0,0,0,1]")
                    + ",\"dependsOn\":[]}"
            );
        }
        foreach (
            var (id, reason) in new[]
            {
                ((string?)null, ModObjects.NeedsMarkerId),
                (SecondDraw, ReplacementMarkerIds.UsedBy(SecondDraw, new MarkerIdUser(SignPath)).Text),
                (
                    FirstDraw,
                    ReplacementMarkerIds
                        .UsedBy(FirstDraw, new MarkerIdUser("World/Large Scenery/Alarka Signs/Yard Limit"))
                        .Text
                ),
            }
        )
        {
            var world = new World(false);
            var outcome = world.Engine.Apply(MarkerDoc(id), "author/pack").Outcomes["mod-object-sign"];
            Assert(
                !outcome.Applied
                    && outcome.Error == reason
                    && outcome.Failure == FailureKind.Refused
                    && world.Builder.BuiltWith.Count == 0,
                "Marker ID " + (id ?? "none") + " fails before build"
            );
            Assert(world.Own(world.Source) == "Sjdl|a|10", "The source keeps its registration");
        }
        var free = new World(false);
        var applied = free.Engine.Apply(MarkerDoc("Mfree"), "author/pack").Outcomes["mod-object-sign"];
        Assert(
            applied.Applied && free.Builder.BuiltWith.SequenceEqual(FreeIdOnly),
            "A free id of its own builds it: " + applied.Error
        );
    }

    static void AMilepostOfTheMapTakesAReplacementId()
    {
        var world = new World(true);
        var session = world.Session(out _, out _);
        world.Markers.UnregisterOwn(world.Other);
        world.Other.Id = world.Source.Id;
        world.Markers.Register(world.Other);
        var repair = session.SetMarkerId(world.Id(PostPath), "Mnew1", null);
        Assert(
            repair.Applied
                && world.Source.Id == "Mnew1"
                && world.Other.Id == SecondDraw
                && world.Markers.Registrations(world.Other).Any(r => r.HoldsMarker),
            "Milepost repair preserves other holder"
        );
    }

    static void AMarkerBuiltFromAnIdenticalInstanceKeepsItsOwnIdAndBinding(bool milepost)
    {
        var world = new World(milepost);
        world.LayTrack();
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            world.Id(world.Path),
            new Placement(world.BesideTrack, Upright),
            null,
            null,
            Draws()
        );
        var item = Item(session, NotNull(placed.Target));
        Assert(
            placed.Applied && (string?)NotNull(item["source"])["build"] == World.Build,
            Kind(milepost) + " placed with source build"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(milepost, original: false);
        next.LayTrack();
        var key = item.Parent is JProperty owner
            ? owner.Name
            : NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Cast<JProperty>().Single().Name;
        var outcome = next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes[key];
        var copy = next.Standing(NotNull(placed.Target));
        Assert(
            outcome.Applied && next.Builder.BuiltFrom.SequenceEqual(new object[] { next.Twin }) && copy != null,
            "Built from identical instance without original"
        );
        Assert(
            NotNull(copy).Id == ThirdDraw
                && next.Builder.BuiltWith.SequenceEqual(new[] { ThirdDraw })
                && NotNull(copy).Segment == "S9sc"
                && next.Own(NotNull(copy)) == "S9sc|a|20",
            "Keeps own marker ID and binding"
        );
        Assert(
            next.Twin.Id == "Mtwin" && next.Own(next.Twin) == "Sjdl|b|30",
            "Identical instance keeps ID and registration"
        );
        var taken = new World(milepost, original: false);
        taken.LayTrack();
        var refused = taken
            .Engine.Apply(NotNull(store.Patch).Replace("\"" + ThirdDraw + "\"", "\"Mtwin\""), "author/pack")
            .Outcomes[key];
        Assert(
            !refused.Applied
                && refused.Error == ReplacementMarkerIds.UsedBy("Mtwin", new MarkerIdUser(World.TwinPath)).Text
                && taken.Builder.BuiltWith.Count == 0
                && taken.Own(taken.Twin) == "Sjdl|b|30",
            "Instance's own ID is refused before build"
        );
    }

    static void AMarkerPartIsDuplicatedBesideItsGroup()
    {
        const string Group = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)",
            Whistle = Group + "/Whistle Sign E";
        var fixture = Fixture(Whistle, FamilyId.TrackMarker);
        var world = new World(false);
        world.LayTrack();
        var sign = new FakeMarker
        {
            Id = "Mwhis",
            Segment = "Sjdl",
            End = "b",
            Distance = 60,
            Position = new[] { fixture.At[0] - world.Markers.Origin, 0, fixture.At[1] },
        };
        world.Markers.Objects[Whistle] = new List<object> { sign };
        world.Markers.Load(sign);
        world.Markers.Relative(sign);
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            world.Id(Whistle),
            new Placement(world.BesideTrack, Upright),
            null,
            Group,
            Draws()
        );
        Assert(
            placed.Applied
                && ModObjects.ParentOf(NotNull(placed.Target).Path) == "World/Large Scenery/Alarka Jct"
                && ModObjects
                    .NameOf(NotNull(placed.Target).Path)
                    .StartsWith("Whistle Sign E [mod object ", StringComparison.Ordinal),
            "Whistle sign copy stands beside group"
        );
        var copy = world.Copy(NotNull(placed.Target));
        var item = Item(session, NotNull(placed.Target));
        Assert(
            copy != null
                && copy.Id == ThirdDraw
                && (string?)item[ReplacementMarkerIds.Member] == ThirdDraw
                && copy.Segment == "S9sc"
                && world.Own(copy) == "S9sc|a|20"
                && (string?)NotNull(NotNull(item["relationships"])["trackMarker"])["segment"] == "S9sc",
            "Copy holds own ID and track binding"
        );
        Assert(
            sign.Id == "Mwhis" && world.Own(sign) == "Sjdl|b|60" && world.Markers.Objects[Whistle].Single() == sign,
            "Whistle sign keeps ID, registration and group"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World(false);
        next.LayTrack();
        var twin = new FakeMarker
        {
            Id = "Mwhis",
            Segment = "Sjdl",
            End = "b",
            Distance = 60,
        };
        next.Markers.Objects[Whistle] = new List<object> { twin };
        next.Markers.Load(twin);
        next.Markers.Relative(twin);
        Assert(
            next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && next.Copy(NotNull(placed.Target))?.Id == ThirdDraw
                && next.Own(twin) == "Sjdl|b|60",
            "Fresh load builds copy beside group with own ID"
        );
    }

    static void ACopyOfAnOriginMilepostIsNoOrigin()
    {
        foreach (var keeps in new[] { false, true })
        {
            var world = new World(true);
            world.LayTrack();
            var posts = (FakeMilepostWorld)world.Markers;
            posts.Posts[world.Source].Origin = true;
            posts.OriginCache["T"] = world.Source;
            world.Builder.KeepsOrigin = keeps;
            var session = world.Session(out _, out _);
            var placed = session.PlaceModObject(
                world.Id(PostPath),
                new Placement(world.BesideTrack, Upright),
                null,
                null,
                Draws()
            );
            Assert(
                posts.Posts[world.Source].Origin
                    && posts.OriginCache["T"] == world.Source
                    && world.Own(world.Source) == "Sjdl|a|10",
                "Source stays prefix origin"
            );
            if (!keeps)
            {
                var copy = world.Copy(NotNull(placed.Target));
                Assert(
                    placed.Applied && copy != null && !posts.Posts[copy].Origin,
                    "Copy of origin milepost is no origin"
                );
            }
            else
            {
                Assert(
                    !placed.Applied
                        && placed.Error == MilepostScene.ModObjectOrigin
                        && world.Copy(placed.Target ?? world.Id(PostPath + " none")) == null
                        && !posts.Made.Any(m => world.Markers.Objects.Values.Any(v => v.Contains(m))),
                    "Origin copy is refused and removed"
                );
            }
        }
    }
}
