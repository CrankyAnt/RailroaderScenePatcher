// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // One object that may join a complex, with the facts about it and the objects above it that complexes are formed from.
    public sealed class GroupObject {
        public GroupObject(
            object node,
            IEnumerable<object> above,
            bool crossingController = false,
            bool trackMarker = false,
            bool topSceneObject = false,
            bool childObject = false,
            bool constructionController = false,
            IEnumerable<object> targets = null,
            IEnumerable<IEnumerable<object>> targetsAbove = null,
            object crossing = null) {
            Node = node ?? throw new ArgumentNullException(nameof(node));
            Above = above ?? Enumerable.Empty<object>();
            CrossingController = crossingController;
            TrackMarker = trackMarker;
            TopSceneObject = topSceneObject;
            ChildObject = childObject;
            ConstructionController = constructionController;
            Targets = targets == null ? Array.Empty<object>() : targets.Where(target => target != null).ToArray();
            TargetsAbove = targetsAbove == null ? Array.Empty<IReadOnlyList<object>>() : targetsAbove.Select(Listed).ToArray();
            Crossing = crossing;
        }

        // Crossing anchor for a crossbuck/pad without a controller (shared parents include pad marker ID); null otherwise.
        public object Crossing { get; }
        public object Node { get; }
        public IEnumerable<object> Above { get; }
        public bool TopSceneObject { get; }
        public bool ChildObject { get; }
        public bool ConstructionController { get; }
        public IReadOnlyList<object> Targets { get; }
        // Ancestors per target (nearest first); non-inventory targets bind to their nearest inventory ancestor (e.g., bridge
        // steel/abutments).
        public IReadOnlyList<IReadOnlyList<object>> TargetsAbove { get; }
        public bool CrossingController { get; }
        // Non-pad track markers under a crossing controller are whistle signs (no dedicated game component).
        public bool TrackMarker { get; }

        static IReadOnlyList<object> Listed(IEnumerable<object> above) => above == null ? Array.Empty<object>() : above.ToArray();
    }
}
