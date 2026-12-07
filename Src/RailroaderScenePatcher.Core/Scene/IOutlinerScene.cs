// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // What the outliner reads from the loaded world.
    internal interface IOutlinerScene {
        // Changes when loaded scenes or map data change so places reload.
        string WorldKey { get; }

        IHierarchyNode Facts(SceneObservation entry);

        // Map x/z bounds center from world geometry, or null if unavailable.
        double[] Bounds(SceneObservation entry);

        // Non-inventory place sources (map data, map labels, unlisted Loc: boards) at their map positions in the
        // unpatched state.
        IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes);

        // Map x/z offset from the placement in the unpatched state (now minus then), or null if unmoved/unknown.
        double[] Displacement(SceneObservation entry);

        // The evidence the classification read before patches, or null.
        ISceneEvidence Evidence { get; }
    }
}
