// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class BoardTests
{
    const string Scene = "BushnellWhittier-MapManager",
        Culler = "Helpers.Culling.RendererCuller";
    static readonly double[] Moved =  { 25772.99, 633.4856, 393.795837 },
        Far =  { 26310.0, 640.0, 393.8 },
        Turned =  { 0.0, 0.13052619, 0.0, 0.99144486 };
    static readonly double[] OtherStart =  { 100.0, 5.0, 100.0 },
        OtherMoved =  { 110.0, 5.0, 90.0 },
        OtherDependent =  { 120.0, 5.0, 80.0 },
        OtherOrphaned =  { 130.0, 5.0, 70.0 };
    static readonly string[] RetriedTile = { "52,0" };

    static string Mod(
        string id,
        double[]? p = null,
        double[]? r = null,
        bool? active = null,
        string deps = "[]",
        string path = LocationSigns.SylvaPath,
        string structure = LocationSigns.Structure
    ) => SceneMod(id, Scene, path, Culler, structure, p, p == null ? null : r ?? Turned, active: active, deps: deps);

    static bool Consistent(FakeBoardWorld world, FakeBoard board)
    {
        if (!board.Active)
            return board.Sphere == null && board.Keys.Count == 0;
        return Near(board.Sphere, board.Position)
            && board.Keys.Count == board.Masks
            && board.Keys.All(k => world.MaskStore.ContainsKey(k) && Near(world.MaskStore[k], board.Position));
    }

    static bool flattening;

    static (FakeBoardWorld, FakeBoard, LocationSigns, PatchEngine) Setup()
    {
        var world = new FakeBoardWorld();
        var board = world.Add(new FakeBoard { Flattens = flattening });
        world.BuildTiles();
        var boards = new LocationSigns(world);
        return (world, board, boards, new PatchEngine(boards));
    }

    internal static void Run()
    {
        PlacementMovesBoardAndItsRegistrations();
        ConformingBoardsQualifyWithoutTrackBinding();
        PreflightRefusalLeavesBoardUnchanged();
        TargetResolutionAndMapContext();
        RepeatAndOrderDoNotAccumulate();
        ActivityReleasesAndRestoresRegistrations();
        TerrainOutputFollowsTheEdit();
        TerrainWriteFailureIsReportedAndRetryable();
        RestorationWaitsForTerrainOutput();
        ModdedBoardFollowsHistoryAndRemoval();
        EditedTerrainFailureKeepsEditAndRetries();
        FailedEditWaitsForRestoredOutput();
        SaveRaisesMinimumForPatternBoards();
        FileVersionReportsInvalidBoardRotation();
        FlatteningBoardMovesWithItsMask();
    }

    static void FlatteningBoardMovesWithItsMask()
    {
        flattening = true;
        try
        {
            var (world, board, boards, _) = Setup();
            Assert(
                FakeBoardWorld.Facts(board).FlattensHeight && boards.Refusal(board) == null,
                "Flattening board is not refused"
            );
            PlacementMovesBoardAndItsRegistrations();
            TerrainOutputFollowsTheEdit();
            ModdedBoardFollowsHistoryAndRemoval();
            SaveRaisesMinimumForPatternBoards();
        }
        finally
        {
            flattening = false;
        }
    }

    static void FileVersionReportsInvalidBoardRotation()
    {
        var (_, board, _, session, _, store) = PatchEditing(Doc(Mod("move", Moved)));
        store.Patch = Doc(Mod("move", Moved, new[] { 1.0, 0.22025036811828613, 0.0, -0.9754433631896973 }));
        session.CheckFileVersion();
        var choice = session.UseFileVersion(session.ObservedVersion);
        var outcome = NotNull(session.LastVersionApplication).Outcomes["move"];
        Assert(
            choice.Applied
                && !outcome.Applied
                && outcome.Failure == FailureKind.AwaitingOutput
                && Near(board.Position, new FakeBoard().Position),
            "Invalid board rotation is refused and leaves underlying placement: "
                + outcome.Failure
                + " / "
                + outcome.Error
        );
    }

    static readonly TargetIdentity Sylva = new TargetIdentity(
        Scene,
        LocationSigns.SylvaPath,
        LocationSigns.CullerType,
        LocationSigns.Structure
    );
    static readonly TargetIdentity Whittier = new TargetIdentity(
        Scene,
        OtherPath,
        LocationSigns.CullerType,
        LocationSigns.Structure
    );

    static Placement PlacementAt(double[] p) => new Placement((double[])p.Clone(), (double[])Turned.Clone());

    static (FakeBoardWorld, FakeBoard, LocationSigns, PatchEditingSession, NativeMapEditor, Store) PatchEditing(
        string? patch = null
    )
    {
        var (world, board, boards, engine) = Setup();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        if (patch != null)
            engine.Apply(patch, "author/pack");
        var session = new PatchEditingSession(engine, mapEditor, store);
        mapEditor.Session = session;
        return (world, board, boards, session, mapEditor, store);
    }

    static void PlacementMovesBoardAndItsRegistrations()
    {
        var (world, board, _, engine) = Setup();
        var result = engine.Apply(Doc(Mod("move", Moved)), "author/pack");
        Assert(
            result.Error == null
                && result.Outcomes["move"].Applied
                && Near(board.Position, Moved)
                && Near(board.Rotation, Turned)
                && Consistent(world, board)
                && world.Registrations == 1,
            "Board placement applies with culling and one mask registration"
        );
    }

    const string OtherPath = "World/Signs/Loc: Whittier";

    static void ConformingBoardsQualifyWithoutTrackBinding()
    {
        var (world, board, boards, engine) = Setup();
        var other = world.Add(new FakeBoard { Path = OtherPath, Position = OtherStart });
        Assert(
            engine.Apply(Doc(Mod("other", OtherMoved, path: OtherPath)), "author/pack").Outcomes["other"].Applied
                && Near(other.Position, OtherMoved)
                && Consistent(world, other)
                && Near(board.Position, new FakeBoard().Position),
            "Conforming board moves with refreshed registrations while others stay"
        );
        Assert(
            boards.MinimumPatcherVersion(Whittier) == "0.5.0" && boards.MinimumPatcherVersion(Sylva) == null,
            "Version minimum distinguishes Sylva from other boards"
        );
    }

    static void PreflightRefusalLeavesBoardUnchanged()
    {
        foreach (
            var (name, change) in new (string, Action<FakeBoard>)[]
            {
                ("track dependency", b => b.Unexpected = "Track.TrackMarker"),
                ("disabled culler", b => b.CullerEnabled = false),
                ("two masks", b => b.Masks = 2),
                ("inactive parent", b => b.ParentsActive = false),
            }
        )
        {
            var (world, board, boards, engine) = Setup();
            change(board);
            var before = (
                Position: (double[])board.Position.Clone(),
                Sphere: board.Sphere,
                Keys: board.Keys.ToArray(),
                Rebuilds: world.Rebuilds,
                Writes: world.PlacementWrites
            );
            var outcome = engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused, name + ": preflight refuses");
            Assert(
                Near(board.Position, before.Position)
                    && ReferenceEquals(board.Sphere, before.Sphere)
                    && board.Keys.SequenceEqual(before.Keys)
                    && world.Rebuilds == before.Rebuilds
                    && world.PlacementWrites == before.Writes
                    && boards.Output(board).Settled
                    && boards.Output(board).Completed.Count == 0,
                name + ": refusal leaves state and terrain untouched"
            );
        }
    }

    static void TargetResolutionAndMapContext()
    {
        var (world, board, _, engine) = Setup();
        var missing = engine.Apply(
            Doc(Mod("missing", Moved, path: "World/Signs/Absent"), Mod("move", Moved)),
            "author/pack"
        );
        Assert(
            !missing.Outcomes["missing"].Applied
                && missing.Outcomes["missing"].Failure == FailureKind.Refused
                && missing.Outcomes["move"].Applied,
            "Missing board fails alone"
        );
        var mismatch = engine.Apply(DocFor("elsewhere", Mod("move", Moved)), "author/pack");
        Assert(mismatch.Error != null && mismatch.Outcomes.Count == 0, "Map mismatch rejects before resolution");
        foreach (
            var (setup, mod, id, step) in new (Action<FakeBoardWorld>, string, string, string)[]
            {
                (w => w.Add(new FakeBoard()), Mod("move", Moved), "move", "Ambiguous board"),
                (_ => { }, Mod("wrong", Moved, structure: "bridge-v1"), "wrong", "Wrong structure"),
            }
        )
        {
            var (w, _, _, e) = Setup();
            setup(w);
            Assert(
                !e.Apply(Doc(mod), "author/pack").Outcomes[id].Applied
                    && !w.Boards.Any(b => Near(b.Position, Moved))
                    && w.PlacementWrites == 0,
                step + " does not resolve"
            );
        }
    }

    static void RepeatAndOrderDoNotAccumulate()
    {
        var (world, board, boards, engine) = Setup();
        var other = world.Add(new FakeBoard { Path = OtherPath, Position = OtherStart });
        var json = Doc(Mod("second", OtherDependent, deps: "[\"first\"]", path: OtherPath), Mod("first", Moved));
        var result = engine.Apply(json, "author/pack");
        Assert(
            result.Outcomes["first"].Applied && result.Outcomes["second"].Applied,
            "Dependent placement listed first applies after prerequisite"
        );
        new PatchEngine(boards).Apply(json, "author/pack");
        new PatchEngine(boards).Apply(json, "author/pack");
        Assert(
            Near(board.Position, Moved)
                && Near(other.Position, OtherDependent)
                && Consistent(world, board)
                && Consistent(world, other)
                && world.Registrations == 2,
            "Repeated application accumulates no offset or registration"
        );
        var missing = new PatchEngine(boards).Apply(
            Doc(Mod("second", OtherOrphaned, deps: "[\"absent\"]", path: OtherPath)),
            "author/pack"
        );
        Assert(
            !missing.Outcomes["second"].Applied
                && missing.Outcomes["second"].Failure == FailureKind.Refused
                && Near(other.Position, OtherDependent),
            "Missing prerequisite isolates dependent: "
                + missing.Outcomes["second"].Failure
                + " / "
                + missing.Outcomes["second"].Error
        );
    }

    static void ActivityReleasesAndRestoresRegistrations()
    {
        var (world, board, boards, engine) = Setup();
        Assert(
            engine.Apply(Doc(Mod("hide", active: false)), "author/pack").Outcomes["hide"].Applied
                && !board.Active
                && board.Sphere == null
                && board.Keys.Count == 0
                && world.Registrations == 0,
            "Disable releases sphere and mask"
        );
        Assert(
            new PatchEngine(boards)
                .Apply(Doc(Mod("hide", Moved, active: false)), "author/pack")
                .Outcomes["hide"]
                .Applied
                && Near(board.Position, Moved)
                && world.Registrations == 0,
            "Disabled board moves without registering"
        );
        Assert(
            new PatchEngine(boards).Apply(Doc(Mod("show", active: true)), "author/pack").Outcomes["show"].Applied
                && Consistent(world, board)
                && world.Registrations == 1,
            "Enable registers once at current placement"
        );
    }

    static void TerrainOutputFollowsTheEdit()
    {
        var (world, board, boards, engine) = Setup();
        var original = (double[])board.Position.Clone();
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        var output = boards.Output(board);
        Assert(
            output.Outstanding.Count == 2 && output.Error == null && !output.Settled,
            "Old and new positions remain outstanding"
        );
        boards.Poll();
        Assert(!boards.Output(board).Settled, "Idle terrain alone does not settle unbuilt tiles");
        world.BuildTiles("51,0");
        boards.Poll();
        Assert(boards.Output(board).Completed.Count == 0, "Partial rebuild does not complete");
        world.BuildTiles();
        boards.Poll();
        Assert(
            boards.Output(board).Settled && boards.Output(board).Completed.Count == 2,
            "Rebuilt tiles complete both writes"
        );
        (world, board, boards, engine) = Setup();
        world.UnloadedTiles.Add("52,0");
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        Assert(
            boards.Output(board).Outstanding.Count == 1
                && boards.Output(board).Completed.Count == 1
                && !Near(board.Position, original)
                && Near(board.Position, Far)
                && Consistent(world, board),
            "Unloaded tile needs no rebuild while board moves"
        );
    }

    static void TerrainWriteFailureIsReportedAndRetryable()
    {
        var (world, board, boards, engine) = Setup();
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        world.PendingTiles.Remove("52,0");
        world.BuildTiles();
        boards.Poll();
        world.Clock = TerrainOutput.Timeout + 1;
        boards.Poll();
        var output = boards.Output(board);
        Assert(
            output.Error != null
                && output.Completed.Count == 1
                && output.Outstanding.Count == 1
                && !output.Settled
                && Near(board.Position, Far)
                && Consistent(world, board)
                && boards.Failures.Count() == 1,
            "Failed terrain write is reported and edit is kept"
        );
        boards.RetryOutput(board);
        Assert(
            boards.Output(board).Error == null
                && !boards.Output(board).Settled
                && world.Invalidated.SequenceEqual(RetriedTile),
            "Retry requests outstanding writes again"
        );
        world.BuildTiles();
        boards.Poll();
        Assert(
            boards.Output(board).Settled && boards.Output(board).Completed.Count == 2 && !boards.Failures.Any(),
            "Retried writes complete"
        );
    }

    static void RestorationWaitsForTerrainOutput()
    {
        var (world, board, boards, engine) = Setup();
        world.FailRebuildCount = 1;
        Assert(
            engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput,
            "Restored placement waits for terrain output"
        );
        var retry = engine.Apply(Doc(Mod("again", Moved)), "author/pack").Outcomes["again"];
        Assert(
            !retry.Applied && retry.Failure == FailureKind.AwaitingOutput,
            "Retry waits while restored terrain output is outstanding"
        );
        world.BuildTiles();
        boards.Poll();
        Assert(
            engine.Apply(Doc(Mod("later", Moved)), "author/pack").Outcomes["later"].Applied
                && Near(board.Position, Moved),
            "Verified terrain output lifts guard"
        );
    }

    static void ModdedBoardFollowsHistoryAndRemoval()
    {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        var original = (double[])board.Position.Clone();
        Assert(
            session.Edit(Sylva, PlacementAt(Moved), null).Applied
                && Near(board.Position, Moved)
                && Consistent(world, board)
                && world.Registrations == 1,
            "Board placement moves board and registrations"
        );
        var modification = NotNull(
            (JObject?)NotNull(NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).First).First
        );
        Assert(
            (string?)NotNull(modification["target"])["structure"] == LocationSigns.Structure
                && modification["placement"] != null
                && modification.Properties().All(p => p.Name != "binding"),
            "Patch file records placement without binding"
        );
        mapEditor.Undo();
        Assert(
            Near(board.Position, original) && Consistent(world, board) && world.Registrations == 1,
            "Undo restores placement and registrations"
        );
        mapEditor.Redo();
        Assert(
            Near(board.Position, Moved) && Consistent(world, board) && world.Registrations == 1,
            "Redo reapplies placement and registrations"
        );
        Assert(
            session.Edit(Sylva, null, false).Applied && world.Registrations == 0 && board.Sphere == null,
            "Disable releases registrations"
        );
        mapEditor.Undo();
        Assert(board.Active && Consistent(world, board) && world.Registrations == 1, "Undo of disable registers once");
        Assert(
            session.Remove(Sylva).Applied
                && Near(board.Position, original)
                && Consistent(world, board)
                && world.Registrations == 1,
            "Removal restores underlying state"
        );
        mapEditor.Undo();
        Assert(Near(board.Position, Moved) && Consistent(world, board), "Undo of removal restores placement");
        world.BuildTiles();
        boards.Poll();
        Assert(session.Output(Sylva).Settled, "Terrain output completes");
    }

    static void EditedTerrainFailureKeepsEditAndRetries()
    {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        Assert(session.Edit(Sylva, PlacementAt(Far), null).Applied, "Board edit applies");
        world.PendingTiles.Remove("52,0");
        world.BuildTiles();
        boards.Poll();
        world.Clock = TerrainOutput.Timeout + 1;
        boards.Poll();
        var output = session.Output(Sylva);
        Assert(
            output.Error != null
                && output.Completed.Count == 1
                && output.Outstanding.Count == 1
                && Near(board.Position, Far)
                && NotNull(session.ScenePatchFileText).Contains("26310"),
            "Edit survives terrain failure"
        );
        Assert(
            mapEditor.Save() == null && !mapEditor.IsDirty && !session.Output(Sylva).Settled,
            "Save persists file without completing terrain"
        );
        Assert(
            session.RetryOutput(Sylva).Applied && !session.Output(Sylva).Settled && session.Output(Sylva).Error == null,
            "Retry requests outstanding write"
        );
        world.BuildTiles();
        boards.Poll();
        Assert(
            session.Output(Sylva).Settled
                && session.Output(Sylva).Completed.Count == 2
                && !session.RetryOutput(Sylva).Applied,
            "Retried write completes and further retry is refused"
        );
    }

    static void FailedEditWaitsForRestoredOutput()
    {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        var original = (double[])board.Position.Clone();
        world.FailRebuildCount = 1;
        var failed = session.Edit(Sylva, PlacementAt(Moved), null);
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.AwaitingOutput
                && Near(board.Position, original)
                && Consistent(world, board),
            "Failed edit restores board and waits for output"
        );
        Assert(
            !NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Any()
                && mapEditor.UndoGroups.Count == 0,
            "Failed edit leaves file and history unchanged"
        );
        var blocked = session.Edit(Sylva, PlacementAt(Moved), null);
        Assert(
            !blocked.Applied && blocked.Failure == FailureKind.AwaitingOutput && !session.CleanupUnverified(Sylva),
            "Board waits for restored terrain output without incomplete cleanup"
        );
        world.PendingTiles.Clear();
        world.Clock = TerrainOutput.Timeout + 1;
        boards.Poll();
        Assert(
            session.Output(Sylva).Error != null && !session.Edit(Sylva, PlacementAt(Moved), null).Applied,
            "Stopped restored output keeps guard"
        );
        Assert(
            session.Recheck(Sylva).Applied
                && world.Invalidated.Count > 0
                && !session.Edit(Sylva, PlacementAt(Moved), null).Applied,
            "Recheck requests output again and keeps guard until verified"
        );
        world.BuildTiles();
        boards.Poll();
        Assert(
            session.Edit(Sylva, PlacementAt(Moved), null).Applied && Near(board.Position, Moved),
            "Verified restored output permits retry"
        );
    }

    static void SaveRaisesMinimumForPatternBoards()
    {
        var (world, _, _, session, mapEditor, store) = PatchEditing();
        world.Add(new FakeBoard { Path = OtherPath, Position = OtherStart });
        Assert(
            session.Edit(Sylva, PlacementAt(Moved), null).Applied && session.MinimumPatcherVersion == "0.1.0",
            "Sylva board keeps 0.1.0 minimum"
        );
        Assert(
            session.Edit(Whittier, PlacementAt(OtherMoved), null).Applied && session.MinimumPatcherVersion == "0.5.0",
            "Conforming board needs 0.5.0"
        );
        Assert(
            mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"),
            "Save writes raised dependency minimum"
        );
    }
}
