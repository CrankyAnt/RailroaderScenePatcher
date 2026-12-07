// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // A hierarchy path within one Unity scene.
    internal readonly struct ScenePath : IEquatable<ScenePath> {
        internal readonly string Scene;
        internal readonly string Path;

        internal ScenePath(string scene, string path) {
            Scene = scene;
            Path = path;
        }

        // The row's own path.
        internal static ScenePath Of(SceneObservation row) => new ScenePath(row.Identity.Scene, row.Identity.Path);

        // Another path in the row's scene, such as its group's.
        internal static ScenePath Of(SceneObservation row, string path) => new ScenePath(row.Identity.Scene, path);

        public bool Equals(ScenePath other) => Scene == other.Scene && Path == other.Path;

        public override bool Equals(object other) => other is ScenePath path && Equals(path);

        public override int GetHashCode() {
            var scene = Scene?.GetHashCode() ?? 0;
            var path = Path?.GetHashCode() ?? 0;
            return (scene * 397) ^ path;
        }

        public override string ToString() => Scene + "\n" + Path;
    }
}
