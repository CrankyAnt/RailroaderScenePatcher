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

static class CompositionTests
{
    const string Scene = "BushnellWhittier-MapManager",
        BridgePath = "World/Large Scenery/Ela/Ela Bridge",
        OtherBoard = "World/Signs/Loc: Whittier",
        Culler = "Helpers.Culling.RendererCuller";
    static readonly double[] Moved = { 25772.99, 633.4856, 393.795837 };
    static readonly double[] BridgeRootPosition = { 1050.0, 5.0, 7.0 };
    static readonly double[] OtherBoardTarget = { 110.0, 5.0, 90.0 };
    static readonly double[] OtherBoardPosition = { 100.0, 5.0, 100.0 };

    static string Board(
        string id,
        double[] p,
        string path = LocationSigns.SylvaPath,
        string? structure = LocationSigns.Structure,
        string extra = ""
    ) =>
        structure == null
            ? "\""
                + id
                + "\":{\"target\":{\"scene\":\""
                + Scene
                + "\",\"path\":\""
                + path
                + "\",\"component\":\""
                + Culler
                + "\"},"
                + FixedPlacement(p)
                + extra
                + ",\"dependsOn\":[]}"
            : SceneMod(id, Scene, path, Culler, structure, p, extra: extra);

    static string Bridge(string id, double x = 1055, string deps = "[]") =>
        SceneMod(id, Scene, BridgePath, Culler, BridgeScene.Structure, new[] { x, 5, 7 }, deps: deps);

    sealed class World : IDisposable
    {
        public FakeBoardWorld Boards = new FakeBoardWorld();
        public FakeBoard Board;
        public FakeBridgeWorld Bridges = new FakeBridgeWorld();
        public FakeBridge Bridge = new FakeBridge();
        public LocationSigns? BoardCapability;
        public SceneCapabilities Scene;
        public PatchEngine Engine;

        public World(bool boardAvailable = true, bool bridgeAvailable = true)
        {
            Board = Boards.Add();
            Boards.BuildTiles();
            Boards.Add(
                new FakeBoard
                {
                    Path = BridgePath,
                    Masks = 0,
                    MaskEnabled = false,
                    Position = BridgeRootPosition,
                }
            );
            Boards.BuildTiles();
            Bridges.Objects[BridgePath] = new List<object> { Bridge };
            Scene = new SceneCapabilities(() => Boards.Maps);
            if (boardAvailable)
                Scene.Add(BoardCapability = new LocationSigns(Boards));
            else
                Scene.AddUnavailable(LocationSigns.Structure, "board functions missing");
            if (bridgeAvailable)
                Scene.Add(new BridgeScene(Bridges, Capability.Unchecked));
            else
                Scene.AddUnavailable(BridgeScene.Structure, "bridge functions missing");
            Engine = new PatchEngine(Scene);
        }

        public bool BoardConsistent =>
            Board.Active
                ? Board.Sphere != null && Board.Keys.Count == 1 && Boards.MaskStore.ContainsKey(Board.Keys[0])
                : Board.Sphere == null && Board.Keys.Count == 0;

        public void Dispose() => Scene.Dispose();
    }

    internal static void Run()
    {
        OneScenePatchFileAppliesBoardAndBridge();
        DependentOutputReachesTheOwningCapability();
        UnavailableCapabilityLeavesTheOtherAvailable();
        VersionMinimumIsTheScenePatchFileMaximum();
        Console.WriteLine("PASS: board and bridge capability composition");
    }

    static void OneScenePatchFileAppliesBoardAndBridge()
    {
        var w = new World();
        var result = w.Engine.Apply(
            Doc(Bridge("bridge", 1055, "[\"board\"]") + "," + Board("board", Moved)),
            "author/pack"
        );
        Assert(
            result.Error == null && result.Outcomes["board"].Applied && result.Outcomes["bridge"].Applied,
            "One scene patch file places the board and the bridge"
        );
        Assert(
            Near(w.Board.Position, Moved) && w.BoardConsistent && w.Boards.Registrations == 1,
            "The board moves with its culling and mask registration"
        );
        Assert(
            Math.Abs(w.Bridge.Position[0] - 55) < 0.001 && w.Bridges.TrestlePosition[0] == 60,
            "The bridge moves and its separate trestle stays"
        );
        result = new PatchEngine(w.Scene).Apply(Doc(Board("untyped", Moved, structure: null)), "author/pack");
        Assert(
            result.Outcomes["untyped"].Applied,
            "A board target without structure resolves only to the board: " + result.Outcomes["untyped"].Error
        );
        result = new PatchEngine(w.Scene).Apply(
            Doc(Board("bridge-untyped", new[] { 1060.0, 5, 7 }, BridgePath, null)),
            "author/pack"
        );
        Assert(
            result.Outcomes["bridge-untyped"].Applied && Math.Abs(w.Bridge.Position[0] - 60) < 0.001,
            "The bridge root, a culler without a circle mask, is not claimed by the board capability: "
                + result.Outcomes["bridge-untyped"].Error
        );
    }

