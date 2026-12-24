// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class TrackLocationTests
{
    const double Length = 100;
    static readonly double[] Upright = { 0, 0, 0, 1 };

    sealed class Map(SceneTargetHandler scene, TargetIdentity target)
    {
        internal readonly SceneTargetHandler Scene = scene;
        internal readonly TargetIdentity Target = target;
        internal required Func<TrackLocation, string> Value;
        internal required Func<PatchEditingSession, TrackLocation, Outcome> Set;
        internal required Func<string> Read;
        internal required Func<PatchEditingSession, Outcome> SetOther;
        internal FakeMarkerWorld? World;
        internal FakeMarker? Marker;
        internal Dictionary<string, List<double>>? Segments;

        internal string Entry(TrackLocation location) =>
            Doc("\"m\":{\"target\":" + LayeredMap.TargetJson(Target) + "," + Value(location) + ",\"dependsOn\":[]}");
    }

    static readonly (string Name, Func<Map> Create)[] Settings =
    {
        ("sign binding", Sign),
        ("milepost binding", Milepost),
        ("crossing pad binding", Pad),
        ("starter track location", Starter),
        ("detection span", () => Detection(false)),
        ("detection addition", () => Detection(true)),
        ("follow anchor", Follow),
    };

    static string Json(TrackLocation location) =>
        new JObject
        {
            ["segment"] = location.Segment,
            ["end"] = location.End,
            ["distance"] = location.Distance,
        }.ToString(Newtonsoft.Json.Formatting.None);

    static string Binding(TrackLocation location) => "\"relationships\":{\"trackMarker\":" + Json(location) + "}";

    static string Text(string? segment, string? end, double distance) =>
        segment + "/" + end + "/" + distance.ToString("R", CultureInfo.InvariantCulture);

    static void AddSegments(Dictionary<string, List<double>> segments)
    {
        segments["Srule"] = new List<double> { Length };
        segments["Stwice"] = new List<double> { Length, Length };
        segments["Sspare"] = new List<double> { Length };
    }

    static Map Bound(FakeMarkerWorld world, SceneTargetHandler scene, TargetIdentity target, FakeMarker marker) =>
        new Map(scene, target)
        {
            World = world,
            Marker = marker,
            Segments = world.Segments,
            Value = Binding,
            Set = (session, at) => session.Bind(target, MarkerBinding.At(at)),
            Read = () => Text(marker.Segment, marker.End, marker.Distance),
            SetOther = session => session.Edit(target, null, false),
        };

    static Map Sign()
    {
        var (world, marker, scene) = UnderlyingModTests.MarkerWorld();
        AddSegments(world.Segments);
        return Bound(
            world,
            scene,
            new TargetIdentity("s", "marker", "Track.TrackMarker", TrackMarkerScene.Structure),
            marker
        );
    }

    static Map Milepost()
    {
        var (world, post, _, scene) = MilepostTests.Setup();
        AddSegments(world.Segments);
        return Bound(
            world,
            scene,
            new TargetIdentity("s", MilepostTests.T46, "Helpers.MilePost", MilepostScene.Structure),
            post
        );
    }

    static Map Pad()
    {
        var (world, pad, scene) = UnderlyingModTests.PadWorld();
        AddSegments(world.Segments);
        return Bound(
            world,
            scene,
            new TargetIdentity("s", "pad", "Track.TrackMarker", CrossingPadScene.Structure),
            pad
        );
    }

    static Map Starter()
    {
        var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
        world.Line("Sbefore", 1900, 100);
        world.Line("Srule", 2000, Length);
        world.Line("Safter", 2100, 100);
        world.Line("Sspare", 5000, Length);
        world.Segments["Stwice"] = new List<double> { Length, Length };
        world.Starts["Stwice"] = 3000;
        var target = new TargetIdentity(
            "level4",
            world.Objects.Single(pair => pair.Value.Contains(hopper)).Key,
            "Track.TrackMarker",
            StarterPlacementScene.Structure
        );
        return new Map(scene, target)
        {
            World = world,
            Marker = hopper,
            Segments = world.Segments,
            Value = at => "\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":" + Json(at) + "}",
            Set = (session, at) => session.PlaceStarter(target, at),
            Read = () => Text(hopper.Segment, hopper.End, hopper.Distance),
            SetOther = session => session.SetStarterWreck(target, true),
        };
    }

    static Map Detection(bool addition)
    {
        var fixture = new CoverageKit.Fixture();
        AddSegments(fixture.World.Segments);
        static SpanRange[] Ranges(TrackLocation at)
        {
            TrackLocation On(double distance) => new TrackLocation("Srule", "a", distance);
            return new[] { new SpanRange(On(60), at), new SpanRange(On(40), On(60)), new SpanRange(On(40), On(20)) };
        }
        static string Circuit(TrackLocation at) =>
            "{"
            + String.Join(
                ",",
                Ranges(at)
                    .Select(
                        (range, i) =>
                            "\""
                            + CircuitCoverage.Roles[i]
                            + "\":{\"from\":"
                            + Json(range.From)
                            + ",\"to\":"
                            + Json(range.To)
                            + "}"
                    )
            )
            + "}";
        return new Map(fixture.Scene, CoverageKit.Crossing)
        {
            Value = at =>
                "\"relationships\":{\"crossingCoverage\":{"
                + (addition ? "\"additions\":{\"extra\":" : "\"circuits\":{\"Pipr\":")
                + Circuit(at)
                + "}}}",
            Set = (session, at) =>
            {
                var ranges = Ranges(at);
                return addition
                    ? session.AddDetection(
                        CoverageKit.Crossing,
                        "extra",
                        CircuitCoverage.Added(ranges[0], ranges[1], ranges[2])
                    )
                    : session.Cover(
                        CoverageKit.Crossing,
                        "Pipr",
                        CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2])
                    );
            },
            Read = () =>
            {
                var circuits = fixture.Crossing.Circuits;
                var end = (addition ? circuits[circuits.Count - 1] : circuits[0]).Spans[0].Range.To;
                return Text(end.Segment, end.End, end.Distance);
            },
            SetOther = session => session.Cover(CoverageKit.Crossing, "P6id", CoverageKit.Selected()),
        };
    }

    static Map Follow()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        AddSegments(scene.Lengths);
        scene.PoseAt = anchor =>
            anchor.Location is { Segment: "Srule" or "Sspare" } at
                ? new TrackPose(new[] { at.End == "a" ? at.Distance : Length - at.Distance, 0, 0 }, Upright)
                : null;
        var target = new TargetIdentity("s", "p", "c");
        return new Map(scene, target)
        {
            Segments = scene.Lengths,
            Value = at =>
                "\"placement\":{\"mode\":\"following\",\"anchor\":{\"type\":\"track\","
                + Json(at).TrimStart('{')
                + ",\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}",
            Set = (session, at) => session.Follow(target, FollowAnchor.At(at)),
            Read = () => scene.LastAnchor?.Location is { } at ? Text(at.Segment, at.End, at.Distance) : "x " + box.X,
            SetOther = session => session.Edit(target, null, false),
        };
    }

    public static void Run()
    {
        OneRuleDecidesForEverySetting();
        ALocationJustOutsideKeepsItsStoredValue();
        AMissingNodeIsRefused();
        ABindingThatTheGameRejectsIsWrittenAgain();
        APadEditedJustPastTheOtherEndLoadsAgain();
        ABindingOffTheTrackIsRepairedAtOnce();
        UndoOfARepairGivesBackTheFault();
        UndoOfARepairLeavesAnotherMarkerWithTheSameId();
        AFileVersionReplacesARestoredFault();
        AMarkerEditedOffTheTrackStaysEditableWhenTheTrackReturns();
        Console.WriteLine("PASS: track locations");
    }

    static IEnumerable<(string Name, TrackLocation At, double? InGame)> Cases()
    {
        foreach (var end in new[] { "a", "b" })
        {
            yield return ("the start", new TrackLocation("Srule", end, 0), 0);
            yield return ("the end", new TrackLocation("Srule", end, Length), Length);
            yield return ("1 mm before the start", new TrackLocation("Srule", end, -0.001), 0);
            yield return ("1 mm past the end", new TrackLocation("Srule", end, Length + 0.001), Length);
            yield return ("2 mm before the start", new TrackLocation("Srule", end, -0.002), null);
            yield return ("2 mm past the end", new TrackLocation("Srule", end, Length + 0.002), null);
        }
        yield return ("a missing segment", new TrackLocation("Sgone", "a", 10), null);
        yield return ("a segment that exists twice", new TrackLocation("Stwice", "a", 10), null);
    }

    static void OneRuleDecidesForEverySetting()
    {
        foreach (var (setting, create) in Settings)
        foreach (var (name, at, inGame) in Cases())
        {
            var pad = setting == "crossing pad binding" && at.End == "b" && inGame != null;
            var expected =
                inGame is not double distance ? null
                : pad ? Text(at.Segment, "a", Length - distance)
                : Text(at.Segment, at.End, distance);
            var when = setting + ", " + name + ", end " + at.End;

            var loaded = create();
            var before = loaded.Read();
            var outcome = new PatchEngine(loaded.Scene).Apply(loaded.Entry(at)).Outcomes["m"];
            Assert(outcome.Applied == (expected != null), when + ", from a file: " + outcome.Error);
            Assert(
                expected == null
                    ? loaded.Read() == before && outcome.Failure == FailureKind.Refused
                    : loaded.Read() == expected,
                when + ", from a file: " + loaded.Read() + ", " + outcome.Error
            );

            var edited = create();
            var map = new LayeredMap(edited.Scene, null, Doc());
            before = edited.Read();
            var edit = edited.Set(map.Session, at);
            Assert(edit.Applied == (expected != null), when + ", from an edit: " + edit.Error);
            Assert(
                expected == null
                    ? map.Entries.Count == 0
                        && !map.MapEditor.CanUndo
                        && edited.Read() == before
                        && edit.Failure == FailureKind.Refused
                    : edited.Read() == expected,
                when + ", from an edit: " + edited.Read() + ", " + edit.Error
            );
        }
    }

    static void ALocationJustOutsideKeepsItsStoredValue()
    {
        foreach (var (setting, create) in Settings)
        foreach (var distance in new[] { -0.0007, Length + 0.0007 })
        foreach (var fromFile in new[] { true, false })
        {
            var scene = create();
            var at = new TrackLocation("Srule", "a", distance);
            var map = new LayeredMap(scene.Scene, null, fromFile ? scene.Entry(at) : Doc());
            var when = setting + " at " + distance + (fromFile ? " from a file" : " from an edit");
            if (!fromFile)
                Assert(scene.Set(map.Session, at).Applied, when + " applies");
            var inGame = Text("Srule", "a", distance < 0 ? 0 : Length);
            var literal = distance.ToString("R", CultureInfo.InvariantCulture);
            void Kept(string step)
            {
                Assert(
                    map.Session.ScenePatchFileText?.Contains("\"distance\": " + literal) == true,
                    when + " keeps its stored value " + step + ": " + map.Session.ScenePatchFileText
                );
                Assert(scene.Read() == inGame, when + " gives the game the end " + step + ": " + scene.Read());
                Assert(map.Session.NotApplied(scene.Target) == null, when + " stays applied " + step);
                Assert(map.Session.ReconcileFollowingAndPads().Count == 0, when + " counts as unchanged " + step);
            }
            Kept("at first");
            Assert(!fromFile || !map.Session.IsDirty(false), when + " leaves nothing to save");
            var other = scene.SetOther(map.Session);
            Assert(other.Applied, when + ", another setting: " + other.Error);
            Kept("after an edit of another setting");
            map.MapEditor.Undo();
            Kept("after Undo");
            map.MapEditor.Redo();
            Kept("after Redo");
            Assert(map.MapEditor.Save() == null, when + " saves");
            Assert(map.Store.Patch?.Contains(literal) == true, when + " is saved with its stored value");
            map.Repeat();
            Kept("after a reload");
            Assert(!map.Session.IsDirty(false), when + " leaves nothing to save after a reload");
            Assert(map.Session.Recheck(scene.Target).Applied, when + " passes Recheck");
        }
    }

    static void AMissingNodeIsRefused()
    {
        foreach (var exists in new[] { true, false })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var target = new TargetIdentity("s", "p", "c");
            var map = new LayeredMap(scene, null, Doc());
            var outcome = map.Session.Follow(target, FollowAnchor.Endpoint(exists ? "N1" : "Ngone"));
            Assert(
                outcome.Applied == exists
                    && map.Entries.Count == (exists ? 1 : 0)
                    && box.X == 1
                    && (exists || outcome.Failure == FailureKind.Refused),
                "Following a track node that exists: " + exists + ", " + outcome.Error
            );
        }
    }

    static void ABindingThatTheGameRejectsIsWrittenAgain()
    {
        var (world, marker, scene) = UnderlyingModTests.MarkerWorld();
        AddSegments(world.Segments);
        (marker.Segment, marker.Distance) = ("Srule", Length + 0.0005);
        world.Unregister(marker);
        marker.CachedGroup = null;
        var map = new LayeredMap(scene, null, Doc());
        var target = new TargetIdentity("s", "marker", "Track.TrackMarker", TrackMarkerScene.Structure);
        var outcome = map.Session.Bind(target, MarkerBinding.At(new TrackLocation("Srule", "a", Length)));
        Assert(
            outcome.Applied && marker.Distance == Length && world.Registrations(marker).Count == 1,
            "A binding just past the game's margin is replaced: " + marker.Distance + ", " + outcome.Error
        );
    }

    static void APadEditedJustPastTheOtherEndLoadsAgain()
    {
        var (world, pad, scene) = UnderlyingModTests.PadWorld();
        AddSegments(world.Segments);
        var target = new TargetIdentity("s", "pad", "Track.TrackMarker", CrossingPadScene.Structure);
        foreach (
            var (length, distance, inGame) in new[]
            {
                (Length, Length + 0.0007, 0),
                (100.0006, 100.0015, 0),
                (100.0006, -0.0009, 100.0006),
                (100.0014, -0.001, 100.0014),
            }
        )
        {
            var when = "A pad at " + distance + " of " + length;
            world.Segments["Srule"] = new List<double> { length };
            var map = new LayeredMap(scene, null, Doc());
            var outcome = map.Session.Bind(target, MarkerBinding.At(new TrackLocation("Srule", "b", distance)));
            Assert(outcome.Applied && pad.Distance == inGame, when + ": " + pad.Distance + ", " + outcome.Error);
            Assert(map.MapEditor.Save() == null, when + " saves");
            map.Repeat();
            Assert(
                map.Session.NotApplied(target) == null && pad.Segment == "Srule" && pad.Distance == inGame,
                when + " loads again: " + map.Session.NotApplied(target)?.Reason + ", " + map.Store.Patch
            );
            Assert(map.Session.Remove(target).Applied, when + " is removed");
        }
    }

    static readonly (string Name, Action<Dictionary<string, List<double>>> Apply)[] TrackEdits =
    {
        ("segment removed", segments => segments.Remove("Srule")),
        ("segment 50 m shorter", segments => segments["Srule"] = new List<double> { Length - 50 }),
        ("segment 5 mm shorter", segments => segments["Srule"] = new List<double> { Length - 0.005 }),
        ("segment 0.5 mm shorter", segments => segments["Srule"] = new List<double> { Length - 0.0005 }),
    };

    static void BindInMap(FakeMarkerWorld world, FakeMarker marker)
    {
        world.Unregister(marker);
        (marker.Segment, marker.End, marker.Distance) = ("Srule", "a", Length);
        world.Load(marker);
        (world as FakePadWorld)?.Generate(marker);
    }

    static void AMarkerEditedOffTheTrackStaysEditableWhenTheTrackReturns()
    {
        foreach (var (edit, apply) in TrackEdits)
        {
            var fixture = Sign();
            var world = NotNull(fixture.World);
            var marker = NotNull(fixture.Marker);
            BindInMap(world, marker);
            var map = new LayeredMap(fixture.Scene, null, Doc());
            var target = fixture.Target;
            apply(world.Segments);
            var moved = map.Session.Edit(target, new Placement(new[] { 40.0, 1, 2 }, Upright), null);
            Assert(moved.Applied && world.Registrations(marker).Count == 0, edit + ", move: " + moved.Error);
            AddSegments(world.Segments);
            var bound = map.Session.Bind(target, MarkerBinding.At(new TrackLocation("Srule", "a", 40)));
            Assert(
                bound.Applied && world.Registrations(marker).Count == 1 && marker.Distance == 40,
                edit + ", then put back: " + bound.Error
            );
        }
    }

    static void ABindingOffTheTrackIsRepairedAtOnce()
    {
        const string onTrack =
            "\"relationships\":{\"trackMarker\":{\"segment\":\"Srule\",\"end\":\"a\",\"distance\":100}}";
        foreach (var (name, create) in new[] { ("sign", (Func<Map>)Sign), ("milepost", Milepost), ("pad", Pad) })
        foreach (var (edit, apply) in TrackEdits)
        foreach (var bound in new[] { true, false })
        foreach (var repair in new[] { "bind", "Detach", "Remove modification", "disable" })
        {
            if (
                repair == "Detach" && name == "pad"
                || (repair == "Remove modification" ? !bound : repair == "disable" && bound)
            )
                continue;
            var when = name + ", " + edit + (bound ? ", bound by the file, " : ", bound by the map, ") + repair;
            var fixture = create();
            var world = NotNull(fixture.World);
            var marker = NotNull(fixture.Marker);
            if (!bound)
                BindInMap(world, marker);
            var map = new LayeredMap(
                fixture.Scene,
                null,
                bound
                    ? Doc(
                        "\"m\":{\"target\":"
                            + LayeredMap.TargetJson(fixture.Target)
                            + ","
                            + onTrack
                            + ",\"dependsOn\":[]}"
                    )
                    : Doc()
            );
            Assert(world.Registrations(marker).Count == 1, when + ": registered before");
            apply(world.Segments);
            map.Session.ReconcileFollowingAndPads();
            map.Session.ReconcileFollowingAndPads();
            var outcome = repair switch
            {
                "bind" => map.Session.Bind(fixture.Target, MarkerBinding.At(new TrackLocation("S9sc", "a", 30))),
                "Detach" => map.Session.Bind(fixture.Target, MarkerBinding.Detached),
                "disable" => map.Session.Edit(fixture.Target, null, false),
                _ => map.Session.Remove(fixture.Target),
            };
            Assert(outcome.Applied, when + ": " + outcome.Error);
            var registered = world.Registrations(marker);
            Assert(
                repair is "bind" or "Remove modification"
                    ? registered.Count == 1 && registered[0].Bucket == marker.Segment && marker.Segment != "Srule"
                    : registered.Count == 0,
                when + " leaves " + registered.Count + " registrations"
            );
            if (repair == "disable")
            {
                var removed = map.Session.Remove(fixture.Target);
                Assert(removed.Applied, when + ", Remove modification: " + removed.Error);
            }
            Assert(!map.Session.CleanupUnverified(fixture.Target), when + " leaves the object editable");
        }
    }

    static void UndoOfARepairGivesBackTheFault()
    {
        foreach (
            var (name, create) in Settings.Where(setting =>
                !setting.Name.StartsWith("detection", StringComparison.Ordinal)
            )
        )
        foreach (var (edit, apply) in TrackEdits.Where(track => track.Name != "segment 0.5 mm shorter"))
        foreach (var save in new[] { false, true })
        foreach (var loadedOnTrack in new[] { false, true })
        {
            var when = name + ", " + edit + (save ? ", saved" : "") + (loadedOnTrack ? ", loaded on the track" : "");
            var fixture = create();
            using var disposable = fixture.Scene as IDisposable;
            var segments = NotNull(fixture.Segments);
            var faulty = new TrackLocation("Srule", "a", Length);
            var map = new LayeredMap(fixture.Scene, null, fixture.Entry(faulty));
            var target = fixture.Target;
            var first = Value();
            var place = Place();
            var entry = map.Entry(target)?.ToString();
            double[] Place() => NotNull(fixture.Scene.Read(fixture.Scene.Resolve(target).Single()).Placement).Position;
            string Value() => fixture.World == null ? "x " + Place()[0] : fixture.Read();
            int Registered() => fixture.World is { } world ? world.Registrations(NotNull(fixture.Marker)).Count : 1;
            void Reconcile()
            {
                for (var pass = 0; pass < 3 && map.Session.HasTrackUpdates; pass++)
                    _ = map.Session.ReconcileFollowingAndPads();
            }
            void Reads(string expected, string step) =>
                Assert(
                    Value() == expected && map.Session.IncompleteOperation == null,
                    when + ", " + step + " reads " + Value() + ": " + map.Session.IncompleteOperation
                );
            void Before(string step)
            {
                Reads(first, step);
                Assert(
                    map.Entry(target)?.ToString() == entry
                        && Place().SequenceEqual(place)
                        && map.Session.NotApplied(target) == null
                        && !map.Session.CleanupUnverified(target),
                    when + ", " + step + " gives back the whole state"
                );
            }
            void Save()
            {
                if (save)
                    Assert(map.MapEditor.Save() == null, when + " saves");
            }
            Assert(map.Session.ProblemStamp().Length == 0, when + " has no problem before");
            apply(segments);
            Reconcile();
            var problem = map.Session.ProblemStamp();
            var repair = fixture.Set(map.Session, new TrackLocation("Sspare", "a", 40));
            Assert(repair.Applied, when + ", repair: " + repair.Error);
            var repaired = Value();
            Save();
            map.MapEditor.Undo();
            Before("Undo");
            Assert(fixture.World == null || Registered() == 0, when + " isn't registered off the track");
            Reconcile();
            Before("Undo, later");
            Assert(map.Session.ProblemStamp() == problem, when + ", Undo lists the fault again");
            map.MapEditor.Redo();
            Reads(repaired, "Redo");
            Reconcile();
            Assert(map.Session.ProblemStamp().Length == 0, when + ", Redo clears the list");
            Assert(Registered() == 1, when + ", Redo registers");
            Save();
            map.MapEditor.Undo();
            Before("second Undo");
            Assert(
                !fixture.Set(map.Session, new TrackLocation("Srule", "a", Length - 0.001)).Applied,
                when + ": a new edit off the track stays refused"
            );
            Assert(map.MapEditor.Save() == null, when + " saves the fault");
            if (!loadedOnTrack)
            {
                map.Repeat();
                Assert(
                    map.Session.NotApplied(target) != null,
                    when + ", loaded: " + map.Session.NotApplied(target)?.Reason
                );
                continue;
            }
            AddSegments(segments);
            Reconcile();
            Before("the track is back");
            Assert(Registered() == 1, when + " is registered again");
            Assert(map.Session.ProblemStamp().Length == 0, when + " has no problem on the track");
            map.Repeat();
            Before("loaded");
        }
    }

    static (LayeredMap Map, FakeMarkerWorld World, FakeMarker Marker, TargetIdentity Target) RestoredFault(
        Map fixture,
        string entry,
        Action<Dictionary<string, List<double>>> apply,
        string when
    )
    {
        var world = NotNull(fixture.World);
        var marker = NotNull(fixture.Marker);
        var map = new LayeredMap(fixture.Scene, null, entry);
        Assert(world.Registrations(marker).Count == 1, when + ": registered");
        apply(world.Segments);
        var repair = map.Session.Bind(fixture.Target, MarkerBinding.At(new TrackLocation("Sspare", "a", 40)));
        Assert(repair.Applied, when + ", repair: " + repair.Error);
        map.MapEditor.Undo();
        Assert(
            map.Session.IncompleteOperation == null && marker.Segment == "Srule" && marker.Distance == Length,
            when + ", Undo: " + map.Session.IncompleteOperation
        );
        return (map, world, marker, fixture.Target);
    }

    static void UndoOfARepairLeavesAnotherMarkerWithTheSameId()
    {
        foreach (var (edit, apply) in TrackEdits.Where(track => track.Name != "segment 0.5 mm shorter"))
        {
            var fixture = Sign();
            var world = NotNull(fixture.World);
            var other = new FakeMarker
            {
                Id = NotNull(fixture.Marker).Id,
                Segment = "Nnew",
                Distance = 7,
            };
            world.Objects["other"] = new List<object> { other };
            world.Load(other);
            bool OtherStands() =>
                world.Buckets["Nnew"].TryGetValue(other.Id, out var held)
                && ReferenceEquals(held.owner, other)
                && held.distance == 7;
            var entry = fixture
                .Entry(new TrackLocation("Srule", "a", Length))
                .Replace(
                    "\"relationships\"",
                    "\"" + ReplacementMarkerIds.Member + "\":\"Mown\",\"relationships\"",
                    StringComparison.Ordinal
                );
            var (map, _, marker, _) = RestoredFault(fixture, entry, apply, edit);
            Assert(OtherStands() && marker.Id == "Mown", edit + ": Undo leaves the other marker");
            map.MapEditor.Redo();
            map.MapEditor.Undo();
            AddSegments(world.Segments);
            _ = map.Session.ReconcileFollowingAndPads();
            var registered = world.Registrations(marker);
            Assert(
                OtherStands() && registered.Count == 1 && registered[0].HoldsMarker && registered[0].Bucket == "Srule",
                edit + ": both markers stand on their own track"
            );
            Assert(!map.Session.HasTrackUpdates, edit + ": nothing waits for its track");
        }
    }

    static void AFileVersionReplacesARestoredFault()
    {
        foreach (var (edit, apply) in TrackEdits.Where(track => track.Name != "segment 0.5 mm shorter"))
        {
            var fixture = Sign();
            var entry = fixture.Entry(new TrackLocation("Srule", "a", Length));
            var (map, world, marker, target) = RestoredFault(fixture, entry, apply, edit);
            map.Store.Patch = fixture.Entry(new TrackLocation("Sspare", "a", 60));
            map.Session.CheckFileVersion();
            var used = map.Session.UseFileVersion(map.Session.ObservedVersion);
            Assert(used.Applied, edit + ", other version: " + used.Error);
            AddSegments(world.Segments);
            _ = map.Session.ReconcileFollowingAndPads();
            Assert(
                marker.Segment == "Sspare"
                    && marker.Distance == 60
                    && world.Registrations(marker).Single().Bucket == "Sspare"
                    && map.Session.NotApplied(target) == null
                    && !map.Session.HasTrackUpdates,
                edit + ": the loaded version stands"
            );
        }
    }
}
