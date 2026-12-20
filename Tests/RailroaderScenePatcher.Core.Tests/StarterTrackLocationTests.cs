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

static class StarterTrackLocationTests
{
    const string WreckPath = "Setups/Starter Equipment Setup/starter-ewh-wreck",
        ShedPath = "Setups/Starter Equipment Setup/starter-ewh-shed1",
        HopperPath = "Setups/Starter Equipment Setup/starter-ewh-int2";
    static readonly TargetIdentity Wreck = new TargetIdentity(
            "level4",
            WreckPath,
            "Track.TrackMarker",
            StarterPlacementScene.Structure
        ),
        Shed = new TargetIdentity("level4", ShedPath, "Track.TrackMarker", StarterPlacementScene.Structure),
        Hopper = new TargetIdentity("level4", HopperPath, "Track.TrackMarker", StarterPlacementScene.Structure);
    static readonly string[] WreckCars =  { "rr/ls-262-g16" },
        ShedCars =  { "rr/ls-460-t17" },
        HopperCars =  { "rr/gb-gondola3", "rr/gb-gondola02" },
        SecondSetupHopperCars =  { "rr/gb-gondola3" };
    static readonly double[] FourStepWalk =  { 50.0, 48.5, 47, 46 },
        ThreeStepWalkChecksTheLastStepTwice =  { 50.0, 48.5, 48.5 },
        TwoStepBody =  { 50.0, 49.5, 49, 48.5, 48 };

    internal static string At(string segment, string end, double distance) =>
        "{\"segment\":\""
        + segment
        + "\",\"end\":\""
        + end
        + "\",\"distance\":"
        + distance.ToString(CultureInfo.InvariantCulture)
        + "}";

    static string Starter(string id, string path, string track, string setup = "ewh-steam", string extra = "") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"level4\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"starterPlacement\":{\"setup\":\""
        + setup
        + "\",\"track\":"
        + track
        + "}"
        + extra
        + ",\"dependsOn\":[]}";

    internal static string Entry(FakeMarkerWorld world, FakeMarker marker)
    {
        var entries = world.Registrations(marker);
        if (entries.Count != 1)
            return entries.Count + " entries";
        var e = entries[0];
        return e.Bucket
            + "|"
            + e.ObservedLocation.End
            + "|"
            + e.ObservedLocation.Distance.ToString(CultureInfo.InvariantCulture)
            + (e.HoldsMarker ? "" : "|foreign");
    }

