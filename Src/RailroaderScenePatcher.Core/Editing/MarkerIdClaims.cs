// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal static class MarkerIdClaims {
        internal static IEnumerable<string> Declarations(JObject modification) {
            var markerId = modification[ReplacementMarkerIds.Member];
            if (markerId?.Type == JTokenType.String && !String.IsNullOrWhiteSpace((string)markerId))
                yield return (string)markerId;
            var parts = modification[ModObjects.PartMarkerIdsMember] as JArray;
            if (parts == null) yield break;
            foreach (var id in parts.Where(value => value.Type == JTokenType.String).Select(value => (string)value).Distinct(StringComparer.Ordinal))
                if (!String.IsNullOrWhiteSpace(id)) yield return id;
        }

        internal static Dictionary<string, List<PatchSource>> Loaded(IScene scene, IEnumerable<LoadedMod> mods) {
            var claims = new Dictionary<string, List<PatchSource>>(StringComparer.Ordinal);
            foreach (var mod in mods.Where(mod => mod?.Applicable == true).GroupBy(mod => mod.Source.Identifier, StringComparer.Ordinal).Select(group => group.First())) {
                var file = ScenePatchFile.Load(mod.Json);
                if (!file.CanWrite || SceneTargetMapCheck.Problem(scene, (string)file.Root["sourceMap"]["mapId"]) != null) continue;
                foreach (var id in file.Items.SelectMany(Declarations).Where(id => ReplacementMarkerIds.Problem(id) == null).Distinct(StringComparer.Ordinal)) {
                    if (!claims.TryGetValue(id, out var sources)) claims.Add(id, sources = new List<PatchSource>());
                    sources.Add(mod.Source);
                }
            }
            return claims;
        }

        internal static string OtherFile(string id, IReadOnlyList<PatchSource> sources) =>
            ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed) + (sources.Count == 1 ? " is declared in a scene patch file from " : " is declared in scene patch files from ")
            + String.Join(", ", sources.Select(Name)) + ". " + WindowGuidance.ChooseAnotherId;

        internal static string Refusal(string id, HashSet<string> local, IReadOnlyDictionary<string, List<PatchSource>> other, out string windowReason) {
            windowReason = null;
            if (id == null) return null;
            if (local.Contains(id)) {
                windowReason = ReplacementMarkerIds.WindowShared(id);
                return ReplacementMarkerIds.Shared(id);
            }
            if (!other.TryGetValue(id, out var sources)) return null;
            return windowReason = OtherFile(id, sources);
        }

        internal static string Conflict(string id, IReadOnlyList<PatchSource> sources) =>
            ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed) + " is declared by "
            + String.Join(", ", sources.Select(Name)) + ". The conflicting declarations were refused.";

        static string Name(PatchSource source) => source.Name == null || source.Name == source.Identifier
            ? source.Identifier : source.Name + " [" + source.Identifier + "]";
    }
}
