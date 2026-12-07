// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Runtime {
    public static class SceneTargetMapCheck {
        public const string Mismatch = "The scene target map is neither the loaded map nor one of its layers";
        // Game's default editor map before a map is chosen (MapIdentifiers.EditorDefault); never offered in New Game.
        public const string EditorDefaultMap = "rr/editor-default-map";

        public static string[] Valid(SceneTargetHandler scene) {
            var patches = MapPatches(scene).ToArray();
            return scene.MapIds
                .Where(id => !patches.Contains(id, StringComparer.Ordinal))
                .ToArray();
        }

        // Map patches only exist in the map editor context; the game skips scene patch files targeting them in play.
        public static string Problem(SceneTargetHandler scene, string mapId) {
            var maps = scene.MapIds.ToArray();
            if (!maps.Contains(mapId, StringComparer.Ordinal)) return Mismatch;
            if (!MapPatches(scene).Contains(mapId, StringComparer.Ordinal)) return null;
            var bottomLayer = PatchEditingSession.SceneTargetMapFor(maps);
            return $"{mapId} is a map patch. The scene patch file wasn't applied; bottom map layer: {bottomLayer}. "
                + "Use the bottom map layer.";
        }

        // Says for which map a file that Problem refused is meant; null when the file needs no such note.
        internal static string NotApplicable(SceneTargetHandler scene, string problem, string mapId) {
            if (problem != Mismatch) return problem;
            var maps = scene.MapIds.ToArray();
            // Ignore the editor's transient default map before a map is chosen.
            if (maps.Length != 0 && maps[0] == EditorDefaultMap) return null;
            var loaded = maps.Length == 0 ? "unknown" : maps[0];
            var layers = maps.Length < 2 ? "none" : String.Join(", ", maps.Skip(1));
            return $"The scene patch file is for map {mapId}, which is neither the loaded map {loaded} nor one of its layers ({layers}). "
                + "Its modifications weren't applied";
        }

        static IEnumerable<string> MapPatches(SceneTargetHandler scene) => scene.MapPatchIds ?? Enumerable.Empty<string>();
    }
}
