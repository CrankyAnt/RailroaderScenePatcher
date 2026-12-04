// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// A controlled board world with the lifecycle the game's components have: enabling a board registers its
// culling sphere and circle-mask modifiers at the current placement, disabling releases them, moving the transform
// leaves both stale until the culling position is refreshed and the mask is rebuilt, and a mask change
// invalidates loaded terrain tiles at its old and new bounds, which then build asynchronously.
class FakeBoard {
    public string Scene = "BushnellWhittier-MapManager", Path = LocationSigns.SylvaPath;
    public double[] Position = { 25692.9766, 633.4856, 441.8128 }, Rotation = { 0.0, 0.0, 0.0, 1.0 };
    public bool Active = true, ParentsActive = true, Culler = true, CullerEnabled = true, MaskEnabled = true, Flattens;
    public int Masks = 1;
    public string Unexpected;
    public object Parent = new object();
    public double[] Sphere;
    public readonly List<string> Keys = new List<string>();
}
class FakeBoardWorld : FakeTargetWorld<BoardObservation>, ITerrainWorld {
    public const double Tile = 500;
    public readonly List<FakeBoard> Boards = new List<FakeBoard>();
    public readonly Dictionary<string, double[]> MaskStore = new Dictionary<string, double[]>();
    public readonly HashSet<string> PendingTiles = new HashSet<string>(), UnloadedTiles = new HashSet<string>();
    public readonly List<string> Invalidated = new List<string>();
    public double Clock;
    public bool FailRebuild;
    public int FailRebuildCount, PlacementWrites, Rebuilds, Finds;
    int nextKey;
    public FakeBoardWorld() { Maps = new[] { "map", "layer" }; Origin = 0; }
    public event Action<double[], double[]> TileBuilt;
    public FakeBoard Add(FakeBoard board = null) { board = board ?? new FakeBoard(); Boards.Add(board); if (board.Active && board.ParentsActive) Register(board); return board; }
    static string TileOf(double[] p) => Math.Floor(p[0] / Tile) + "," + Math.Floor(p[2] / Tile);
    bool Registered(FakeBoard b) => b.Active && b.ParentsActive;
    void Register(FakeBoard b) {
        if (b.Culler && b.CullerEnabled) b.Sphere = (double[])b.Position.Clone();
        if (b.MaskEnabled) for (var i = 0; i < b.Masks; i++) AddKey(b);
    }
    void AddKey(FakeBoard b) { var key = "k" + nextKey++; MaskStore[key] = (double[])b.Position.Clone(); b.Keys.Add(key); Invalidate(b.Position); }
    void RemoveKeys(FakeBoard b) { foreach (var key in b.Keys) { if (MaskStore.TryGetValue(key, out var at)) Invalidate(at); MaskStore.Remove(key); } b.Keys.Clear(); }
    void Invalidate(double[] at) { var tile = TileOf(at); if (!UnloadedTiles.Contains(tile)) PendingTiles.Add(tile); }
    public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
        Finds++;
        return Boards.Where(b => b.Scene == identity.Scene && b.Path == identity.Path && b.Culler).Cast<object>().ToList();
    }
    public BoardFacts Facts(object board) {
        var b = (FakeBoard)board;
        return new BoardFacts(b.Scene, b.Path, true, b.ParentsActive, b.Culler, b.CullerEnabled, b.Masks, b.MaskEnabled, b.Flattens, b.Unexpected, b.Parent);
    }
    public override BoardObservation Observe(object board) {
        var b = (FakeBoard)board;
        var root = new ObjectState(new Placement((double[])b.Position.Clone(), (double[])b.Rotation.Clone()), b.Active);
        var reg = new BoardRegistration(b.Sphere == null ? null : (double[])b.Sphere.Clone(), b.Keys.Where(MaskStore.ContainsKey).Select(k => (double[])MaskStore[k].Clone()), b.Keys.Count(k => !MaskStore.ContainsKey(k)));
        return new BoardObservation(root, Facts(b), reg);
    }
    protected override void ApplyPlacement(object board, Placement placement) {
        var b = (FakeBoard)board;
        PlacementWrites++;
        b.Position = (double[])placement.Position.Clone();
        b.Rotation = (double[])placement.Rotation.Clone();
        if (!b.Active) return;
        RefreshCulling(b);
        RebuildMask(b);
    }
    protected override void ApplyActive(object board, bool active) {
        var b = (FakeBoard)board;
        if (b.Active == active) return;
        b.Active = active;
        if (!b.ParentsActive) return;
        if (active) Register(b); else { b.Sphere = null; RemoveKeys(b); }
    }
    void RefreshCulling(FakeBoard b) {
        if (!Registered(b) || b.Sphere == null) throw new NullReferenceException("culling token");
        b.Sphere = (double[])b.Position.Clone();
    }
    void RebuildMask(FakeBoard b) {
        if (FailRebuild || FailRebuildCount > 0) { FailRebuildCount--; throw new InvalidOperationException("mask injected"); }
        Rebuilds++;
        var count = b.Keys.Count; RemoveKeys(b);
        for (var i = 0; i < count; i++) AddKey(b);
    }
    public bool TileLoaded(double[] position) => !UnloadedTiles.Contains(TileOf(position));
    public void InvalidateTile(double[] position) { Invalidated.Add(TileOf(position)); Invalidate(position); }
    public bool TerrainIdle => PendingTiles.Count == 0;
    public double Now => Clock;
    // The game builds each invalidated loaded tile and raises its bounds.
    public void BuildTiles(string only = null) {
        foreach (var tile in PendingTiles.Where(t => only == null || t == only).ToArray()) {
            var parts = tile.Split(',').Select(Double.Parse).ToArray();
            PendingTiles.Remove(tile);
            TileBuilt?.Invoke(new[] { parts[0] * Tile, 0, parts[1] * Tile }, new[] { (parts[0] + 1) * Tile, 0, (parts[1] + 1) * Tile });
        }
    }
    public int Registrations => MaskStore.Count;
}

