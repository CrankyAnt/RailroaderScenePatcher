// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SceneFactsDump
{
    internal static class Native
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();
        static readonly Dictionary<(Type, string), FieldInfo> fields = new Dictionary<(Type, string), FieldInfo>();
        static readonly Dictionary<string, (UnityEngine.Object value, float retry)> services =
            new Dictionary<string, (UnityEngine.Object, float)>();

        internal static void Reset() => services.Clear();

        static object Live(string name)
        {
            if (services.TryGetValue(name, out var entry) && (entry.value != null || Time.realtimeSinceStartup < entry.retry))
                return entry.value;
            var type = Named(name);
            var value = type == null ? null : UnityEngine.Object.FindAnyObjectByType(type);
            services[name] = (value, Time.realtimeSinceStartup + 2f);
            return value;
        }

        internal static Type Named(string name)
        {
            if (!types.TryGetValue(name, out var type))
            {
                type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);
                if (type != null) types[name] = type;
            }
            return type;
        }

        static FieldInfo Find(Type type, string name)
        {
            if (fields.TryGetValue((type, name), out var field)) return field;
            for (var t = type; t != null && field == null; t = t.BaseType)
                field = t.GetField(name, Flags);
            fields[(type, name)] = field;
            return field;
        }

        internal static object Read(object owner, string name)
        {
            if (owner == null || owner is Type || owner is UnityEngine.Object native && native == null) return null;
            var field = Find(owner.GetType(), name);
            return field != null && !field.IsStatic ? field.GetValue(owner) : null;
        }

        static object Auto(object owner, string name) => Read(owner, "<" + name + ">k__BackingField");

        static object State => Live("Game.State.StateManager");
        static object EditorController => Live("Game.MapEditor.MapEditorController");
        static object MapLoader => Live("Game.MapLoader");
        static object MapObjects => Read(MapLoader, "_mapObjectManager");
        internal static string MapId
        {
            get
            {
                if (Read(State, "_mapIdentifier") is string id) return id;
                // MapLoader resolves its map through ActiveMapDefinition before creating the object manager.
                var type = Named("Game.ActiveMapDefinition");
                var current = MapObjects == null || type == null ? null : Find(type, "<Current>k__BackingField")?.GetValue(null);
                return Auto(current, "Identifier") as string ?? Read(current, "Identifier") as string;
            }
        }
        internal static string Mode => Read(Read(State, "gameManager"), "_gameSceneMode")?.ToString();
        internal static Vector3? KnownOffset
        {
            get
            {
                // OnEnable writes the static offset before assigning the coroutine.
                var live = Live("Helpers.WorldTransformer");
                return Read(live, "_checkCoroutine") != null
                    ? Find(Named("Helpers.WorldTransformer"), "_currentOffset")?.GetValue(null) as Vector3? : null;
            }
        }
        internal static Vector3 Offset => KnownOffset ?? Vector3.zero;
        internal static bool WorldReady => MapObjects != null && (Mode == "Editor"
            ? Read(EditorController, "_mapEditor") != null : Auto(State, "IsSessionReady") is bool ready && ready);

        internal static bool? TerrainIdle()
        {
            var type = Named("Map.Runtime.MapManager");
            var manager = Live("Map.Runtime.MapManager") as Component;
            if (manager == null) return null;
            // Unlike MapManager.Instance, this audited query does not populate the singleton or change terrain state.
            return type.GetMethod("IsTerrainWorkIdle", Flags, null, Type.EmptyTypes, null)?.Invoke(manager, null) as bool?;
        }

        internal static JObject TerrainState()
        {
            var manager = Live("Map.Runtime.MapManager");
            return new JObject { ["idle"] = TerrainIdle(), ["loadedTiles"] = Count(Read(manager, "_terrains")),
                ["queuedLoads"] = Count(Read(manager, "_queuedTileLoads")), ["buildingTiles"] = Count(Read(manager, "_buildingTiles")),
                ["pendingUnloads"] = Count(Read(manager, "_pendingTileUnloads")), ["pendingInvalidations"] = Count(Read(manager, "_tilesPendingInvalidate")),
                ["invalidatedTiles"] = Count(Read(manager, "_invalidatedTiles")), ["overrideLoads"] = Count(Read(manager, "_overrideTileLoads")) };
        }

        static int? Count(object value) => value is ICollection collection ? collection.Count : Read(value, "_count") as int?;

        internal static JObject Extra(Component component, FieldReader reader, string path)
        {
            var result = new JObject();
            var type = component.GetType().FullName;
            if (type == "Game.MapObjectActivation")
            {
                var key = Auto(component, "Key") as string;
                var editorObjects = Read(Read(EditorController, "_mapEditor"), "_objectsEditor");
                var objects = (Auto(MapObjects, "Objects") ?? Auto(Read(editorObjects, "_map"), "objects")) as IDictionary;
                var dto = key == null ? null : objects?[key];
                result["dataId"] = key;
                result["trackGroupEnabled"] = Value(Read(component, "_trackGroupEnabled"));
                result["activeSelf"] = component.gameObject.activeSelf;
                result["dtoType"] = dto?.GetType().FullName;
                // MapObjectSpawner.SpawnOne calls TryGetBuilder and Build before attaching the activation.
                var registry = Named("Track.Data.MapObjectRegistry");
                var builders = key != null && registry != null ? Find(registry, "_buildersByDtoType")?.GetValue(null) as IDictionary : null;
                for (var candidate = dto?.GetType(); candidate != null && candidate != typeof(object); candidate = candidate.BaseType)
                {
                    var builder = builders?[candidate];
                    if (builder == null) continue;
                    result["registeredBuilderType"] = builder.GetType().FullName;
                    result["registeredBuilderDtoType"] = candidate.FullName;
                    break;
                }
                if (result["registeredBuilderType"] == null) result["registeredBuilderType"] = reader.Omit("builder registration unavailable");
            }

            if (type == "Helpers.SimpleCuller")
            {
                var group = Read(component, "_cullingGroup") as CullingGroup;
                var spheres = Read(component, "_cullingSpheres") as BoundingSphere[];
                if (group != null && spheres != null && spheres.Length > 0)
                {
                    result["culling"] = Cull(group, spheres[0], 0, null);
                    result["culling"]["distanceBands"] = new JArray(Value(Read(component, "distance")));
                }
            }
            else if (Read(component, "_cullingToken") is object token
                && token.GetType().FullName == "Helpers.Culling.CullingManager+Token")
            {
                result["culling"] = TokenCull(token);
            }

            if (IsA(component, "Scenery.BulkScenery"))
            {
                var tokens = Read(component, "_tokens") as Array;
                var variants = new JArray();
                var registered = 0;
                var countKnown = true;
                var pending = 0;
                if (tokens != null)
                {
                    foreach (var item in tokens)
                    {
                        if (item == null) continue;
                        if (!(Read(item, "Length") is int length))
                        {
                            variants.Add(reader.Omit("bulk instancer token layout"));
                            countKnown = false;
                            continue;
                        }
                        if (length > 0) registered += length;
                        else pending++;
                        variants.Add(new JObject { ["registeredInstances"] = length, ["offset"] = Value(Read(item, "Offset")),
                            ["prefab"] = reader.Value(Read(item, "Prefab"), path + "/bulk/prefab") });
                    }
                }
                result["bulk"] = new JObject
                {
                    ["fullness"] = Value(Read(component, "fullness")),
                    ["cullingVisible"] = Value(Read(component, "_cullingVisible")),
                    ["layoutDirty"] = Value(Read(component, "_layoutDirty")),
                    ["registeredInstances"] = countKnown ? (int?)registered : null,
                    ["drawnInstances"] = reader.Omit("post-GPU draw count unavailable"),
                    ["zeroLengthTokens"] = pending,
                    ["variants"] = variants
                };
            }

            if (IsA(component, "BezierCurveMesh.CurveMeshBuilderBase"))
            {
                var renderers = Read(component, "_renderers") as Renderer[];
                result["generatedMesh"] = new JObject
                {
                    ["rendererCount"] = renderers?.Length ?? 0,
                    ["drawnRendererCount"] = reader.Omit("exact draw count unavailable"),
                    ["activeEnabledRendererCount"] = renderers?.Count(r => r != null && r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff) ?? 0,
                    ["visibleRendererCountAnyCamera"] = renderers?.Count(r => r != null && r.isVisible) ?? 0,
                    ["renderers"] = reader.Value(renderers, path + "/generatedMesh/renderers")
                };
            }

            if (type == "Map.Runtime.MapTerrain" || type == "Map.Runtime.RailroaderGPUITerrain")
            {
                result["terrain"] = new JObject
                {
                    ["generatedTreeInstances"] = (Read(component, "TreeInstances") as Array)?.Length,
                    ["loadedTreeInstances"] = (Read(component, "_treeInstances") as Array)?.Length,
                    ["buildStatus"] = Read(component, "buildStatus")?.ToString()
                };
            }

            if (type == "Scenery.BulkIndustryStorageSynchronizer")
            {
                var industry = Read(component, "_industry");
                var load = Read(component, "_load");
                result["synchronizer"] = new JObject
                {
                    ["industryComponentId"] = Value(Read(component, "industryComponentId")),
                    ["loadId"] = Value(Read(component, "loadId")),
                    ["storagePrefix"] = Value(Read(component, "_storagePrefix")),
                    ["capacity"] = Value(Read(component, "_maxStorage")),
                    ["resolvedHandles"] = industry != null && (!(industry is UnityEngine.Object native) || native != null) && load != null,
                    ["observingStorage"] = Read(component, "_storageObserver") != null,
                    ["industry"] = reader.Value(industry, path + "/synchronizer/industry"),
                    ["load"] = reader.Value(load, path + "/synchronizer/load")
                };
            }
            return result;
        }

        static bool IsA(object value, string type)
        {
            for (var t = value.GetType(); t != null; t = t.BaseType)
                if (t.FullName == type) return true;
            return false;
        }

        internal static IEnumerable<int?> GeneratedRenderers()
        {
            var type = Named("BezierCurveMesh.CurveMeshBuilderBase");
            if (type == null) yield break;
            var builders = Resources.FindObjectsOfTypeAll(type);
            if (builders.Length > 10000) throw new InvalidOperationException("Generated mesh builder limit exceeded");
            foreach (var value in builders)
            {
                yield return null;
                if (!(value is Component owner) || owner == null || !owner.gameObject.scene.isLoaded
                    || !(Read(owner, "_renderers") is Renderer[] renderers)) continue;
                if (renderers.Length > 4096) throw new InvalidOperationException("Generated renderer list limit exceeded");
                foreach (var renderer in renderers)
                    yield return renderer == null ? (int?)null : renderer.gameObject.GetInstanceID();
            }
        }

        static JObject TokenCull(object token)
        {
            var manager = Read(token, "Manager");
            var index = Auto(token, "Index") as int?;
            var removed = Auto(token, "IsRemoved") as bool?;
            var result = new JObject { ["index"] = index, ["removed"] = removed,
                ["managerId"] = (manager as Component)?.GetInstanceID(), ["managerName"] = Read(manager, "_managerName") as string };
            if (removed == false && index.HasValue && index.Value >= 0
                && Read(manager, "_sphereCount") is int count && index.Value < count
                && Read(manager, "_spheres") is BoundingSphere[] array && index.Value < array.Length
                && Read(manager, "_tokens") is IList tokens && index.Value < tokens.Count && ReferenceEquals(tokens[index.Value], token))
            {
                foreach (var value in Cull(Read(manager, "_cullingGroup") as CullingGroup, array[index.Value], index.Value, manager))
                    result[value.Key] = value.Value;
            }
            return result;
        }

        internal static JObject Cull(CullingGroup group, BoundingSphere sphere, int index, object manager)
        {
            var result = new JObject { ["worldPosition"] = FieldReader.Vec(sphere.position),
                ["mapPosition"] = FieldReader.Vec(sphere.position - Offset), ["radius"] = sphere.radius,
                ["distanceBands"] = Read(manager, "_distances") is float[] distances ? new JArray(distances) : null };
            if (group == null) return result;
            result["groupEnabled"] = group.enabled;
            result["visible"] = group.IsVisible(index);
            result["distanceBand"] = group.GetDistance(index);
            var camera = group.targetCamera;
            result["targetCameraId"] = camera == null ? (int?)null : camera.GetInstanceID();
            return result;
        }

        internal static IEnumerable<(string name, object value)> Registries()
        {
            var controller = EditorController;
            var editor = Read(controller, "_mapEditor");
            var selection = Read(editor, "_selection");
            var objects = Read(editor, "_objectsEditor");
            var enabled = Read(controller, "_enabledWorld");
            var graph = Read(Read(editor, "_graphEditor"), "_graph") ?? Read(MapLoader, "_graph");
            var features = Live("Game.Progression.MapFeatureManager");
            var ops = Live("Model.Ops.OpsController");
            yield return ("map.objects", Auto(MapObjects, "Objects"));
            yield return ("map.root", Read(MapObjects, "_root"));
            yield return ("editor.selection", Read(selection, "_items"));
            yield return ("editor.selectionAnchor", Read(selection, "_anchor"));
            yield return ("editor.objectKeys", Read(objects, "_keyByObject"));
            yield return ("editor.mapObjects", Auto(Read(objects, "_map"), "objects"));
            yield return ("editor.mapFolders", Auto(Read(objects, "_map"), "folders"));
            yield return ("editor.baselineObjects", Auto(Auto(Read(editor, "_composition"), "BaselineData"), "objects"));
            yield return ("editor.transformHandles", Read(objects, "_handlesByObject"));
            yield return ("editor.segmentHandles", Read(objects, "_segmentsByObject"));
            yield return ("editor.appliedActivation", Read(enabled, "_applied"));
            yield return ("editor.disabledKeys", Read(enabled, "_disabledKeys"));
            yield return ("editor.presentKeys", Read(enabled, "_presentKeys"));
            yield return ("track.groups", Read(graph, "_groupIds"));
            yield return ("track.enabledGroups", Read(graph, "enabledGroupIds"));
            yield return ("track.availableGroups", Read(graph, "availableGroupIds"));
            yield return ("progression.features", Read(features, "_features"));
            yield return ("progression.cachedEnables", Read(features, "_cachedFeatureEnables"));
            yield return ("progression.mapObjectFeatures", Read(features, "_featuresByMapObject"));
            yield return ("progression.enabledEntities", Read(features, "_progressionEnabledSet"));
            yield return ("industry.components", Read(ops, "_industryComponentLookup"));
            yield return ("industry.areas", Read(ops, "_loadedAreas"));
            var instancer = Live("Scenery.BulkInstancer");
            yield return ("bulk.instancerEntries", Read(instancer, "_entries"));
            yield return ("bulk.pendingAdd", Read(instancer, "_pendingAdd"));
            yield return ("bulk.pendingRemove", Read(instancer, "_pendingRemove"));
        }

        internal static IEnumerable<(string name, object manager)> CullingManagers()
        {
            var initializer = Live("Helpers.Culling.CullingManagerInitializer");
            foreach (var name in new[] { "Hose", "Bridge", "CTC", "Signal", "Scenery", "Flare" })
                yield return (name, Read(initializer, name));
        }

        internal static object HandlerAt(object manager, int index)
        {
            return Read(manager, "_tokens") is IList tokens && index < tokens.Count ? Read(tokens[index], "Handler") : null;
        }

        static JToken Value(object value) => value == null ? JValue.CreateNull() : new JValue(value);
    }
}
