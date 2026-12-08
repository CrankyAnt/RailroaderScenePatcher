// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Executable modifications that would apply in this load, read once so restore-time callbacks (which run before
    // world-load apply) know whether to defer.
    public sealed class RestoreTargets {
        readonly List<KeyValuePair<TargetIdentity, ObjectState>> entries;
        RestoreTargets(List<KeyValuePair<TargetIdentity, ObjectState>> entries) { this.entries = entries; }
        public static readonly RestoreTargets Empty = new RestoreTargets(new List<KeyValuePair<TargetIdentity, ObjectState>>());
        public static RestoreTargets Read(
            IEnumerable<LoadedMod> mods, IReadOnlyCollection<string> mapIds, IReadOnlyCollection<string> mapPatchIds) {
            var found = new List<KeyValuePair<TargetIdentity, ObjectState>>();
            var maps = mapIds ?? Array.Empty<string>();
            var patches = mapPatchIds ?? Array.Empty<string>();
            foreach (var mod in mods ?? Enumerable.Empty<LoadedMod>()) {
                if (mod == null || !mod.Applicable || mod.Json == null) continue;
                try {
                    var file = ScenePatchFile.Load(mod.Json);
                    if (!file.CanWrite) continue;
                    var map = (string)file.Root["sourceMap"]["mapId"];
                    if (!maps.Contains(map, StringComparer.Ordinal) || patches.Contains(map, StringComparer.Ordinal)) continue;
                    foreach (var entry in ModificationParser.Entries(file.Modifications)) {
                        try {
                            var parsed = ModificationParser.Parse(entry.Value, mod.Source.Identifier, entry.Key);
                            found.Add(new KeyValuePair<TargetIdentity, ObjectState>(parsed.Identity, parsed.State));
                        } catch (InvalidOperationException) { }
                    }
                } catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }
            return new RestoreTargets(found);
        }
        // Matches valid component names for the object type so wrong-component patches still defer here and fail in the engine after load.
        public IReadOnlyList<ObjectState> For(string scene, string path, IEnumerable<string> components) {
            var carried = new HashSet<string>(components ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            return entries
                .Where(e => e.Key.Scene == scene && e.Key.Path == path && carried.Contains(e.Key.Component))
                .Select(e => e.Value)
                .ToArray();
        }
        public IReadOnlyList<ConstructionSegments> ConstructionSegments(string scene, string path, IEnumerable<string> components) =>
            For(scene, path, components).Select(s => s.Segments).Where(s => s != null).ToArray();
    }
    public static class DeferredRestoreRule {
        // Defer only when a saved segment ID is off-track and the last valid patched setting (not detached, non-empty,
        // all IDs on-track or matching saved) puts all IDs on-track.
        public static bool DeferConstruction(
            IReadOnlyList<ConstructionSegments> settings, IReadOnlyList<string> saved, Func<string, bool> onTrack) {
            if (settings == null || settings.Count == 0 || saved == null || onTrack == null) return false;
            if (saved.All(id => id != null && onTrack(id))) return false;
            var native = Families.ConstructionSegments.Of(saved.Where(id => id != null));
            bool OnTrack(ConstructionSegments s) => s.Ids.All(id => id != null && onTrack(id));
            var applied = settings.LastOrDefault(
                s => s != null && !s.IsDetached && s.Ids.Count > 0 && (Families.ConstructionSegments.Same(s, native) || OnTrack(s)));
            return applied != null && OnTrack(applied);
        }
    }
}
