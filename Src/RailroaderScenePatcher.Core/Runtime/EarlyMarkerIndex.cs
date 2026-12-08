// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // The targets of every writable scene patch file for this map, read once per load attempt for early native checks.
    // The normal pass still re-reads the files and confirms their revision.
    internal sealed class EarlyMarkerIndex {
        readonly (LoadedMod Mod, string Scene, string Path)[] targets;
        readonly Dictionary<(string Scene, string Path), List<LoadedMod>> files;

        EarlyMarkerIndex((LoadedMod Mod, string Scene, string Path)[] targets, IReadOnlyDictionary<string, string> markerConflicts) {
            this.targets = targets;
            MarkerConflicts = markerConflicts;
            files = targets
                .GroupBy(item => (item.Scene, item.Path))
                .ToDictionary(group => group.Key, group => group.Select(item => item.Mod).Distinct().ToList());
        }

        internal IReadOnlyDictionary<string, string> MarkerConflicts { get; }

        internal static EarlyMarkerIndex Read(IReadOnlyList<LoadedMod> mods, PatchEngine engine) {
            var targets = new List<(LoadedMod Mod, string Scene, string Path)>();
            foreach (var mod in mods.Where(mod => mod != null && mod.Applicable && mod.Error == null))
                targets.AddRange(TargetsOf(mod, engine.Scene));
            var claims = MarkerIdClaims.Loaded(engine.Scene, engine.AdditionalMarkerClaimSources?.Invoke() ?? mods);
            var conflicts = claims
                .Where(claim => claim.Value.Count > 1)
                .ToDictionary(claim => claim.Key, claim => MarkerIdClaims.Conflict(claim.Key, claim.Value), StringComparer.Ordinal);
            return new EarlyMarkerIndex(targets.ToArray(), conflicts);
        }

        static IEnumerable<(LoadedMod Mod, string Scene, string Path)> TargetsOf(LoadedMod mod, SceneTargetHandler scene) {
            var file = ScenePatchFile.Load(mod.Json);
            if (!file.CanWrite || SceneTargetMapCheck.Problem(scene, (string)file.Root["sourceMap"]["mapId"]) != null) yield break;
            foreach (var entry in file.Modifications.Properties()) {
                var identity = (entry.Value as JObject)?["target"] as JObject;
                if (identity?["scene"]?.Type != JTokenType.String || identity["path"]?.Type != JTokenType.String) continue;
                yield return (mod, (string)identity["scene"], ModObjects.Canonical((string)identity["path"]));
            }
        }

        // The mods whose files target this object; null when none does.
        internal IReadOnlyList<LoadedMod> Candidates(TargetIdentity target) =>
            files.TryGetValue((target.Scene, ModObjects.Canonical(target.Path)), out var candidates) ? candidates : null;

        internal IEnumerable<(string Scene, string Path)> TargetsOutside(LoadedMod mod) => targets
            .Where(item => !ReferenceEquals(item.Mod, mod))
            .Select(item => (item.Scene, item.Path));
    }
}
