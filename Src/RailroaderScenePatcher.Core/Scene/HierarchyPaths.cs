// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    // Reads the slash-separated hierarchy paths of scene objects.
    internal static class HierarchyPaths {
        // The last segment: the object's own name.
        internal static string Last(string path) => path.Substring(path.LastIndexOf('/') + 1);

        // The path of the object above, or null for a top object.
        internal static string Parent(string path) {
            var at = path.LastIndexOf('/');
            return at < 0 ? null : path.Substring(0, at);
        }
    }
}
