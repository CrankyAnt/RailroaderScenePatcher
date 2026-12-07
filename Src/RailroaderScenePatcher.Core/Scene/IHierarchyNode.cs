// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One object of the scene hierarchy, as the scene object rules read it.
    public interface IHierarchyNode {
        string Name { get; }
        IHierarchyNode Parent { get; }
        IReadOnlyList<string> Components { get; }
        bool Physical { get; }
        // False for runtime-created objects not serialized in the scene.
        bool Serialized { get; }
        bool HasFamily { get; }
        bool LodLevel { get; }
        // Animated transforms (e.g., clock hands, gauge needles) move every frame.
        bool Animated { get; }
        bool DirectionalLight { get; }
        bool Collider { get; }
        bool PatcherOwned { get; }
        // The scene object a mod object was duplicated from; null for every other object.
        IHierarchyNode Source { get; }
        IReadOnlyList<IHierarchyNode> ConstructionTargets { get; }
        // Read only for crossing pads of an unprotected crossing.
        string MarkerId { get; }
        string MarkerType { get; }
        string SynchronizedText { get; }
        // Text the node's own text renderer shows, or null.
        string ShownText { get; }
        int? Layer { get; }
        IReadOnlyList<IHierarchyNode> Children { get; }
    }
}
