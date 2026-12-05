// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SceneFactsDump
{
    internal sealed class ObjectIdentity
    {
        internal sealed class OfflineIndex
        {
            internal JObject Header;
            internal readonly Dictionary<string, List<JObject>> Paths = new Dictionary<string, List<JObject>>(StringComparer.Ordinal);
        }

        readonly OfflineIndex offline;
        readonly Dictionary<int, JObject> rows = new Dictionary<int, JObject>();
        readonly Dictionary<string, int> roots = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, int> candidates = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, int> hierarchies = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<int, string> generated = new Dictionary<int, string>();
        readonly List<Component> components = new List<Component>();
        readonly string mapId = Native.MapId;

        internal ObjectIdentity(OfflineIndex offline) { this.offline = offline; }

        internal JObject Index => (JObject)offline.Header.DeepClone();

        internal void MarkGenerated(int targetId, string cause) => generated[targetId] = cause;

        static string Hash(Stream stream)
        {
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static OfflineIndex Load(string output, string gameDataPath)
        {
            var path = Path.Combine(output, "scene-identity.jsonl");
            var index = new OfflineIndex();
            using (var file = File.OpenRead(path))
            {
                if (file.Length == 0 || file.Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("The offline scene identity index is empty or exceeds 32 MiB.");
                var indexHash = Hash(file);
                file.Position = 0;
                using (var lines = new StreamReader(file))
                {
                    var header = JObject.Parse(lines.ReadLine());
                    if ((int?)header["schemaVersion"] != 1 || (string)header["sceneFile"] != "level5"
                        || (int?)header["buildIndex"] != 5
                        || (string)header["sceneAsset"] != "Assets/Scenes/BushnellWhittier-MapManager.unity")
                        throw new InvalidDataException("The index must identify the extracted base-map scene.");
                    using (var asset = File.OpenRead(Path.Combine(gameDataPath, "level5")))
                        if (!string.Equals(Hash(asset), (string)header["sceneSha256"], StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The offline scene identity index differs from the installed level5.");
                    header["indexSha256"] = indexHash;
                    index.Header = header;

                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    string line;
                    while ((line = lines.ReadLine()) != null)
                    {
                        var row = JObject.Parse(line);
                        var names = (JArray)row["path"];
                        var indexes = (JArray)row["childIndexes"];
                        var id = (string)row["id"];
                        if (names.Count != indexes.Count + 1 || !long.TryParse(id, out var numericId)
                            || numericId == 0 || !ids.Add(id) || !(row["components"] is JArray))
                            throw new InvalidDataException("Invalid or duplicate offline GameObject identity.");
                        var key = Key(names[0], indexes);
                        if (!index.Paths.TryGetValue(key, out var matches))
                            index.Paths[key] = matches = new List<JObject>();
                        matches.Add(row);
                    }
                    if (ids.Count == 0 || ids.Count != (int?)header["count"])
                        throw new InvalidDataException("The offline identity index count does not match its header.");
                }
            }
            return index;
        }

        static string Key(params object[] values) => new JArray(values).ToString(Formatting.None);

        static void Increment(IDictionary<string, int> counts, string value)
        {
            counts.TryGetValue(value, out var count);
            counts[value] = count + 1;
        }

        internal void Add(int id, GameObject go)
        {
            var row = new JObject { ["status"] = "unverified", ["key"] = Key("snapshot-local", id), ["joinable"] = false };
            rows[id] = row;
            try
            {
                var scene = go.scene;
                var asset = scene.path;
                var buildIndex = scene.buildIndex;
                row["sceneAsset"] = asset;
                row["sceneBuildIndex"] = buildIndex;
                var names = new List<string>();
                var indexes = new List<int>();
                var activationType = Native.Named("Game.MapObjectActivation");
                var nativeOwnerDepth = -1;
                string nativeId = null;
                for (var node = go.transform; node != null; node = node.parent)
                {
                    if (names.Count == 256)
                        throw new InvalidDataException("Identity hierarchy exceeds 256 levels.");
                    if (nativeOwnerDepth < 0 && activationType != null && node.GetComponent(activationType) is Component owner)
                    {
                        nativeOwnerDepth = names.Count;
                        nativeId = Native.Read(owner, "<Key>k__BackingField") as string;
                    }
                    names.Add(node.name);
                    indexes.Add(node.GetSiblingIndex());
                }
                names.Reverse();
                indexes.Reverse();
                var path = new JArray(names);
                var chain = new JArray(indexes);
                row["path"] = path;
                row["siblingIndexes"] = chain;
                row["key"] = Key("hierarchy", buildIndex, string.IsNullOrEmpty(asset) ? scene.name : asset, chain, path);
                row["hierarchyKey"] = row["key"];
                Increment(hierarchies, (string)row["key"]);
                row["reason"] = "scene has no pinned offline hierarchy";

                if (nativeOwnerDepth >= 0)
                {
                    row["generated"] = true;
                    row["nativeSection"] = "/objects";
                    row["nativeDataId"] = nativeId;
                    row["nativeOwnerDepth"] = nativeOwnerDepth;
                    row["status"] = "generated";
                    if (nativeOwnerDepth != 0 || string.IsNullOrEmpty(mapId) || string.IsNullOrEmpty(nativeId))
                    {
                        row["reason"] = "native data ID identifies the owner only or is unavailable";
                        return;
                    }
                    row["key"] = Key("native", mapId, "/objects", nativeId);
                    row["joinable"] = true;
                    row.Remove("reason");
                    Increment(candidates, (string)row["key"]);
                    return;
                }

                if (buildIndex != (int)offline.Header["buildIndex"]
                    || !string.Equals(asset, (string)offline.Header["sceneAsset"], StringComparison.Ordinal)
                    || Application.unityVersion != (string)offline.Header["unityVersion"])
                    return;
                var root = Key(asset, names[0]);
                if (names.Count == 1) Increment(roots, root);
                var childIndexes = new JArray(indexes.Skip(1));
                if (!offline.Paths.TryGetValue(Key(names[0], childIndexes), out var matches))
                {
                    row["reason"] = "no serialized root and child index match";
                    return;
                }
                if (matches.Count != 1 || (bool?)matches[0]["rootNameUnique"] != true)
                {
                    row["status"] = "ambiguous";
                    row["reason"] = "offline root or hierarchy address is non-unique";
                    return;
                }
                var match = matches[0];
                if (!JToken.DeepEquals(path, match["path"]))
                {
                    row["reason"] = "runtime path differs from the serialized hierarchy";
                    return;
                }
                row["candidateKey"] = Key("serialized", offline.Header["sceneSha256"], match["id"]);
                if ((bool?)match["indistinguishable"] == true)
                {
                    row["status"] = "ambiguous";
                    row["reason"] = "the offline path, component types and local pose are shared";
                    return;
                }
                if (match["duplicatePathPose"] is JArray pose && !PoseMatches(go.transform, pose))
                {
                    row["reason"] = "the duplicate path has a different local pose";
                    return;
                }
                if (!ComponentsMatch(go, (JArray)match["components"]))
                {
                    row["reason"] = "runtime component types differ from the serialized object";
                    return;
                }
                row["root"] = root;
                row["offlinePathId"] = match["id"];
                row["offlineSceneSha256"] = offline.Header["sceneSha256"];
                row["key"] = row["candidateKey"];
                row.Remove("candidateKey");
                row["status"] = "confirmed";
                row["joinable"] = true;
                row.Remove("reason");
                Increment(candidates, (string)row["key"]);
            }
            catch (Exception error)
            {
                row["status"] = "unverified";
                row["joinable"] = false;
                row["reason"] = error.GetType().Name + ": " + error.Message;
            }
        }

        static bool PoseMatches(Transform transform, JArray pose)
        {
            var position = new Vector3((float)pose[0][0], (float)pose[0][1], (float)pose[0][2]);
            var rotation = new Quaternion((float)pose[1][0], (float)pose[1][1], (float)pose[1][2], (float)pose[1][3]);
            var scale = new Vector3((float)pose[2][0], (float)pose[2][1], (float)pose[2][2]);
            return (position - transform.localPosition).sqrMagnitude <= 0.00000001f
                && Quaternion.Angle(rotation, transform.localRotation) <= 0.1f
                && (scale - transform.localScale).sqrMagnitude <= 0.00000001f;
        }

        bool ComponentsMatch(GameObject go, JArray expected)
        {
            components.Clear();
            go.GetComponents(components);
            if (components.Count > 256 || components.Count != expected.Count || components.Any(value => value == null)) return false;
            var actual = components.Select(component => component.GetType()).ToList();
            foreach (var token in expected)
            {
                var name = (string)token;
                var index = name.Contains(":")
                    ? actual.FindIndex(type => type.Assembly.GetName().Name + ":" + type.FullName == name)
                    : actual.FindIndex(type => type.Name == name && type.Namespace != null
                        && type.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal));
                if (index < 0) return false;
                actual.RemoveAt(index);
            }
            return true;
        }

        internal JObject For(int id)
        {
            var row = rows[id];
            var hierarchyKey = (string)row["hierarchyKey"];
            row.Remove("hierarchyKey");
            var root = (string)row["root"];
            row.Remove("root");
            if (generated.TryGetValue(id, out var cause))
            {
                row["generated"] = true;
                row["generator"] = cause;
                if ((string)row["status"] == "confirmed") Reject(row, hierarchyKey, "generated", "producer owns this runtime object");
                if ((string)row["status"] == "unverified") row["status"] = "generated";
            }
            if ((bool?)row["joinable"] == true
                && ((root != null && (!roots.TryGetValue(root, out var rootCount) || rootCount != 1))
                    || candidates[(string)row["key"]] != 1))
                Reject(row, hierarchyKey, "ambiguous", "identity or scene root is non-unique in this census");
            if ((bool?)row["joinable"] != true && hierarchyKey != null && hierarchies[hierarchyKey] > 1)
            {
                row["status"] = "ambiguous";
                row["reason"] = "runtime hierarchy appears more than once in this census";
            }
            return row;
        }

        static void Reject(JObject row, string hierarchyKey, string status, string reason)
        {
            row["status"] = status;
            row["joinable"] = false;
            row["reason"] = reason;
            row["candidateKey"] = row["key"];
            row["key"] = hierarchyKey;
            row.Remove("offlinePathId");
            row.Remove("offlineSceneSha256");
        }
    }
}
