// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class EditEntries {
    public static SceneObservation Of(string family, string? structure, string? operations, BridgeKind bridge = BridgeKind.None, Refusal? refusal = null) =>
        new SceneObservation(new object(), new TargetIdentity("scene", "World/Edit", "UnityEngine.Transform", structure), family, true, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(), Array.Empty<string>(), Array.Empty<string>(), operations, new SceneObservationDetails { Bridge = bridge, Refusal = refusal });
}
