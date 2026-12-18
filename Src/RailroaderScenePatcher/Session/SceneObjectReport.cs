// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Diagnostics;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;

namespace RailroaderScenePatcher.Session;

internal sealed class SceneObjectReport {
    const int LinesPerFrame = 4;
    const double MillisecondsPerFrame = 2;

    enum Phase { Idle, Waiting, Describing, Listing }

    readonly Queue<string> lines = new Queue<string>();
    Phase phase;
    IReadOnlyList<SceneObservation>? entries;
    IReadOnlyList<NativeSceneObjects.ReportFact> facts = Array.Empty<NativeSceneObjects.ReportFact>();
    SceneObjectSummary summary = new SceneObjectSummary();
    IEnumerator<string>? listed;
    string label = "";
    int from, next;

    internal void Start(IReadOnlyList<SceneObservation>? inventory, string attempt, int frame) {
        Flush();
        entries = inventory; label = attempt; from = frame + 1; phase = Phase.Waiting;
    }

    internal void Tick(int frame) {
        if (frame >= from) Step(MillisecondsPerFrame);
        for (var i = 0; i < LinesPerFrame && lines.Count != 0; i++) PatcherLog.Debug(lines.Dequeue());
    }

    internal void Flush() {
        Step(Double.PositiveInfinity);
        while (lines.Count != 0) PatcherLog.Debug(lines.Dequeue());
    }

    void Step(double milliseconds) {
        if (phase == Phase.Idle) return;
        var clock = Stopwatch.StartNew();
        try {
            if (phase == Phase.Waiting) Capture();
            while (phase != Phase.Idle && clock.Elapsed.TotalMilliseconds < milliseconds) Advance();
        } catch (Exception e) {
            Stop();
            lines.Enqueue(label + "The patcher couldn't report the scene object checks: " + PatcherLog.Reason(e, useBaseException: true));
        }
    }

    void Capture() {
        var dissolved = entries;
        entries = null;
        facts = NativeSceneObjects.CaptureReport((scene, path) => OutlinerGrouping.IsDissolvedPath(dissolved, scene, path));
        summary = new SceneObjectSummary();
        next = 0;
        phase = Phase.Describing;
    }

    void Advance() {
        if (phase == Phase.Describing) {
            if (next < facts.Count) {
                var line = NativeSceneObjects.Describe(facts[next++]);
                summary.Add(line.Key, line.Value);
                return;
            }
            listed = summary.Lines().GetEnumerator();
            facts = Array.Empty<NativeSceneObjects.ReportFact>();
            phase = Phase.Listing;
            return;
        }
        if (listed != null && listed.MoveNext()) lines.Enqueue(label + listed.Current);
        else Stop();
    }

    void Stop() {
        phase = Phase.Idle; entries = null; next = 0;
        facts = Array.Empty<NativeSceneObjects.ReportFact>();
        summary = new SceneObjectSummary();
        listed?.Dispose(); listed = null;
    }
}
