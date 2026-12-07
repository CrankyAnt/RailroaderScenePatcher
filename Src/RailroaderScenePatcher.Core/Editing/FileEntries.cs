// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Finds modifications in the scene patch file an editing session edits, and hands out keys and marker IDs that the
    // file doesn't use yet.
    internal sealed class FileEntries {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        // The modifications per target, rebuilt when the file changes, so a check per outliner row stays cheap.
        Dictionary<(string Scene, string CanonicalPath, string Component), List<JObject>> byTarget;
        ScenePatchFile indexedFile;
        int indexedVersion = -1;

        internal FileEntries(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
        }

        ScenePatchFile File => session.Document;

        // True when a modification for the target passes the test. Reads the file only, so it is safe per frame.
        // matchStructure also compares the structure that the modification and the target name.
        internal bool Any(TargetIdentity target, Func<JObject, bool> test, bool matchStructure = false) {
            if (File == null || target == null) return false;
            if (!ByTarget().TryGetValue(IndexKey(target), out var items)) return false;
            foreach (var item in items) {
                var matches = matchStructure
                    ? ModificationJson.Targets(item, target)
                    : item["target"] is JObject other && TargetIdentity.SameObject(other, target);
                if (matches && test(item)) return true;
            }
            return false;
        }

        // The modifications whose target resolves to this object.
        internal List<JObject> Own(object resolved) {
            var own = new List<JObject>();
            foreach (var item in File.Items) {
                try {
                    var target = engine.ResolveUnique(TargetIdentity.Parse(item["target"] as JObject));
                    if (ReferenceEquals(target, resolved)) own.Add(item);
                } catch (InvalidOperationException) {
                    // A modification whose target doesn't resolve belongs to no object.
                }
            }
            return own;
        }

        // The one modification for this object, or null when the file has none. An edit needs one to work on.
        internal JObject Single(object resolved) {
            var own = Own(resolved);
            if (own.Count > 1) throw new InvalidOperationException(PatchEditingSession.SeveralModifications);
            return own.FirstOrDefault();
        }

        // A key the file doesn't use yet, made from the prefix and the object's name.
        internal string NewId(TargetIdentity target, string prefix = "place-") {
            var objectName = target.Path.Substring(target.Path.LastIndexOf('/') + 1).ToLowerInvariant();
            var keyCharacters = objectName
                .Select(c => Char.IsLetterOrDigit(c) ? c : '-')
                .ToArray();
            var name = new string(keyCharacters).Trim('-');
            var stem = prefix + name;
            if (name.Length == 0) {
                stem = prefix + "object";
            } else if (name.StartsWith(prefix, StringComparison.Ordinal)) {
                stem = name;
            }
            var used = new HashSet<string>(File.Modifications.Properties().Select(m => m.Name), StringComparer.Ordinal);
            if (prefix == ModObjects.KeyPrefix) return ModObjects.NextKey(stem, used);
            var id = stem;
            for (var n = 2; used.Contains(id); n++) {
                id = $"{stem}-{n}";
            }
            return id;
        }

        // The marker IDs the file declares, leaving out one modification.
        internal HashSet<string> MarkerIds(JObject except = null) {
            var items = File?.Items ?? Enumerable.Empty<JObject>();
            var ids = items
                .Where(item => !ReferenceEquals(item, except))
                .SelectMany(MarkerIdClaims.Declarations);
            return new HashSet<string>(ids, StringComparer.Ordinal);
        }

        // Refuses a marker ID that value newly declares when this file or another loaded mod declares it too.
        internal void CheckMarkerIdDeclarations(JObject current, JObject value) {
            if (value == null) return;
            var declared = current == null ? Enumerable.Empty<string>() : MarkerIdClaims.Declarations(current);
            var added = MarkerIdClaims.Declarations(value)
                .Except(declared, StringComparer.Ordinal)
                .ToArray();
            if (added.Length == 0) return;
            var file = MarkerIds(current);
            var other = engine.OtherMarkerIdClaims(session.ScenePatchFileKey);
            foreach (var id in added) {
                var refusal = MarkerIdClaims.Refusal(id, file, other);
                if (refusal != null) throw new InvalidPatchDefinitionException(refusal);
            }
        }

        Dictionary<(string Scene, string CanonicalPath, string Component), List<JObject>> ByTarget() {
            var current = byTarget != null && ReferenceEquals(indexedFile, File) && indexedVersion == File.Version;
            if (current) return byTarget;
            var index = new Dictionary<(string, string, string), List<JObject>>();
            foreach (var item in File.Items) {
                var target = TargetIdentity.TryParse(item["target"] as JObject);
                if (target == null) continue;
                var key = IndexKey(target);
                if (!index.TryGetValue(key, out var list)) {
                    list = new List<JObject>(1);
                    index[key] = list;
                }
                list.Add(item);
            }
            indexedFile = File;
            indexedVersion = File.Version;
            byTarget = index;
            return index;
        }

        static (string Scene, string CanonicalPath, string Component) IndexKey(TargetIdentity target) =>
            (target.Scene ?? "", ModObjects.Canonical(target.Path) ?? "", target.Component ?? "");
    }
}
