// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine.LowLevel;

namespace PerformanceProbe;

internal sealed class FrameCounters
{
    const string StepPrefix = "loop:";
    const long Missing = long.MinValue;
    const int NamesLimit = 512,
        FramesPerSecondLimit = 400;

    sealed class Series
    {
        internal Series(string name, string unit, int capacity)
        {
            Name = name;
            Unit = unit;
            Values = new long[capacity];
        }

        internal string Name { get; }
        internal string Unit { get; }
        internal long[] Values { get; }
        internal long Begun { get; set; }
        internal long Current { get; set; }
        internal ProfilerRecorder Recorder { get; set; }
        internal bool Floating { get; set; }
    }

    readonly Dictionary<string, Series> steps = new(StringComparer.Ordinal);
    readonly List<Series> counters = [];
    readonly int capacity;
    int count,
        dropped;
    bool stopped;

    FrameCounters(int capacity) => this.capacity = capacity;

    internal static IReadOnlyList<string>? Names(JObject request)
    {
        if (!request.ContainsKey("counters"))
            return null;
        if (
            request["counters"] is not JArray { Count: > 0 and <= NamesLimit } listed
            || listed.Any(n => n.Type != JTokenType.String)
        )
            throw new InvalidDataException("counters must be 1 to " + NamesLimit + " names");
        return [.. listed.Select(n => (string?)n ?? "").Distinct(StringComparer.Ordinal)];
    }

    internal static JArray Available()
    {
        var found = new JArray();
        foreach (var description in Descriptions().Select(d => d.Description))
            found.Add(
                new JObject
                {
                    ["name"] = description.Name,
                    ["unit"] = description.UnitType.ToString(),
                    ["category"] = description.Category.Name,
                }
            );
        foreach (var name in StepNames(PlayerLoop.GetCurrentPlayerLoop()).Distinct(StringComparer.Ordinal))
            found.Add(
                new JObject
                {
                    ["name"] = name,
                    ["unit"] = nameof(ProfilerMarkerDataUnit.TimeNanoseconds),
                    ["category"] = "frame loop",
                }
            );
        return found;
    }

    internal static FrameCounters Start(IReadOnlyList<string> names, int seconds, int frameLimit)
    {
        var started = new FrameCounters(Math.Min(frameLimit, seconds * FramesPerSecondLimit));
        try
        {
            started.Open(names);
            return started;
        }
        catch
        {
            started.Stop();
            throw;
        }
    }

    void Open(IReadOnlyList<string> names)
    {
        var loop = PlayerLoop.GetCurrentPlayerLoop();
        var available = new HashSet<string>(StepNames(loop), StringComparer.Ordinal);
        var descriptions = Descriptions().ToLookup(d => d.Description.Name, StringComparer.Ordinal);
        var missing = names.Where(n => !available.Contains(n) && !descriptions.Contains(n)).ToArray();
        if (missing.Length != 0)
            throw new InvalidDataException("unknown counters: " + string.Join(", ", missing));
        foreach (var name in names)
        {
            if (available.Contains(name))
            {
                steps.Add(name, new Series(name, nameof(ProfilerMarkerDataUnit.TimeNanoseconds), capacity));
                continue;
            }
            var (handle, description) = descriptions[name].First();
            var series = new Series(name, description.UnitType.ToString(), capacity)
            {
                Floating = description.DataType is ProfilerMarkerDataType.Double or ProfilerMarkerDataType.Float,
            };
            counters.Add(series);
            series.Recorder = new ProfilerRecorder(
                handle,
                1,
                ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.Default
            );
        }
        if (steps.Count == 0)
            return;
        var phases = loop.subSystemList;
        for (int i = 0; i < phases.Length; i++)
        {
            var phase = phases[i];
            var timed = new List<PlayerLoopSystem>();
            foreach (var step in phase.subSystemList ?? [])
            {
                if (!steps.TryGetValue(StepName(phase, step), out var series))
                {
                    timed.Add(step);
                    continue;
                }
                timed.Add(Mark(() => series.Begun = Stopwatch.GetTimestamp()));
                timed.Add(step);
                timed.Add(Mark(() => End(series)));
            }
            phases[i].subSystemList = timed.ToArray();
        }
        PlayerLoop.SetPlayerLoop(loop);
    }

    static void End(Series series)
    {
        if (series.Begun != 0)
            series.Current += Stopwatch.GetTimestamp() - series.Begun;
        series.Begun = 0;
    }

    static PlayerLoopSystem Mark(PlayerLoopSystem.UpdateFunction action) =>
        new() { type = typeof(FrameCounters), updateDelegate = action };

    static IEnumerable<(ProfilerRecorderHandle Handle, ProfilerRecorderDescription Description)> Descriptions()
    {
        var handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);
        return handles.Select(h => (h, ProfilerRecorderHandle.GetDescription(h)));
    }

    static IEnumerable<string> StepNames(PlayerLoopSystem loop) =>
        loop.subSystemList.SelectMany(p => (p.subSystemList ?? []).Select(s => StepName(p, s)));

    static string StepName(PlayerLoopSystem phase, PlayerLoopSystem step) =>
        StepPrefix + phase.type?.Name + "." + step.type?.Name;

    internal void TakeFrame()
    {
        if (count == capacity)
        {
            dropped++;
            return;
        }
        foreach (var series in steps.Values)
        {
            series.Values[count] = (long)(series.Current * (1e9 / Stopwatch.Frequency));
            series.Current = 0;
        }
        foreach (var series in counters)
        {
            var recorder = series.Recorder;
            series.Values[count] =
                !recorder.Valid || recorder.Count == 0 ? Missing
                : series.Floating ? (long)recorder.LastValueAsDouble
                : recorder.LastValue;
        }
        count++;
    }

    internal void Stop()
    {
        if (stopped)
            return;
        stopped = true;
        try
        {
            if (steps.Count == 0)
                return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var phases = loop.subSystemList;
            for (int i = 0; i < phases.Length; i++)
                phases[i].subSystemList = phases[i]
                    .subSystemList?.Where(s => s.type != typeof(FrameCounters))
                    .ToArray();
            PlayerLoop.SetPlayerLoop(loop);
        }
        finally
        {
            foreach (var series in counters)
                series.Recorder.Dispose();
        }
    }

    internal JObject ToJson() =>
        new()
        {
            ["droppedFrames"] = dropped,
            ["series"] = new JArray(
                steps
                    .Values.Concat(counters)
                    .Select(s => new JObject
                    {
                        ["name"] = s.Name,
                        ["unit"] = s.Unit,
                        ["values"] = new JArray(
                            s.Values.Take(count).Select(v => v == Missing ? JValue.CreateNull() : new JValue(v))
                        ),
                    })
            ),
        };
}
