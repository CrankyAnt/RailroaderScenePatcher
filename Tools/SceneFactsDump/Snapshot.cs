// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneFactsDump;

internal sealed class Snapshot : IDisposable
{
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    readonly BlockingCollection<JObject> queue = new BlockingCollection<JObject>(64);
    readonly Dictionary<string, int> omissions = new Dictionary<string, int>();
    readonly FieldReader reader;
    const int MaxObjects = 100000,
        MaxCandidates = 300000,
        MaxRegistryRows = 25000;
    const int MaxRows = 1500000,
        MaxSeconds = 600;
    const long MaxJsonBytes = 512L * 1024 * 1024;
    readonly Task<JObject?> write;
    readonly IEnumerator<JObject?> capture;
    readonly Camera camera;
    readonly Vector3 cameraPosition;
    readonly Quaternion cameraRotation;
    readonly Vector3 origin;
    readonly int driver;
    readonly string folder;
    readonly JObject manifest;
    readonly ObjectIdentity identities;
    readonly List<Component> components = new List<Component>();
    readonly List<Material> materials = new List<Material>();
    readonly List<string> paths = new List<string>();
    JObject? waiting;
    bool finished,
        moved,
        terrainChanged,
        registryTruncated;
    int componentReadErrors;
    float nextTerrainCheck;
    volatile bool aborted;

    internal Snapshot(
        string output,
        string world,
        string label,
        Camera camera,
        bool? terrainIdle,
        int driver,
        ObjectIdentity.OfflineIndex index
    )
    {
        this.driver = driver;
        this.camera = camera;
        cameraPosition = camera.transform.position;
        cameraRotation = camera.transform.rotation;
        origin = Native.Offset;
        folder = Path.Combine(output, label + "-" + world);
        if (Directory.Exists(folder) || File.Exists(folder))
            throw new IOException("Snapshot folder already exists");
        Directory.CreateDirectory(folder);
        identities = new ObjectIdentity(index);
        reader = new FieldReader(omissions);
        var game = Native.Named("Game.ActiveMapDefinition")?.Assembly.Location;
        manifest = new JObject
        {
            ["schemaVersion"] = 2,
            ["worldId"] = world,
            ["label"] = label,
            ["startedUtc"] = DateTime.UtcNow.ToString("O"),
            ["gameVersion"] = Application.version,
            ["unityVersion"] = Application.unityVersion,
            ["modVersion"] = typeof(Entry).Assembly.GetName().Version.ToString(),
            ["mode"] = Native.Mode,
            ["mapId"] = Native.MapId,
            ["terrainIdleAtStart"] = terrainIdle,
            ["terrainAtStart"] = Native.TerrainState(),
            ["offlineIdentity"] = identities.Index,
            ["originOffsetKnown"] = Native.KnownOffset.HasValue,
            ["camera"] = new JObject
            {
                ["instanceId"] = camera.GetInstanceID(),
                ["worldPosition"] = FieldReader.Vec(cameraPosition),
                ["mapPosition"] = FieldReader.Vec(cameraPosition - origin),
                ["rotation"] = FieldReader.Quat(cameraRotation),
                ["nearClip"] = camera.nearClipPlane,
                ["farClip"] = camera.farClipPlane,
            },
            ["originOffset"] = FieldReader.Vec(origin),
            ["testRunEffects"] = new JArray(
                "GameTest clears Mods, ModDev and Saves in the test home, deploys the test mods and rewrites Preferences.json.",
                "GameTest can prune verified old run folders.",
                "A Sandbox game can write initial saves and autosaves in the test home.",
                "CameraHelper changes the live camera view. SceneFactsDump adds a running driver, writes evidence and logs, and uses frame time, memory and disk space."
            ),
        };
        capture = Capture().GetEnumerator();
        write = Task.Run(() => Write(game));
    }

    internal JObject? Step()
    {
        if (elapsed.Elapsed.TotalSeconds >= MaxSeconds)
            throw new TimeoutException("Capture exceeded 600 seconds");
        if (write.IsCompleted)
            return write.GetAwaiter().GetResult();

        if (finished)
            return null;
        TrackCamera();
        var frame = Stopwatch.StartNew();
        for (var count = 0; count < 64 && frame.Elapsed.TotalMilliseconds < 3; count++)
        {
            if (waiting != null && !queue.TryAdd(waiting))
                return null;
            waiting = null;
            if (capture.MoveNext())
                waiting = capture.Current;
            else
            {
                capture.Dispose();
                finished = true;
                queue.CompleteAdding();
                break;
            }
        }
        return null;
    }