    static void DependentOutputReachesTheOwningCapability()
    {
        var w = new World();
        w.Engine.Apply(Doc(Board("board", Moved) + "," + Bridge("bridge")), "author/pack");
        var output = w.Scene.Output(w.Board);
        Assert(
            output.Outstanding.Count == 2 && !output.Settled,
            "The composite reports the board's outstanding terrain output"
        );
        Assert(
            w.Scene.Output(w.Bridge).Settled && w.Scene.Output(w.Bridge).Completed.Count == 0,
            "An adapter without dependent output reports none"
        );
        w.Boards.PendingTiles.Clear();
        w.Boards.Clock = TerrainOutput.Timeout + 1;
        NotNull(w.BoardCapability).Poll();
        Assert(w.Scene.Output(w.Board).Error != null, "A stopped terrain write is visible through the composite");
        w.Scene.RetryOutput(w.Board);
        Assert(
            w.Scene.Output(w.Board).Error == null && w.Boards.Invalidated.Count > 0,
            "Retry reaches the board capability"
        );
        w.Boards.BuildTiles();
        NotNull(w.BoardCapability).Poll();
        Assert(w.Scene.Output(w.Board).Settled, "The retried output completes");
        w = new World();
        w.Boards.FailRebuildCount = 1;
        var result = w.Engine.Apply(Doc(Board("board", Moved)), "author/pack");
        Assert(
            !result.Outcomes["board"].Applied
                && result.Outcomes["board"].Failure == FailureKind.AwaitingOutput
                && w.BoardConsistent,
            "A failed board mutation restores through the composite"
        );
        result = w.Engine.Apply(Doc(Board("again", Moved) + "," + Bridge("bridge")), "author/pack");
        Assert(
            !result.Outcomes["again"].Applied
                && result.Outcomes["again"].Failure == FailureKind.AwaitingOutput
                && result.Outcomes["bridge"].Applied,
            "The board waits for its restored output while the bridge still applies"
        );
        w.Boards.BuildTiles();
        NotNull(w.BoardCapability).Poll();
        Assert(
            w.Engine.Apply(Doc(Board("later", Moved))).Outcomes["later"].Applied,
            "Verified restored output lifts the board's guard"
        );
    }

    static void UnavailableCapabilityLeavesTheOtherAvailable()
    {
        foreach (var (boardOn, missing) in new[] { (false, "board"), (true, "bridge") })
        {
            var w = new World(boardAvailable: boardOn, bridgeAvailable: !boardOn);
            var ok = boardOn ? "board" : "bridge";
            var result = w.Engine.Apply(Doc(Board("board", Moved) + "," + Bridge("bridge")), "author/pack");
            Assert(
                !result.Outcomes[missing].Applied
                    && result.Outcomes[missing].Failure == FailureKind.Refused
                    && result.Outcomes[ok].Applied,
                "An unavailable " + missing + " capability fails only its modification"
            );
            Assert(
                boardOn ? w.Bridges.Mutations == 0 && w.BoardConsistent : w.Boards.PlacementWrites == 0,
                "The unavailable target is untouched"
            );
        }
    }

    static void VersionMinimumIsTheScenePatchFileMaximum()
    {
        PatchEditingSession Session(World w, Store store)
        {
            var mapEditor = new NativeMapEditor();
            var s = new PatchEditingSession(w.Engine, mapEditor, store);
            mapEditor.Session = s;
            return s;
        }
        var cases = new (string Name, string Items, bool BoardAvailable, bool BridgeAvailable, string Expected)[]
        {
            ("Sylva placement", Board("a", Moved), true, true, "0.1.0"),
            ("Sylva with activity", Board("a", Moved, extra: ",\"active\":false"), true, true, "0.2.0"),
            ("another board", Board("a", OtherBoardTarget, OtherBoard), true, true, "0.5.0"),
            (
                "bridge with Sylva activity",
                Board("a", Moved, extra: ",\"active\":false") + "," + Bridge("b"),
                true,
                true,
                "0.5.0"
            ),
            ("another board without its capability", Board("a", OtherBoardTarget, OtherBoard), false, true, "0.5.0"),
            ("bridge without its capability", Bridge("b"), true, false, "0.5.0"),
        };
        foreach (var c in cases)
        {
            var w = new World(c.BoardAvailable, c.BridgeAvailable);
            var session = Session(w, new Store { Patch = Doc(c.Items) });
            Assert(
                session.Blocked == null && session.MinimumPatcherVersion == c.Expected,
                c.Name + ": expected " + c.Expected + ", got " + session.MinimumPatcherVersion
            );
        }
        foreach (var component in new[] { "Track.TrackMarker", CrossingCoverageScene.ComponentType })
        {
            var content =
                "\"disable\":{\"target\":{\"scene\":\"scene\",\"path\":\"unavailable\",\"component\":\""
                + component
                + "\"},\"active\":false,\"dependsOn\":[]}";
            var session = Session(new World(false, false), new Store { Patch = Doc(content) });
            Assert(
                session.MinimumPatcherVersion == "0.5.0",
                "A known newer target component requires 0.5.0: " + component
            );
        }
        var stricter = new World();
        var store = new Store
        {
            Patch = Doc(Board("a", OtherBoardTarget, OtherBoard)),
            Info =
                "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.5.0\"]}}",
        };
        stricter.Boards.Add(new FakeBoard { Path = OtherBoard, Position = OtherBoardPosition });
        Assert(
            !Session(stricter, store).Outstanding(false).Contains(PatchEditingSession.Metadata),
            "A stricter existing constraint is kept"
        );
    }
}