    internal static (
        FakeStarterWorld world,
        FakeMarker wreck,
        FakeMarker shed,
        FakeMarker hopper,
        StarterPlacementScene scene
    ) Setup()
    {
        var world = new FakeStarterWorld();
        world.Segments.Clear();
        world.Line("S1", 0, 100);
        world.Line("S2", 100, 100);
        world.Line("Sclosed", 200, 60);
        world.Line("Sshort", 500, 10);
        world.Unavailable.Add("Sclosed");
        world.Segments["Sdup"] = new List<double> { 40, 40 };
        world.Starts["Sdup"] = 900;
        var wreck = new FakeMarker
        {
            Id = "Mwreck",
            Segment = "S1",
            End = "a",
            Distance = 50,
            Position = new double[] { 12450, 560, 4700 },
        };
        var shed = new FakeMarker
        {
            Id = "Mshed",
            Segment = "S2",
            End = "a",
            Distance = 50,
            Active = false,
        };
        var hopper = new FakeMarker
        {
            Id = "Mhop",
            Segment = "S2",
            End = "a",
            Distance = 90,
        };
        world.Objects[WreckPath] = new List<object> { wreck };
        world.Objects[ShedPath] = new List<object> { shed };
        world.Objects[HopperPath] = new List<object> { hopper };
        foreach (var m in new[] { wreck, shed, hopper })
            world.Load(m);
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 0, 3, wreck, WreckCars, true));
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 1, 3, shed, ShedCars, false));
        world.Placements.Add(new StarterCarPlacement("ewh-steam", true, 2, 3, hopper, HopperCars, false));
        world.Mutations = 0;
        return (world, wreck, shed, hopper, new StarterPlacementScene(world, Capability.Unchecked));
    }

    internal static (
        FakeStarterWorld world,
        FakeMarker hopper,
        PatchEditingSession session,
        NativeMapEditor mapEditor,
        Store store
    ) Session(string? patch = null, bool apply = false)
    {
        var (world, _, _, hopper, scene) = Setup();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var engine = new PatchEngine(scene);
        if (apply && patch != null)
            engine.Apply(patch, "author/pack");
        var session = new PatchEditingSession(engine, mapEditor, store);
        mapEditor.Session = session;
        return (world, hopper, session, mapEditor, store);
    }

    internal static JObject Only(PatchEditingSession session) =>
        NotNull((JObject?)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single().First);

    internal static void Run()
    {
        StarterCutsFollowTheGameRule();
        OmittedAndSetTrackLocations();
        InvalidPlacementsAndReaderMismatchesAreRefused();
        ObjectPlacementAndActivityLeaveTheTrackLocation();
        FollowingLeavesTheStarterSetting();
        CutsAreJudgedWithTheScenePatchFilesOtherStarterPlacements();
        ARefusedMoveKeepsItsPlaceOccupied();
        AMoveWaitsForNoPlaceThatARefusedModificationKeeps();
        AnInvalidModificationIsNotRepairedEarly();
        ARepairAppliesBeforeTheGameChecksTheMarker();
        DuplicateIdsAndNativeFailures();
        ConvergenceRollbackAndCleanupBlock();
        EditingHistoryRemovalAndSave();
        Console.WriteLine("Starter track location tests passed");
    }

    static void StarterCutsFollowTheGameRule()
    {
        var (world, _, _, _, _) = Setup();
        Check(
            StarterCutRule
                .SampledTrackLocations(world, new TrackLocation("S1", "a", 50), 4)
                .Select(l => world.Position(l)[0])
                .SequenceEqual(FourStepWalk)
                && StarterCutRule
                    .SampledTrackLocations(world, new TrackLocation("S1", "a", 50), 3)
                    .Select(l => world.Position(l)[0])
                    .SequenceEqual(ThreeStepWalkChecksTheLastStepTwice)
                && StarterCutRule
                    .Body(world, new TrackLocation("S1", "a", 50), 2)
                    .Select(p => p[0])
                    .SequenceEqual(TwoStepBody),
            "Cut walk and body geometry match game rule"
        );
    }

    static void OmittedAndSetTrackLocations()
    {
        var (world, wreck, shed, hopper, scene) = Setup();
        var engine = new PatchEngine(scene);
        var result = engine.Apply(Doc(Starter("move-hopper", HopperPath, At("S2", "a", 80))));
        var shedResult = engine.Apply(Doc(Starter("move-shed", ShedPath, At("S2", "b", 60)))).Outcomes["move-shed"];
        var read = scene.Read(hopper);
        Check(
            result.Error == null
                && result.Outcomes["move-hopper"].Applied
                && Entry(world, hopper) == "S2|a|80"
                && hopper.Position[0] == 20
                && hopper.Active
                && Entry(world, wreck) == "S1|a|50"
                && shedResult.Applied
                && shed.Segment == "S2"
                && shed.End == "b"
                && shed.Distance == 60
                && world.Registrations(shed).Count == 0
                && !shed.Active
                && NotNull(read.Starter).Setup == "ewh-steam"
                && NotNull(NotNull(NotNull(read.Starter).Track).Location)
                    is { Segment: "S2", End: "a", Distance: 80.0 },
            "Starter placements apply, preserve omitted markers and object state, keep disabled unregistered, and read back"
        );
    }

    static void InvalidPlacementsAndReaderMismatchesAreRefused()
    {
        var cases = new (string Id, string Json, Action<FakeStarterWorld, FakeMarker>? Prep)[]
        {
            ("detach", Starter("detach", HopperPath, "{\"detach\":true}"), null),
            ("gone", Starter("gone", HopperPath, At("Sgone", "a", 5)), null),
            ("dup", Starter("dup", HopperPath, At("Sdup", "a", 5)), null),
            ("far", Starter("far", HopperPath, At("S1", "a", 150)), null),
            ("short", Starter("short", HopperPath, At("S1", "a", 10)), null),
            ("closed", Starter("closed", HopperPath, At("Sclosed", "a", 40)), null),
            ("blocked", Starter("blocked", HopperPath, At("S1", "a", 45)), null),
            ("blocks", Starter("blocks", WreckPath, At("S2", "a", 60)), null),
            (
                "rel",
                "\"rel\":{\"target\":{\"scene\":\"level4\",\"path\":\""
                    + HopperPath
                    + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"relationships\":{\"trackMarker\":"
                    + At("S2", "a", 80)
                    + "},\"dependsOn\":[]}",
                null
            ),
            (
                "bad",
                "\"bad\":{\"target\":{\"scene\":\"level4\",\"path\":\""
                    + HopperPath
                    + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"},\"starterPlacement\":{\"track\":"
                    + At("S2", "a", 80)
                    + "},\"dependsOn\":[]}",
                null
            ),
            ("none", Starter("none", HopperPath, At("S2", "a", 80)), (w, _) => w.Placements.RemoveAt(2)),
            ("several", Starter("several", HopperPath, At("S2", "a", 80)), (w, h) =>
                w.Placements.Add(new StarterCarPlacement("ewh-diesel", true, 0, 1, h, SecondSetupHopperCars, false))
            ),
            ("other", Starter("other", HopperPath, At("S2", "a", 80), "ewh-diesel"), null),
            ("unreadable", Starter("unreadable", HopperPath, At("S2", "a", 80)), (w, _) => w.FailSetups = true),
            ("against", Starter("against", HopperPath, At("S2", "a", 10)), (w, _) => w.Against.Add(100)),
            ("unknown", Starter("unknown", HopperPath, At("S1", "a", 80)), (w, _) =>
                w.CarLengths.Remove("rr/gb-gondola02")
            ),
        };
        foreach (var c in cases)
        {
            var (world, wreck, _, hopper, scene) = Setup();
            c.Prep?.Invoke(world, hopper);
            world.Mutations = 0;
            var outcome = new PatchEngine(scene).Apply(Doc(c.Json)).Outcomes[c.Id];
            Check(
                !outcome.Applied
                    && outcome.Cause == FailureCause.InvalidDefinition
                    && outcome.Failure == FailureKind.Refused
                    && world.Mutations == 0
                    && Entry(world, hopper) == "S2|a|90"
                    && Entry(world, wreck) == "S1|a|50",
                $"{c.Id} refused without mutation"
            );
        }
        var (w1, _, _, h1, sc1) = Setup();
        Check(
            new PatchEngine(sc1).Apply(Doc(Starter("fits", HopperPath, At("S1", "a", 28)))).Outcomes["fits"].Applied
                && Entry(w1, h1) == "S1|a|28",
            "Cut clearing earlier cut fits"
        );
        (w1, _, _, h1, sc1) = Setup();
        ((FakeMarker)w1.Objects[WreckPath][0]).Distance = 5;
        Check(
            new PatchEngine(sc1)
                .Apply(Doc(Starter("independent", HopperPath, At("S2", "a", 80))))
                .Outcomes["independent"]
                .Applied,
            "Unrelated failing cut does not refuse valid cut"
        );
    }

    static void ObjectPlacementAndActivityLeaveTheTrackLocation()
    {
        const string Placed = ",\"placement\":{\"mode\":\"fixed\",\"position\":[1030,1,2],\"rotation\":[0,0,0,1]}";
        foreach (
            var (id, json, active, position) in new (string, string, bool, double)[]
            {
                ("off", Starter("off", HopperPath, At("S2", "a", 80), extra: ",\"active\":false"), false, 20),
                (
                    "placed",
                    "\"placed\":{\"target\":{\"scene\":\"level4\",\"path\":\""
                        + HopperPath
                        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"starter-placement-v1\"}"
                        + Placed
                        + ",\"dependsOn\":[]}",
                    true,
                    30
                ),
            }
        )
        {
            var (world, _, _, hopper, scene) = Setup();
            var outcome = new PatchEngine(scene).Apply(Doc(json)).Outcomes[id];
            var read = scene.Read(hopper);
            Check(
                outcome.Applied
                    && hopper.Active == active
                    && hopper.Position[0] == position
                    && NotNull(read.Starter).Setup == "ewh-steam"
                    && hopper.Segment == "S2"
                    && (
                        id == "off"
                            ? hopper.Distance == 80 && world.Registrations(hopper).Count == 0
                            : hopper.Distance == 90 && Entry(world, hopper) == "S2|a|90"
                    ),
                id + ": object setting applies and the track location stays the setup's"
            );
        }
    }

    static void FollowingLeavesTheStarterSetting()
    {
        foreach (var stops in new[] { false, true })
        {
            var (world, _, _, hopper, scene) = Setup();
            var tracks = new FakeTrackScene();
            tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
            var capabilities = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
            capabilities.Add(scene);
            var store = new Store();
            var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(new PatchEngine(capabilities), mapEditor, store);
            mapEditor.Session = session;
            if (stops)
                Check(session.Follow(Hopper, FollowAnchor.Endpoint("N1")).Applied, "Fixture follows");
            Check(
                session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80)).Applied
                    && session.SetStarterWreck(Hopper, true).Applied,
                "Fixture sets the starter placement"
            );
            var changed = stops ? session.StopFollowing(Hopper) : session.Follow(Hopper, FollowAnchor.Endpoint("N1"));
            Check(
                changed.Applied
                    && Entry(world, hopper) == "S2|a|80"
                    && session.StarterWreck(Hopper) == true
                    && mapEditor.Save() == null,
                "Placement change leaves the starter setting, stops: " + stops
            );
            var (fresh, _, _, freshHopper, freshScene) = Setup();
            var reloaded = new SceneCapabilities(() => fresh.MapIds) { Tracks = tracks };
            reloaded.Add(freshScene);
            var loaded = new PatchEngine(reloaded).Apply(NotNull(store.Patch));
            Check(
                loaded.Outcomes.Values.Single().Applied
                    && Entry(fresh, freshHopper) == "S2|a|80"
                    && NotNull(freshScene.Read(freshHopper).Starter).Wreck == true,
                "Reload applies the kept starter setting, stops: " + stops
            );
        }
    }

    static void CutsAreJudgedWithTheScenePatchFilesOtherStarterPlacements()
    {
        foreach (var keys in new[] { new[] { "a-hopper", "b-shed" }, new[] { "b-hopper", "a-shed" } })
        {
            var (world, _, shed, hopper, scene) = Setup();
            var result = new PatchEngine(scene).Apply(
                Doc(
                    Starter(keys[0], HopperPath, At("S2", "a", 50))
                        + ","
                        + Starter(keys[1], ShedPath, At("S2", "a", 90))
                )
            );
            Check(
                result.Outcomes[keys[0]].Applied
                    && result.Outcomes[keys[1]].Applied
                    && Entry(world, hopper) == "S2|a|50"
                    && shed.Distance == 90,
                "Swapped cuts apply in either key order"
            );
        }
        var (_, _, session, mapEditor, store) = Session();
        Check(
            session.PlaceStarter(Shed, new TrackLocation("S1", "a", 80)).Applied
                && session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 50)).Applied
                && session.Recheck(Shed).Applied
                && session.Recheck(Hopper).Applied
                && mapEditor.Save() == null,
            "Sequential swapped moves save and pass Recheck"
        );
        var (world2, _, shed2, hopper2, scene2) = Setup();
        Check(
            new PatchEngine(scene2).Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && Entry(world2, hopper2) == "S2|a|50"
                && shed2.Segment == "S1"
                && shed2.Distance == 80,
            "Saved swapped cuts reload cleanly"
        );

        var (_, _, _, _, scene3) = Setup();
        var engine3 = new PatchEngine(scene3);
        Check(
            engine3.Apply(Doc(Starter("away", ShedPath, At("S1", "a", 80)))).Outcomes["away"].Applied
                && !engine3.Apply(Doc(Starter("in", HopperPath, At("S1", "a", 78)))).Outcomes["in"].Applied,
            "Later patch judges against applied location"
        );
    }

    static void ARefusedMoveKeepsItsPlaceOccupied()
    {
        foreach (var keys in new[] { new[] { "a-hopper", "b-shed" }, new[] { "b-hopper", "a-shed" } })
        foreach (
            var (shedTo, wreckTo) in new (string, string?)[]
            {
                (At("Sclosed", "a", 40), null),
                (At("S2", "a", 90), At("S1", "a", 2)),
                (At("S1", "a", 50), At("S1", "a", 2)),
            }
        )
        {
            var (world, wreck, shed, hopper, scene) = Setup();
            var engine = new PatchEngine(scene);
            string File(string shedAt) =>
                Doc(
                    new[]
                    {
                        Starter(keys[0], HopperPath, At("S2", "a", 50)),
                        Starter(keys[1], ShedPath, shedAt),
                        wreckTo == null ? null : Starter("c-wreck", WreckPath, wreckTo),
                    }
                        .OfType<string>()
                        .ToArray()
                );
            var result = engine.Apply(File(shedTo));
            var shedMoves = shedTo == At("S2", "a", 90);
            Check(
                result.Outcomes[keys[0]].Applied == shedMoves
                    && result.Outcomes[keys[1]].Applied == shedMoves
                    && Entry(world, hopper) == (shedMoves ? "S2|a|50" : "S2|a|90")
                    && shed.Distance == (shedMoves ? 90 : 50)
                    && Entry(world, wreck) == "S1|a|50",
                "A move into a place that stays occupied is refused: " + keys[0] + " " + shedTo
            );
            engine.Reenter();
            Check(
                engine.Apply(File(At("S2", "a", 90))).Outcomes[keys[0]].Applied && Entry(world, hopper) == "S2|a|50",
                "The move applies after the correction"
            );
        }
    }

    static void AMoveWaitsForNoPlaceThatARefusedModificationKeeps()
    {
        string Depends(string entry, string on) => entry.Replace("\"dependsOn\":[]", "\"dependsOn\":[\"" + on + "\"]");
        foreach (var keys in new[] { new[] { "a-hopper", "b-shed" }, new[] { "b-hopper", "a-shed" } })
        foreach (
            var (name, needs, extra) in new (string, string?, string?)[]
            {
                ("no prerequisite", null, null),
                ("missing prerequisite", "gone", null),
                ("refused prerequisite", "c-wreck", Starter("c-wreck", WreckPath, At("Sclosed", "a", 40))),
                (
                    "prerequisite of a refused prerequisite",
                    "d-wreck",
                    Depends(Starter("d-wreck", WreckPath, At("S1", "a", 80)), "gone")
                ),
                ("working prerequisite", "c-wreck", Starter("c-wreck", WreckPath, At("S1", "a", 80))),
            }
        )
        {
            var (world, _, shed, hopper, scene) = Setup();
            var move = Starter(keys[1], ShedPath, At("S2", "a", 90));
            var result = new PatchEngine(scene).Apply(
                Doc(
                    new[]
                    {
                        Starter(keys[0], HopperPath, At("S2", "a", 50)),
                        needs == null ? move : Depends(move, needs),
                        extra,
                    }
                        .OfType<string>()
                        .ToArray()
                )
            );
            var moves = name == "no prerequisite" || name == "working prerequisite";
            Check(
                result.Outcomes[keys[0]].Applied == moves
                    && result.Outcomes[keys[1]].Applied == moves
                    && Entry(world, hopper) == (moves ? "S2|a|50" : "S2|a|90")
                    && shed.Distance == (moves ? 90 : 50),
                name + ", " + keys[0] + ": " + Entry(world, hopper) + " and " + shed.Distance
            );
        }
    }

    static void ARepairAppliesBeforeTheGameChecksTheMarker()
    {
        foreach (var activity in new[] { "", ",\"active\":false", ",\"active\":true" })
        {
            var (world, _, _, hopper, scene) = Setup();
            world.UnregisterOwn(hopper);
            hopper.Segment = "Sgone";
            var engine = new PatchEngine(scene);
            var json = Doc(Starter("repair", HopperPath, At("S2", "a", 80), extra: activity));
            var early = RuntimeRuns.Early(engine, json, "fixture", Hopper, hopper);
            Check(
                early?.Outcomes.TryGetValue("repair", out var repair) == true
                    && repair.Applied
                    && hopper.Active
                    && Entry(world, hopper) == "S2|a|80",
                "The track is repaired before the check and the marker stays as it is"
                    + activity
                    + ": "
                    + early?.EarlyRouteUnavailable
            );
            var loaded = engine.Apply(json, "fixture").Outcomes["repair"];
            Check(
                loaded.Applied && hopper.Segment == "S2" && hopper.Active != activity.Contains("false"),
                "The normal load sets the activity" + activity + ": " + loaded.Error
            );
        }
    }

    static void AnInvalidModificationIsNotRepairedEarly()
    {
        foreach (var extra in new[] { ",\"active\":\"false\"", ",\"active\":null", ",\"active\":0" })
        {
            var (world, _, _, hopper, scene) = Setup();
            world.UnregisterOwn(hopper);
            hopper.Segment = "Sgone";
            var engine = new PatchEngine(scene);
            var json = Doc(Starter("repair", HopperPath, At("S2", "a", 80), extra: extra));
            var early = RuntimeRuns.Early(engine, json, "fixture", Hopper, hopper);
            Check(
                early?.Outcomes.ContainsKey("repair") != true
                    && hopper.Segment == "Sgone"
                    && !engine.Apply(json, "fixture").Outcomes["repair"].Applied
                    && hopper.Segment == "Sgone",
                "An invalid modification changes nothing at either moment" + extra
            );
        }
    }

    static void DuplicateIdsAndNativeFailures()
    {
        var (world, wreck, shed, hopper, scene) = Setup();
        shed.Id = wreck.Id;
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), editor, new Store());
        editor.Session = session;
        var repair = session.SetMarkerId(Shed, "Mstarter-repair", null);
        Check(
            repair.Applied
                && shed.Id == "Mstarter-repair"
                && !shed.Active
                && shed.Distance == 50
                && !world.WreckOf(shed)
                && ReferenceEquals(NotNull(world.Setups().Reader(shed, out _)).Marker, shed)
                && Entry(world, wreck) == "S1|a|50",
            "Repair preserves inactive starter and other registration"
        );
        editor.Undo();
        Check(
            shed.Id == wreck.Id && !shed.Active && Entry(world, wreck) == "S1|a|50",
            "Undo preserves other starter registration"
        );

        (world, _, _, hopper, scene) = Setup();
        world.NoPositionAt = 25;
        var outcome = new PatchEngine(scene).Apply(Doc(Starter("fails", HopperPath, At("S1", "a", 28)))).Outcomes[
            "fails"
        ];
        var body = StarterCutRule.Body(world, new TrackLocation("S1", "a", 28), 10, out var error);
        Check(
            !outcome.Applied
                && outcome.Cause == FailureCause.InvalidDefinition
                && Entry(world, hopper) == "S2|a|90"
                && error != null
                && body.Count > 0,
            "Native walk failure refuses"
        );

        (world, _, _, hopper, scene) = Setup();
        world.Objects["World/Twin"] = new List<object>
        {
            new FakeMarker
            {
                Id = "Mhop",
                Segment = "S1",
                End = "a",
                Distance = 5,
                Active = false,
            },
        };
        world.Mutations = 0;
        var dup = new PatchEngine(scene).Apply(Doc(Starter("dup-id", HopperPath, At("S2", "a", 80)))).Outcomes[
            "dup-id"
        ];
        Check(
            !dup.Applied
                && dup.Failure == FailureKind.Refused
                && world.Mutations == 0
                && Entry(world, hopper) == "S2|a|90",
            "Duplicate marker ID refused before mutation"
        );

        var mw = new FakeMarkerWorld();
        var sign = new FakeMarker
        {
            Id = "Mi4f",
            Segment = "S9sc",
            End = "a",
            Distance = 2,
        };
        mw.Objects["Sign"] = new List<object> { sign };
        mw.Load(sign);
        var generic = new PatchEngine(new TrackMarkerScene(mw, Capability.Unchecked))
            .Apply(
                Doc(
                    "\"s\":{\"target\":{\"scene\":\"level4\",\"path\":\"Sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"starterPlacement\":{\"setup\":\"ewh-steam\",\"track\":"
                        + At("Nnew", "a", 3)
                        + "},\"dependsOn\":[]}"
                )
            )
            .Outcomes["s"];
        Check(
            !generic.Applied && generic.Failure == FailureKind.Refused && sign.Segment == "S9sc",
            "Generic marker refuses starter placement"
        );
    }

    static void ConvergenceRollbackAndCleanupBlock()
    {
        var (world, _, _, hopper, scene) = Setup();
        var engine = new PatchEngine(scene);
        var file = Doc(Starter("move-hopper", HopperPath, At("S2", "a", 80)));
        engine.Apply(file);
        var mutations = world.Mutations;
        Check(
            engine.Apply(file).Outcomes["move-hopper"].Applied
                && Entry(world, hopper) == "S2|a|80"
                && world.Mutations == mutations,
            "Converged marker skips redundant write"
        );
        hopper.Distance = 30;
        foreach (var b in world.Buckets.Values)
            b.Remove("Mhop");
        world.Load(hopper);
        Check(
            engine.Apply(file).Outcomes["move-hopper"].Applied && Entry(world, hopper) == "S2|a|80",
            "Drifted marker reapplies"
        );
        var (w2, _, session, _, _) = Session();
        w2.StickyRegistration = true;
        var failed = session.PlaceStarter(Hopper, new TrackLocation("S1", "a", 80));
        w2.StickyRegistration = false;
        Check(
            !failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && !session.Recheck(Hopper).Applied,
            "Recheck refuses while stray registration remains"
        );
    }

    static void EditingHistoryRemovalAndSave()
    {
        var (world, hopper, session, mapEditor, store) = Session();
        var placed = session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80));
        var item = Only(session);
        Check(
            placed.Applied
                && Entry(world, hopper) == "S2|a|80"
                && hopper.Position[0] == 20
                && NotNull((JProperty?)item.Parent).Name == "starter-ewh-int2"
                && (string?)NotNull(item["starterPlacement"])["setup"] == "ewh-steam"
                && (string?)NotNull(NotNull(item["starterPlacement"])["track"])["segment"] == "S2"
                && (double)NotNull(NotNull(NotNull(item["starterPlacement"])["track"])["distance"]) == 80
                && item["placement"] == null
                && item["active"] == null
                && item["relationships"] == null
                && (string?)NotNull(item["target"])["structure"] == StarterPlacementScene.Structure
                && session.HasStarterTrack(Hopper)
                && session.Changes(Hopper).Count == 1,
            "Place writes canonical entry"
        );
        Check(
            session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 90)).Reverted
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}")
                && Entry(world, hopper) == "S2|a|90",
            "Underlying location reverts"
        );

        (world, hopper, session, mapEditor, store) = Session();
        var before = session.ScenePatchFileText;
        foreach (
            var bad in new[]
            {
                new TrackLocation("Sgone", "a", 1),
                new TrackLocation("S1", "a", 999),
                new TrackLocation("S1", "a", 10),
                new TrackLocation("S1", "a", 45),
            }
        )
        {
            var refused = session.PlaceStarter(Hopper, bad);
            Check(
                !refused.Applied
                    && refused.Error != null
                    && session.ScenePatchFileText == before
                    && Entry(world, hopper) == "S2|a|90"
                    && !mapEditor.CanUndo,
                $"Invalid location refused: {bad.Display}"
            );
        }
        Check(
            session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 90)).Unchanged
                && !mapEditor.CanUndo
                && !session.ClearStarterTrack(Hopper).Applied
                && hopper.Position[0] == 20,
            "No-op edits record nothing"
        );
        var (pw, ph, ps, pm, _) = Session();
        Check(
            ps.Edit(Hopper, new Placement(new[] { 1001.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && ph.Position[0] == 1
                && Entry(pw, ph) == "S2|a|90"
                && pm.CanUndo,
            "A placement edit moves the object and keeps the setup's track location"
        );

        session.PlaceStarter(Hopper, new TrackLocation("S2", "a", 80));
        Check(
            session.ClearStarterTrack(Hopper).Applied
                && Entry(world, hopper) == "S2|a|90"
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Clear returns underlying location"
        );
        mapEditor.Undo();
        Check(
            Entry(world, hopper) == "S2|a|80" && mapEditor.Save() == null,
            "Undo restores cleared location and saves"
        );
        var saved = JObject.Parse(NotNull(store.Patch));
        var savedItem = NotNull((JObject?)NotNull(saved["modifications"]).Single().First);
        Check(
            (int)NotNull(saved["formatVersion"]) == 1
                && String.Join(",", savedItem.Properties().Select(p => p.Name)) == "target,starterPlacement,dependsOn"
                && String.Join(",", NotNull((JObject?)savedItem["starterPlacement"]).Properties().Select(p => p.Name))
                    == "setup,track"
                && String.Join(
                    ",",
                    NotNull((JObject?)NotNull(savedItem["starterPlacement"])["track"]).Properties().Select(p => p.Name)
                ) == "segment,end,distance",
            "Canonical member order written"
        );

        var reordered =
            "{\"modifications\":{\"starter-int2\":{\"dependsOn\":[],\"starterPlacement\":{\"track\":{\"distance\":80,\"end\":\"a\",\"segment\":\"S2\"},\"setup\":\"ewh-steam\"},\"target\":{\"structure\":\"starter-placement-v1\",\"component\":\"Track.TrackMarker\",\"path\":\""
            + HopperPath
            + "\",\"scene\":\"level4\"}}},\"sourceMap\":{\"mapId\":\"map\"},\"formatVersion\":1}";
        var (w3, h3, s2, m2, st2) = Session(reordered);
        Check(
            Entry(w3, h3) == "S2|a|90"
                && !s2.Outstanding(m2.NativeDirty).Contains(PatchEditingSession.PatchData)
                && s2.PlaceStarter(Hopper, new TrackLocation("S2", "a", 85)).Applied
                && m2.Save() == null,
            "Reordered file loads clean and saves"
        );
        var written = NotNull((JObject?)NotNull(JObject.Parse(NotNull(st2.Patch))["modifications"])["starter-int2"]);
        Check(
            String.Join(",", written.Properties().Select(p => p.Name)) == "target,starterPlacement,dependsOn"
                && String.Join(",", NotNull((JObject?)written["starterPlacement"]).Properties().Select(p => p.Name))
                    == "setup,track",
            "Saved reordered file uses canonical order"
        );
    }
}