static class BoardTests {
    const string Scene = "BushnellWhittier-MapManager", Culler = "Helpers.Culling.RendererCuller";
    static readonly double[] Moved = { 25772.99, 633.4856, 393.795837 }, Far = { 26310.0, 640.0, 393.8 }, Turned = { 0.0, 0.13052619, 0.0, 0.99144486 };
    static string Mod(string id, double[] p = null, double[] r = null, bool? active = null, string deps = "[]", string path = LocationSigns.SylvaPath, string structure = LocationSigns.Structure) =>
        SceneMod(id, Scene, path, Culler, structure, p, p == null ? null : r ?? Turned, active: active, deps: deps);
    // The registrations the native components hold agree with the board's own placement and activity.
    static bool Consistent(FakeBoardWorld world, FakeBoard board) {
        if (!board.Active) return board.Sphere == null && board.Keys.Count == 0;
        return Near(board.Sphere, board.Position) && board.Keys.Count == board.Masks && board.Keys.All(k => world.MaskStore.ContainsKey(k) && Near(world.MaskStore[k], board.Position));
    }
    // Whether Setup's board holds a mask that also flattens the terrain height.
    static bool flattening;
    static (FakeBoardWorld, FakeBoard, LocationSigns, PatchEngine) Setup() {
        var world = new FakeBoardWorld(); var board = world.Add(new FakeBoard { Flattens = flattening }); world.BuildTiles();
        var boards = new LocationSigns(world); return (world, board, boards, new PatchEngine(boards));
    }
    internal static void Run() {
        PlacementMovesBoardAndItsRegistrations();
        ConformingBoardsQualifyWithoutTrackBinding();
        PreflightRefusalLeavesBoardUnchanged();
        TargetResolutionAndMapContext();
        RepeatAndOrderDoNotAccumulate();
        ActivityReleasesAndRestoresRegistrations();
        FailedMutationRestoresBoardAndRegistrations();
        UnverifiedRestorationGuardsRetry();
        TerrainOutputFollowsTheEdit();
        WindowWaitsForEditedTerrain();
        TerrainWriteFailureIsReportedAndRetryable();
        RestorationWaitsForTerrainOutput();
        ModdedBoardFollowsHistoryAndRemoval();
        EditedTerrainFailureKeepsEditAndRetries();
        FailedEditWaitsForRestoredOutput();
        SaveRaisesMinimumForPatternBoards();
        InspectedOutputResolvesOncePerInspection();
        ChangedObjectsAreReadFromTheScenePatchFile();
        FileVersionReportsInvalidBoardRotation();
        FlatteningBoardMovesWithItsMask();
    }
    static void FlatteningBoardMovesWithItsMask() {
        flattening = true;
        try {
            var (world, board, boards, _) = Setup();
            Assert(world.Facts(board).FlattensHeight && boards.Refusal(board) == null, "Flattening board is not refused");
            PlacementMovesBoardAndItsRegistrations();
            FailedMutationRestoresBoardAndRegistrations();
            UnverifiedRestorationGuardsRetry();
            TerrainOutputFollowsTheEdit();
            ModdedBoardFollowsHistoryAndRemoval();
            SaveRaisesMinimumForPatternBoards();
        } finally { flattening = false; }
    }
    static void FileVersionReportsInvalidBoardRotation() {
        var (_, board, _, session, _, store) = PatchEditing(Doc(Mod("move", Moved)));
        store.Patch = Doc(Mod("move", Moved, new[] { 1.0, 0.22025036811828613, 0.0, -0.9754433631896973 }));
        session.CheckFileVersion();
        var choice = session.UseFileVersion();
        var outcome = session.LastVersionApplication.Outcomes["move"];
        Assert(choice.Applied && !outcome.Applied && outcome.Failure == FailureKind.AwaitingOutput && Near(board.Position, new FakeBoard().Position),
            "Invalid board rotation is refused and leaves underlying placement: " + outcome.Failure + " / " + outcome.Error);
    }
    static void ChangedObjectsAreReadFromTheScenePatchFile() {
        var (world, _, _, session, mapEditor, _) = PatchEditing();
        Assert(!session.IsChanged(Sylva) && session.Edit(Sylva, PlacementAt(Moved), null).Applied, "Board is placed");
        var finds = world.Finds;
        for (var row = 0; row < 825; row++) Assert(session.IsChanged(Sylva) && !session.IsChanged(Whittier), "Placed board is changed, other is not");
        Assert(session.IsChanged(new TargetIdentity(Scene, LocationSigns.SylvaPath, LocationSigns.CullerType)) && !session.IsChanged(new TargetIdentity(Scene, LocationSigns.SylvaPath, "Other.Component")),
            "Observation without structure matches same object; another component does not");
        Assert(world.Finds == finds, "Marking rows does not search scene");
        mapEditor.Undo(); Assert(!session.IsChanged(Sylva), "Undo leaves object unchanged");
        mapEditor.Redo(); Assert(session.IsChanged(Sylva) && session.Remove(Sylva).Applied && !session.IsChanged(Sylva), "Remove leaves object unchanged");
    }
    static void InspectedOutputResolvesOncePerInspection() {
        var (world, board, boards, session, _, _) = PatchEditing();
        Assert(session.Edit(Sylva, PlacementAt(Far), null).Applied, "Board moves to another tile");
        SceneObservation Observe() => new SceneObservation(board, Sylva, "Location sign", true, board.Position, board.Rotation, new string[0], new string[0], new string[0], "Fixed placement and activity");
        var inspected = Observe();
        var output = new InspectedOutput();
        var finds = world.Finds;
        for (var frame = 0; frame < 100; frame++) {
            var current = output.Of(session, inspected, out var problem);
            Assert(problem == null && current.Outstanding.Count == 2 && !current.Settled, "Every frame reads outstanding output");
        }
        Assert(world.Finds == finds + 1, "One inspection searches once");
        world.BuildTiles(); boards.Poll();
        Assert(output.Of(session, inspected, out _).Settled && world.Finds == finds + 1, "Completion read without another search");
        var expected = session.Output(Sylva);
        var cached = output.Of(session, inspected, out _);
        Assert(cached.Completed.SequenceEqual(expected.Completed) && cached.Outstanding.SequenceEqual(expected.Outstanding) && cached.Error == expected.Error, "Cached read matches resolving read");
        finds = world.Finds;
        var refreshed = Observe();
        Assert(output.Of(session, refreshed, out _).Settled && output.Of(session, refreshed, out _).Settled && world.Finds == finds + 1, "New observation searches once again");
        var twin = world.Add(new FakeBoard());
        finds = world.Finds;
        var ambiguous = Observe();
        var none = output.Of(session, ambiguous, out var ambiguity);
        Assert(ambiguity == null && none.Completed.Count == 0 && none.Outstanding.Count == 0 && none.Error == null && session.Output(Sylva).Completed.Count == 0, "Ambiguous target has no output");
        output.Of(session, ambiguous, out _);
        Assert(world.Finds == finds + 2, "Failed resolution is remembered for that observation");
        world.Boards.Remove(twin);
    }
    static readonly TargetIdentity Sylva = new TargetIdentity(Scene, LocationSigns.SylvaPath, LocationSigns.CullerType, LocationSigns.Structure);
    static readonly TargetIdentity Whittier = new TargetIdentity(Scene, OtherPath, LocationSigns.CullerType, LocationSigns.Structure);
    static Placement PlacementAt(double[] p) => new Placement((double[])p.Clone(), (double[])Turned.Clone());
    static (FakeBoardWorld, FakeBoard, LocationSigns, PatchEditingSession, NativeMapEditor, Store) PatchEditing(string patch = null) {
        var (world, board, boards, engine) = Setup();
        var store = new Store { Patch = patch }; var mapEditor = new NativeMapEditor();
        if (patch != null) engine.Apply(patch, "author/pack");
        var session = new PatchEditingSession(engine, mapEditor, store); mapEditor.Session = session;
        return (world, board, boards, session, mapEditor, store);
    }
    static void PlacementMovesBoardAndItsRegistrations() {
        var (world, board, _, engine) = Setup();
        var result = engine.Apply(Doc(Mod("move", Moved)), "author/pack");
        Assert(result.Error == null && result.Outcomes["move"].Applied && Near(board.Position, Moved) && Near(board.Rotation, Turned) && Consistent(world, board) && world.Registrations == 1,
            "Board placement applies with culling and one mask registration");
    }
    const string OtherPath = "World/Signs/Loc: Whittier";
    static void ConformingBoardsQualifyWithoutTrackBinding() {
        var (world, board, boards, engine) = Setup();
        var other = world.Add(new FakeBoard { Path = OtherPath, Position = new[] { 100.0, 5.0, 100.0 } });
        Assert(engine.Apply(Doc(Mod("other", new[] { 110.0, 5.0, 90.0 }, path: OtherPath)), "author/pack").Outcomes["other"].Applied
            && Near(other.Position, new[] { 110.0, 5.0, 90.0 }) && Consistent(world, other) && Near(board.Position, new FakeBoard().Position),
            "Conforming board moves with refreshed registrations while others stay");
        Assert(boards.MinimumPatcherVersion(Whittier) == "0.5.0" && boards.MinimumPatcherVersion(Sylva) == null, "Version minimum distinguishes Sylva from other boards");
    }
    static void PreflightRefusalLeavesBoardUnchanged() {
        foreach (var (name, change) in new (string, Action<FakeBoard>)[] {
            ("track dependency", b => b.Unexpected = "Track.TrackMarker"),
            ("disabled culler", b => b.CullerEnabled = false),
            ("two masks", b => b.Masks = 2),
            ("inactive parent", b => b.ParentsActive = false),
        }) {
            var (world, board, boards, engine) = Setup();
            change(board);
            var before = (Position: (double[])board.Position.Clone(), Sphere: board.Sphere, Keys: board.Keys.ToArray(), Rebuilds: world.Rebuilds, Writes: world.PlacementWrites);
            var outcome = engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused, name + ": preflight refuses");
            Assert(Near(board.Position, before.Position) && ReferenceEquals(board.Sphere, before.Sphere) && board.Keys.SequenceEqual(before.Keys)
                && world.Rebuilds == before.Rebuilds && world.PlacementWrites == before.Writes && boards.Output(board).Settled && boards.Output(board).Completed.Count == 0,
                name + ": refusal leaves state and terrain untouched");
        }
    }
    static void TargetResolutionAndMapContext() {
        var (world, board, _, engine) = Setup();
        var missing = engine.Apply(Doc(Mod("missing", Moved, path: "World/Signs/Absent"), Mod("move", Moved)), "author/pack");
        Assert(!missing.Outcomes["missing"].Applied && missing.Outcomes["missing"].Failure == FailureKind.Refused && missing.Outcomes["move"].Applied, "Missing board fails alone");
        var mismatch = engine.Apply(DocFor("elsewhere", Mod("move", Moved)), "author/pack");
        Assert(mismatch.Error != null && mismatch.Outcomes.Count == 0, "Map mismatch rejects before resolution");
        foreach (var (setup, mod, id, step) in new (Action<FakeBoardWorld>, string, string, string)[] {
            (w => w.Add(new FakeBoard()), Mod("move", Moved), "move", "Ambiguous board"),
            (_ => { }, Mod("wrong", Moved, structure: "bridge-v1"), "wrong", "Wrong structure"),
        }) {
            var (w, _, _, e) = Setup();
            setup(w);
            Assert(!e.Apply(Doc(mod), "author/pack").Outcomes[id].Applied && !w.Boards.Any(b => Near(b.Position, Moved)) && w.PlacementWrites == 0, step + " does not resolve");
        }
    }
    static void RepeatAndOrderDoNotAccumulate() {
        var (world, board, boards, engine) = Setup();
        var other = world.Add(new FakeBoard { Path = OtherPath, Position = new[] { 100.0, 5.0, 100.0 } });
        var json = Doc(Mod("second", new[] { 120.0, 5.0, 80.0 }, deps: "[\"first\"]", path: OtherPath), Mod("first", Moved));
        var result = engine.Apply(json, "author/pack");
        Assert(result.Outcomes["first"].Applied && result.Outcomes["second"].Applied, "Dependent placement listed first applies after prerequisite");
        new PatchEngine(boards).Apply(json, "author/pack");
        new PatchEngine(boards).Apply(json, "author/pack");
        Assert(Near(board.Position, Moved) && Near(other.Position, new[] { 120.0, 5.0, 80.0 }) && Consistent(world, board) && Consistent(world, other) && world.Registrations == 2,
            "Repeated application accumulates no offset or registration");
        var missing = new PatchEngine(boards).Apply(Doc(Mod("second", new[] { 130.0, 5.0, 70.0 }, deps: "[\"absent\"]", path: OtherPath)), "author/pack");
        Assert(!missing.Outcomes["second"].Applied && missing.Outcomes["second"].Failure == FailureKind.Refused && Near(other.Position, new[] { 120.0, 5.0, 80.0 }), "Missing prerequisite isolates dependent: " + missing.Outcomes["second"].Failure + " / " + missing.Outcomes["second"].Error);
    }
    static void ActivityReleasesAndRestoresRegistrations() {
        var (world, board, boards, engine) = Setup();
        Assert(engine.Apply(Doc(Mod("hide", active: false)), "author/pack").Outcomes["hide"].Applied && !board.Active && board.Sphere == null && board.Keys.Count == 0 && world.Registrations == 0, "Disable releases sphere and mask");
        Assert(new PatchEngine(boards).Apply(Doc(Mod("hide", Moved, active: false)), "author/pack").Outcomes["hide"].Applied && Near(board.Position, Moved) && world.Registrations == 0, "Disabled board moves without registering");
        Assert(new PatchEngine(boards).Apply(Doc(Mod("show", active: true)), "author/pack").Outcomes["show"].Applied && Consistent(world, board) && world.Registrations == 1, "Enable registers once at current placement");
    }
    static void FailedMutationRestoresBoardAndRegistrations() {
        var (world, board, _, engine) = Setup();
        var original = (double[])board.Position.Clone();
        world.FailRebuildCount = 1;
        var outcome = engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"];
        Assert(!outcome.Applied && (outcome.Failure == FailureKind.Restored || outcome.Failure == FailureKind.AwaitingOutput) && Near(board.Position, original) && Consistent(world, board) && world.Registrations == 1,
            "Failed mutation restores placement and registrations: " + outcome.Failure + " / " + outcome.Error);
    }
    static void UnverifiedRestorationGuardsRetry() {
        var (world, _, _, engine) = Setup();
        world.FailRebuild = true;
        Assert(engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"].Failure == FailureKind.IncompleteCleanup, "Unverified restoration reports incomplete cleanup");
        world.FailRebuild = false;
        Assert(engine.Apply(Doc(Mod("again", Moved)), "author/pack").Outcomes["again"].Failure == FailureKind.Blocked, "Retry on same board is blocked until cleanup is verified");
    }
    static void TerrainOutputFollowsTheEdit() {
        var (world, board, boards, engine) = Setup();
        var original = (double[])board.Position.Clone();
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        var output = boards.Output(board);
        Assert(output.Outstanding.Count == 2 && output.Error == null && !output.Settled, "Old and new positions remain outstanding");
        boards.Poll(); Assert(!boards.Output(board).Settled, "Idle terrain alone does not settle unbuilt tiles");
        world.BuildTiles("51,0"); boards.Poll(); Assert(boards.Output(board).Completed.Count == 0, "Partial rebuild does not complete");
        world.BuildTiles(); boards.Poll();
        Assert(boards.Output(board).Settled && boards.Output(board).Completed.Count == 2, "Rebuilt tiles complete both writes");
        (world, board, boards, engine) = Setup();
        world.UnloadedTiles.Add("52,0");
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        Assert(boards.Output(board).Outstanding.Count == 1 && boards.Output(board).Completed.Count == 1 && !Near(board.Position, original) && Near(board.Position, Far) && Consistent(world, board),
            "Unloaded tile needs no rebuild while board moves");
    }
    static void WindowWaitsForEditedTerrain() {
        var (world, _, boards, engine) = Setup();
        using (boards) {
            var queue = new RequestQueue(new EditFeedback());
            var revision = boards.TerrainRevision;
            queue.Enqueue("Placement", "Move", () => { engine.Apply(Doc(Mod("move", Far)), "author/pack"); if (boards.TerrainWorkingSince(revision)) queue.WaitForTerrain(); });
            queue.Run();
            world.BuildTiles("51,0"); boards.Poll(); queue.ObserveTerrain(boards.TerrainWorkingSince(revision));
            Assert(queue.Busy, "Window stays busy after first of two tiles");
            world.BuildTiles(); boards.Poll(); queue.ObserveTerrain(boards.TerrainWorkingSince(revision));
            Assert(!queue.Busy, "Window unblocks after both tiles rebuild");
            revision = boards.TerrainRevision;
            queue.Enqueue("Placement", "Move back", () => { engine.Apply(Doc(Mod("move", Moved)), "author/pack"); if (boards.TerrainWorkingSince(revision)) queue.WaitForTerrain(); });
            queue.Run(); Assert(queue.Busy, "Moving back starts terrain wait");
            world.Clock = TerrainOutput.Timeout + 1; boards.Poll(); queue.ObserveTerrain(boards.TerrainWorkingSince(revision));
            Assert(!queue.Busy && boards.Failures.Any(), "Terrain timeout ends busy state with failure");
        }
    }
    static void TerrainWriteFailureIsReportedAndRetryable() {
        var (world, board, boards, engine) = Setup();
        engine.Apply(Doc(Mod("move", Far)), "author/pack");
        world.PendingTiles.Remove("52,0"); world.BuildTiles(); boards.Poll();
        world.Clock = LocationSigns.OutputTimeout + 1; boards.Poll();
        var output = boards.Output(board);
        Assert(output.Error != null && output.Completed.Count == 1 && output.Outstanding.Count == 1 && !output.Settled && Near(board.Position, Far) && Consistent(world, board) && boards.Failures.Count() == 1,
            "Failed terrain write is reported and edit is kept");
        boards.RetryOutput(board);
        Assert(boards.Output(board).Error == null && !boards.Output(board).Settled && world.Invalidated.SequenceEqual(new[] { "52,0" }), "Retry requests outstanding writes again");
        world.BuildTiles(); boards.Poll();
        Assert(boards.Output(board).Settled && boards.Output(board).Completed.Count == 2 && !boards.Failures.Any(), "Retried writes complete");
    }
    static void RestorationWaitsForTerrainOutput() {
        var (world, board, boards, engine) = Setup();
        world.FailRebuildCount = 1;
        Assert(engine.Apply(Doc(Mod("move", Moved)), "author/pack").Outcomes["move"].Failure == FailureKind.AwaitingOutput, "Restored placement waits for terrain output");
        var retry = engine.Apply(Doc(Mod("again", Moved)), "author/pack").Outcomes["again"];
        Assert(!retry.Applied && retry.Failure == FailureKind.AwaitingOutput, "Retry waits while restored terrain output is outstanding");
        world.BuildTiles(); boards.Poll();
        Assert(engine.Apply(Doc(Mod("later", Moved)), "author/pack").Outcomes["later"].Applied && Near(board.Position, Moved), "Verified terrain output lifts guard");
    }
    static void ModdedBoardFollowsHistoryAndRemoval() {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        var original = (double[])board.Position.Clone();
        Assert(session.Edit(Sylva, PlacementAt(Moved), null).Applied && Near(board.Position, Moved) && Consistent(world, board) && world.Registrations == 1, "Board placement moves board and registrations");
        var modification = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].First.First;
        Assert((string)modification["target"]["structure"] == LocationSigns.Structure && modification["placement"] != null && modification.Properties().All(p => p.Name != "binding"), "Patch file records placement without binding");
        mapEditor.Undo(); Assert(Near(board.Position, original) && Consistent(world, board) && world.Registrations == 1, "Undo restores placement and registrations");
        mapEditor.Redo(); Assert(Near(board.Position, Moved) && Consistent(world, board) && world.Registrations == 1, "Redo reapplies placement and registrations");
        Assert(session.Edit(Sylva, null, false).Applied && world.Registrations == 0 && board.Sphere == null, "Disable releases registrations");
        mapEditor.Undo(); Assert(board.Active && Consistent(world, board) && world.Registrations == 1, "Undo of disable registers once");
        Assert(session.Remove(Sylva).Applied && Near(board.Position, original) && Consistent(world, board) && world.Registrations == 1, "Removal restores underlying state");
        mapEditor.Undo(); Assert(Near(board.Position, Moved) && Consistent(world, board), "Undo of removal restores placement");
        world.BuildTiles(); boards.Poll(); Assert(session.Output(Sylva).Settled, "Terrain output completes");
    }
    static void EditedTerrainFailureKeepsEditAndRetries() {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        Assert(session.Edit(Sylva, PlacementAt(Far), null).Applied, "Board edit applies");
        world.PendingTiles.Remove("52,0"); world.BuildTiles(); boards.Poll();
        world.Clock = LocationSigns.OutputTimeout + 1; boards.Poll();
        var output = session.Output(Sylva);
        Assert(output.Error != null && output.Completed.Count == 1 && output.Outstanding.Count == 1 && Near(board.Position, Far) && session.ScenePatchFileText.Contains("26310"), "Edit survives terrain failure");
        Assert(mapEditor.Save() == null && !mapEditor.IsDirty && !session.Output(Sylva).Settled, "Save persists file without completing terrain");
        Assert(session.RetryOutput(Sylva).Applied && !session.Output(Sylva).Settled && session.Output(Sylva).Error == null, "Retry requests outstanding write");
        world.BuildTiles(); boards.Poll();
        Assert(session.Output(Sylva).Settled && session.Output(Sylva).Completed.Count == 2 && !session.RetryOutput(Sylva).Applied, "Retried write completes and further retry is refused");
    }
    static void FailedEditWaitsForRestoredOutput() {
        var (world, board, boards, session, mapEditor, _) = PatchEditing();
        var original = (double[])board.Position.Clone();
        world.FailRebuildCount = 1;
        var failed = session.Edit(Sylva, PlacementAt(Moved), null);
        Assert(!failed.Applied && failed.Failure == FailureKind.AwaitingOutput && Near(board.Position, original) && Consistent(world, board), "Failed edit restores board and waits for output");
        Assert(JObject.Parse(session.ScenePatchFileText)["modifications"].Count() == 0 && mapEditor.UndoGroups.Count == 0, "Failed edit leaves file and history unchanged");
        var blocked = session.Edit(Sylva, PlacementAt(Moved), null);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.AwaitingOutput && !session.CleanupUnverified(Sylva), "Board waits for restored terrain output without incomplete cleanup");
        world.PendingTiles.Clear(); world.Clock = LocationSigns.OutputTimeout + 1; boards.Poll();
        Assert(session.Output(Sylva).Error != null && !session.Edit(Sylva, PlacementAt(Moved), null).Applied, "Stopped restored output keeps guard");
        Assert(session.Recheck(Sylva).Applied && world.Invalidated.Count > 0 && !session.Edit(Sylva, PlacementAt(Moved), null).Applied, "Recheck requests output again and keeps guard until verified");
        world.BuildTiles(); boards.Poll();
        Assert(session.Edit(Sylva, PlacementAt(Moved), null).Applied && Near(board.Position, Moved), "Verified restored output permits retry");
    }
    static void SaveRaisesMinimumForPatternBoards() {
        var (world, _, _, session, mapEditor, store) = PatchEditing();
        world.Add(new FakeBoard { Path = OtherPath, Position = new[] { 100.0, 5.0, 100.0 } });
        Assert(session.Edit(Sylva, PlacementAt(Moved), null).Applied && session.MinimumPatcherVersion == "0.1.0", "Sylva board keeps 0.1.0 minimum");
        Assert(session.Edit(Whittier, PlacementAt(new[] { 110.0, 5.0, 90.0 }), null).Applied && session.MinimumPatcherVersion == "0.5.0", "Conforming board needs 0.5.0");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"), "Save writes raised dependency minimum");
    }
}
