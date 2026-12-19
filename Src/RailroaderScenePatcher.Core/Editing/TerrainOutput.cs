// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class DependentOutput
{
    public static readonly DependentOutput None = new DependentOutput(
        Array.Empty<string>(),
        Array.Empty<string>(),
        null
    );

    public DependentOutput(IEnumerable<string> completed, IEnumerable<string> outstanding, string? error)
    {
        Completed = Array.AsReadOnly(completed.ToArray());
        Outstanding = Array.AsReadOnly(outstanding.ToArray());
        Error = error;
    }

    public IReadOnlyList<string> Completed { get; }
    public IReadOnlyList<string> Outstanding { get; }
    public string? Error { get; }
    public bool Settled => Outstanding.Count == 0 && Error == null;
}

public interface ITerrainWorld
{
    bool TileLoaded(double[] position);
    void InvalidateTile(double[] position);
    bool TerrainIdle { get; }
    double Now { get; }
    event Action<double[], double[]> TileBuilt;
}

public sealed class TerrainOutput : IDisposable
{
    public const double Timeout = 30;

    internal static string Line(
        string? problem,
        string? error,
        bool settled,
        string completed,
        string outstanding,
        bool anyCompleted
    ) =>
        problem != null ? "Terrain state unknown: " + problem
        : error != null
            ? "Terrain update stopped: "
                + error
                + " (updated: "
                + completed
                + "; pending: "
                + outstanding
                + "). Edit kept."
        : !settled ? "Terrain pending: " + outstanding + " (updated: " + completed + ")."
        : anyCompleted ? "Terrain updated: " + completed + "."
        : "Terrain unchanged.";

    internal static string GroupLine(string group, string groupResult, bool retry, bool retryHere = false) =>
        "Result of editing the group "
        + group
        + ": "
        + groupResult
        + (
            !retry ? ""
            : retryHere ? " " + WindowGuidance.RetryOnChanges
            : " Retry is on the group's Changes tab."
        );

    readonly ITerrainWorld world;
    readonly Dictionary<object, Work> work = new Dictionary<object, Work>();
    readonly Action<double[], double[]> built;
    internal long Revision { get; private set; }

    sealed class Write
    {
        internal Write(double[] position, string label, (long X, long Z) key)
        {
            Position = position;
            Label = label;
            Key = key;
        }

        internal double[] Position { get; }
        internal string Label { get; }
        internal (long X, long Z) Key { get; }
        internal bool Built;
    }

    sealed class Work
    {
        internal readonly List<Write> Outstanding = new List<Write>();
        internal readonly List<string> Completed = new List<string>();
        internal double Since;
        internal long Revision;
        internal string? Error;
        internal bool Settled => Outstanding.Count == 0 && Error == null;
    }

    public TerrainOutput(ITerrainWorld world)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        built = TileBuilt;
        world.TileBuilt += built;
    }

    public void Track(object target, double[] position)
    {
        if (!work.TryGetValue(target, out var item))
            work.Add(target, item = new Work());
        else if (item.Settled)
            item.Completed.Clear();
        item.Error = null;
        item.Since = world.Now;
        item.Revision = ++Revision;
        var label = "terrain output at map x=" + Text(position[0]) + ", z=" + Text(position[2]);
        if (!world.TileLoaded(position))
        {
            item.Completed.Add(label + " (the game will build this tile from the current mask)");
            return;
        }
        var key = CoalescedTile(position);
        if (item.Outstanding.Any(w => w.Key == key))
        {
            foreach (var w in item.Outstanding.Where(w => w.Key == key))
                w.Built = false;
            return;
        }
        item.Outstanding.Add(new Write((double[])position.Clone(), label, key));
    }

    void TileBuilt(double[] min, double[] max)
    {
        foreach (var item in work.Values)
        foreach (var write in item.Outstanding)
            if (
                write.Position[0] >= min[0]
                && write.Position[0] <= max[0]
                && write.Position[2] >= min[2]
                && write.Position[2] <= max[2]
            )
                write.Built = true;
    }

    public void Poll()
    {
        foreach (var item in work.Values)
        {
            if (item.Error != null || item.Outstanding.Count == 0)
                continue;
            foreach (var write in item.Outstanding.ToArray())
                if (!world.TileLoaded(write.Position))
                {
                    item.Outstanding.Remove(write);
                    item.Completed.Add(
                        write.Label + " (the game will use the current mask when it loads this tile again)"
                    );
                }
            if (world.TerrainIdle)
            {
                var done = item.Outstanding.Where(w => w.Built).ToArray();
                foreach (var write in done)
                {
                    item.Outstanding.Remove(write);
                    item.Completed.Add(write.Label);
                }
            }
            if (item.Outstanding.Count != 0 && world.Now - item.Since > Timeout)
                item.Error =
                    "Terrain output didn't complete within "
                    + Timeout.ToString(CultureInfo.InvariantCulture)
                    + " seconds";
        }
    }

    public DependentOutput Output(object target)
    {
        if (target == null || !work.TryGetValue(target, out var item))
            return DependentOutput.None;
        return new DependentOutput(item.Completed, item.Outstanding.Select(w => w.Label), item.Error);
    }

    public void RetryOutput(object target)
    {
        if (target == null || !work.TryGetValue(target, out var item) || item.Outstanding.Count == 0)
            return;
        item.Error = null;
        item.Since = world.Now;
        item.Revision = ++Revision;
        foreach (var write in item.Outstanding.ToArray())
        {
            if (!world.TileLoaded(write.Position))
            {
                item.Outstanding.Remove(write);
                item.Completed.Add(write.Label + " (the game will use the current mask when it loads this tile again)");
                continue;
            }
            write.Built = false;
            try
            {
                world.InvalidateTile(write.Position);
            }
            catch (Exception e)
            {
                item.Error = "Couldn't request terrain output again: " + PatcherLog.Reason(e);
                return;
            }
        }
    }

    public IEnumerable<KeyValuePair<object, DependentOutput>> Failures =>
        work.Where(p => p.Value.Error != null)
            .Select(p => new KeyValuePair<object, DependentOutput>(p.Key, Output(p.Key)))
            .ToArray();
    public int Stopped => work.Count(p => p.Value.Error != null);
    public int Outstanding => work.Values.Sum(w => w.Outstanding.Count);

    internal bool WorkingSince(long revision) =>
        work.Values.Any(item => item.Revision > revision && item.Error == null && item.Outstanding.Count != 0);

    public void Dispose()
    {
        world.TileBuilt -= built;
        work.Clear();
    }

    static string Text(double v) => DisplayText.Number(v);

    static (long X, long Z) CoalescedTile(double[] position) =>
        (
            (long)Math.Round(position[0] * 10, MidpointRounding.AwayFromZero),
            (long)Math.Round(position[2] * 10, MidpointRounding.AwayFromZero)
        );
}
