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

sealed class FakeBoard
{
    public string Scene = "BushnellWhittier-MapManager",
        Path = LocationSigns.SylvaPath;
    public double[] Position =  { 25692.9766, 633.4856, 441.8128 },
        Rotation =  { 0.0, 0.0, 0.0, 1.0 };
    public bool Active = true,
        ParentsActive = true,
        Culler = true,
        CullerEnabled = true,
        MaskEnabled = true,
        Flattens;
    public int Masks = 1;
    public string? Unexpected;
    public object Parent = new object();
    public double[]? Sphere;
    public readonly List<string> Keys = new List<string>();
}

sealed class FakeBoardWorld : FakeTargetWorld<BoardObservation>, ITerrainWorld
{
    public const double Tile = 500;
    public readonly List<FakeBoard> Boards = new List<FakeBoard>();
    public readonly Dictionary<string, double[]> MaskStore = new Dictionary<string, double[]>();
    public readonly HashSet<string> PendingTiles = new HashSet<string>(),
        UnloadedTiles = new HashSet<string>();
    public readonly List<string> Invalidated = new List<string>();
    public double Clock;
    public bool FailRebuild;
    public int FailRebuildCount,
        PlacementWrites,
        Rebuilds,
        Finds;
    int nextKey;
    Action<double[], double[]>? tileBuilt;

    public FakeBoardWorld()
    {
        Maps = new[] { "map", "layer" };
        Origin = 0;
    }

    public event Action<double[], double[]> TileBuilt
    {
        add => tileBuilt += value;
        remove => tileBuilt -= value;
    }

    public FakeBoard Add(FakeBoard? board = null)
    {
        board = board ?? new FakeBoard();
        Boards.Add(board);
        if (board.Active && board.ParentsActive)
            Register(board);
        return board;
    }

    static string TileOf(double[] p) => Math.Floor(p[0] / Tile) + "," + Math.Floor(p[2] / Tile);

    static bool Registered(FakeBoard b) => b.Active && b.ParentsActive;

    void Register(FakeBoard b)
    {
        if (b.Culler && b.CullerEnabled)
            b.Sphere = (double[])b.Position.Clone();
        if (b.MaskEnabled)
            for (var i = 0; i < b.Masks; i++)
                AddKey(b);
    }

    void AddKey(FakeBoard b)
    {
        var key = "k" + nextKey++;
        MaskStore[key] = (double[])b.Position.Clone();
        b.Keys.Add(key);
        Invalidate(b.Position);
    }

    void RemoveKeys(FakeBoard b)
    {
        foreach (var key in b.Keys)
        {
            if (MaskStore.TryGetValue(key, out var at))
                Invalidate(at);
            MaskStore.Remove(key);
        }
        b.Keys.Clear();
    }

    void Invalidate(double[] at)
    {
        var tile = TileOf(at);
        if (!UnloadedTiles.Contains(tile))
            PendingTiles.Add(tile);
    }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        Finds++;
        return Boards
            .Where(b => b.Scene == identity.Scene && b.Path == identity.Path && b.Culler)
            .Cast<object>()
            .ToList();
    }

    public static BoardFacts Facts(object board)
    {
        var b = (FakeBoard)board;
        return new BoardFacts(
            b.Scene,
            b.Path,
            true,
            b.ParentsActive,
            b.Culler,
            b.CullerEnabled,
            b.Masks,
            b.MaskEnabled,
            b.Flattens,
            b.Unexpected,
            b.Parent
        );
    }

    public override BoardObservation Observe(object board)
    {
        var b = (FakeBoard)board;
        var root = new ObjectState(new Placement((double[])b.Position.Clone(), (double[])b.Rotation.Clone()), b.Active);
        var reg = new BoardRegistration(
            b.Sphere == null ? null : (double[])b.Sphere.Clone(),
            b.Keys.Where(MaskStore.ContainsKey).Select(k => (double[])MaskStore[k].Clone()),
            b.Keys.Count(k => !MaskStore.ContainsKey(k))
        );
        return new BoardObservation(root, Facts(b), reg);
    }

    protected override void ApplyPlacement(object board, Placement placement)
    {
        var b = (FakeBoard)board;
        PlacementWrites++;
        b.Position = (double[])placement.Position.Clone();
        b.Rotation = (double[])placement.Rotation.Clone();
        if (!b.Active)
            return;
        RefreshCulling(b);
        RebuildMask(b);
    }

    protected override void ApplyActive(object board, bool active)
    {
        var b = (FakeBoard)board;
        if (b.Active == active)
            return;
        b.Active = active;
        if (!b.ParentsActive)
            return;
        if (active)
            Register(b);
        else
        {
            b.Sphere = null;
            RemoveKeys(b);
        }
    }

    static void RefreshCulling(FakeBoard b)
    {
        if (!Registered(b) || b.Sphere == null)
            throw new GameNullReferenceException("culling token");
        b.Sphere = (double[])b.Position.Clone();
    }

    void RebuildMask(FakeBoard b)
    {
        if (FailRebuild || FailRebuildCount > 0)
        {
            FailRebuildCount--;
            throw new InvalidOperationException("mask injected");
        }
        Rebuilds++;
        var count = b.Keys.Count;
        RemoveKeys(b);
        for (var i = 0; i < count; i++)
            AddKey(b);
    }

    public bool TileLoaded(double[] position) => !UnloadedTiles.Contains(TileOf(position));

    public void InvalidateTile(double[] position)
    {
        Invalidated.Add(TileOf(position));
        Invalidate(position);
    }

    public bool TerrainIdle => PendingTiles.Count == 0;
    public double Now => Clock;

    public void BuildTiles(string? only = null)
    {
        foreach (var tile in PendingTiles.Where(t => only == null || t == only).ToArray())
        {
            var parts = tile.Split(',').Select(Double.Parse).ToArray();
            PendingTiles.Remove(tile);
            tileBuilt?.Invoke(
                new[] { parts[0] * Tile, 0, parts[1] * Tile },
                new[] { (parts[0] + 1) * Tile, 0, (parts[1] + 1) * Tile }
            );
        }
    }

    public int Registrations => MaskStore.Count;
}