    void TrackCamera()
    {
        moved |=
            camera == null
            || camera != Camera.main
            || origin != Native.KnownOffset
            || (camera.transform.position - cameraPosition).sqrMagnitude > 0.01f
            || Quaternion.Angle(camera.transform.rotation, cameraRotation) > 0.1f;
        if (!terrainChanged && Time.realtimeSinceStartup >= nextTerrainCheck)
        {
            nextTerrainCheck = Time.realtimeSinceStartup + 1f;
            terrainChanged = !JToken.DeepEquals(manifest["terrainAtStart"], Native.TerrainState());
        }
    }

    internal void Abort()
    {
        aborted = true;
        if (finished)
            return;
        finished = true;
        capture.Dispose();
        queue.CompleteAdding();
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        write.ContinueWith(_ => queue.Dispose(), TaskScheduler.Default);
    }

    static GameObject[] Candidates()
    {
        var candidates = Resources.FindObjectsOfTypeAll<GameObject>();
        if (candidates.Length > MaxCandidates)
            throw new InvalidOperationException("Census candidate limit exceeded");
        return candidates;
    }

    IEnumerator<KeyValuePair<int, GameObject?>> SceneMembers(
        GameObject[] candidates,
        IDictionary<int, SceneCount> scenes
    )
    {
        var count = 0;
        foreach (var go in candidates)
        {
            if (go != null)
            {
                var scene = go.scene;
                var id = go.GetInstanceID();
                if (id != driver && scene.IsValid() && scene.isLoaded)
                {
                    if (++count > MaxObjects)
                        throw new InvalidOperationException("Scene object limit exceeded");
                    if (!scenes.TryGetValue(scene.handle, out var info))
                        scenes[scene.handle] = info = new SceneCount(scene);
                    info.Count++;
                    yield return new KeyValuePair<int, GameObject?>(id, go);
                    continue;
                }
            }
            yield return default;
        }
    }

