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

sealed class HeldMaskTerrain : IGroundMaskWorld
{
    internal object? Holder;
    internal Func<ObjectState>? Read;
    internal string HolderName = "Mask";
    internal double[] Offset = { 0, 0, 0 };
    internal double[]? Registered;
    internal int Rebuilds;
    internal bool FailRebuild,
        Built;
    Action<double[], double[]>? tileBuilt;
    public event Action<double[], double[]> TileBuilt
    {
        add => tileBuilt += value;
        remove => tileBuilt -= value;
    }
    ObjectState Now => NotNull(Read)();
    double[] Place =>
        (Now.Placement ?? throw new InvalidOperationException("The fake has no placement"))
            .Position.Select((v, i) => v + Offset[i])
            .ToArray();
    bool Active => Now.Active != false;

    void Sync()
    {
        if (!Active)
            Registered = null;
        else if (Registered == null)
            Registered = Place;
    }

    static double[] Axis(Placement at)
    {
        var f = Turn.Rotate(at.Rotation, new[] { 0.0, 0, 1 });
        var l = Math.Sqrt(f[0] * f[0] + f[2] * f[2]);
        return new[] { f[0] / l, 0, f[2] / l };
    }

    double[]? registeredAxis;

    public IReadOnlyList<GroundMaskState> Masks(object target)
    {
        if (!ReferenceEquals(target, Holder))
            return Array.Empty<GroundMaskState>();
        Sync();
        var at = Now.Placement;
        if (Registered != null && registeredAxis == null)
            registeredAxis = Axis(NotNull(at));
        if (Registered == null)
            registeredAxis = null;
        var registrations =
            Registered == null
                ? Array.Empty<GroundMaskRegistration>()
                : new[] { new GroundMaskRegistration(Registered, registeredAxis) };
        return new[]
        {
            new GroundMaskState("mask", HolderName, Active, true, Place, Axis(NotNull(at)), 1, registrations, 0, Place),
        };
    }

    public void Rebuild(object target, string id)
    {
        if (FailRebuild)
            throw new InvalidOperationException("mask injected");
        Rebuilds++;
        Registered = Place;
        registeredAxis = Axis(NotNull(Now.Placement));
        Built = false;
    }

    public bool TileLoaded(double[] position) => true;

    public void InvalidateTile(double[] position)
    {
        Built = false;
    }

    public bool TerrainIdle => Built;
    double ITerrainWorld.Now => 0;

    internal void BuildTiles(IEnumerable<double[]> places)
    {
        Built = true;
        foreach (var p in places)
            tileBuilt?.Invoke(
                new[] { Math.Floor(p[0]), 0, Math.Floor(p[2]) },
                new[] { Math.Floor(p[0]) + 1, 0, Math.Floor(p[2]) + 1 }
            );
    }
}

static class GroundMaskTests
{
    const string SceneName = "BushnellWhittier-MapManager",
        Station = "World/Large Scenery/Rhodo/Rhodo Station",
        Foundation = Station + "/Foundation",
        Bench = Station + "/Bench",
        RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask";
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        Serialized =  { 1100, 10, 20 },
        Near =  { 1110, 10, 20 },
        Far =  { 1700, 12, 40 };
    static readonly string[] RetriedTiles =  { "3,0", "3,0" },
        MaskHolderComponents =  { "UnityEngine.Transform", "Map.Runtime.MaskComponents.CircleMapMask" },
        LightComponents =  { "UnityEngine.Light" };
    static readonly TargetIdentity StationId = new TargetIdentity(
        SceneName,
        Station,
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );

    sealed class Stop : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeMaskWorld Terrain;
        public readonly GroundMasks Masks;
        public readonly FakeGroup Group = new FakeGroup
        {
            Parts = new List<FakePart>(),
            Cullers = new List<FakeCuller>(),
            RootCulling = null,
        };
        public readonly FakePart Slab,
            Seat;
        public readonly FakeMask Mask;
        public readonly PatchEngine Engine;

        public Stop(bool onPart = false, bool flattens = false, double[]? curveOffset = null)
        {
            Terrain = new FakeMaskWorld(World);
            Masks = new GroundMasks(Terrain);
            Slab = Group.Add(new FakePart { Id = "Foundation#1", Offset = new[] { 0.0, 0, 4 } });
            Seat = Group.Add(new FakePart { Id = "Bench#2", Offset = new[] { 3.0, 0, 0 } });
            World.Objects[Station] = new List<object> { Group };
            World.PartsAt[Foundation] = new List<object> { Slab };
            World.PartsAt[Bench] = new List<object> { Seat };
            World.SetActive(Group, true);
            World.Mutations = 0;
            Mask = Terrain.Add(
                new FakeMask
                {
                    Id = "mask",
                    Holder = onPart ? "Foundation" : "Rhodo Station",
                    Group = Group,
                    On = onPart ? Slab : null,
                    Degrees = 30,
                    Flattens = flattens,
                    CurveOffset = curveOffset,
                }
            );
            Terrain.BuildTiles();
            Engine = new PatchEngine(Scene(this));
        }

        public void Dispose()
        {
            Masks.Dispose();
            World.Dispose();
        }

        public double[] At(object handle) =>
            (
                (
                    handle is FakeGroup group
                        ? World.Observe(group).Root.Placement
                        : World.ObservePart(handle).Part.Placement
                ) ?? throw new InvalidOperationException("The fake has no placement")
            ).Position.ToArray();

