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

static class FamilyLifecycleContractTests
{
    sealed class ContractWorld
    {
        public required SceneTargetHandler Handler;
        public required TargetIdentity Target;
        public required Func<string, string, string> Mod;
        public required Func<PatchEditingSession, Outcome> Edit;
        public required Func<bool> IsSerialized;
        public required Func<bool> IsEdited;
        public string MinVersion = "0.5.0";
        public required Action InjectPreflightRefusal;
        public required Action InjectRestoredFailure;
        public required Action InjectIncompleteCleanup;
        public required Action UnblockCleanup;
        public Action? Settle;
        public FailureKind ExpectedFailure = FailureKind.Restored;
    }

    sealed class ContractRow
    {
        public readonly string Name;
        public readonly Func<ContractWorld> Create;

        public ContractRow(string name, Func<ContractWorld> create)
        {
            Name = name;
            Create = create;
        }
    }

    static readonly double[] Upright = { 0, 0, 0, 1 };
    static readonly double[] BoardMoved =  { 25772.99, 633.4856, 393.795837 },
        BoardTurned =  { 0, 0.258819, 0, 0.965926 };
    static readonly double[] SteelOffset = { 0.0, 2.0, 0.0 };
    static readonly string[] ElaSegments =  { "S-ela" },
        ElaBSegments =  { "S-ela-b" };

    static string WrapDeps(string mod, string deps) =>
        deps == "[]" ? mod : mod.Replace("\"dependsOn\":[]", "\"dependsOn\":" + deps);

    public static void Run()
    {
        var rows = Rows();
        foreach (var row in rows)
            Verify(row);
        EachFamilyAcceptsOnlyItsOwnEdits(rows);
        Console.WriteLine("PASS: family lifecycle contract (" + rows.Length + " handlers)");
    }