    IEnumerable<JObject?> Capture()
    {
        var before = new Census();
        var after = new Census();
        var initial = new List<KeyValuePair<int, GameObject>>();
        using (var objects = SceneMembers(Candidates(), before.Scenes))
        {
            while (objects.MoveNext())
            {
                var pair = objects.Current;
                var go = pair.Value;
                if (go != null)
                {
                    initial.Add(new KeyValuePair<int, GameObject>(pair.Key, go));
                    identities.Add(pair.Key, go);
                    before.Add(pair.Key, go, omissions);
                }
                yield return null;
            }
        }

        foreach (var id in Native.GeneratedRenderers())
        {
            if (id.HasValue)
                identities.MarkGenerated(id.Value, "BezierCurveMesh.CurveMeshBuilderBase._renderers");
            yield return null;
        }

        foreach (var pair in initial)
        {
            JObject row;
            try
            {
                row = ObjectRow(pair.Key, pair.Value);
            }
            catch (Exception error)
            {
                row = new JObject
                {
                    ["kind"] = "object",
                    ["id"] = pair.Key,
                    ["error"] = Error(error),
                    ["referencesTruncated"] = true,
                };
            }
            row["identity"] = identities.For(pair.Key);
            before.Rows++;
            if (row["error"] != null)
                before.Errors++;
            yield return row;
            foreach (var incoming in Incoming(row))
                yield return incoming;
        }

        foreach (var registry in Native.Registries())
        {
            JObject? registryError = null;
            using (var rows = RegistryRows(registry.name, registry.value).GetEnumerator())
            {
                var count = 0;
                while (true)
                {
                    JObject? row;
                    try
                    {
                        row = rows.MoveNext() ? rows.Current : null;
                    }
                    catch (Exception error)
                    {
                        registryError = new JObject
                        {
                            ["kind"] = "registry",
                            ["registry"] = registry.name,
                            ["truncated"] = true,
                            ["rowsEmitted"] = count,
                            ["error"] = Error(error),
                        };
                        break;
                    }
                    if (row == null)
                        break;
                    if (count == MaxRegistryRows)
                    {
                        registryError = new JObject
                        {
                            ["kind"] = "registry",
                            ["registry"] = registry.name,
                            ["truncated"] = true,
                            ["rowsEmitted"] = count,
                            ["reason"] = "registry row limit",
                        };
                        break;
                    }
                    count++;
                    row["registryRow"] = count;
                    yield return row;
                    foreach (var incoming in Incoming(row))
                        yield return incoming;
                }
            }
            if (registryError != null)
            {
                registryTruncated = true;
                yield return registryError;
            }
        }

        foreach (var item in Native.CullingManagers())
        {
            if (
                !(Native.Read(item.manager, "_sphereCount") is int limit)
                || !(Native.Read(item.manager, "_spheres") is BoundingSphere[])
            )
            {
                yield return new JObject
                {
                    ["kind"] = "cullingGroup",
                    ["manager"] = item.name,
                    ["state"] = reader.Omit("native culling manager absent or not initialized"),
                };
                continue;
            }
            yield return new JObject
            {
                ["kind"] = "cullingGroup",
                ["manager"] = item.name,
                ["sphereCountAtStart"] = limit,
            };
            var truncated = limit > MaxRegistryRows;
            for (var index = 0; index < Math.Min(limit, MaxRegistryRows); index++)
            {
                JObject row;
                try
                {
                    if (
                        !(Native.Read(item.manager, "_sphereCount") is int count)
                        || index >= count
                        || !(Native.Read(item.manager, "_spheres") is BoundingSphere[] spheres)
                        || index >= spheres.Length
                    )
                    {
                        truncated = true;
                        row = new JObject
                        {
                            ["kind"] = "cullingSphere",
                            ["manager"] = item.name,
                            ["index"] = index,
                            ["unread"] = "sphere removed during sampling",
                        };
                    }
                    else
                    {
                        var edges = new JArray();
                        reader.Begin(edges);
                        row = new JObject
                        {
                            ["kind"] = "cullingSphere",
                            ["manager"] = item.name,
                            ["index"] = index,
                            ["frame"] = Time.frameCount,
                            ["sphere"] = Native.Cull(
                                Native.Read(item.manager, "_cullingGroup") as CullingGroup,
                                spheres[index],
                                index,
                                item.manager
                            ),
                            ["handler"] = reader.Value(Native.HandlerAt(item.manager, index), "handler"),
                            ["references"] = edges,
                        };
                        row["referencesTruncated"] = reader.ReferencesTruncated;
                    }
                }
                catch (Exception error)
                {
                    truncated = true;
                    row = new JObject
                    {
                        ["kind"] = "cullingSphere",
                        ["manager"] = item.name,
                        ["index"] = index,
                        ["error"] = Error(error),
                    };
                }
                yield return row;
                foreach (var incoming in Incoming(row))
                    yield return incoming;
            }
            if (truncated || !Equals(Native.Read(item.manager, "_sphereCount"), limit))
            {
                registryTruncated = true;
                yield return new JObject
                {
                    ["kind"] = "cullingGroup",
                    ["manager"] = item.name,
                    ["truncated"] = true,
                    ["reason"] = "sphere limit, read error or registry changed during sampling",
                };
            }
        }

        using (var objects = SceneMembers(Candidates(), after.Scenes))
        {
            while (objects.MoveNext())
            {
                var pair = objects.Current;
                var go = pair.Value;
                if (go != null)
                    after.Add(pair.Key, go, omissions);
                yield return null;
            }
        }

        var hierarchyCount = 0;
        var hierarchyMatches = true;
        var stack = new Stack<Transform>();
        var sceneSet = new List<Scene>(after.Scenes.Values.Select(value => value.Scene));
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && !after.Scenes.ContainsKey(scene.handle))
                sceneSet.Add(scene);
        }
        foreach (var scene in sceneSet)
        {
            var count = 0;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                hierarchyMatches = false;
                continue;
            }
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.GetInstanceID() != driver)
                    stack.Push(root.transform);
                yield return null;
            }
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (t == null)
                    continue;
                count++;
                for (var i = 0; i < t.childCount; i++)
                {
                    stack.Push(t.GetChild(i));
                    yield return null;
                    if (t == null)
                        break;
                }
                yield return null;
            }
            hierarchyCount += count;
            hierarchyMatches &= count == (after.Scenes.TryGetValue(scene.handle, out var end) ? end.Count : 0);
        }

        var removed = 0;
        var changed = 0;
        var added = 0;
        foreach (var pair in before.Poses)
        {
            if (!after.Poses.TryGetValue(pair.Key, out var pose))
                removed++;
            else if (pose != pair.Value)
                changed++;
            yield return null;
        }
        foreach (var pair in after.Poses)
        {
            if (!before.Poses.ContainsKey(pair.Key))
                added++;
            yield return null;
        }
        var countMatches =
            before.Rows == before.Count
            && before.Count == after.Count
            && hierarchyMatches
            && before.Count == before.Poses.Count
            && after.Count == after.Poses.Count
            && before.Scenes.All(pair =>
                after.Scenes.TryGetValue(pair.Key, out var end) && end.Count == pair.Value.Count
            )
            && before.Scenes.Count == after.Scenes.Count;
        var stable =
            countMatches
            && before.BadPoses == 0
            && after.BadPoses == 0
            && added == 0
            && removed == 0
            && changed == 0
            && before.Checksum == after.Checksum;
        var check = new JObject
        {
            ["beforeSceneCount"] = before.Count,
            ["afterSceneCount"] = after.Count,
            ["independentHierarchyCount"] = hierarchyCount,
            ["rows"] = before.Rows,
            ["objectErrors"] = before.Errors,
            ["componentReadErrors"] = componentReadErrors,
            ["fieldReadErrors"] = reader.FieldReadErrors,
            ["referenceReadErrors"] = reader.ReferenceReadErrors,
            ["countMatches"] = countMatches,
            ["added"] = added,
            ["removed"] = removed,
            ["changedTransformsOrActiveFlags"] = changed,
            ["beforeChecksum"] = before.Checksum,
            ["afterChecksum"] = after.Checksum,
            ["stable"] = stable,
        };
        manifest["selfCheck"] = check;
        manifest["cameraMovedDuringSampling"] = moved;
        manifest["cameraAtEnd"] =
            camera == null
                ? null
                : new JObject
                {
                    ["instanceId"] = camera.GetInstanceID(),
                    ["worldPosition"] = FieldReader.Vec(camera.transform.position),
                    ["mapPosition"] = FieldReader.Vec(camera.transform.position - Native.Offset),
                    ["rotation"] = FieldReader.Quat(camera.transform.rotation),
                    ["originOffset"] = FieldReader.Vec(Native.Offset),
                };
        var terrainEnd = Native.TerrainState();
        manifest["terrainAtEnd"] = terrainEnd;
        var terrainChangedDuringSampling = terrainChanged || !JToken.DeepEquals(manifest["terrainAtStart"], terrainEnd);
        manifest["terrainChangedDuringSampling"] = terrainChangedDuringSampling;
        manifest["registryTruncated"] = registryTruncated;
        manifest["comparisonReliable"] =
            !moved
            && !registryTruncated
            && !terrainChangedDuringSampling
            && stable
            && before.Errors == 0
            && componentReadErrors == 0
            && reader.FieldReadErrors == 0
            && reader.ReferenceReadErrors == 0
            && (bool?)manifest["originOffsetKnown"] == true
            && Native.KnownOffset.HasValue
            && (bool?)manifest["terrainIdleAtStart"] == true
            && (bool?)terrainEnd?["idle"] == true
            && JToken.DeepEquals(manifest["terrainAtStart"], terrainEnd);
        manifest["scenesAtStart"] = Scenes(before.Scenes);
        manifest["scenesAtEnd"] = Scenes(after.Scenes);
        manifest["omissions"] = JObject.FromObject(omissions);
        manifest["unmeasured"] = new JArray(
            "arbitrary properties and static fields without proven initialization",
            "exact pixels and post-GPU instance visibility",
            "off-scene assets and objects that never entered a census",
            "unregistered builder provenance"
        );
        Driver.Log((string?)manifest["label"] + " self-check " + check.ToString(Formatting.None));
    }

    static IEnumerable<JObject> Incoming(JObject row)
    {
        if (!(row["references"] is JArray edges))
            yield break;
        foreach (var edge in edges.OfType<JObject>())
        {
            if (edge["gameObjectId"] == null)
                continue;
            yield return new JObject
            {
                ["kind"] = "incoming",
                ["id"] = edge["gameObjectId"],
                ["sourceKind"] = row["kind"],
                ["sourceObjectId"] = row["id"],
                ["sourceRegistry"] = row["registry"],
                ["sourceRegistryRow"] = row["registryRow"],
                ["sourceCullingManager"] = row["manager"],
                ["sourceSphere"] = row["index"],
                ["targetInstanceId"] = edge["instanceId"],
                ["path"] = edge["path"],
            };
        }
    }

    IEnumerable<JObject> RegistryRows(string name, object? value)
    {
        if (value == null)
        {
            yield return new JObject
            {
                ["kind"] = "registry",
                ["registry"] = name,
                ["value"] = reader.Omit("native registry absent or not initialized"),
            };
            yield break;
        }

        if (value is IDictionary dictionary && FieldReader.IsBuiltInCollection(value.GetType()))
        {
            foreach (DictionaryEntry pair in dictionary)
                yield return RegistryRow(name, pair.Key, pair.Value);
        }
        else if (FieldReader.IsBuiltInCollection(value.GetType()))
        {
            var index = 0;
            foreach (var item in (IEnumerable)value)
                yield return RegistryRow(name, index++, item);
        }
        else
            yield return RegistryRow(name, null, value);
    }

    JObject RegistryRow(string name, object? key, object? value)
    {
        var edges = new JArray();
        reader.Begin(edges);
        return new JObject
        {
            ["kind"] = "registry",
            ["registry"] = name,
            ["key"] = reader.Value(key, name + "/key"),
            ["value"] = reader.Value(value, name + "/value"),
            ["references"] = edges,
            ["referencesTruncated"] = reader.ReferencesTruncated,
        };
    }

    JObject ObjectRow(int id, GameObject go)
    {
        if (go == null)
            throw new InvalidOperationException("Object disappeared after census");
        var t = go.transform;
        var p = t.position;
        var parent = t.parent;
        var scene = go.scene;
        paths.Clear();
        for (var node = t; node != null; node = node.parent)
        {
            if (paths.Count == 256)
                throw new InvalidOperationException("Hierarchy depth limit exceeded");
            paths.Add(node.name);
        }
        paths.Reverse();
        var delta = p - cameraPosition;
        var edges = new JArray();
        reader.Begin(edges);
        reader.Value(parent == null ? null : parent.gameObject, "parent");
        var items = new JArray();
        var row = new JObject
        {
            ["kind"] = "object",
            ["id"] = id,
            ["presentInScene"] = true,
            ["frame"] = Time.frameCount,
            ["name"] = go.name,
            ["path"] = new JArray(paths),
            ["siblingIndex"] = t.GetSiblingIndex(),
            ["scene"] = scene.name,
            ["sceneHandle"] = (int)scene.handle,
            ["parentId"] = parent == null ? (int?)null : parent.gameObject.GetInstanceID(),
            ["layer"] = go.layer,
            ["tag"] = go.tag,
            ["hideFlags"] = go.hideFlags.ToString(),
            ["static"] = go.isStatic,
            ["activeSelf"] = go.activeSelf,
            ["activeInHierarchy"] = go.activeInHierarchy,
            ["localPosition"] = FieldReader.Vec(t.localPosition),
            ["localRotation"] = FieldReader.Quat(t.localRotation),
            ["localScale"] = FieldReader.Vec(t.localScale),
            ["worldPosition"] = FieldReader.Vec(p),
            ["worldRotation"] = FieldReader.Quat(t.rotation),
            ["lossyScale"] = FieldReader.Vec(t.lossyScale),
            ["mapPosition"] = FieldReader.Vec(p - Native.Offset),
            ["cameraDistance"] = delta.magnitude,
            ["horizontalCameraDistance"] = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z),
            ["components"] = items,
            ["references"] = edges,
        };

        go.GetComponents(components);
        if (components.Count > 256)
            throw new InvalidOperationException("Object component limit exceeded");
        var renderers = 0;
        var enabledRenderers = 0;
        var visibleRenderers = 0;
        foreach (var component in components)
        {
            if (component == null)
            {
                items.Add(reader.Omit("missing component script"));
                continue;
            }
            var facts = new JObject();
            items.Add(facts);
            try
            {
                facts["type"] = component.GetType().FullName;
                var componentId = component.GetInstanceID();
                facts["id"] = componentId;
                facts["hideFlags"] = component.hideFlags.ToString();
                var path = "components/" + componentId;
                facts["fields"] = reader.Fields(component, path);
                if (component is Behaviour behaviour)
                    facts["enabled"] = behaviour.enabled;
                if (component is Renderer renderer)
                {
                    renderers++;
                    if (renderer.enabled && go.activeInHierarchy && !renderer.forceRenderingOff)
                        enabledRenderers++;
                    if (renderer.isVisible)
                        visibleRenderers++;
                    facts["renderer"] = RendererFacts(renderer, path);
                }
                if (component is MeshFilter filter)
                    facts["mesh"] = MeshFacts(filter.sharedMesh, path);
                if (component is Collider collider)
                    facts["collider"] = new JObject
                    {
                        ["bounds"] = FieldReader.Box(collider.bounds),
                        ["enabled"] = collider.enabled,
                        ["isTrigger"] = collider.isTrigger,
                    };
                if (component is MeshCollider meshCollider)
                    facts["mesh"] = MeshFacts(meshCollider.sharedMesh, path);
                if (component is Light light)
                {
                    var color = light.color;
                    facts["light"] = new JObject
                    {
                        ["type"] = light.type.ToString(),
                        ["intensity"] = light.intensity,
                        ["range"] = light.range,
                        ["color"] = new JArray(color.r, color.g, color.b, color.a),
                        ["spotAngle"] = light.spotAngle,
                        ["shadows"] = light.shadows.ToString(),
                        ["cullingMask"] = light.cullingMask,
                    };
                }
                var native = Native.Extra(component, reader, path);
                if (native.HasValues)
                    facts["native"] = native;
            }
            catch (Exception error)
            {
                componentReadErrors++;
                facts["error"] = Error(error);
                row["referencesTruncated"] = true;
            }
        }
        row["renderers"] = renderers;
        row["activeEnabledRenderers"] = enabledRenderers;
        row["visibleRenderersAnyCamera"] = visibleRenderers;
        row["drawnRenderers"] = reader.Omit("exact draw count unavailable");
        row["referencesTruncated"] = (bool?)row["referencesTruncated"] == true || reader.ReferencesTruncated;
        row["coverageCandidate"] =
            !(t is RectTransform)
            && !string.Equals(scene.name, "DontDestroyOnLoad", StringComparison.Ordinal)
            && (renderers > 0 || components.Count > 1);
        return row;
    }

    JObject RendererFacts(Renderer renderer, string path)
    {
        var shared = new JArray();
        materials.Clear();
        renderer.GetSharedMaterials(materials);
        for (var i = 0; i < Math.Min(materials.Count, 128); i++)
            shared.Add(reader.Value(materials[i], path + "/sharedMaterial/" + i));
        if (materials.Count > 128)
            shared.Add(reader.Omit("shared material list limit"));
        var result = new JObject
        {
            ["enabled"] = renderer.enabled,
            ["worldBounds"] = FieldReader.Box(renderer.bounds),
            ["localBounds"] = FieldReader.Box(renderer.localBounds),
            ["sharedMaterials"] = shared,
            ["shadowCastingMode"] = renderer.shadowCastingMode.ToString(),
            ["receiveShadows"] = renderer.receiveShadows,
            ["isPartOfStaticBatch"] = renderer.isPartOfStaticBatch,
            ["forceRenderingOff"] = renderer.forceRenderingOff,
            ["isVisibleAnyCamera"] = renderer.isVisible,
            ["renderingLayerMask"] = renderer.renderingLayerMask,
        };
        if (renderer is SkinnedMeshRenderer skinned)
            result["mesh"] = MeshFacts(skinned.sharedMesh, path);
        return result;
    }

    JObject? MeshFacts(Mesh? mesh, string path)
    {
        if (mesh == null)
            return null;
        return new JObject
        {
            ["sharedMesh"] = reader.Value(mesh, path + "/sharedMesh"),
            ["localBounds"] = FieldReader.Box(mesh.bounds),
            ["vertexCount"] = mesh.vertexCount,
            ["subMeshCount"] = mesh.subMeshCount,
        };
    }

    JObject Error(Exception error) => reader.Omit("capture error: " + error.GetBaseException().GetType().Name);

    static JArray Scenes(IDictionary<int, SceneCount> scenes) =>
        new JArray(
            scenes.Select(pair => new JObject
            {
                ["handle"] = pair.Key,
                ["name"] = pair.Value.Name,
                ["path"] = pair.Value.Path,
                ["count"] = pair.Value.Count,
            })
        );

    JObject? Write(string? gameAssembly)
    {
        var data = Path.Combine(folder, "facts.jsonl.gz");
        var plan = new CameraPlan();
        var encoding = new UTF8Encoding(false);
        long bytes = 0;
        var count = 0;
        using (var file = new FileStream(data, FileMode.CreateNew))
        using (var gzip = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
        using (var lines = new StreamWriter(gzip, encoding))
        {
            foreach (var row in queue.GetConsumingEnumerable())
            {
                if (aborted)
                    return null;
                var line = row.ToString(Formatting.None);
                var size = encoding.GetByteCount(line) + 1;
                bytes += size;
                if (size > 4 * 1024 * 1024 || bytes > MaxJsonBytes || ++count > MaxRows)
                    throw new IOException("Capture output size or row limit exceeded");
                plan.Add(row);
                lines.Write(line);
                lines.Write('\n');
            }
        }

        if (aborted)
            return null;
        var planPath = Path.Combine(folder, "camera-plan.json");
        File.WriteAllText(planPath, plan.Build().ToString(Formatting.Indented));
        manifest["status"] = "complete";
        manifest["assemblies"] = new JObject
        {
            ["gameSha256"] = Hash(gameAssembly),
            ["modSha256"] = Hash(typeof(Entry).Assembly.Location),
        };
        manifest["cameraPlanSha256"] = Hash(planPath);
        manifest["factsSha256"] = Hash(data);
        manifest["durationSeconds"] = elapsed.Elapsed.TotalSeconds;
        manifest["jsonBytes"] = bytes;
        manifest["jsonRows"] = count;
        var temp = Path.Combine(folder, "manifest.tmp");
        File.WriteAllText(temp, manifest.ToString(Formatting.Indented));
        var manifestHash = Hash(temp);
        var final = Path.Combine(folder, "manifest.json");
        if (aborted)
            return null;
        File.Move(temp, final);
        if (
            Hash(final) != manifestHash
            || Hash(data) != (string?)manifest["factsSha256"]
            || Hash(planPath) != (string?)manifest["cameraPlanSha256"]
        )
            throw new IOException("Finalized snapshot hash verification failed");
        return new JObject
        {
            ["label"] = manifest["label"],
            ["status"] = "success",
            ["snapshotDirectory"] = Path.GetFileName(folder),
            ["manifestSha256"] = manifestHash,
        };
    }

    static string? Hash(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;
        using (var file = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }

    sealed class SceneCount
    {
        internal readonly Scene Scene;
        internal readonly string Name,
            Path;
        internal int Count;

        internal SceneCount(Scene scene)
        {
            Scene = scene;
            Name = scene.name;
            Path = scene.path;
        }
    }

    sealed class Census
    {
        internal readonly Dictionary<int, SceneCount> Scenes = new Dictionary<int, SceneCount>();
        internal readonly Dictionary<int, ulong> Poses = new Dictionary<int, ulong>();
        internal int Rows,
            Errors,
            BadPoses;
        ulong checksum;
        internal string Checksum => checksum.ToString("x16", CultureInfo.CurrentCulture);
        internal int Count => Scenes.Values.Sum(scene => scene.Count);

        internal void Add(int id, GameObject go, Dictionary<string, int> omissions)
        {
            try
            {
                var t = go.transform;
                var parent = t.parent;
                var pose = new PoseHash(14695981039346656037ul);
                pose.Add(id);
                pose.Add(go.scene.handle);
                pose.Add(parent == null ? 0 : parent.GetInstanceID());
                pose.Add(t.GetSiblingIndex());
                pose.Add(t.localPosition);
                var q = t.localRotation;
                pose.Add(q.x);
                pose.Add(q.y);
                pose.Add(q.z);
                pose.Add(q.w);
                pose.Add(t.localScale);
                pose.Add(go.activeSelf ? 1 : 0);
                pose.Add(go.activeInHierarchy ? 1 : 0);
                Poses[id] = pose.Value;
                checksum ^= pose.Value;
            }
            catch (Exception error)
            {
                BadPoses++;
                var name = "checksum error: " + error.GetBaseException().GetType().Name;
                omissions.TryGetValue(name, out var count);
                omissions[name] = count + 1;
            }
        }
    }

    struct PoseHash
    {
        internal ulong Value;

        internal PoseHash(ulong value)
        {
            Value = value;
        }

        internal void Add(int value) => Value = unchecked((Value ^ (uint)value) * 1099511628211ul);

        internal void Add(float value) => Add(value.GetHashCode());

        internal void Add(Vector3 value)
        {
            Add(value.x);
            Add(value.y);
            Add(value.z);
        }
    }
}
