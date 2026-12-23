// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Settings;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace PerformanceProbe;

internal sealed class FrameMeasurement
{
    static readonly string[] CounterStats =
    [
        "CPU Main Thread Frame Time",
        "CPU Render Thread Frame Time",
        "GPU Frame Time",
    ];

    struct Sample
    {
        public bool Focused,
            LimitOff;
        public double Main,
            Render,
            Gpu;
    }

    sealed class Counter : IDisposable
    {
        ProfilerRecorder recorder;
        readonly bool floating;
        int seen;

        internal Counter(ProfilerRecorderHandle handle, int capacity)
        {
            var type = ProfilerRecorderHandle.GetDescription(handle).DataType;
            floating = type is ProfilerMarkerDataType.Double or ProfilerMarkerDataType.Float;
            recorder = new ProfilerRecorder(
                handle,
                capacity,
                ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.Default
            );
        }

        internal double Next()
        {
            int count = recorder.Valid ? recorder.Count : seen;
            if (count == seen)
                return double.NaN;
            seen = count;
            double value = floating ? recorder.LastValueAsDouble : recorder.LastValue;
            return value > 0 ? value : double.NaN;
        }

        public void Dispose() => recorder.Dispose();
    }

    readonly Counter?[] counters = new Counter?[CounterStats.Length];
    readonly Sample[] samples;
    readonly bool suspendedBefore = GraphicsSettingsApplicator.IsFrameRateCapSuspended;
    readonly int targetBefore = Application.targetFrameRate,
        vSyncBefore = QualitySettings.vSyncCount;
    JObject? after;
    int count;

    FrameMeasurement(int capacity) => samples = new Sample[capacity];

    void OpenCounters()
    {
        var handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);
        foreach (var handle in handles)
        {
            var description = ProfilerRecorderHandle.GetDescription(handle);
            int i = Array.IndexOf(CounterStats, description.Name);
            if (i >= 0 && counters[i] == null && description.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds)
                counters[i] = new Counter(handle, samples.Length);
        }
    }

    internal static FrameMeasurement Start(int capacity)
    {
        var started = new FrameMeasurement(capacity);
        try
        {
            started.OpenCounters();
            GraphicsSettingsApplicator.IsFrameRateCapSuspended = true;
            return started;
        }
        catch
        {
            started.Stop();
            throw;
        }
    }

    internal void TakeFrame()
    {
        samples[count++] = new Sample
        {
            Focused = Application.isFocused,
            LimitOff = Application.targetFrameRate <= 0 && QualitySettings.vSyncCount == 0,
            Main = counters[0]?.Next() ?? double.NaN,
            Render = counters[1]?.Next() ?? double.NaN,
            Gpu = counters[2]?.Next() ?? double.NaN,
        };
    }

    internal void Stop()
    {
        if (after != null)
            return;
        try
        {
            GraphicsSettingsApplicator.IsFrameRateCapSuspended = suspendedBefore;
        }
        finally
        {
            Application.targetFrameRate = targetBefore;
            QualitySettings.vSyncCount = vSyncBefore;
            after = Settings(
                GraphicsSettingsApplicator.IsFrameRateCapSuspended,
                Application.targetFrameRate,
                QualitySettings.vSyncCount
            );
            foreach (var counter in counters)
                counter?.Dispose();
        }
    }

    internal JObject ToJson()
    {
        var taken = samples.Take(count).ToArray();
        return new JObject
        {
            ["limitOff"] = count > 0 && taken.All(s => s.LimitOff),
            ["focused"] = count > 0 && taken.All(s => s.Focused),
            ["before"] = Settings(suspendedBefore, targetBefore, vSyncBefore),
            ["after"] = after,
            ["columns"] = new JArray("focused", "limitOff", "mainNs", "renderNs", "gpuNs"),
            ["frames"] = new JArray(
                taken.Select(s => new JArray(
                    s.Focused ? 1 : 0,
                    s.LimitOff ? 1 : 0,
                    Value(s.Main),
                    Value(s.Render),
                    Value(s.Gpu)
                ))
            ),
        };
    }

    static JValue Value(double ns) => double.IsNaN(ns) ? JValue.CreateNull() : new JValue(ns);

    static JObject Settings(bool suspended, int target, int vSync) =>
        new()
        {
            ["limitSuspended"] = suspended,
            ["targetFrameRate"] = target,
            ["vSyncCount"] = vSync,
        };
}
