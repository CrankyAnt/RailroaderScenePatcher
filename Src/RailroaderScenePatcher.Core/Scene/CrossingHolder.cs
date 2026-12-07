// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // The crossing a part is listed under: Row is its controller or its crossing object. A crossing without a
    // controller and without a row of its own is opened through its outliner node instead.
    internal sealed class CrossingHolder {
        internal string Label;
        internal string Path;
        internal string NodeKey;
        internal SceneObservation Row;
        internal OutlinerGrouping.GroupNode Node;
    }
}