    static void EachFamilyAcceptsOnlyItsOwnEdits(ContractRow[] rows)
    {
        const string Placement = "{\"placement\":{\"mode\":\"fixed\",\"position\":[1,2,3],\"rotation\":[0,0,0,1]}}",
            Disable = "{\"active\":false}",
            Detach = "{\"relationships\":{\"trackMarker\":{\"detach\":true}}}",
            Segments = "{\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela\"]}}}",
            Bell = "{\"relationships\":{\"crossingBell\":\"none\"}}",
            MarkerId = "{\"markerId\":\"Mnew1\"}",
            PadLength = "{\"padLength\":12}",
            Coverage =
                "{\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"T1I\":{"
                + "\"approachA\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":308},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":550}},"
                + "\"island\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":292},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":308}},"
                + "\"approachB\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":292},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":50}}}}}}}";
        var edits = new[] { Placement, Disable, Detach, Segments, Bell, MarkerId, PadLength, Coverage };
        foreach (
            var (family, accepted, reasoned) in new (string Family, string[] Accepted, (string, RefusalCode)[] Codes)[]
            {
                ("LocationSigns", new[] { Placement, Disable }, NoCodes),
                ("BridgeScene", new[] { Placement, Disable }, NoCodes),
                ("SceneObjects", new[] { Placement, Disable }, NoCodes),
                ("SceneObjects (rail bridge)", new[] { Placement, Disable, Segments }, NoCodes),
                ("ChildObjects", new[] { Placement, Disable }, NoCodes),
                ("SpawnPointScene", new[] { Placement, Disable }, NoCodes),
                ("StationMapIconScene", new[] { Placement, Disable }, NoCodes),
                ("MilepostScene", new[] { Placement, Disable, Detach, MarkerId }, NoCodes),
                ("TrackMarkerScene", new[] { Placement, Disable, Detach, MarkerId }, NoCodes),
                (
                    "CrossingPadScene",
                    new[] { Disable, MarkerId, PadLength },
                    new[] { (Placement, RefusalCode.PadFollowsTrack) }
                ),
                ("StarterPlacementScene", new[] { Placement, Disable, MarkerId }, NoCodes),
                (
                    "ConstructionSceneryScene",
                    new[] { Placement, Segments },
                    new[] { (Disable, RefusalCode.ControllerNoActivity) }
                ),
                ("ExistingEquipmentScene (Mast)", new[] { Placement, Disable }, NoCodes),
                ("ExistingEquipmentScene (Bell)", new[] { Placement, Disable }, NoCodes),
                ("CrossingObjectScene", new[] { Placement }, new[] { (Disable, RefusalCode.CrossingObjectActivity) }),
                (
                    "CrossingCoverageScene",
                    new[] { Placement, Bell, Coverage },
                    new[] { (Disable, RefusalCode.CrossingNoActivity) }
                ),
            }
        )
        foreach (var edit in edits)
        {
            var w = rows.Single(row => row.Name == family).Create();
            var modification = JObject.Parse("{" + w.Mod("m", "[]") + "}").Properties().Single();
            modification.Value = new JObject(
                ((JObject)modification.Value)
                    .Properties()
                    .Where(member => member.Name == "target" || member.Name == "dependsOn")
                    .Concat(JObject.Parse(edit).Properties())
            );
            var outcome = new PatchEngine(w.Handler).Apply(Doc(modification.ToString())).Outcomes["m"];
            var expected = accepted.Contains(edit);
            Assert(
                outcome.Applied == expected
                    && (expected || outcome.Failure == FailureKind.Refused && w.IsSerialized())
                    && reasoned.All(reason => reason.Item1 != edit || outcome.RefusalCode == reason.Item2),
                family
                    + (expected ? " accepts " : " refuses ")
                    + edit
                    + ": "
                    + outcome.RefusalCode
                    + " "
                    + outcome.Error
            );
        }
    }

    static readonly (string, RefusalCode)[] NoCodes = Array.Empty<(string, RefusalCode)>();

    static void Verify(ContractRow row)
    {
        string Tag(string check) => row.Name + ": " + check;

        {
            var w = row.Create();
            var result = new PatchEngine(w.Handler).Apply(DocFor("other-map", w.Mod("m", "[]")));
            Assert(
                result.Error != null && result.Outcomes.Count == 0 && w.IsSerialized(),
                Tag("map mismatch leaves scene untouched")
            );
        }

        {
            var w = row.Create();
            w.InjectPreflightRefusal();
            var outcome = new PatchEngine(w.Handler).Apply(Doc(w.Mod("m", "[]"))).Outcomes["m"];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && w.IsSerialized(),
                Tag("runtime preflight refusal leaves scene untouched")
            );
        }
        {
            var w = row.Create();
            var store = new Store();
            var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(new PatchEngine(w.Handler), mapEditor, store);
            mapEditor.Session = session;
            w.InjectPreflightRefusal();
            var outcome = w.Edit(session);
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && w.IsSerialized()
                    && !mapEditor.IsDirty
                    && store.Patch == null,
                Tag("session preflight refusal leaves scene and file untouched")
            );
        }

        {
            var w = row.Create();
            var outcome = new PatchEngine(w.Handler).Apply(Doc(w.Mod("m", "[\"missing-dep\"]"))).Outcomes["m"];
            Assert(!outcome.Applied && w.IsSerialized(), Tag("missing dependsOn leaves scene untouched"));
        }

        {
            var w = row.Create();
            var engine = new PatchEngine(w.Handler);
            w.InjectRestoredFailure();
            var first = engine.Apply(Doc(w.Mod("m", "[]"))).Outcomes["m"];
            w.Settle?.Invoke();
            Assert(
                !first.Applied && first.Failure == w.ExpectedFailure && w.IsSerialized(),
                Tag("failed mutation restores original state (got " + first.Failure + ": " + first.Error + ")")
            );
            var second = engine.Apply(Doc(w.Mod("m", "[]"))).Outcomes["m"];
            Assert(
                !second.Applied && second.Failure == FailureKind.AlreadyFailed && w.IsSerialized(),
                Tag("same-load retry after failure is blocked")
            );
        }

        {
            var w = row.Create();
            var engine = new PatchEngine(w.Handler);
            var store = new Store();
            var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(engine, mapEditor, store);
            mapEditor.Session = session;
            w.InjectIncompleteCleanup();
            var inc = engine.Apply(Doc(w.Mod("m", "[]"))).Outcomes["m"];
            Assert(
                !inc.Applied && inc.Failure == FailureKind.IncompleteCleanup,
                Tag("incomplete cleanup reported (got " + inc.Failure + ": " + inc.Error + ")")
            );
            var blockedRuntime = engine.Apply(Doc(w.Mod("again", "[]"))).Outcomes["again"];
            Assert(
                !blockedRuntime.Applied && blockedRuntime.Failure == FailureKind.Blocked,
                Tag("runtime retry after incomplete cleanup is Blocked (got " + blockedRuntime.Failure + ")")
            );
            var blockedSession = w.Edit(session);
            Assert(
                !blockedSession.Applied && blockedSession.Failure == FailureKind.Blocked,
                Tag("session retry after incomplete cleanup is Blocked (got " + blockedSession.Failure + ")")
            );
            w.UnblockCleanup();
            var recheck = session.Recheck(w.Target);
            w.Settle?.Invoke();
            Assert(recheck.Applied, Tag("Recheck lifts guard (got " + recheck.Error + ")"));
            var after = w.Edit(session);
            w.Settle?.Invoke();
            Assert(after.Applied && w.IsEdited(), Tag("edit succeeds after Recheck (got " + after.Error + ")"));
        }

        {
            var w = row.Create();
            var store = new Store();
            var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(new PatchEngine(w.Handler), mapEditor, store);
            mapEditor.Session = session;
            var edited = w.Edit(session);
            w.Settle?.Invoke();
            Assert(edited.Applied && w.IsEdited() && mapEditor.IsDirty, Tag("session edit applies"));
            mapEditor.Undo();
            w.Settle?.Invoke();
            Assert(w.IsSerialized() && !mapEditor.IsDirty, Tag("Undo restores serialized state"));
            mapEditor.Redo();
            w.Settle?.Invoke();
            Assert(w.IsEdited() && mapEditor.IsDirty, Tag("Redo reapplies edit"));
            var removed = session.Remove(w.Target);
            w.Settle?.Invoke();
            Assert(removed.Applied && w.IsSerialized(), Tag("Remove restores serialized state"));
            mapEditor.Undo();
            w.Settle?.Invoke();
            Assert(w.IsEdited(), Tag("Undo of Remove reapplies edit"));
            Assert(mapEditor.Save() == null && !mapEditor.IsDirty, Tag("Save succeeds"));
            Assert(
                (int)NotNull(JObject.Parse(NotNull(store.Patch))["formatVersion"]) == 1,
                Tag("Save writes formatVersion 1")
            );
            Assert(
                store.Info.Contains("crankyant/scene-patcher >=" + w.MinVersion),
                Tag("Save bumps dependency to >=" + w.MinVersion)
            );

            var sw = row.Create();
            var strictStore = new Store
            {
                Info =
                    "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}",
            };
            var strictEditor = new NativeMapEditor();
            var strictSession = new PatchEditingSession(new PatchEngine(sw.Handler), strictEditor, strictStore);
            strictEditor.Session = strictSession;
            Assert(sw.Edit(strictSession).Applied, Tag("strict edit applies"));
            sw.Settle?.Invoke();
            Assert(
                strictEditor.Save() == null
                    && strictStore.Info.Contains(">=0.9.0")
                    && !strictStore.Info.Contains(">=" + sw.MinVersion),
                Tag("Save retains stricter >=0.9.0 dependency")
            );

            var rw = row.Create();
            var reloadEngine = new PatchEngine(rw.Handler);
            var reload = reloadEngine.Apply(NotNull(store.Patch));
            rw.Settle?.Invoke();
            Assert(
                reload.Error == null
                    && reload.Outcomes.Count == 1
                    && reload.Outcomes.Values.Single().Applied
                    && rw.IsEdited(),
                Tag("reload applies saved patch")
            );
            var repeat = reloadEngine.Apply(NotNull(store.Patch));
            rw.Settle?.Invoke();
            Assert(
                repeat.Error == null && repeat.Outcomes.Values.Single().Applied && rw.IsEdited(),
                Tag("repeated application converges")
            );
        }
    }

    static ContractWorld SceneObjectWorld(string path, string[]? segments)
    {
        const string scene = "BushnellWhittier-MapManager";
        var world = new FakeGroupWorld();
        var group = new FakeGroup();
        world.Objects[path] = new List<object> { group };
        world.Graph["S-ela"] = 1;
        if (segments != null)
            world.SegmentsOf[group] = segments;
        world.SetActive(group, true);
        world.Mutations = 0;
        double[] serialized =  { 100, 10, 20 },
            moved =  { 1110, 10, 20 };
        var target = new TargetIdentity(scene, path, SceneObjects.ComponentType, SceneObjects.Structure);
        return new ContractWorld
        {
            Handler = new SceneObjects(world),
            Target = target,
            Mod = (id, deps) =>
                WrapDeps(
                    SceneMod(id, scene, path, SceneObjects.ComponentType, SceneObjects.Structure, moved, Upright),
                    deps
                ),
            Edit = s => s.Edit(target, new Placement(moved, Upright), null),
            IsSerialized = () => Near(group.Position, serialized) && group.Active,
            IsEdited = () => Near(group.Position, new[] { 110.0, 10, 20 }) && group.Active,
            InjectPreflightRefusal = () => world.Refused = Refusal.Custom("group scene unloaded"),
            InjectRestoredFailure = () => world.ThrowAfterPlacement = true,
            InjectIncompleteCleanup = () =>
            {
                world.LeavePartBehind = true;
                world.KeepPartBehind = true;
            },
            UnblockCleanup = () =>
            {
                world.KeepPartBehind = false;
                group.Parts[0].Offset = new[] { 0.0, 0, 5 };
            },
        };
    }

    static ContractRow[] Rows() => new[] { new ContractRow("LocationSigns", () =>
            {
                const string path = "World/Signs/Loc: Whittier",
                    scene = "BushnellWhittier-MapManager";
                var world = new FakeBoardWorld();
                var board = world.Add(new FakeBoard { Path = path });
                world.BuildTiles();
                var serialized = board.Position.ToArray();
                double[] moved = BoardMoved,
                    turned = BoardTurned;
                var handler = new LocationSigns(world);
                var target = new TargetIdentity(scene, path, LocationSigns.CullerType, LocationSigns.Structure);
                return new ContractWorld
                {
                    Handler = handler,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(id, scene, path, LocationSigns.CullerType, LocationSigns.Structure, moved, turned),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, turned), null),
                    IsSerialized = () => Near(board.Position, serialized) && world.Registrations == 1,
                    IsEdited = () => Near(board.Position, moved) && world.Registrations == 1,
                    InjectPreflightRefusal = () => world.Refused = "board unavailable",
                    InjectRestoredFailure = () => world.FailRebuildCount = 1,
                    InjectIncompleteCleanup = () => world.FailRebuild = true,
                    UnblockCleanup = () =>
                    {
                        world.FailRebuild = false;
                        world.InvalidateTile(serialized);
                        world.InvalidateTile(moved);
                        world.BuildTiles();
                        handler.Poll();
                    },
                    Settle = () =>
                    {
                        world.BuildTiles();
                        handler.Poll();
                    },
                    ExpectedFailure = FailureKind.AwaitingOutput,
                };
            }), new ContractRow("BridgeScene", () =>
            {
                const string path = "World/Large Scenery/Ela/Ela Bridge",
                    scene = "BushnellWhittier-MapManager";
                var world = new FakeBridgeWorld();
                var bridge = new FakeBridge();
                world.Add(path, bridge);
                double[] serialized =  { 50, 5, 7 },
                    moved =  { 1055, 5, 7 },
                    turned =  { 0, 0.130526, 0, 0.991445 };
                var target = new TargetIdentity(scene, path, "Helpers.Culling.RendererCuller", BridgeScene.Structure);
                return new ContractWorld
                {
                    Handler = new BridgeScene(world, Capability.Unchecked),
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                "Helpers.Culling.RendererCuller",
                                BridgeScene.Structure,
                                moved,
                                turned
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, turned), null),
                    IsSerialized = () => Near(bridge.Position, serialized),
                    IsEdited = () => Near(bridge.Position, new[] { 55.0, 5, 7 }),
                    InjectPreflightRefusal = () => world.Refused = "bridge unavailable",
                    InjectRestoredFailure = () => world.ThrowAfterPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        world.DesyncOnPlacement = true;
                        world.KeepDesync = true;
                    },
                    UnblockCleanup = () =>
                    {
                        world.KeepDesync = false;
                        bridge.Colliders[0].Offset = SteelOffset;
                    },
                };
            }), new ContractRow("SceneObjects", () => SceneObjectWorld("World/Large Scenery/Bryson/Bryson House Track", null)), new ContractRow("SceneObjects (rail bridge)", () => SceneObjectWorld("World/Large Scenery/Bryson/Bridge 1", ElaBSegments)), new ContractRow("ChildObjects", () =>
            {
                var f = new ChildObjectTests.Fixture();
                const string path = "World/Large Scenery/Whittier/Whittier Saw Mill/Jetty",
                    scene = "BushnellWhittier-MapManager";
                double[] serialized =  { 1100, 10, 14 },
                    moved =  { 1130, 10, 30 };
                var target = new TargetIdentity(scene, path, ChildObjects.ComponentType, ChildObjects.Structure);
                return new ContractWorld
                {
                    Handler = f.Scene,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                ChildObjects.ComponentType,
                                ChildObjects.Structure,
                                moved,
                                Upright
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () => Near(f.MapOf(f.Jetty).Position, serialized),
                    IsEdited = () => Near(f.MapOf(f.Jetty).Position, moved),
                    InjectPreflightRefusal = () => f.World.PartRefused = Refusal.Custom("part scene unloaded"),
                    InjectRestoredFailure = () => f.World.ThrowAfterPartPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        f.World.MoveSibling = true;
                        f.World.KeepSiblingMoved = true;
                    },
                    UnblockCleanup = () =>
                    {
                        f.World.KeepSiblingMoved = false;
                        f.Platform.Offset = new[] { 0.0, 0, 5 };
                    },
                };
            }), new ContractRow("SpawnPointScene", () =>
            {
                const string path = "World/POIs/Alarka",
                    scene = "level4";
                var world = new FakeSpawnWorld();
                var spawn = new FakeSpawn();
                world.Add(path, spawn);
                double[] serialized =  { 4194.8, 645.5, -3139.2 },
                    moved =  { 5210, 650, -3100 };
                var target = new TargetIdentity(scene, path, SpawnPoints.Component, SpawnPoints.Structure);
                return new ContractWorld
                {
                    Handler = new SpawnPointScene(world, Capability.Unchecked),
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(id, scene, path, SpawnPoints.Component, SpawnPoints.Structure, moved, Upright),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () => Near(spawn.Position, serialized),
                    IsEdited = () => Near(spawn.Position, new[] { 4210.0, 650, -3100 }),
                    InjectPreflightRefusal = () => world.Refused = "spawn scene unloaded",
                    InjectRestoredFailure = () => world.ThrowAfterPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        world.DriftOnPlacement = true;
                        world.KeepDrift = true;
                    },
                    UnblockCleanup = () =>
                    {
                        world.DriftOnPlacement = false;
                        world.KeepDrift = false;
                        spawn.Position = (double[])serialized.Clone();
                    },
                };
            }), new ContractRow("StationMapIconScene", () =>
            {
                var f = new StationMapIconTests.Icons();
                const string path = "World/Map Labels/Station Icons/Bryson",
                    scene = "level4";
                double[] serialized =  { 1000, 80, 400 },
                    moved =  { 1250, 80, 460 };
                var target = new TargetIdentity(
                    scene,
                    path,
                    StationMapIconRules.Component,
                    StationMapIconRules.Structure
                );
                return new ContractWorld
                {
                    Handler = f.Capabilities,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                StationMapIconRules.Component,
                                StationMapIconRules.Structure,
                                moved,
                                Upright
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () =>
                        Near(f.At(f.BrysonIcon), serialized) && f.World.Registered.Contains(f.BrysonIcon),
                    IsEdited = () => Near(f.At(f.BrysonIcon), moved) && f.World.Registered.Contains(f.BrysonIcon),
                    InjectPreflightRefusal = () => f.World.Refused = "icon scene unloaded",
                    InjectRestoredFailure = () => f.World.ThrowAfterPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        var tripped = false;
                        f.World.InterceptSetPlacement = (t, p) =>
                        {
                            if (!tripped)
                            {
                                tripped = true;
                                f.World.ThrowAfterPlacement = true;
                                return false;
                            }
                            return true;
                        };
                    },
                    UnblockCleanup = () =>
                    {
                        f.World.InterceptSetPlacement = null;
                        f.BrysonIcon.Position = new[] { 900.0, 80, 400 };
                    },
                };
            }), new ContractRow("MilepostScene", () =>
            {
                const string path = "World/Mile Posts/T-46",
                    scene = "BushnellWhittier";
                var world = new FakeMilepostWorld();
                world.Segments["Stvw"] = new List<double> { 120 };
                world.Segments["Stky0cg9c"] = new List<double> { 400 };
                world.Groups["Stvw"] = "sy-db";
                world.Groups["Stky0cg9c"] = "sy-db";
                world.EnabledGroups.Add("sy-db");
                var post = new FakeMarker
                {
                    Id = "M46",
                    Segment = "Stvw",
                    End = "b",
                    Distance = 51.20403,
                    Position = new[] { 20.0, 1, 2 },
                };
                world.Objects[path] = new List<object> { post };
                world.Posts[post] = new FakeMilepostWorld.Post
                {
                    Origin = true,
                    Mileage = 46,
                    Text = "46",
                    Rendered = "46",
                };
                world.LoadFollower(post);
                world.Relative(post);
                var target = new TargetIdentity(scene, path, "Helpers.MilePost", MilepostScene.Structure);
                var movedLoc = new TrackLocation("Stky0cg9c", "b", 266.9192);
                return new ContractWorld
                {
                    Handler = new MilepostScene(world, world.Milepost, Capability.Unchecked),
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + scene
                        + "\",\"path\":\""
                        + path
                        + "\",\"component\":\"Helpers.MilePost\",\"structure\":\""
                        + MilepostScene.Structure
                        + "\"},\"relationships\":{\"trackMarker\":{\"segment\":\"Stky0cg9c\",\"end\":\"b\",\"distance\":266.9192}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.Bind(target, MarkerBinding.At(movedLoc)),
                    IsSerialized = () =>
                        post.Segment == "Stvw"
                        && Math.Abs(post.Distance - 51.20403) < 1e-6
                        && world.Registrations(post).Count == 1,
                    IsEdited = () =>
                        post.Segment == "Stky0cg9c"
                        && Math.Abs(post.Distance - 266.9192) < 1e-6
                        && world.Registrations(post).Count == 1,
                    InjectPreflightRefusal = () => post.Pattern = "unsupported milepost",
                    InjectRestoredFailure = () => world.ThrowAfterLocation = true,
                    InjectIncompleteCleanup = () => world.StickyRegistration = true,
                    UnblockCleanup = () =>
                    {
                        world.StickyRegistration = false;
                        foreach (var b in world.Buckets.Values)
                            b.Remove("M46");
                        world.Load(post);
                    },
                };
            }), new ContractRow("TrackMarkerScene", () =>
            {
                const string path = "World/Large Scenery/Ela/Signs/Station Sign (1)",
                    scene = "BushnellWhittier";
                var world = new FakeMarkerWorld();
                var sign = new FakeMarker
                {
                    Id = "Mi4f",
                    Segment = "S9sc",
                    End = "a",
                    Distance = 225.6681,
                };
                world.Objects[path] = new List<object> { sign };
                world.Load(sign);
                world.Relative(sign);
                var target = new TargetIdentity(scene, path, "Track.TrackMarker", TrackMarkerScene.Structure);
                var movedLoc = new TrackLocation("Nnew", "b", 12.25);
                return new ContractWorld
                {
                    Handler = new TrackMarkerScene(world, Capability.Unchecked),
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + scene
                        + "\",\"path\":\""
                        + path
                        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
                        + TrackMarkerScene.Structure
                        + "\"},\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"b\",\"distance\":12.25}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.Bind(target, MarkerBinding.At(movedLoc)),
                    IsSerialized = () =>
                        sign.Segment == "S9sc"
                        && Math.Abs(sign.Distance - 225.6681) < 1e-6
                        && world.Registrations(sign).Count == 1,
                    IsEdited = () =>
                        sign.Segment == "Nnew"
                        && Math.Abs(sign.Distance - 12.25) < 1e-6
                        && world.Registrations(sign).Count == 1,
                    InjectPreflightRefusal = () => sign.Pattern = "unsupported marker",
                    InjectRestoredFailure = () => world.SkipRegister = true,
                    InjectIncompleteCleanup = () => world.StickyRegistration = true,
                    UnblockCleanup = () =>
                    {
                        world.StickyRegistration = false;
                        foreach (var b in world.Buckets.Values)
                            b.Remove("Mi4f");
                        world.Load(sign);
                    },
                };
            }), new ContractRow("CrossingPadScene", () =>
            {
                const string path = "World/Roads Wilmot/Crossing Unprotected/Crossing Pad",
                    scene = "BushnellWhittier";
                var world = new FakePadWorld();
                world.Segments["Sj7c"] = new List<double> { 400 };
                var pad = new FakeMarker
                {
                    Id = "Mg74",
                    Segment = "Sj7c",
                    End = "a",
                    Distance = 185.9477,
                };
                world.Objects[path] = new List<object> { pad };
                world.Load(pad);
                world.Relative(pad);
                world.Generated(pad);
                var target = new TargetIdentity(scene, path, "Track.TrackMarker", CrossingPadScene.Structure);
                var movedLoc = new TrackLocation("Sj7c", "a", 186.9477);
                return new ContractWorld
                {
                    Handler = new CrossingPadScene(world, Capability.Unchecked),
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + scene
                        + "\",\"path\":\""
                        + path
                        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
                        + CrossingPadScene.Structure
                        + "\"},\"relationships\":{\"trackMarker\":{\"segment\":\"Sj7c\",\"end\":\"a\",\"distance\":186.9477}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.Bind(target, MarkerBinding.At(movedLoc)),
                    IsSerialized = () =>
                        pad.Segment == "Sj7c"
                        && Math.Abs(pad.Distance - 185.9477) < 1e-6
                        && NotNull(world.Geometry(pad).Signature)
                            .StartsWith("Sj7c|a|185.9477", StringComparison.Ordinal),
                    IsEdited = () =>
                        pad.Segment == "Sj7c"
                        && Math.Abs(pad.Distance - 186.9477) < 1e-6
                        && NotNull(world.Geometry(pad).Signature)
                            .StartsWith("Sj7c|a|186.9477", StringComparison.Ordinal),
                    InjectPreflightRefusal = () => pad.Pattern = "unsupported pad",
                    InjectRestoredFailure = () => world.FailGenerate = true,
                    InjectIncompleteCleanup = () => world.StaleCulling = true,
                    UnblockCleanup = () =>
                    {
                        world.StaleCulling = false;
                        world.Generate(pad);
                    },
                };
            }), new ContractRow("StarterPlacementScene", () =>
            {
                var (world, _, _, hopper, scene) = StarterTrackLocationTests.Setup();
                const string path = "Setups/Starter Equipment Setup/starter-ewh-int2",
                    sc = "level4";
                var target = new TargetIdentity(sc, path, "Track.TrackMarker", StarterPlacementScene.Structure);
                var movedLoc = new TrackLocation("S1", "a", 80);
                return new ContractWorld
                {
                    Handler = scene,
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + sc
                        + "\",\"path\":\""
                        + path
                        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\""
                        + StarterPlacementScene.Structure
                        + "\"},\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":80}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.PlaceStarter(target, movedLoc),
                    IsSerialized = () =>
                        hopper.Segment == "S2"
                        && Math.Abs(hopper.Distance - 90) < 1e-6
                        && world.Registrations(hopper).Count == 1,
                    IsEdited = () =>
                        hopper.Segment == "S1"
                        && Math.Abs(hopper.Distance - 80) < 1e-6
                        && world.Registrations(hopper).Count == 1,
                    InjectPreflightRefusal = () => world.FailSetups = true,
                    InjectRestoredFailure = () => world.ThrowAfterLocation = true,
                    InjectIncompleteCleanup = () => world.StickyRegistration = true,
                    UnblockCleanup = () =>
                    {
                        world.StickyRegistration = false;
                        world.Buckets["S1"].Remove("Mhop");
                    },
                };
            }), new ContractRow("ConstructionSceneryScene", () =>
            {
                const string path = "World/Large Scenery/Ela/Ela Bridge Scenery",
                    scene = "BushnellWhittier-MapManager";
                var world = new ConstructionSegmentTests.Scenery();
                var target = new TargetIdentity(
                    scene,
                    path,
                    ConstructionSceneryScene.ComponentType,
                    ConstructionSceneryScene.Structure
                );
                return new ContractWorld
                {
                    Handler = new ConstructionSceneryScene(world),
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + scene
                        + "\",\"path\":\""
                        + path
                        + "\",\"component\":\""
                        + ConstructionSceneryScene.ComponentType
                        + "\",\"structure\":\""
                        + ConstructionSceneryScene.Structure
                        + "\"},\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela-b\"]}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.SetConstructionSegments(target, ElaBSegments, null),
                    IsSerialized = () => world.Ids.SequenceEqual(new[] { "S-ela" }),
                    IsEdited = () => world.Ids.SequenceEqual(new[] { "S-ela-b" }),
                    InjectPreflightRefusal = () => world.Refused = "controller scene unloaded",
                    InjectRestoredFailure = () => world.FailOnce = true,
                    InjectIncompleteCleanup = () => world.Sticky = true,
                    UnblockCleanup = () =>
                    {
                        world.Sticky = false;
                        world.Ids = ElaSegments;
                    },
                };
            }), new ContractRow("ExistingEquipmentScene (Mast)", () =>
            {
                var f = new ExistingEquipmentTests.Fixture();
                const string path = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett/Signal 1/Signal 1",
                    scene = "BushnellWhittier-MapManager";
                double[] serialized =  { 1094, 10, 24 },
                    moved =  { 1090, 10, 26 };
                var target = new TargetIdentity(
                    scene,
                    path,
                    ExistingEquipmentScene.MastComponent,
                    ExistingEquipmentScene.MastStructure
                );
                return new ContractWorld
                {
                    Handler = f.Scene,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                ExistingEquipmentScene.MastComponent,
                                ExistingEquipmentScene.MastStructure,
                                moved,
                                Upright
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () => Near(f.MapOf(f.Mast1).Position, serialized) && f.Mast1.Active,
                    IsEdited = () => Near(f.MapOf(f.Mast1).Position, moved) && f.Mast1.Active,
                    InjectPreflightRefusal = () => f.World.PartRefused = Refusal.Custom("nonconforming mast"),
                    InjectRestoredFailure = () => f.World.ThrowAfterPartPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        f.World.MoveSibling = true;
                        f.World.KeepSiblingMoved = true;
                    },
                    UnblockCleanup = () =>
                    {
                        f.World.KeepSiblingMoved = false;
                        f.Outer2.Offset = new[] { 6.0, 0, -4 };
                    },
                };
            }), new ContractRow("ExistingEquipmentScene (Bell)", () =>
            {
                var f = new ExistingEquipmentTests.Fixture();
                const string path = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett/Crossing Bell",
                    scene = "BushnellWhittier-MapManager";
                double[] serialized =  { 1100, 10, 20 },
                    moved =  { 1103, 12, 21 };
                var target = new TargetIdentity(
                    scene,
                    path,
                    ExistingEquipmentScene.BellComponent,
                    ExistingEquipmentScene.BellStructure
                );
                return new ContractWorld
                {
                    Handler = f.Scene,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                ExistingEquipmentScene.BellComponent,
                                ExistingEquipmentScene.BellStructure,
                                moved,
                                Upright
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () => Near(f.MapOf(f.Bell).Position, serialized) && f.Bell.Active,
                    IsEdited = () => Near(f.MapOf(f.Bell).Position, moved) && f.Bell.Active,
                    InjectPreflightRefusal = () => f.World.PartRefused = Refusal.Custom("nonconforming bell"),
                    InjectRestoredFailure = () => f.World.ThrowAfterPartPlacement = true,
                    InjectIncompleteCleanup = () =>
                    {
                        f.World.MoveSibling = true;
                        f.World.KeepSiblingMoved = true;
                    },
                    UnblockCleanup = () =>
                    {
                        f.World.KeepSiblingMoved = false;
                        f.Outer1.Offset = new[] { -6.0, 0, 4 };
                    },
                };
            }), new ContractRow("CrossingObjectScene", () =>
            {
                var f = new CrossingObjectMoveTests.Fixture();
                const string path = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)";
                const string scene = "BushnellWhittier";
                double[] serialized =  { 1620, 9, 1211 },
                    moved =  { 1630, 9, 1216 };
                var target = CrossingObjectScene.Identity(scene, path);
                return new ContractWorld
                {
                    Handler = f.Crossing,
                    Target = target,
                    Mod = (id, deps) =>
                        WrapDeps(
                            SceneMod(
                                id,
                                scene,
                                path,
                                CrossingObjectScene.ComponentType,
                                CrossingObjectScene.Structure,
                                moved,
                                Upright
                            ),
                            deps
                        ),
                    Edit = s => s.Edit(target, new Placement(moved, Upright), null),
                    IsSerialized = () => Near(CrossingObjectMoveTests.Fixture.Where(f.Alarka), serialized),
                    IsEdited = () => Near(CrossingObjectMoveTests.Fixture.Where(f.Alarka), moved),
                    InjectPreflightRefusal = () => f.Tree.GroupRefusal = Refusal.Custom("nonconforming crossing"),
                    InjectRestoredFailure = () => f.Tree.ThrowAfterMove = true,
                    InjectIncompleteCleanup = () =>
                    {
                        f.Tree.ThrowAfterMove = true;
                        f.Tree.KeepRestoreBlocked = true;
                    },
                    UnblockCleanup = () =>
                    {
                        f.Tree.KeepRestoreBlocked = false;
                        f.Tree.BlockRestore = false;
                        CrossingObjectMoveTests.Tree.SetWorld(f.Alarka, new Placement(serialized, Upright));
                    },
                };
            }), new ContractRow("CrossingCoverageScene", () =>
            {
                var f = new CrossingSetupTests.Fixture();
                var world = f.Crossings;
                var crossing = f.Crossing;
                var bells = new CrossingBellChoiceTests.FakeBellWorld();
                bells.Selected[f.Controller] = CrossingBellChoice.Default;
                var target = CrossingSetupTests.ControllerId();
                var selected = CircuitCoverage.Tracks(
                    new SpanRange(new TrackLocation("Snew", "a", 308), new TrackLocation("Snew", "a", 550)),
                    new SpanRange(new TrackLocation("Snew", "a", 292), new TrackLocation("Snew", "a", 308)),
                    new SpanRange(new TrackLocation("Snew", "a", 292), new TrackLocation("Snew", "a", 50))
                );
                return new ContractWorld
                {
                    Handler = new CrossingCoverageScene(
                        world,
                        Capability.Unchecked,
                        new WholeMove(f.World, f.Holds),
                        bellChoice: bells
                    ),
                    Target = target,
                    Mod = (id, deps) =>
                        "\""
                        + id
                        + "\":{\"target\":{\"scene\":\""
                        + target.Scene
                        + "\",\"path\":\""
                        + target.Path
                        + "\",\"component\":\""
                        + CrossingCoverageScene.ComponentType
                        + "\",\"structure\":\""
                        + CrossingCoverageScene.Structure
                        + "\"},\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"T1I\":{"
                        + "\"approachA\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":308},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":550}},"
                        + "\"island\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":292},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":308}},"
                        + "\"approachB\":{\"from\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":292},\"to\":{\"segment\":\"Snew\",\"end\":\"a\",\"distance\":50}}}}}},\"dependsOn\":"
                        + deps
                        + "}",
                    Edit = s => s.Cover(target, "T1I", selected),
                    IsSerialized = () => crossing.Circuits[0].Spans.SequenceEqual(f.NativeSpans),
                    IsEdited = () =>
                        crossing.Circuits[0].Spans.All(s => s.Range.From.Segment == "Snew")
                        && crossing.Circuits[0].Spans.Length == 3,
                    InjectPreflightRefusal = () => crossing.Pattern = "nonconforming crossing",
                    InjectRestoredFailure = () => world.FailSetSpansOnce = true,
                    InjectIncompleteCleanup = () =>
                    {
                        world.FailSetSpansOnce = true;
                        world.StickyDestroy = true;
                    },
                    UnblockCleanup = () =>
                    {
                        world.StickyDestroy = false;
                        foreach (var s in world.Graph.Values.Where(v => v.Owned).ToList())
                            world.Graph.Remove(s.Id);
                        crossing.Circuits[0].Spans = f.NativeSpans;
                    },
                };
            }) };
}
