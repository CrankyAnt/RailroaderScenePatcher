// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

// Debug summary of scene object verdicts: collapsed counts, descending frequency, paths listed up to limit.
static class SceneObjectCheckTests {
    internal static void Run() {
        SummaryPerLoad();
        Console.WriteLine("PASS: scene object checks");
    }

    static void SummaryPerLoad() {
        const string generated = "generated", crossing = "crossing", rig = "rig";
        var checks = Enumerable.Range(0, 2400).Select(_ => new KeyValuePair<string, string>("s/World/Track/Mask Container", generated))
            .Concat(Enumerable.Range(0, 3).Select(i => new KeyValuePair<string, string>("s/World/Roads/Crossing " + (3 - i), crossing)))
            .Append(new KeyValuePair<string, string>("s/World/Builder Photo Setup/Camera", rig))
            .ToArray();
        var lines = SceneObjectChecks.Summary(checks, 3).ToArray();
        Assert(lines.Length == 8 && lines[0].Contains("2404"), "Summary includes header and collapses only verdicts above the limit: " + String.Join(" | ", lines));
        Assert(lines[1].Contains("2400") && lines[1].Contains(generated), "Most frequent verdict is first and lists no paths");
        Assert(lines[2].Contains("3") && lines[2].Contains(crossing)
            && lines.Skip(3).Take(3).Select(l => l.Trim()).SequenceEqual(new[] { "s/World/Roads/Crossing 1", "s/World/Roads/Crossing 2", "s/World/Roads/Crossing 3" }),
            "Verdict at the limit lists its paths sorted");
        Assert(lines[6].Contains("1") && lines[6].Contains(rig) && lines[7].Trim() == "s/World/Builder Photo Setup/Camera", "Single-object verdict lists its path");
    }
}
