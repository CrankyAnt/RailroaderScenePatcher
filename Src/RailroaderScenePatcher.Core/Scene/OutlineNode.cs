// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // A folder or object row of the outliner tree. Context marks a non-matching parent shown only to hold matching
    // descendants.
    internal sealed class OutlineNode {
        internal string Key;
        internal string Label;
        internal SceneObservation Row;
        internal bool Context;
        internal int Count;
        internal readonly List<OutlineNode> Children = new List<OutlineNode>();
    }
}