        public bool RegisteredOnceAt(double[] centre, double yaw) =>
            Terrain.Store.Count == 1
            && Mask.Keys.Count == 1
            && Close(Terrain.Store[Mask.Keys[0]].Centre, centre)
            && TestAssert.Near(
                Terrain.Store[Mask.Keys[0]].Axis,
                new[] { Math.Sin(yaw * Math.PI / 180), 0, Math.Cos(yaw * Math.PI / 180) }
            );

        public string Where() =>
            "group "
            + N(At(Group))
            + "; "
            + String.Join(
                "; ",
                Terrain.Store.Values.Select(r => "registration " + N(r.Centre) + " axis " + N(NotNull(r.Axis)))
            );
    }

    static SceneCapabilities Scene(Stop f)
    {
        var holds = new PartHolds();
        var scene = new SceneCapabilities(() => f.World.Maps, null);
        scene.Add(new SceneObjects(f.World, holds: holds, masks: f.Masks));
        scene.Add(new ChildObjects(f.World, holds, masks: f.Masks));
        return scene;
    }

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(
        string id,
        string path,
        string structure,
        double[]? position = null,
        bool? active = null,
        double yaw = 0,
        double[]? rotation = null
    ) =>
        SceneMod(
            id,
            SceneName,
            path,
            "UnityEngine.Transform",
            structure,
            position,
            position == null ? null : rotation ?? Turn.Yaw(yaw),
            active
        );

    static string GroupMod(
        string id,
        double[]? position = null,
        bool? active = null,
        double yaw = 0,
        double[]? rotation = null
    ) => Mod(id, Station, SceneObjects.Structure, position, active, yaw, rotation);

    static string PartMod(string id, string path, double[]? position = null, bool? active = null, double yaw = 0) =>
        Mod(id, path, ChildObjects.Structure, position, active, yaw);

    static string MarkerMod(string id, string path, double x) =>
        SceneMod(id, "BushnellWhittier", path, "Track.TrackMarker", "track-marker-v1", new[] { x, 1, 2 });

    static (Store, NativeMapEditor, PatchEditingSession) Session(Stop f, Store? store = null)
    {
        store = store ?? new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        return (store, mapEditor, session);
    }

    public static void Run()
    {
        NearbyTerrainWritesMergeWithinFiveCentimetres();
        TheNextWorldKeepsTheMaskMembersWhenTheEarlierHostIsDestroyed();
        foreach (var flattens in new[] { false, true })
        {
            GroupMoveCarriesTheMaskOfItsRoot(flattens);
            PartMoveCarriesTheMaskItHolds(flattens);
            ActivityReleasesAndRegistersTheMask(flattens);
            FailureAfterMutationRestoresTheMask(flattens);
            EditingHistorySaveAndReload(flattens);
        }
        HeldMaskPartStaysWhenItsGroupMoves();
        MaskTheEditLeavesAloneIsNotJudged();
        SmallMovesDoNotLeaveTheMaskBehind();
        FailedSecondRebuildRestoresAndWaitsForTerrain();
        HeightOnlyMoveRebuildsTheFlatteningMask();
        CurveMaskFollowsItsHolderPose();
        RefusedLoadMoveShowsAsRefused();
        TerrainWriteFailureIsIdentifiableAndRetryable();
        InventoryListsTheStationsAndDepotsWithTheirParts();
        MarkerRootAndSceneMaskWiring();
        BoardMaskRules();
        Console.WriteLine("PASS: ground masks");
    }

    static void TheNextWorldKeepsTheMaskMembersWhenTheEarlierHostIsDestroyed()
    {
        var availability = new WorldOwnedFlag();
        object earlier = new object(),
            next = new object();
        availability.Take(earlier);
        availability.Release(earlier);
        Assert(!availability.Held, "Released world gives up members");
        availability.Take(next);
        availability.Release(earlier);
        Assert(availability.Held, "Earlier release keeps next members");
        availability.Release(null);
        Assert(availability.Held, "Null host releases nothing");
        availability.Release(next);
        Assert(!availability.Held, "Owning teardown clears members");
    }

    sealed class BuiltTerrain : ITerrainWorld
    {
        public bool TileLoaded(double[] position) => true;

        public void InvalidateTile(double[] position) { }

        public bool TerrainIdle => true;
        public double Now => 0;
        public event Action<double[], double[]> TileBuilt
        {
            add { }
            remove { }
        }
    }

    static void NearbyTerrainWritesMergeWithinFiveCentimetres()
    {
        using var output = new TerrainOutput(new BuiltTerrain());
        var target = new object();
        output.Track(target, new[] { 100.0, 5, 200 });
        output.Track(target, new[] { 100.04, 5, 200.03 });
        Assert(output.Output(target).Outstanding.Count == 1, "Writes within 0.05 m merge");
        output.Track(target, new[] { 100.06, 5, 200 });
        var list = output.Output(target).Outstanding;
        Assert(list.Count == 2, "Write 0.06 m away tracks separately");
    }

    static void GroupMoveCarriesTheMaskOfItsRoot(bool flattens)
    {
        var f = new Stop(flattens: flattens);
        Assert(f.RegisteredOnceAt(Serialized, 30), "Initial registration");
        var doc = Doc(GroupMod("move-station", Far, yaw: 40));
        Assert(
            f.Engine.Apply(doc).Outcomes["move-station"].Applied
                && Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 70),
            "Group move carries mask: " + f.Where()
        );
        var output = f.Masks.Output(f.Group);
        Assert(
            output.Outstanding.Count == 2
                && !output.Settled
                && output.Error == null
                && output.Outstanding.Any(l => l.Contains("x=1100,"))
                && output.Outstanding.Any(l => l.Contains("x=1700,")),
            "Old and new tiles outstanding"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        var rebuilds = f.Terrain.Rebuilds;
        Assert(f.Masks.Output(f.Group).Settled && f.Masks.Output(f.Group).Completed.Count == 2, "Tiles complete");
        Assert(
            f.Engine.Apply(doc).Outcomes["move-station"].Applied
                && f.RegisteredOnceAt(Far, 70)
                && f.Terrain.Rebuilds == rebuilds
                && f.Masks.Output(f.Group).Settled,
            "Repeated apply skips rebuild"
        );
        var shifted = new Stop(flattens: flattens);
        shifted.World.Origin = 1010;
        Assert(
            shifted.Engine.Apply(doc).Outcomes["move-station"].Applied && shifted.RegisteredOnceAt(Far, 70),
            "Origin shift reaches same registration"
        );
    }

    static void PartMoveCarriesTheMaskItHolds(bool flattens)
    {
        var f = new Stop(onPart: true, flattens: flattens);
        Assert(f.RegisteredOnceAt(new[] { 1100.0, 10, 24 }, 30), "Mask starts at part");
        Assert(
            f.Engine.Apply(Doc(PartMod("move-foundation", Foundation, new[] { 1150.0, 10, 60 }, yaw: 90)))
                .Outcomes["move-foundation"]
                .Applied
                && f.RegisteredOnceAt(new[] { 1150.0, 10, 60 }, 120)
                && Close(f.At(f.Group), Serialized)
                && Close(f.At(f.Seat), new[] { 1103.0, 10, 20 })
                && f.Masks.Output(f.Slab).Outstanding.Count == 2
                && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Mask follows moved part"
        );
        var other = new Stop(onPart: true, flattens: flattens);
        var rebuilds = other.Terrain.Rebuilds;
        Assert(
            other
                .Engine.Apply(Doc(PartMod("move-bench", Bench, new[] { 1120.0, 10, 30 })))
                .Outcomes["move-bench"]
                .Applied
                && other.Terrain.Rebuilds == rebuilds
                && other.RegisteredOnceAt(new[] { 1100.0, 10, 24 }, 30),
            "Other part leaves mask untouched"
        );
        var whole = new Stop(onPart: true, flattens: flattens);
        Assert(
            whole.Engine.Apply(Doc(GroupMod("move-station", Near))).Outcomes["move-station"].Applied
                && whole.RegisteredOnceAt(new[] { 1110.0, 10, 24 }, 30),
            "Group move carries part mask"
        );
    }

    static void MaskTheEditLeavesAloneIsNotJudged()
    {
        var f = new Stop(onPart: true);
        f.Mask.Reported = 2;
        var rebuilds = f.Terrain.Rebuilds;
        Assert(
            f.Engine.Apply(Doc(PartMod("move-bench", Bench, new[] { 1120.0, 10, 30 }))).Outcomes["move-bench"].Applied
                && f.Terrain.Rebuilds == rebuilds,
            "Unrelated move ignores mask"
        );
        Assert(
            new PatchEngine(Scene(f))
                .Apply(Doc(PartMod("hide-bench", Bench, active: false)))
                .Outcomes["hide-bench"]
                .Applied
                && !f.Seat.Active
                && f.Terrain.Rebuilds == rebuilds
                && f.RegisteredOnceAt(new[] { 1100.0, 10, 24 }, 30),
            "Unrelated disable ignores mask"
        );
        var moved = new PatchEngine(Scene(f))
            .Apply(Doc(PartMod("move-foundation", Foundation, new[] { 1150.0, 10, 60 })))
            .Outcomes["move-foundation"];
        Assert(
            !moved.Applied && moved.Failure == FailureKind.IncompleteCleanup,
            "Holder move verifies mask: " + moved.Failure + " / " + moved.Error
        );
    }

    static void SmallMovesDoNotLeaveTheMaskBehind()
    {
        var f = new Stop();
        foreach (var x in new[] { 1100.06, 1100.12, 1100.18, 1100.24 })
            Assert(
                new PatchEngine(Scene(f)).Apply(Doc(GroupMod("nudge", new[] { x, 10, 20 }))).Outcomes["nudge"].Applied,
                "Nudge applies at " + x
            );
        Assert(
            f.RegisteredOnceAt(new[] { 1100.24, 10, 20 }, 30),
            "Small steps accumulate and rebuild mask: " + f.Where()
        );
    }

    static void FailedSecondRebuildRestoresAndWaitsForTerrain()
    {
        var f = new Stop();
        var second = f.Terrain.Add(
            new FakeMask
            {
                Id = "second",
                Holder = "Foundation",
                Group = f.Group,
                On = f.Slab,
            }
        );
        f.Terrain.BuildTiles();
        f.Terrain.FailAttempt = f.Terrain.Attempts + 2;
        var outcome = f.Engine.Apply(Doc(GroupMod("move-station", Far))).Outcomes["move-station"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.AwaitingOutput
                && NotNull(outcome.Error).Contains("mask injected")
                && Close(f.At(f.Group), Serialized)
                && f.Terrain.Store.Count == 2
                && Close(f.Terrain.Store[f.Mask.Keys.Single()].Centre, Serialized)
                && Close(f.Terrain.Store[second.Keys.Single()].Centre, new[] { 1100.0, 10, 24 }),
            "Placement and both masks restored: " + outcome.Failure + " / " + outcome.Error
        );
        var output = f.Masks.Output(f.Group);
        Assert(
            output.Outstanding.Count == 2
                && output.Error == null
                && output.Outstanding.Any(l => l.Contains("x=1100,"))
                && output.Outstanding.Any(l => l.Contains("x=1700,")),
            "Restored output outstanding"
        );
        var again = f.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
        Assert(
            !again.Applied && again.Failure == FailureKind.AwaitingOutput && Close(f.At(f.Group), Serialized),
            "Next edit waits for terrain"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            f.Masks.Output(f.Group).Settled
                && f.Masks.Output(f.Group).Completed.Count == 2
                && f.Engine.Apply(Doc(GroupMod("later", Near))).Outcomes["later"].Applied
                && Close(f.At(f.Group), Near)
                && f.Terrain.Store.Count == 2,
            "Settled terrain lifts guard"
        );
    }

    static void RefusedLoadMoveShowsAsRefused()
    {
        var f = new Stop();
        f.World.PlacementRefused[f.Group] = new Refusal(RefusalCode.Other, "The station can't be placed in this test.");
        var text = Doc(GroupMod("move-station", Far));
        Assert(
            f.Engine.Apply(text, "author/pack").Outcomes["move-station"].Failure == FailureKind.Refused,
            "Load refuses move"
        );
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(
            f.Engine,
            mapEditor,
            new Store { Patch = text },
            scenePatchFileKey: "author/pack"
        );
        mapEditor.Session = session;
        var refusal = session.Refusal(StationId);
        Assert(
            refusal != null && session.IsChanged(StationId) && session.Changes(StationId).Count == 1,
            "Session exposes refusal"
        );
        Assert(
            new PatchEditingSession(
                f.Engine,
                new NativeMapEditor(),
                new Store { Patch = text },
                scenePatchFileKey: "other/pack"
            ).Refusal(StationId) == null,
            "Other key sees no refusal"
        );
        Assert(
            session.Remove(StationId).Applied && session.Refusal(StationId) == null && !session.IsChanged(StationId),
            "Remove clears refusal"
        );
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null
                && session.Refusal(StationId) != null
                && Close(f.At(f.Group), Serialized),
            "Undo restores refusal"
        );
    }

    static void HeldMaskPartStaysWhenItsGroupMoves()
    {
        var f = new Stop(onPart: true);
        var held = new[] { 1150.0, 10, 60 };
        var moved = new[] { 1160.0, 10, 60 };
        Assert(
            f.Engine.Apply(Doc(PartMod("hold-foundation", Foundation, held), GroupMod("move-station", Near)))
                .Outcomes.Values.All(o => o.Applied)
                && Close(f.At(f.Group), Near)
                && Close(f.At(f.Slab), moved)
                && f.RegisteredOnceAt(moved, 30),
            "Held mask part moves with group"
        );
    }

    static void HeightOnlyMoveRebuildsTheFlatteningMask()
    {
        var f = new Stop(flattens: true);
        var raised = new[] { 1100.0, 74, 20 };
        var rebuilds = f.Terrain.Rebuilds;
        Assert(
            f.Engine.Apply(Doc(GroupMod("raise-station", raised))).Outcomes["raise-station"].Applied
                && Close(f.At(f.Group), raised)
                && f.Terrain.Rebuilds == rebuilds + 1
                && f.RegisteredOnceAt(raised, 30)
                && f.Masks.Output(f.Group).Outstanding.Single().Contains("x=1100, z=20"),
            "Height move rebuilds flattening mask"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(f.Masks.Output(f.Group).Settled && f.Masks.Output(f.Group).Completed.Count == 1, "Write completes");
        var lowered = new[] { 1100.0, 9.95, 20 };
        Assert(
            new PatchEngine(Scene(f)).Apply(Doc(GroupMod("raise-station", lowered))).Outcomes["raise-station"].Applied
                && f.RegisteredOnceAt(lowered, 30)
                && f.Terrain.Rebuilds == rebuilds + 2,
            "Lower rebuilds again"
        );
        var plain = new Stop();
        rebuilds = plain.Terrain.Rebuilds;
        Assert(
            plain.Engine.Apply(Doc(GroupMod("raise-station", raised))).Outcomes["raise-station"].Applied
                && plain.Terrain.Rebuilds == rebuilds
                && plain.Masks.Output(plain.Group).Outstanding.Count == 0,
            "Non-flattening mask skips height rebuild"
        );
    }

    static void CurveMaskFollowsItsHolderPose()
    {
        var offset = new[] { 0.0, 3, 10 };
        double[] Expected(double[] pos, double[] rot)
        {
            var t = Turn.Rotate(rot, offset);
            return new[] { pos[0] + t[0], pos[1] + t[1], pos[2] + t[2] };
        }
        double[] Registered(Stop stop) => stop.Terrain.Store[stop.Mask.Keys.Single()].Centre.ToArray();
        var f = new Stop(flattens: true, curveOffset: offset);
        Assert(
            f.Engine.Apply(Doc(GroupMod("move-station", Far, yaw: 40))).Outcomes["move-station"].Applied
                && Close(Registered(f), Expected(Far, Turn.Yaw(40))),
            "Move carries curve"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        var raised = new[] { Far[0], Far[1] + 20, Far[2] };
        var rebuilds = f.Terrain.Rebuilds;
        Assert(
            new PatchEngine(Scene(f))
                .Apply(Doc(GroupMod("move-station", raised, yaw: 40)))
                .Outcomes["move-station"]
                .Applied
                && f.Terrain.Rebuilds == rebuilds + 1
                && Close(Registered(f), Expected(raised, Turn.Yaw(40)))
                && f.Masks.Output(f.Group).Outstanding.Count == 1,
            "Height rebuilds curve"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        var pitch = Turn.Multiply(
            Turn.Yaw(40),
            new[] { Math.Sin(5 * Math.PI / 180), 0, 0, Math.Cos(5 * Math.PI / 180) }
        );
        rebuilds = f.Terrain.Rebuilds;
        Assert(
            new PatchEngine(Scene(f))
                .Apply(Doc(GroupMod("move-station", raised, rotation: pitch)))
                .Outcomes["move-station"]
                .Applied
                && f.Terrain.Rebuilds == rebuilds + 1
                && Close(Registered(f), Expected(raised, pitch)),
            "Pitch rebuilds curve"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        rebuilds = f.Terrain.Rebuilds;
        var at = raised.ToArray();
        for (var step = 1; step <= 4; step++)
        {
            at = new[] { at[0], at[1] + 0.06, at[2] };
            Assert(
                new PatchEngine(Scene(f))
                    .Apply(Doc(GroupMod("move-station", at, rotation: pitch)))
                    .Outcomes["move-station"]
                    .Applied
                    && Math.Abs(Registered(f)[1] - Expected(at, pitch)[1]) <= 0.1,
                "Step " + step
            );
            f.Terrain.BuildTiles();
            f.Masks.Poll();
        }
        Assert(
            f.Terrain.Rebuilds > rebuilds
                && new PatchEngine(Scene(f))
                    .Apply(Doc(GroupMod("move-station", at, rotation: pitch)))
                    .Outcomes["move-station"]
                    .Applied
                && f.Masks.Output(f.Group).Settled,
            "Small steps accumulate then settle"
        );
        var stuck = new Stop(flattens: true, curveOffset: offset);
        stuck.Mask.StuckHeight = Registered(stuck)[1];
        var refused = stuck
            .Engine.Apply(Doc(GroupMod("raise-station", new[] { Serialized[0], Serialized[1] + 5, Serialized[2] })))
            .Outcomes["raise-station"];
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.AwaitingOutput
                && Close(stuck.At(stuck.Group), Serialized),
            "Stuck curve height restores: " + refused.Failure + " / " + refused.Error
        );
    }

    static void ActivityReleasesAndRegistersTheMask(bool flattens)
    {
        var f = new Stop(flattens: flattens);
        Assert(
            f.Engine.Apply(Doc(GroupMod("hide", active: false))).Outcomes["hide"].Applied
                && f.Terrain.Store.Count == 0
                && f.Mask.Keys.Count == 0
                && f.Masks.Output(f.Group).Outstanding.Count == 1,
            "Disable releases mask"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            new PatchEngine(Scene(f)).Apply(Doc(GroupMod("hide", Near, false))).Outcomes["hide"].Applied
                && f.Terrain.Store.Count == 0
                && f.Masks.Output(f.Group).Settled,
            "Disabled move registers nothing"
        );
        Assert(
            new PatchEngine(Scene(f)).Apply(Doc(GroupMod("show", active: true))).Outcomes["show"].Applied
                && f.RegisteredOnceAt(Near, 30),
            "Enable registers at new place"
        );
    }

    static void FailureAfterMutationRestoresTheMask(bool flattens)
    {
        var f = new Stop(flattens: flattens);
        f.Terrain.FailRebuildCount = 1;
        var outcome = f.Engine.Apply(Doc(GroupMod("move-station", Far, yaw: 40))).Outcomes["move-station"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && Close(f.At(f.Group), Serialized)
                && f.RegisteredOnceAt(Serialized, 30)
                && f.Masks.Output(f.Group).Settled
                && f.Terrain.Store.Count == 1
                && f.Engine.Apply(Doc(GroupMod("later", Far))).Outcomes["later"].Applied
                && f.RegisteredOnceAt(Far, 30),
            "Failed rebuild restores cleanly"
        );
        var stuck = new Stop(flattens: flattens);
        stuck.Terrain.Add(
            new FakeMask
            {
                Id = "second",
                Holder = "Foundation",
                Group = stuck.Group,
                On = stuck.Slab,
            }
        );
        stuck.Terrain.FailAfterRebuilds = stuck.Terrain.Rebuilds + 1;
        Assert(
            stuck.Engine.Apply(Doc(GroupMod("move-station", Far))).Outcomes["move-station"].Failure
                == FailureKind.IncompleteCleanup,
            "Incomplete cleanup"
        );
        stuck.Terrain.FailAfterRebuilds = -1;
        var mutations = stuck.World.Mutations;
        var retry = stuck.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
        Assert(
            !retry.Applied && retry.Failure == FailureKind.Blocked && stuck.World.Mutations == mutations,
            "Retry blocked"
        );
        var part = new Stop(onPart: true, flattens: flattens);
        part.Terrain.FailRebuildCount = 1;
        outcome = part.Engine.Apply(Doc(PartMod("move-foundation", Foundation, Far))).Outcomes["move-foundation"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && part.RegisteredOnceAt(new[] { 1100.0, 10, 24 }, 30),
            "Part move failure restored"
        );
    }

    static void TerrainWriteFailureIsIdentifiableAndRetryable()
    {
        var f = new Stop();
        var (_, mapEditor, session) = Session(f);
        Assert(session.Edit(StationId, new Placement(Far, Upright), null).Applied, "Move applies");
        f.Terrain.PendingTiles.Remove("3,0");
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        f.Terrain.Clock = TerrainOutput.Timeout + 1;
        f.Masks.Poll();
        var output = session.Output(StationId);
        Assert(
            output.Error != null
                && output.Completed.Count == 1
                && output.Outstanding.Count == 1
                && !output.Settled
                && output.Completed[0].Contains("x=1100,")
                && output.Outstanding[0].Contains("x=1700,")
                && f.Masks.Failures.Count() == 1
                && Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 30),
            "Timed-out write identifiable"
        );
        Assert(mapEditor.Save() == null && !session.Output(StationId).Settled, "Save keeps unsettled state");
        Assert(
            session.RetryOutput(StationId).Applied
                && session.RetryOutput(StationId).Applied
                && f.Terrain.Invalidated.SequenceEqual(RetriedTiles)
                && session.Output(StationId).Error == null
                && !session.Output(StationId).Settled
                && f.RegisteredOnceAt(Far, 30),
            "Retry invalidates outstanding tile"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            session.Output(StationId).Settled
                && session.Output(StationId).Completed.Count == 2
                && !f.Masks.Failures.Any()
                && !session.RetryOutput(StationId).Applied,
            "Retry settles"
        );
    }

    static void EditingHistorySaveAndReload(bool flattens)
    {
        var f = new Stop(flattens: flattens);
        var (store, mapEditor, session) = Session(f);
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        var none = Array.Empty<string>();
        void Persistence(bool dirty, string[] outstanding, string step) =>
            Assert(
                mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding),
                step
            );
        Assert(
            session.Edit(StationId, new Placement(Far, Turn.Yaw(40)), null).Applied && f.RegisteredOnceAt(Far, 70),
            "Move applies"
        );
        Persistence(true, all, "After move");
        mapEditor.Undo();
        Assert(Close(f.At(f.Group), Serialized) && f.RegisteredOnceAt(Serialized, 30), "Undo");
        Persistence(false, none, "Clean");
        mapEditor.Redo();
        Assert(
            Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 70)
                && session.Output(StationId).Outstanding.Count == 2,
            "Redo tracks terrain"
        );
        Persistence(true, all, "Dirty");
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            session.Output(StationId).Settled
                && session.Remove(StationId).Applied
                && Close(f.At(f.Group), Serialized)
                && f.RegisteredOnceAt(Serialized, 30),
            "Settle and remove"
        );
        mapEditor.Undo();
        Assert(
            f.RegisteredOnceAt(Far, 70)
                && mapEditor.Save() == null
                && store.Info.Contains("crankyant/scene-patcher >=0.5.0")
                && (int)NotNull(JObject.Parse(NotNull(store.Patch))["formatVersion"]) == 1,
            "Undo removal and save"
        );
        Persistence(false, none, "After Save");
        var fresh = new Stop(flattens: flattens);
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.Single().Applied
                && fresh.RegisteredOnceAt(Far, 70)
                && fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.RegisteredOnceAt(Far, 70),
            "Reload and reapply"
        );
        var strict = new Store
        {
            Info =
                "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}",
        };
        var (_, strictEditor, kept) = Session(new Stop(flattens: flattens), strict);
        Assert(
            kept.Edit(StationId, new Placement(Far, Upright), null).Applied
                && strictEditor.Save() == null
                && strict.Info.Contains(">=0.9.0")
                && !strict.Info.Contains(">=0.5.0"),
            "Stricter dependency kept"
        );
    }

    static Node SmallStation(string name) =>
        new Node(
            name,
            new Node("Station").With("Helpers.PropInstance"),
            new Node("Spotlight Outdoor (3)").With("UnityEngine.Light", "Effects.NightLightController").Solid(),
            new Node("Mask").With(RectangleMask),
            new Node(
                "Sign-Station Synchronized",
                new Node("Text").With("TMPro.TextMeshPro").Solid(),
                new Node("Sign-Station").Solid()
            )
            {
                SynchronizedText = "Station",
            }.With("Helpers.TextSynchronizer"),
            new Node(
                "Sign-Station Synchronized (1)",
                new Node("Text").With("TMPro.TextMeshPro").Solid(),
                new Node("Sign-Station").Solid()
            )
            {
                SynchronizedText = "Station",
            }.With("Helpers.TextSynchronizer")
        );

    static Node Depot(string name) =>
        new Node(
            name,
            new Node(
                "Southern Railway Combination Depot Heath Springs, SC (1)",
                new Node("Wall").Solid(),
                new Node("Clock").With("RollingStock.ClockController")
            ),
            new Node("Mask").With(RectangleMask)
        );

    static readonly string[][] Stations =
    {
        new[] { "Alarka Jct", "Alarka Jct Station" },
        new[] { "Cochran", "Cochran flagstopstation" },
        new[] { "Ela", "flagstopstation" },
        new[] { "Nantahala", "Nantahala Station" },
        new[] { "Rhodo", "Rhodo Station" },
        new[] { "Topton", "Topton Station" },
        new[] { "Wilmot", "Wilmot Station" },
    };
    static readonly string[][] Depots =
    {
        new[] { "Alarka", "Alarka Depot" },
        new[] { "Almond", "Almond Depot" },
        new[] { "Sylva", "Sylva Depot" },
        new[] { "Whittier", "Southern Combination Depot" },
    };

    static void InventoryListsTheStationsAndDepotsWithTheirParts()
    {
        var hemingway = SmallStation("Hemingway flagstopstation")
            .With("Track.TrackMarker", "Track.TrackRelativePosition")
            .Family();
        var towns = Stations
            .Select(s => new Node(s[0], SmallStation(s[1])))
            .Concat(Depots.Select(d => new Node(d[0], Depot(d[1]))))
            .Append(new Node("Hemingway", hemingway))
            .ToArray();
        var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(towns)));
        var parts = SceneObjectRules.Parts(verdicts).ToDictionary(p => p.Path, p => p);
        foreach (var item in Stations.Concat(Depots))
        {
            var path = "World/Large Scenery/" + item[0] + "/" + item[1];
            var v = verdicts.SingleOrDefault(x => x.Path == path);
            Assert(
                v?.Disposition == GroupDisposition.Group && parts[path + "/Mask"].Disposition == PartDisposition.Part,
                path
            );
        }
        var rhodo = "World/Large Scenery/Rhodo/Rhodo Station/";
        Assert(
            parts[rhodo + "Station"].Disposition == PartDisposition.NotListed
                && parts[rhodo + "Station"].Reason == SceneObjectRules.NoPhysicalPresence,
            "Prop instance excluded"
        );
        Assert(
            verdicts
                .SingleOrDefault(v => v.Path == "World/Large Scenery/Hemingway/Hemingway flagstopstation")
                ?.Disposition == GroupDisposition.ExistingFamily,
            "Hemingway keeps marker family"
        );
        Assert(
            !SceneObjectRules.Exclusions.Any(e =>
                e.Component.StartsWith(SceneObjectRules.GroundMasks, StringComparison.Ordinal)
            )
                && SceneObjectRules.HoldsGroundMask(MaskHolderComponents)
                && !SceneObjectRules.HoldsGroundMask(LightComponents)
                && !SceneObjectRules.HoldsGroundMask(null),
            "HoldsGroundMask rules"
        );
    }

    internal static void HeldMaskFollowsItsHolder(
        string family,
        Func<GroundMasks, (object Holder, SceneTargetHandler Scene)> setup,
        string move,
        string holderName = "Mask",
        double[]? offset = null
    )
    {
        (object Holder, SceneTargetHandler Scene, HeldMaskTerrain Terrain, GroundMasks Masks) Fresh()
        {
            var terrain = new HeldMaskTerrain { HolderName = holderName, Offset = offset ?? new double[3] };
            var masks = new GroundMasks(terrain);
            var (holder, scene) = setup(masks);
            terrain.Holder = holder;
            terrain.Read = () => scene.Read(holder);
            terrain.Masks(holder);
            return (holder, scene, terrain, masks);
        }
        var f = Fresh();
        var serialized = NotNull(f.Terrain.Registered).ToArray();
        var outcome = new PatchEngine(f.Scene).Apply(move).Outcomes.Values.Single();
        var now = (f.Scene.Read(f.Holder).Placement ?? throw new InvalidOperationException("The fake has no placement"))
            .Position.Select((v, i) => v + (offset?[i] ?? 0))
            .ToArray();
        Assert(
            outcome.Applied
                && f.Terrain.Rebuilds == 1
                && TestAssert.Near(f.Terrain.Registered, now)
                && !Close(now, serialized),
            family + " carries mask"
        );
        var output = f.Scene.Output(f.Holder);
        Assert(output.Outstanding.Count == 2 && output.Error == null, family + " reports terrain output");
        f.Terrain.BuildTiles(new[] { serialized, now });
        f.Masks.Poll();
        Assert(f.Scene.Output(f.Holder).Settled, family + " output settles");
        var g = Fresh();
        var place = (
            g.Scene.Read(g.Holder).Placement ?? throw new InvalidOperationException("The fake has no placement")
        ).Position.ToArray();
        var registered = NotNull(g.Terrain.Registered).ToArray();
        g.Terrain.FailRebuild = true;
        var failed = new PatchEngine(g.Scene).Apply(move).Outcomes.Values.Single();
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && TestAssert.Near(g.Scene.Read(g.Holder).Placement?.Position, place)
                && TestAssert.Near(g.Terrain.Registered, registered),
            family + " restores failed rebuild"
        );
    }

    static (FakeMarkerWorld world, FakeMarker marker) MarkerSetup(string path, string id)
    {
        var world = new FakeMarkerWorld();
        var marker = new FakeMarker
        {
            Id = id,
            Segment = "S9sc",
            End = "a",
            Distance = 46.52,
        };
        world.Objects[path] = new List<object> { marker };
        world.Load(marker);
        world.Relative(marker);
        return (world, marker);
    }

    static void MarkerRootAndSceneMaskWiring()
    {
        const string hemingway = "World/Large Scenery/Hemingway/Hemingway flagstopstation",
            whistle = "World/Signs/Sign-Whistle Masked";
        var (world, marker) = MarkerSetup(hemingway, "Mo0j");
        var terrain = new MarkerTerrain(world, marker);
        var masks = new GroundMasks(terrain);
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Unchecked, masks));
        Assert(
            engine.Apply(Doc(MarkerMod("move", hemingway, 1160))).Outcomes["move"].Applied
                && terrain.Registered.Count == 1
                && Close(terrain.Registered[0], new[] { 1160.0, 1, 2 })
                && terrain.Rebuilds == 1
                && masks.Output(marker).Completed.Count + masks.Output(marker).Outstanding.Count == 2,
            "Marker rebuilds and tracks terrain"
        );
        terrain.Flattens = true;
        Assert(
            engine.Apply(Doc(MarkerMod("again", hemingway, 1220))).Outcomes["again"].Applied
                && Close(terrain.Registered[0], new[] { 1220.0, 1, 2 })
                && terrain.Rebuilds == 2,
            "Flattening mask follows marker"
        );

        var (w2, m2) = MarkerSetup(hemingway, "Mo0j");
        var firstTerrain = new MarkerTerrain(w2, m2) { Flattens = true };
        var secondTerrain = new MarkerTerrain(w2, m2);
        var lateScene = new TrackMarkerScene(w2, Capability.Unchecked);
        lateScene.UseMasks(new GroundMasks(firstTerrain));
        lateScene.UseMasks(new GroundMasks(secondTerrain));
        Assert(
            new PatchEngine(lateScene).Apply(Doc(MarkerMod("move", hemingway, 1160))).Outcomes["move"].Applied
                && firstTerrain.Rebuilds == 1
                && secondTerrain.Rebuilds == 0,
            "First masks attach once"
        );

        HeldMaskFollowsItsHolder(
            "Generic track marker",
            m =>
            {
                var (w3, m3) = MarkerSetup(whistle, "Mw1x");
                return (m3, new TrackMarkerScene(w3, Capability.Unchecked, m));
            },
            Doc(MarkerMod("move", whistle, 1160))
        );
    }

    static void BoardMaskRules()
    {
        const string path = "World/Signs/Sign-Whistle Masked";
        HeldMaskFollowsItsHolder(
            "Board below a track marker",
            masks =>
            {
                var (world, marker) = MarkerSetup(path, "Mw1x");
                return (marker, new TrackMarkerScene(world, Capability.Unchecked, masks));
            },
            Doc(MarkerMod("move", path, 1160)),
            "Loc: Sylva Int",
            new[] { 3.0, 0, 0 }
        );
        var board = new[]
        {
            "UnityEngine.Transform",
            "Helpers.Culling.RendererCuller",
            "Map.Runtime.MaskComponents.CircleMapMask",
            "Helpers.TextSynchronizer",
        };
        foreach (
            var (rootEdit, components, expected) in new[]
            {
                (false, board, true),
                (true, board, false),
                (true, new[] { "UnityEngine.Transform", "Track.TrackMarker", RectangleMask }, true),
                (false, new[] { RectangleMask }, true),
            }
        )
            Assert(GroundMasks.MovedByEdit(rootEdit, components) == expected, "MovedByEdit");
        foreach (
            var (components, expected) in new[]
            {
                (board, true),
                (
                    new[] { "UnityEngine.Transform", "Track.TrackMarker", "Map.Runtime.MaskComponents.CircleMapMask" },
                    false
                ),
                (new[] { RectangleMask }, false),
                (new[] { "Helpers.Culling.RendererCuller", RectangleMask }, false),
                (Array.Empty<string>(), false),
                (
                    new[]
                    {
                        "Track.TrackMarker",
                        "Helpers.Culling.RendererCuller",
                        "Map.Runtime.MaskComponents.CircleMapMask",
                    },
                    false
                ),
            }
        )
            Assert(GroundMasks.HeldByBoard(components) == expected, "HeldByBoard");
    }

    sealed class MarkerTerrain : IGroundMaskWorld
    {
        readonly FakeMarkerWorld world;
        readonly FakeMarker marker;
        public readonly List<double[]> Registered = new List<double[]>();
        public bool Flattens;
        public int Rebuilds;

        public MarkerTerrain(FakeMarkerWorld world, FakeMarker marker)
        {
            this.world = world;
            this.marker = marker;
            Registered.Add(world.Position(marker));
        }

        public IReadOnlyList<GroundMaskState> Masks(object target) =>
            !ReferenceEquals(target, marker)
                ? Array.Empty<GroundMaskState>()
                : new[]
                {
                    new GroundMaskState(
                        "mask",
                        "Mask",
                        true,
                        Flattens,
                        world.Position(marker),
                        new[] { 0.0, 0, 1 },
                        1,
                        Registered.Select(r => new GroundMaskRegistration(r, new[] { 0.0, 0, 1 })),
                        0,
                        world.Position(marker)
                    ),
                };

        public void Rebuild(object target, string id)
        {
            Rebuilds++;
            Registered.Clear();
            Registered.Add(world.Position(marker));
        }

        public bool TileLoaded(double[] position) => true;

        public void InvalidateTile(double[] position) { }

        public bool TerrainIdle => true;
        public double Now => 0;
        public event Action<double[], double[]> TileBuilt
        {
            add { }
            remove { }
        }
    }
}
