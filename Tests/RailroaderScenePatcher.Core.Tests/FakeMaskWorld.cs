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

sealed class FakeMask
{
    public required string Id,
        Holder;
    public required FakeGroup Group;
    public FakePart? On;
    public bool Flattens,
        ComponentEnabled = true;
    public double Degrees;
    public int Modifiers = 1;
    public int? Reported;
    public double[]? CurveOffset;
    public double? StuckHeight;
    public readonly List<string> Keys = new List<string>();
    internal bool Registered;
}

sealed class FakeMaskWorld : IGroundMaskWorld
{
    public const double Tile = 500;
    readonly FakeGroupWorld groups;
    public readonly List<FakeMask> All = new List<FakeMask>();
    public readonly Dictionary<string, GroundMaskRegistration> Store = new Dictionary<string, GroundMaskRegistration>();
    public readonly HashSet<string> PendingTiles = new HashSet<string>(),
        UnloadedTiles = new HashSet<string>();
    public readonly List<string> Invalidated = new List<string>();
    public double Clock;
    public int FailRebuildCount,
        Rebuilds,
        FailAfterRebuilds = -1,
        Attempts,
        FailAttempt = -1;
    int nextKey;
    Action<double[], double[]>? tileBuilt;
    public event Action<double[], double[]> TileBuilt
    {
        add => tileBuilt += value;
        remove => tileBuilt -= value;
    }

    public FakeMaskWorld(FakeGroupWorld groups)
    {
        this.groups = groups;
    }

    public FakeMask Add(FakeMask mask)
    {
        All.Add(mask);
        Sync();
        return mask;
    }

    static string TileOf(IReadOnlyList<double> p) => Math.Floor(p[0] / Tile) + "," + Math.Floor(p[2] / Tile);

    static bool Active(FakeMask mask)
    {
        if (!mask.ComponentEnabled || !mask.Group.Active)
            return false;
        for (var part = mask.On; part != null; part = part.Parent)
            if (!part.Active)
                return false;
        return true;
    }

    Placement At(FakeMask mask) =>
        (mask.On == null ? groups.Observe(mask.Group).Root.Placement : groups.ObservePart(mask.On).Part.Placement)
        ?? throw new InvalidOperationException("The fake has no placement");

    static double[] Axis(FakeMask mask, Placement at)
    {
        var forward = Turn.Rotate(Turn.Multiply(Turn.Yaw(mask.Degrees), at.Rotation), new[] { 0.0, 0, 1 });
        var length = Math.Sqrt(forward[0] * forward[0] + forward[2] * forward[2]);
        return new[] { forward[0] / length, 0, forward[2] / length };
    }

    void Invalidate(IReadOnlyList<double> at)
    {
        var tile = TileOf(at);
        if (!UnloadedTiles.Contains(tile))
            PendingTiles.Add(tile);
    }

    void Register(FakeMask mask)
    {
        var at = At(mask);
        var centre = Shape(mask, at);
        if (mask.StuckHeight != null)
            centre[1] = mask.StuckHeight.Value;
        for (var i = 0; i < mask.Modifiers; i++)
        {
            var key = "k" + nextKey++;
            Store[key] = new GroundMaskRegistration(centre, Axis(mask, at));
            mask.Keys.Add(key);
            Invalidate(at.Position);
        }
        mask.Registered = true;
    }

    static double[] Shape(FakeMask mask, Placement at)
    {
        if (mask.CurveOffset == null)
            return at.Position.ToArray();
        var turned = Turn.Rotate(at.Rotation, mask.CurveOffset);
        return new[] { at.Position[0] + turned[0], at.Position[1] + turned[1], at.Position[2] + turned[2] };
    }

    void Release(FakeMask mask)
    {
        foreach (var key in mask.Keys)
        {
            if (Store.TryGetValue(key, out var held))
                Invalidate(held.Centre);
            Store.Remove(key);
        }
        mask.Keys.Clear();
        mask.Registered = false;
    }

    void Sync()
    {
        foreach (var mask in All)
        {
            var active = Active(mask);
            if (active && !mask.Registered)
                Register(mask);
            else if (!active && mask.Registered)
                Release(mask);
        }
    }

    public IReadOnlyList<GroundMaskState> Masks(object target)
    {
        Sync();
        var found = All.Where(mask =>
            target is FakeGroup group ? mask.Group == group : mask.On == target || groups.Below(mask.On, target)
        );
        return found
            .Select(mask =>
            {
                var at = At(mask);
                return new GroundMaskState(
                    mask.Id,
                    mask.Holder,
                    Active(mask),
                    mask.Flattens,
                    at.Position,
                    Axis(mask, at),
                    mask.Reported ?? mask.Modifiers,
                    mask.Keys.Where(Store.ContainsKey).Select(key => Store[key]),
                    mask.Keys.Count(key => !Store.ContainsKey(key)),
                    Shape(mask, at)
                );
            })
            .ToArray();
    }

    public void Rebuild(object target, string id)
    {
        Sync();
        Attempts++;
        if (
            FailRebuildCount > 0
            || (FailAfterRebuilds >= 0 && Rebuilds >= FailAfterRebuilds)
            || Attempts == FailAttempt
        )
        {
            FailRebuildCount--;
            throw new InvalidOperationException("mask injected");
        }
        Rebuilds++;
        var mask = All.Single(m => m.Id == id);
        Release(mask);
        Register(mask);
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
}
