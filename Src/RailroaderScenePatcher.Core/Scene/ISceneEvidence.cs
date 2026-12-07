// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // Game data the name-free rules read besides the hierarchy, in map coordinates, read before any patch moves an object.
    public interface ISceneEvidence {
        // Axis-aligned box of the node's own serialized renderers and colliders, or null.
        SceneBox BoxOf(IHierarchyNode node);
        // Catalogue tags of the node's PropInstance, or null.
        IReadOnlyList<string> PropTags(IHierarchyNode node);
        // Ops spans, as the game's own span points, typed by the industry component or passenger stop that lists them.
        IReadOnlyList<SpanEvidence> Spans { get; }
        // Every track segment curve as sampled points.
        IReadOnlyList<TrackEvidence> Track { get; }
    }
}
