// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Runtime;

static class LegacyCrossingEquipmentTests {
    public static void Run() {
        var legacy = new Box { X = 7 };
        var dependent = new Box { X = 8 };
        var independent = new Box { X = 9 };
        var scene = new Scene();
        scene.Objects["crossing"] = new List<object> { legacy };
        scene.Objects["dependent"] = new List<object> { dependent };
        scene.Objects["independent"] = new List<object> { independent };
        const string json = """
            {
              "formatVersion": 1,
              "sourceMap": {"mapId":"map"},
              "modifications": {
                "legacy": {
                  "target": {"scene":"s","path":"crossing","component":"Track.Crossings.GradeCrossingController"},
                  "dependsOn": [],
                  "placement": {"mode":"fixed","position":[112,0,0],"rotation":[0,0,0,1]},
                  "relationships": {
                    "crossingEquipment": {
                      "old-bell": {
                        "pattern":"crossing-bell-v1",
                        "source":{"definition":"sample/bell"},
                        "placement":{"mode":"fixed","position":[112,0,0],"rotation":[0,0,0,1]}
                      }
                    }
                  }
                },
                "dependent": {
                  "target": {"scene":"s","path":"dependent","component":"c"},
                  "placement": {"mode":"fixed","position":[112,0,0],"rotation":[0,0,0,1]},
                  "dependsOn": ["legacy"]
                },
                "independent": {
                  "target": {"scene":"s","path":"independent","component":"c"},
                  "dependsOn": [],
                  "placement": {"mode":"fixed","position":[112,0,0],"rotation":[0,0,0,1]}
                }
              }
            }
            """;

        var result = new PatchEngine(scene).Apply(json);
        var rejected = result.Outcomes["legacy"];
        Assert(result.Error == null && !rejected.Applied && rejected.Error.Contains("relationships.crossingEquipment"),
            "Expected the refusal to name relationships.crossingEquipment. Got: " + (rejected.Error ?? result.Error ?? "no error"));
        Assert(legacy.X == 7 && !result.Outcomes["dependent"].Applied && dependent.X == 8,
            "The refused modification and its dependent leave their targets untouched");
        Assert(result.Outcomes["independent"].Applied && independent.X == 12,
            "The independent modification still applies");
    }

    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
}
