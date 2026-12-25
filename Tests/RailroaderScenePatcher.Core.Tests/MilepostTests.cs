// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class MilepostTests
{
    const string T46 = "World/Mile Posts/T-46",
        T47 = "World/Mile Posts/T-47";

    static string Target(string path = T46) =>
        "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\""
        + path
        + "\",\"component\":\"Helpers.MilePost\",\"structure\":\"milepost-v1\"}";

    static string Item(string id, string body, string path = T46, string deps = "[]") =>
        "\"" + id + "\":{" + Target(path) + body + ",\"dependsOn\":" + deps + "}";

    static string Bind(string marker) => ",\"relationships\":{\"trackMarker\":" + marker + "}";

    static string Place(double x, double qy = 0, double qw = 1) =>
        ",\"placement\":{\"mode\":\"fixed\",\"position\":["
        + x.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",1,2],\"rotation\":[0,"
        + qy.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",0,"
        + qw.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "]}";

    static string At(string segment, string end, double distance) =>
        "{\"segment\":\""
        + segment
        + "\",\"end\":\""
        + end
        + "\",\"distance\":"
        + distance.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "}";

    const string Detach = "{\"detach\":true}";

    static (FakeMilepostWorld world, FakeMarker t46, FakeMarker t47, MilepostScene scene) Setup()
    {
        var world = new FakeMilepostWorld();
        world.Segments["Stvw"] = new List<double> { 120 };
        world.Segments["Stky0cg9c"] = new List<double> { 400 };
        world.Groups["Stvw"] = "sy-db";
        world.Groups["Stky0cg9c"] = "sy-db";
        world.EnabledGroups.Add("sy-db");
        var t46 = new FakeMarker
        {
            Id = "Mdow",
            Segment = "Stvw",
            End = "b",
            Distance = 51.20403,
        };
        var t47 = new FakeMarker
        {
            Id = "Mnau",
            Segment = "Stky0cg9c",
            End = "b",
            Distance = 266.9192,
            Position = new double[] { 60, 1, 2 },
        };
        world.Objects[T46] = new List<object> { t46 };
        world.Objects[T47] = new List<object> { t47 };
        world.Posts[t46] = new FakeMilepostWorld.Post
        {
            Origin = true,
            Mileage = 46,
            Text = "46",
            Rendered = "46",
        };
        world.Posts[t47] = new FakeMilepostWorld.Post
        {
            Mileage = 47,
            Text = "47",
            Rendered = "47",
        };
        foreach (var m in new[] { t46, t47 })
        {
            world.LoadFollower(m);
            world.Relative(m);
        }
        world.Mutations = 0;
        return (world, t46, t47, new MilepostScene(world, world.Milepost, Capability.Unchecked));
    }

    static string Entry(FakeMarkerWorld world, FakeMarker marker)
    {
        var entries = world.Registrations(marker);
        if (entries.Count != 1)
            return entries.Count + " entries";
        var e = entries[0];
        return e.Bucket
            + "|"
            + e.ObservedLocation.End
            + "|"
            + e.ObservedLocation.Distance.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    static string Kept(FakeMilepostWorld world, FakeMarker m)
    {
        var p = world.Posts[m];
        return p.Prefix + "|" + p.Origin + "|" + p.Mileage + "|" + p.Text + "|" + p.Model;
    }

    public static void Run()
    {
        RestoredEarlyPlacementFailureLeavesNormalPassAvailable();
        EarlyPlacementAppliesOnceBeforeNormalPass();
        GroundMaskTests.HeldMaskFollowsItsHolder(
            "Milepost",
            masks =>
            {
                var (world, t46, _, _) = Setup();
                return (t46, new MilepostScene(world, world.Milepost, Capability.Unchecked, masks));
            },
            Doc(Item("move-post", Place(90)))
        );
        PlacementAndBindingAreSeparateSettings();
        TargetsResolveExactlyOnce();
        ReplacementTracksResolveExactlyOnce();
        OmittedSetAndDetachedValues();
        DependenciesResolveRegardlessOfOrder();
        RepeatedApplicationConverges();
        OriginCacheKeepsItsEntry();
        PreflightRefusalLeavesTheSceneUnchanged();
        PostMutationFailureRestoresOrGuardsRetry();
        EditingSetsPlacementAndBindingWithUndoRedo();
        RemovalRecomputesUnderlyingState();
        FirstActivationOfASleepingPostApplies();
        DuplicateMarkerIdRefusesRebindButNotPlacement();
        AFollowingMilepostKeepsItsMileValueAndText();
        Console.WriteLine("PASS: milepost placement, activity and track binding");
    }

    static (
        FakeMilepostWorld world,
        FakeMarker post,
        PatchEngine engine,
        TargetIdentity target,
        string patch
    ) EarlySetup()
    {
        var (world, _, post, scene) = Setup();
        post.Segment = "missing";
        world.Unregister(post);
        world.RefreshDependents(post);
        world.ObserveGroup(post);
        return (
            world,
            post,
            new PatchEngine(scene),
            new TargetIdentity("BushnellWhittier", T47, MilepostScene.Component, MilepostScene.Structure),
            Doc(Item("move-post", Place(1090) + Bind(At("Stvw", "a", 13.82)) + ",\"markerId\":\"NEW1\"", T47))
        );
    }

    static void RestoredEarlyPlacementFailureLeavesNormalPassAvailable()
    {
        var (world, post, engine, target, patch) = EarlySetup();
        world.AfterPlacement = () =>
        {
            world.AfterPlacement = null;
            throw new InvalidOperationException("Injected culling refresh failure after moving the post");
        };
        var early = NotNull(RuntimeRuns.Early(engine, patch, "fixture", target, post));
        Assert(
            world.AfterPlacement == null
                && post.Position[0] == 60
                && post.Segment == "missing"
                && world.Registrations(post).Count == 0
                && early.Outcomes.Count == 0
                && NotNull(early.EarlyRouteUnavailable).Contains("culling refresh failure"),
            "early attempt restores and defers"
        );
        Assert(
            engine.Apply(patch, "fixture").Outcomes["move-post"].Applied
                && post.Position[0] == 90
                && Entry(world, post) == "Stvw|a|13.82",
            "normal pass applies after restored early attempt"
        );
    }

    static void EarlyPlacementAppliesOnceBeforeNormalPass()
    {
        var (world, post, engine, target, patch) = EarlySetup();
        var early = NotNull(RuntimeRuns.Early(engine, patch, "fixture", target, post));
        Assert(
            early.Outcomes.TryGetValue("move-post", out var move)
                && move.Applied
                && post.Position[0] == 90
                && Entry(world, post) == "Stvw|a|13.82",
            "native check sees pose and binding early"
        );
        var mutations = world.Mutations;
        Assert(
            engine.Apply(patch, "fixture").Outcomes["move-post"].Applied && world.Mutations == mutations,
            "normal pass confirms without second write"
        );
    }

    static void PlacementAndBindingAreSeparateSettings()
    {
        var (world, t46, _, scene) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Item("rebind-t46", Bind(At("Stky0cg9c", "b", 266.9192)))));
        Assert(
            result.Error == null
                && result.Outcomes["rebind-t46"].Applied
                && Entry(world, t46) == "Stky0cg9c|b|266.9192"
                && t46.Position[0] == 20
                && Kept(world, t46) == "T|True|46|46|post-mesh",
            "binding keeps pose and mile value"
        );
        (world, t46, _, scene) = Setup();
        result = new PatchEngine(scene).Apply(Doc(Item("move-t46", Place(1025, 1, 0))));
        Assert(
            result.Outcomes["move-t46"].Applied
                && t46.Position[0] == 25
                && t46.Rotation[1] == 1
                && Entry(world, t46) == "Stvw|b|51.20403"
                && Kept(world, t46) == "T|True|46|46|post-mesh",
            "placement keeps binding and mile value"
        );
    }

    static void TargetsResolveExactlyOnce()
    {
        var (world, t46, t47, scene) = Setup();
        var twin = new FakeMarker
        {
            Id = "Mtwn",
            Segment = "Stvw",
            End = "a",
            Distance = 3,
        };
        world.Objects["World/Mile Posts/T-48"] = new List<object>
        {
            twin,
            new FakeMarker
            {
                Id = "Mtw2",
                Segment = "Stvw",
                End = "a",
                Distance = 4,
            },
        };
        foreach (var m in world.Objects["World/Mile Posts/T-48"].Cast<FakeMarker>())
            world.Posts[m] = new FakeMilepostWorld.Post { Mileage = 48, Text = "48" };
        var result = new PatchEngine(scene).Apply(
            Doc(
                Item("missing", Bind(Detach), "World/Mile Posts/T-99")
                    + ","
                    + Item("ambiguous", Bind(Detach), "World/Mile Posts/T-48")
                    + ","
                    + Item("keep", Place(1070), T47)
            )
        );
        Assert(
            !result.Outcomes["missing"].Applied
                && result.Outcomes["missing"].Failure == FailureKind.Refused
                && !result.Outcomes["ambiguous"].Applied
                && result.Outcomes["ambiguous"].Failure == FailureKind.Refused
                && result.Outcomes["keep"].Applied
                && t47.Position[0] == 70
                && Entry(world, t46) == "Stvw|b|51.20403"
                && twin.Segment == "Stvw",
            "missing and ambiguous refused without substitute"
        );
        var asMarker = new PatchEngine(scene).Apply(
            Doc(
                "\"as-marker\":{\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\""
                    + T46
                    + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"milepost-v1\"}"
                    + Bind(Detach)
                    + ",\"dependsOn\":[]}"
            )
        );
        Assert(
            !asMarker.Outcomes["as-marker"].Applied
                && asMarker.Outcomes["as-marker"].Failure == FailureKind.Refused
                && t46.Segment == "Stvw",
            "milepost requires Helpers.MilePost component"
        );
    }

    static void ReplacementTracksResolveExactlyOnce()
    {
        foreach (
            var (marker, segment) in new[]
            {
                (At("Smissing", "a", 1), "Smissing"),
                (At("Sdup", "a", 1), "Sdup"),
                (At("Stvw", "a", 500), "Stvw"),
            }
        )
        {
            var (world, t46, t47, scene) = Setup();
            world.Segments["Sdup"] = new List<double> { 50, 50 };
            var result = new PatchEngine(scene).Apply(
                Doc(Item("rebind", Bind(marker)) + "," + Item("keep", Bind(At("Stvw", "a", 9)), T47))
            );
            Assert(
                result.Outcomes["rebind"].Applied
                    && t46.Segment == segment
                    && Entry(world, t46) == "0 entries"
                    && Kept(world, t46) == "T|True|46|46|post-mesh"
                    && result.Outcomes["keep"].Applied
                    && Entry(world, t47) == "Stvw|a|9",
                "a post without its track loads unregistered: " + marker
            );
        }
    }

    static void OmittedSetAndDetachedValues()
    {
        var (world, t46, _, scene) = Setup();
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("detach", Bind(Detach)))).Outcomes["detach"].Applied
                && t46.Segment == null
                && world.Registrations(t46).Count == 0
                && t46.Position[0] == 20
                && t46.Active
                && Kept(world, t46) == "T|True|46|46|post-mesh",
            "detach clears binding only"
        );
        (world, t46, _, scene) = Setup();
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("disable", ",\"active\":false"))).Outcomes["disable"].Applied
                && !t46.Active
                && t46.Held
                && world.Registrations(t46).Count == 0
                && t46.Segment == "Stvw",
            "disable holds follower"
        );
        world.SetGroupEnabled("sy-db", false);
        world.SetGroupEnabled("sy-db", true);
        Assert(!t46.Active, "group activation keeps disable");
        var enabled = new PatchEngine(scene).Apply(Doc(Item("enable", ",\"active\":true"))).Outcomes["enable"];
        Assert(
            !enabled.Applied
                && enabled.Failure == FailureKind.Refused
                && enabled.RefusalCode == RefusalCode.GroupEnable,
            "explicit enable of follower refused"
        );
        (world, t46, _, scene) = Setup();
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Item("both", Bind(At("Stky0cg9c", "a", 10)) + Place(1030))))
                .Outcomes["both"]
                .Applied
                && t46.Position[0] == 30
                && Entry(world, t46) == "Stky0cg9c|a|10",
            "placement and binding apply together"
        );
    }

    static void DependenciesResolveRegardlessOfOrder()
    {
        var (world, t46, t47, scene) = Setup();
        var failed = new PatchEngine(scene).Apply(
            Doc(Item("dependent", Bind(Detach), T47, "[\"base\"]") + "," + Item("base", Bind(At("Smissing", "c", 1))))
        );
        Assert(
            !failed.Outcomes["dependent"].Applied
                && failed.Outcomes["dependent"].Failure == FailureKind.DependencyFailed
                && !failed.Outcomes["base"].Applied
                && Entry(world, t47) == "Stky0cg9c|b|266.9192",
            "failed edit isolates dependents"
        );
        var ok = new PatchEngine(scene).Apply(
            Doc(
                Item("dependent", Bind(Detach), T47, "[\"base\"]")
                    + ","
                    + Item("base", Bind(At("Stky0cg9c", "b", 266.9192)))
            )
        );
        Assert(
            ok.Outcomes["dependent"].Applied
                && ok.Outcomes["base"].Applied
                && world.Registrations(t47).Count == 0
                && Entry(world, t46) == "Stky0cg9c|b|266.9192",
            "dependencies run regardless of file order"
        );
    }

    static void RepeatedApplicationConverges()
    {
        var (world, t46, _, scene) = Setup();
        var patch = Doc(Item("both", Bind(At("Stky0cg9c", "b", 266.9192)) + Place(1025, 1, 0)));
        for (var i = 0; i < 3; i++)
            Assert(new PatchEngine(scene).Apply(patch).Outcomes["both"].Applied, "apply " + i);
        Assert(
            t46.Position[0] == 25
                && t46.Rotation[1] == 1
                && Entry(world, t46) == "Stky0cg9c|b|266.9192"
                && world.Buckets.Values.Sum(b => b.Count(e => e.Key == "Mdow")) == 1
                && t46.Subscriptions == 1
                && t46.ObservedGroup == "sy-db"
                && Kept(world, t46) == "T|True|46|46|post-mesh",
            "repeated apply converges"
        );
    }

    static void OriginCacheKeepsItsEntry()
    {
        var (world, t46, t47, scene) = Setup();
        world.OriginCache["T"] = t46;
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Item("rebind", Bind(At("Stky0cg9c", "b", 266.9192)) + Place(1025))))
                .Outcomes["rebind"]
                .Applied
                && ReferenceEquals(world.OriginCache["T"], t46)
                && Kept(world, t47) == "T|False|47|47|post-mesh",
            "cached origin kept"
        );
        (world, _, _, scene) = Setup();
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("rebind", Bind(Detach)))).Outcomes["rebind"].Applied
                && !world.OriginCache.ContainsKey("T"),
            "absent cache stays absent"
        );
        (world, t46, _, scene) = Setup();
        world.OriginCache["T"] = t46;
        world.DropCacheOnLocation = true;
        var outcome = new PatchEngine(scene).Apply(Doc(Item("rebind", Bind(At("Stky0cg9c", "b", 1))))).Outcomes[
            "rebind"
        ];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && !world.OriginCache.ContainsKey("T"),
            "dropped origin cache fails verification"
        );
        (world, t46, _, scene) = Setup();
        world.OriginCache["T"] = t46;
        var twin = new FakeMarker { Id = "twin" };
        world.Objects.Values.Single(found => found.Contains(t46)).Add(twin);
        world.AfterPlacement = () => world.OriginCache["T"] = twin;
        outcome = new PatchEngine(scene).Apply(Doc(Item("move", Place(1025)))).Outcomes["move"];
        Assert(!outcome.Applied, "another milepost at the same path isn't the cached origin");
    }

    static void PreflightRefusalLeavesTheSceneUnchanged()
    {
        var (world, t46, _, scene) = Setup();
        t46.Pattern = "unsupported";
        var result = new PatchEngine(scene).Apply(Doc(Item("refused", Bind(At("Stky0cg9c", "a", 1)) + Place(1030))));
        Assert(
            !result.Outcomes["refused"].Applied
                && result.Outcomes["refused"].Failure == FailureKind.Refused
                && world.Mutations == 0
                && Entry(world, t46) == "Stvw|b|51.20403"
                && t46.Position[0] == 20,
            "pattern problem refused before mutation"
        );
        (world, t46, var t47, scene) = Setup();
        world.Buckets["Stky0cg9c"]["Mdow"] = ("a", 1, t47);
        var foreign = new PatchEngine(scene).Apply(Doc(Item("foreign", Bind(Detach)))).Outcomes["foreign"];
        Assert(
            !foreign.Applied && foreign.Failure == FailureKind.Refused && world.Mutations == 0,
            "incoherent registration refused before mutation"
        );
    }

    static void PostMutationFailureRestoresOrGuardsRetry()
    {
        foreach (
            var inject in new Action<FakeMilepostWorld>[]
            {
                w => w.ThrowAfterLocation = true,
                w => w.SkipRegister = true,
                w => w.ChangeMileageOnLocation = true,
            }
        )
        {
            var (world, t46, t47, scene) = Setup();
            world.OriginCache["T"] = t46;
            var engine = new PatchEngine(scene);
            var keep = engine.Apply(Doc(Item("keep", Bind(Detach), T47))).Outcomes["keep"];
            inject(world);
            var injectedMileage = world.ChangeMileageOnLocation;
            var outcome = engine.Apply(Doc(Item("rebind", Bind(At("Stky0cg9c", "a", 5)) + Place(1030)))).Outcomes[
                "rebind"
            ];
            if (injectedMileage)
            {
                var retry = engine.Apply(Doc(Item("retry", Place(1040)))).Outcomes["retry"];
                Assert(
                    !outcome.Applied
                        && outcome.Failure == FailureKind.IncompleteCleanup
                        && !retry.Applied
                        && retry.Failure == FailureKind.Blocked
                        && t46.Position[0] == 20,
                    "changed mileage leaves incomplete cleanup and guards retry"
                );
                continue;
            }
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Entry(world, t46) == "Stvw|b|51.20403"
                    && t46.Position[0] == 20
                    && ReferenceEquals(world.OriginCache["T"], t46)
                    && Kept(world, t46) == "T|True|46|46|post-mesh"
                    && keep.Applied
                    && world.Registrations(t47).Count == 0
                    && t47.Segment == null,
                "post-mutation failure restores preserving prior work"
            );
        }
    }

    static readonly TargetIdentity Post46 = new TargetIdentity(
        "BushnellWhittier",
        T46,
        "Helpers.MilePost",
        MilepostScene.Structure
    );
    static readonly TargetIdentity Post47 = new TargetIdentity(
        "BushnellWhittier",
        T47,
        "Helpers.MilePost",
        MilepostScene.Structure
    );

    static (
        FakeMilepostWorld world,
        FakeMarker t46,
        FakeMarker t47,
        PatchEditingSession session,
        NativeMapEditor mapEditor,
        Store store
    ) Session(string? patch = null)
    {
        var (world, t46, t47, scene) = Setup();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store);
        mapEditor.Session = session;
        return (world, t46, t47, session, mapEditor, store);
    }

    static Newtonsoft.Json.Linq.JObject Only(PatchEditingSession session) =>
        NotNull(
            (Newtonsoft.Json.Linq.JObject?)
                NotNull(Newtonsoft.Json.Linq.JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                    .Single()
                    .First
        );

    static void EditingSetsPlacementAndBindingWithUndoRedo()
    {
        var (world, t46, t47, session, mapEditor, _) = Session();
        world.OriginCache["T"] = t46;
        Assert(
            session.Bind(Post46, MarkerBinding.At(new TrackLocation("Stky0cg9c", "b", 266.9192))).Applied
                && Entry(world, t46) == "Stky0cg9c|b|266.9192"
                && t46.Position[0] == 20,
            "edit binds without moving"
        );
        var item = Only(session);
        Assert(
            (string?)NotNull(item["target"])["structure"] == "milepost-v1"
                && (string?)NotNull(item["target"])["component"] == "Helpers.MilePost"
                && (string?)NotNull(NotNull(item["relationships"])["trackMarker"])["segment"] == "Stky0cg9c"
                && item["placement"] == null
                && session.MinimumPatcherVersion == "0.5.0",
            "file records binding and 0.5.0"
        );
        Assert(
            session.Edit(Post46, new Placement(new[] { 1030.0, 1, 2 }, new[] { 0.0, 1, 0, 0 }), null).Applied
                && t46.Position[0] == 30
                && Entry(world, t46) == "Stky0cg9c|b|266.9192"
                && Only(session)["placement"] != null
                && Only(session)["relationships"] != null,
            "placement edit keeps binding"
        );
        Assert(
            session.Edit(Post46, null, false).Applied && !t46.Active && t46.Held && world.Registrations(t46).Count == 0,
            "disable holds post"
        );
        Assert(
            session.Bind(Post46, MarkerBinding.Detached).Applied && t46.Segment == null && t46.Position[0] == 30,
            "detach clears binding only"
        );
        Assert(
            ReferenceEquals(world.OriginCache["T"], t46)
                && Kept(world, t46) == "T|True|46|46|post-mesh"
                && Kept(world, t47) == "T|False|47|47|post-mesh",
            "edits keep cache and mile values"
        );
        mapEditor.Undo();
        Assert(t46.Segment == "Stky0cg9c" && !t46.Active && t46.Held, "Undo detach");
        mapEditor.Undo();
        Assert(t46.Active && !t46.Held && Entry(world, t46) == "Stky0cg9c|b|266.9192", "Undo disable");
        mapEditor.Undo();
        Assert(
            t46.Position[0] == 20 && t46.Rotation[3] == 1 && Entry(world, t46) == "Stky0cg9c|b|266.9192",
            "Undo placement"
        );
        mapEditor.Undo();
        Assert(
            Entry(world, t46) == "Stvw|b|51.20403"
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Undo binding"
        );
        for (var i = 0; i < 4; i++)
            mapEditor.Redo();
        Assert(
            t46.Segment == null
                && t46.Position[0] == 30
                && !t46.Active
                && t46.Held
                && ReferenceEquals(world.OriginCache["T"], t46)
                && Kept(world, t46) == "T|True|46|46|post-mesh"
                && Entry(world, t47) == "Stky0cg9c|b|266.9192"
                && t47.Position[0] == 60,
            "Redo reapplies without touching other"
        );
    }

    static void RemovalRecomputesUnderlyingState()
    {
        var (world, t46, t47, session, mapEditor, _) = Session();
        session.Bind(Post46, MarkerBinding.At(new TrackLocation("Stky0cg9c", "a", 7)));
        session.Edit(Post46, new Placement(new[] { 1030.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), false);
        Assert(session.Bind(Post47, MarkerBinding.Detached).Applied, "other post contribution");
        Assert(
            session.Bind(Post46, null).Applied && t46.Segment == "Stvw" && !t46.Active && t46.Position[0] == 30,
            "clear binding returns underlying"
        );
        Assert(
            session.Remove(Post46).Applied
                && Entry(world, t46) == "Stvw|b|51.20403"
                && t46.Position[0] == 20
                && t46.Active
                && !t46.Held
                && t47.Segment == null
                && world.Registrations(t47).Count == 0,
            "Remove restores underlying without touching other"
        );
        mapEditor.Undo();
        Assert(
            t46.Segment == "Stvw"
                && t46.Position[0] == 30
                && !t46.Active
                && Kept(world, t46) == "T|True|46|46|post-mesh",
            "Undo Remove keeps mile value"
        );
    }

    const string T48 = "World/Mile Posts/T-48";

    static void FirstActivationOfASleepingPostApplies()
    {
        FakeMarker AddSleeping(FakeMilepostWorld w)
        {
            var m = new FakeMarker
            {
                Id = "Mt48",
                Segment = "Stvw",
                End = "a",
                Distance = 10,
                Active = false,
                Position = new double[] { 80, 1, 2 },
            };
            w.Objects[T48] = new List<object> { m };
            w.Posts[m] = new FakeMilepostWorld.Post { Mileage = 48, Text = "48" };
            w.Load(m);
            w.Mutations = 0;
            return m;
        }
        var (world, _, _, scene) = Setup();
        var t48 = AddSleeping(world);
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("enable", ",\"active\":true", T48))).Outcomes["enable"].Applied
                && t48.Active
                && world.Posts[t48].Rendered == "48"
                && world.Posts[t48].TextModel == "tmp-mesh-48"
                && Entry(world, t48) == "Stvw|a|10",
            "first activation applies and registers"
        );

        var post48 = new TargetIdentity("BushnellWhittier", T48, "Helpers.MilePost", MilepostScene.Structure);
        var (w2, _, _, scene2) = Setup();
        var u48 = AddSleeping(w2);
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene2), mapEditor, new Store());
        mapEditor.Session = session;
        Assert(session.Edit(post48, null, true).Applied && u48.Active, "editing enable of sleeping post applies");
        mapEditor.Undo();
        Assert(!u48.Active && w2.Registrations(u48).Count == 0, "Undo disables sleeping post");
        mapEditor.Redo();
        Assert(u48.Active, "Redo enables sleeping post");
        Assert(
            session.Remove(post48).Applied && !u48.Active && w2.Posts[u48].Mileage == 48 && w2.Posts[u48].Text == "48",
            "Remove restores inactive state keeping mileage and text"
        );
    }

    static void AFollowingMilepostKeepsItsMileValueAndText()
    {
        var (world, _, t47, scene) = Setup();
        var tracks = new FakeTrackPoses(new TrackPose(new[] { 1200.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }));
        var capabilities = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
        capabilities.Add(scene);
        var follow = Doc(
            Item(
                "follow-post",
                "," + FollowingPlacementJson(TrackLocationAnchor("Stky0cg9c", "b", 200), "[3,0,0]"),
                T47
            )
        );
        var engine = new PatchEngine(capabilities);
        Assert(
            engine.Apply(follow).Outcomes["follow-post"].Applied
                && t47.Position[0] == 203
                && Kept(world, t47) == "T|False|47|47|post-mesh"
                && world.Posts[t47].Rendered == "47"
                && Entry(world, t47) == "Stky0cg9c|b|266.9192",
            "following places the post and keeps mile value, text and binding"
        );
        tracks.DefaultPose = new TrackPose(new[] { 1250.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            engine.Apply(follow).Outcomes["follow-post"].Applied
                && t47.Position[0] == 253
                && Kept(world, t47) == "T|False|47|47|post-mesh"
                && world.Posts[t47].Rendered == "47",
            "moved track carries the post and keeps mile value and text"
        );
    }

    static void DuplicateMarkerIdRefusesRebindButNotPlacement()
    {
        var (world, t46, _, scene) = Setup();
        var twin = new FakeMarker
        {
            Id = "Mdow",
            Segment = "Stky0cg9c",
            End = "a",
            Distance = 30,
            Position = new double[] { 90, 1, 2 },
        };
        world.Objects[T48] = new List<object> { twin };
        world.Posts[twin] = new FakeMilepostWorld.Post
        {
            Mileage = 48,
            Text = "48",
            Rendered = "48",
        };
        world.Mutations = 0;
        var rebind = new PatchEngine(scene).Apply(Doc(Item("rebind", Bind(At("Stky0cg9c", "b", 5))))).Outcomes[
            "rebind"
        ];
        Assert(
            !rebind.Applied && rebind.Failure == FailureKind.Refused && world.Mutations == 0 && t46.Segment == "Stvw",
            "duplicate ID rebind refused before mutation"
        );
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("move", Place(1030)))).Outcomes["move"].Applied
                && t46.Position[0] == 30
                && t46.Segment == "Stvw"
                && twin.Segment == "Stky0cg9c"
                && twin.Position[0] == 90,
            "placement edit with duplicate ID applies"
        );
    }
}
