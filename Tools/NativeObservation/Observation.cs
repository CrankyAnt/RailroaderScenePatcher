// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NativeObservation;

internal sealed class SnapshotLabel
{
    SnapshotLabel(string text, bool baseline)
    {
        Text = text;
        IsBaseline = baseline;
    }

    internal static readonly SnapshotLabel Baseline = new("baseline", true);
    internal static readonly SnapshotLabel After = new("after", false);
    internal static readonly SnapshotLabel Restoration = new("restoration", false);

    internal string Text { get; }
    internal bool IsBaseline { get; }

    internal static SnapshotLabel Trace(string? stage) => new("trace-" + stage, false);
}

internal sealed class Observation : MonoBehaviour
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Home = @"C:\TMP\RailroaderMapResearch\RuntimeHome";
    const string Mod = Home + @"\Mods\NativeObservation";
    const string FixtureMap = "crankyant/fixed-placement-fixture-map";
    const string FixtureScene = "BushnellWhittier-MapManager";
    const string BoardPath = "World/Signs/Loc: Sylva Int";
    const string MilePostPath = "World/Mile Posts/T-47";
    const string AttemptTrace = "Attempt trace: ";
    const string SimpleCuller = "Helpers.SimpleCuller";
    const string RendererCuller = "Helpers.Culling.RendererCuller";
    const string GameObjectCuller = "Helpers.Culling.GameObjectCuller";
    const string CircleMapMask = "Map.Runtime.MaskComponents.CircleMapMask";
    const string CurveMaskDescriptor = "Map.Runtime.CurveMaskDescriptor";
    static readonly string[] TracedStages = ["mutation", "applied", "restore-request", "restore-result"];
    static readonly string[] SpanRoles = ["approachA", "island", "approachB"];

    string? directory,
        file,
        loadId,
        mapId,
        railroaderHash,
        observerHash,
        patcherHash,
        coreHash,
        referenceError;
    JObject? referenceSource;
    string status = "Waiting for isolated fixture";
    bool loaded,
        ready,
        tracingSnapshot;
    Vector3? baselinePoint;
    long sequence;
    readonly List<JObject> buffered = [];
    object? terrain;
    EventInfo? tileEvent;
    Action<Bounds>? tileHandler;
    Rect window = new(740, 30, 380, 290);
    bool windowsShown;

    string cullingPath = "World/Large Scenery/Whittier/Whittier Saw Mill",
        cullingPadMarkerId = "",
        cullingLabel = "";
    string cullingStatus = "No readout yet";
    long cullingSequence,
        colliderSequence,
        spanSequence;
    Rect cullingWindow = new(740, 330, 380, 270);

    string animationPaths =
        "World/Large Scenery/Robinson Gap Mine/Coal Loader;World/Large Scenery/Bryson/Bryson Depot/Clock Simple";
    string animationPropId = "aj-coal-loader-mine",
        animationLabel = "",
        animationStatus = "No readout yet";
    long animationSequence;
    Rect animationWindow = new(1130, 30, 380, 340);

    string inventoryStatus = "No dump yet";
    long inventorySequence;
    Rect inventoryWindow = new(1130, 380, 380, 140);

    string Folder => directory ?? throw new InvalidOperationException("Observer mod folder is not set");

    public void Init(string path)
    {
        directory = path;
        Application.logMessageReceived += Log;
    }

    public void WorldLoad()
    {
        Unsubscribe();
        loaded = true;
        ready = false;
        mapId = null;
        var id = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        loadId = id;
        baselinePoint = null;
        referenceSource = null;
        referenceError = null;
        foreach (var trace in buffered)
            TraceLoad.Assign(trace, id);
    }

    public void WorldUnload()
    {
        if (ready && GuardStillValid())
            Emit("world-unload", new JObject());
        loaded = false;
        ready = false;
        Unsubscribe();
        buffered.Clear();
    }

    void OnDestroy()
    {
        Application.logMessageReceived -= Log;
        Unsubscribe();
    }

    static string Text(object? value) => Convert.ToString(value, CultureInfo.CurrentCulture);

    static object Value(object? value) =>
        value ?? throw new InvalidOperationException("Object reference not set to an instance of an object.");

    static JToken FromObject(object? o) => JToken.FromObject(o ?? throw new ArgumentNullException(nameof(o)));

    static string ActiveMap() => Text(Read(TypeNamed("Game.ActiveMapDefinition"), "Identifier"));

    void GuardHome()
    {
        if (!HomeValid())
            throw new InvalidOperationException("Unexpected home or observer mod");
    }

    void Guard()
    {
        GuardHome();
        if (ActiveMap() != FixtureMap)
            throw new InvalidOperationException("Unexpected map");
    }

    static int? EngineRuntimeId()
    {
        try
        {
            var patcher = Patchers().SingleOrDefault(c => c != null);
            var engine = patcher == null ? null : EngineOf(patcher);
            return engine == null ? null : RuntimeHelpers.GetHashCode(engine);
        }
        catch
        {
            return null;
        }
    }

    static readonly Type PatcherType = typeof(RailroaderScenePatcher.EntryPoint).Assembly.GetType(
        "RailroaderScenePatcher.Session.PatcherBehaviour",
        throwOnError: true
    );

    static IEnumerable<Component> Patchers() => Resources.FindObjectsOfTypeAll(PatcherType).OfType<Component>();

    static object? EngineOf(object patcher) =>
        Read(patcher, "prepared") is { } prepared ? Read(prepared, "Engine") : null;

    static string PatcherAssembly => typeof(RailroaderScenePatcher.EntryPoint).Assembly.Location;

    static string HashFile(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    static bool IsPresent(object? value) => value is UnityEngine.Object native ? native != null : value != null;

    static bool Absent(object? value) => !IsPresent(value);

    void LoadReference()
    {
        var path = Path.Combine(Folder, "Baseline.json");
        if (!File.Exists(path))
            return;
        try
        {
            var wrapper = JObject.Parse(File.ReadAllText(path));
            var snapshot = wrapper["snapshot"] as JObject;
            var board = snapshot?["board"] as JObject;
            var pos = board?["mapPosition"] as JArray;
            if (
                (int?)wrapper["schemaVersion"] != 1
                || (string?)snapshot?["event"] != "snapshot"
                || (string?)snapshot?["label"] != SnapshotLabel.Baseline.Text
                || (string?)snapshot?["mapId"] != FixtureMap
                || (int?)board?["matches"] != 1
                || (bool?)board?["eligible"] != true
                || (string?)board?["scene"] != FixtureScene
                || (string?)board?["path"] != BoardPath
                || (string?)board?["component"] != RendererCuller
                || (string?)board?["structure"] != "location-sign-v1"
                || snapshot == null
                || board == null
                || pos == null
                || pos.Count != 3
                || pos.Any(x => x.Type != JTokenType.Float && x.Type != JTokenType.Integer)
                || string.IsNullOrEmpty((string?)snapshot["loadId"])
                || snapshot["sequence"] == null
                || snapshot["processId"] == null
            )
                throw new InvalidDataException("Baseline snapshot identity or coordinates are invalid");
            var point = new Vector3((float)pos[0], (float)pos[1], (float)pos[2]);
            if (
                float.IsNaN(point.x)
                || float.IsInfinity(point.x)
                || float.IsNaN(point.y)
                || float.IsInfinity(point.y)
                || float.IsNaN(point.z)
                || float.IsInfinity(point.z)
            )
                throw new InvalidDataException("Non-finite baseline position");
            baselinePoint = point;
            referenceSource = new JObject
            {
                ["loadId"] = snapshot["loadId"]?.DeepClone(),
                ["sequence"] = snapshot["sequence"]?.DeepClone(),
                ["processId"] = snapshot["processId"]?.DeepClone(),
                ["graphInstanceId"] = snapshot["graphInstanceId"]?.DeepClone(),
                ["boardSceneHandle"] = board["sceneHandle"]?.DeepClone(),
                ["boardInstanceId"] = board["instanceId"]?.DeepClone(),
                ["mapPosition"] = pos.DeepClone(),
            };
        }
        catch (Exception e)
        {
            baselinePoint = null;
            referenceError = e.GetBaseException().Message;
        }
    }

    bool GuardStillValid()
    {
        try
        {
            GuardHome();
            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool Same(string a, string b) =>
        string.Equals(
            Path.GetFullPath(a).TrimEnd('\\', '/'),
            Path.GetFullPath(b).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase
        );

    void Update()
    {
        if (loaded && Input.GetKeyDown(KeyCode.F4) && HomeValid())
            PointerReadout();
        if (Input.GetKeyDown(KeyCode.F11))
            windowsShown = !windowsShown;
        if (!loaded || ready)
            return;
        try
        {
            GuardHome();
            var manager = Read(TypeNamed("Map.Runtime.MapManager"), "Instance");
            terrain = manager;
            if (manager == null || Absent(manager))
                return;
            mapId = ActiveMap();
            var fixture = mapId == FixtureMap;
            var built = manager.GetType().GetEvent("OnTileBuilt", F);
            tileEvent = built;
            if (built == null || built.EventHandlerType != typeof(Action<Bounds>))
                throw new MissingMemberException("OnTileBuilt");
            if (railroaderHash == null)
            {
                var game = HashFile(TypeNamed("Game.ActiveMapDefinition").Assembly.Location);
                var observer = HashFile(Assembly.GetExecutingAssembly().Location);
                var patcher = HashFile(PatcherAssembly);
                railroaderHash = game;
                observerHash = observer;
                patcherHash = patcher;
                coreHash = HashFile(typeof(RailroaderScenePatcher.Core.Runtime.PatchEngine).Assembly.Location);
            }
            if (fixture)
                LoadReference();
            var evidence = Path.Combine(Folder, "Evidence", loadId, "observations.jsonl");
            file = evidence;
            Directory.CreateDirectory(Path.GetDirectoryName(evidence));
            if (fixture)
            {
                Action<Bounds> handler = TileBuilt;
                tileHandler = handler;
                built.AddEventHandler(manager, handler);
            }
            else
            {
                tileEvent = null;
            }
            ready = true;
            Emit(
                "world-ready",
                new JObject
                {
                    ["path"] = evidence,
                    ["fixtureMap"] = fixture,
                    ["engineRuntimeId"] = EngineRuntimeId(),
                    ["gameVersion"] = Application.version,
                    ["referenceSource"] = referenceSource?.DeepClone(),
                    ["referenceError"] = referenceError,
                }
            );
            foreach (var trace in buffered)
                Emit(TraceLoad.Event(trace, loadId), trace);
            buffered.Clear();
            status =
                !fixture ? "Recording attempt traces on " + mapId + ". Snapshots need the fixture map."
                : referenceError == null ? "Ready. Record each phase explicitly."
                : "Invalid baseline reference: " + referenceError;
        }
        catch (Exception e)
        {
            status = "Waiting: " + e.GetBaseException().Message;
        }
    }

    void Unsubscribe()
    {
        var built = tileEvent;
        var manager = terrain;
        var handler = tileHandler;
        if (built != null && manager != null && handler != null)
            built.RemoveEventHandler(manager, handler);
        tileEvent = null;
        tileHandler = null;
        terrain = null;
    }

    void TileBuilt(Bounds b)
    {
        try
        {
            Guard();
            Emit("tile-built", new JObject { ["mapBounds"] = BoundsValue(b) });
        }
        catch (Exception e)
        {
            status = e.GetBaseException().Message;
        }
    }

    static JObject? TracePayload(string condition)
    {
        var at = condition.IndexOf(AttemptTrace, StringComparison.Ordinal);
        if (at < 0)
            return null;
        try
        {
            using var reader = new JsonTextReader(new StringReader(condition.Substring(at + AttemptTrace.Length)));
            return JObject.Load(reader);
        }
        catch
        {
            return null;
        }
    }

    void Log(string condition, string stack, LogType type)
    {
        if (condition == null || condition.IndexOf(AttemptTrace, StringComparison.Ordinal) < 0)
            return;
        var json = TracePayload(condition);
        var trace = new JObject
        {
            ["message"] = condition,
            ["trace"] = json?.DeepClone(),
            ["logType"] = type.ToString(),
            ["sourceFrame"] = Time.frameCount,
            ["sourceUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["sourceLoadId"] = loaded ? (JToken?)loadId : JValue.CreateNull(),
            ["sourceLifecycle"] = loaded ? "active-world" : "unassigned",
            ["engineRuntimeId"] = json?["engineRuntimeId"]?.DeepClone(),
        };
        if (!ready)
        {
            buffered.Add(trace);
            return;
        }
        try
        {
            GuardHome();
            Emit("attempt-trace", trace);
            if (!tracingSnapshot && json != null && mapId == FixtureMap)
            {
                var stage = (string?)json["stage"];
                if (TracedStages.Contains(stage))
                {
                    tracingSnapshot = true;
                    try
                    {
                        Snapshot(SnapshotLabel.Trace(stage));
                    }
                    finally
                    {
                        tracingSnapshot = false;
                    }
                }
            }
        }
        catch (Exception e)
        {
            status = e.GetBaseException().Message;
        }
    }

    void Emit(string kind, JObject data)
    {
        var target = file ?? throw new InvalidOperationException("No observation file for this load");
        data["schemaVersion"] = 1;
        data["evidenceKind"] = "native-observation";
        data["railroaderSha256"] = railroaderHash;
        data["installedAssemblySha256"] = observerHash;
        data["patcherAssemblySha256"] = patcherHash;
        data["coreAssemblySha256"] = coreHash;
        data["event"] = kind;
        data["sequence"] = ++sequence;
        data["loadId"] = loadId;
        data["frame"] = Time.frameCount;
        data["processId"] = System.Diagnostics.Process.GetCurrentProcess().Id;
        data["mapId"] = mapId;
        data["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        File.AppendAllText(target, data.ToString(Formatting.None) + "\n");
    }

    static Type TypeNamed(string name) =>
        AppDomain
            .CurrentDomain.GetAssemblies()
            .Select(a => a.GetType(name, false))
            .OfType<Type>()
            .First(t => t != null);

    static object? Read(object? o, string name)
    {
        var owner = Value(o);
        var t = owner as Type ?? owner.GetType();
        var instance = owner is Type ? null : owner;
        for (; t != null; t = t.BaseType)
        {
            var p = t.GetProperty(name, F | BindingFlags.DeclaredOnly);
            if (p != null)
                return p.GetValue(instance, null);
            var f = t.GetField(name, F | BindingFlags.DeclaredOnly);
            if (f != null)
                return f.GetValue(instance);
        }
        throw new MissingMemberException(name);
    }

    static object? Call(object? o, string name, params object?[] args)
    {
        var owner = Value(o);
        var t = owner as Type ?? owner.GetType();
        var methods = t.GetMethods(F).Where(m => m.Name == name && m.GetParameters().Length == args.Length).ToArray();
        if (methods.Length != 1)
            throw new MissingMethodException(name);
        return methods[0].Invoke(owner is Type ? null : owner, args);
    }

    static Vector3 ConvertPosition(string method, Vector3 p) =>
        (Vector3)Value(Call(TypeNamed("Helpers.WorldTransformer"), method, p));

    static JArray V(Vector3 v) => new(v.x, v.y, v.z);

    static JArray Q(Quaternion q) => new(q.x, q.y, q.z, q.w);

    static JObject BoundsValue(Bounds b) =>
        new()
        {
            ["center"] = V(b.center),
            ["size"] = V(b.size),
            ["min"] = V(b.min),
            ["max"] = V(b.max),
        };

    static string PathOf(Transform t)
    {
        var parent = t.parent;
        return parent == null ? t.name : PathOf(parent) + "/" + t.name;
    }

    static Transform One(string path, string? scene = null)
    {
        var a = Resources
            .FindObjectsOfTypeAll<Transform>()
            .Where(t =>
                t != null
                && t.gameObject.scene.IsValid()
                && t.gameObject.scene.isLoaded
                && (scene == null || t.gameObject.scene.name == scene)
                && PathOf(t) == path
            )
            .ToArray();
        if (a.Length != 1)
            throw new InvalidOperationException(path + " match count=" + a.Length);
        return a[0];
    }

    static Transform OneCrossbuck(string path, string padMarkerId)
    {
        var world = TypeNamed("RailroaderScenePatcher.Families.NativeSceneObjects");
        var a = Resources
            .FindObjectsOfTypeAll<Transform>()
            .Where(t => t != null && t.gameObject.scene.IsValid() && t.gameObject.scene.isLoaded && PathOf(t) == path)
            .ToArray();
        var b = a.Where(t => Text(Call(world, "TargetPadMarkerId", t.gameObject)) == padMarkerId).ToArray();
        if (b.Length != 1)
        {
            throw new InvalidOperationException(
                path
                    + " with pad marker "
                    + padMarkerId
                    + " match count="
                    + b.Length
                    + " of "
                    + a.Length
                    + " at the path"
            );
        }
        return b[0];
    }

    static JObject Placement(Transform t)
    {
        var parent = t.parent;
        return new JObject
        {
            ["instanceId"] = t.gameObject.GetInstanceID(),
            ["scene"] = t.gameObject.scene.name,
            ["sceneHandle"] = t.gameObject.scene.handle.ToString(),
            ["path"] = PathOf(t),
            ["parent"] = parent == null ? null : PathOf(parent),
            ["parentId"] = parent == null ? null : parent.gameObject.GetInstanceID(),
            ["worldPosition"] = V(t.position),
            ["worldRotation"] = Q(t.rotation),
            ["localPosition"] = V(t.localPosition),
            ["localRotation"] = Q(t.localRotation),
            ["localScale"] = V(t.localScale),
            ["lossyScale"] = V(t.lossyScale),
            ["mapPosition"] = V(ConvertPosition("WorldToGame", t.position)),
            ["activeSelf"] = t.gameObject.activeSelf,
            ["activeInHierarchy"] = t.gameObject.activeInHierarchy,
        };
    }

    static Component ComponentAt(Transform t, string type) =>
        t.GetComponents<Component>().Single(c => c != null && c.GetType().FullName == type);

    static JObject Marker()
    {
        var t = One(MilePostPath);
        var post = ComponentAt(t, "Helpers.MilePost");
        if (
            Text(Read(post, "prefix")) != "T"
            || (bool)Value(Read(post, "origin"))
            || Convert.ToDouble(Read(post, "mileage"), CultureInfo.CurrentCulture) != 47.0
        )
            throw new InvalidOperationException("Unexpected T-47 post identity");
        var m = (Component)Value(Read(post, "TrackMarker"));
        var id = Text(Read(m, "id"));
        var markerCount = Resources
            .FindObjectsOfTypeAll(m.GetType())
            .OfType<Component>()
            .Count(c =>
                c != null
                && c.gameObject.scene.IsValid()
                && c.gameObject.scene.isLoaded
                && Text(Read(c, "id")) == "Mnau"
            );
        if (id != "Mnau" || markerCount != 1)
            throw new InvalidOperationException("Unexpected marker identity or match count " + markerCount);
        var sync = (Component)Value(Read(post, "_textSynchronizer"));
        var location = Read(m, "Location");
        var serial = Read(m, "_location");
        var graph = Read(TypeNamed("Track.Graph"), "Shared");
        var buckets = (IDictionary)Value(Read(graph, "_namedLocationsBySegmentId"));
        var entries = new JArray();
        foreach (DictionaryEntry bucket in buckets)
        {
            foreach (DictionaryEntry entry in (IDictionary)Value(bucket.Value))
            {
                if (Text(entry.Key) != id)
                    continue;
                entries.Add(
                    new JObject
                    {
                        ["bucket"] = Text(bucket.Key),
                        ["objectMatches"] = ReferenceEquals(Read(entry.Value, "ObjectValue"), m),
                        ["locationMatches"] = Equals(Read(entry.Value, "Location"), location),
                    }
                );
            }
        }
        return new JObject
        {
            ["matches"] = markerCount,
            ["pose"] = Placement(m.transform),
            ["postPose"] = Placement(t),
            ["postInstanceId"] = post.GetInstanceID(),
            ["prefix"] = "T",
            ["origin"] = false,
            ["mileage"] = FromObject(Read(post, "mileage")),
            ["text"] = Text(Read(sync, "text")),
            ["markerInstanceId"] = m.GetInstanceID(),
            ["id"] = id,
            ["enabled"] = ((Behaviour)m).enabled,
            ["segmentId"] = Text(Read(serial, "segmentId")),
            ["distance"] = FromObject(Read(serial, "distance")),
            ["end"] = Text(Read(serial, "end")),
            ["location"] = Text(location),
            ["registrations"] = entries,
        };
    }

    static JObject Culler(Component c)
    {
        var token = Read(c, "_cullingToken");
        var j = new JObject
        {
            ["enabled"] = ((Behaviour)c).enabled,
            ["radius"] = FromObject(Read(c, "radius")),
            ["tokenPresent"] = token != null,
        };
        if (token == null)
            return j;
        var index = Convert.ToInt32(Read(token, "<Index>k__BackingField"), CultureInfo.CurrentCulture);
        var removed = (bool)Value(Read(token, "<IsRemoved>k__BackingField"));
        var manager = Read(token, "Manager");
        j["index"] = index;
        j["removed"] = removed;
        if (manager is UnityEngine.Object managerObject && managerObject == null)
        {
            j["managerInstanceId"] = null;
            j["sphereCount"] = null;
            j["member"] = false;
            return j;
        }
        var spheres = (BoundingSphere[]?)Read(manager, "_spheres");
        var count = (int)Value(Read(manager, "_sphereCount"));
        j["managerInstanceId"] = manager is UnityEngine.Object u ? u.GetInstanceID() : null;
        j["sphereCount"] = count;
        var member = !removed && index >= 0 && index < count && index < ((BoundingSphere[])Value(spheres)).Length;
        j["member"] = member;
        if (member && spheres != null)
            j["sphere"] = new JObject { ["position"] = V(spheres[index].position), ["radius"] = spheres[index].radius };
        return j;
    }

    (JObject Data, JArray Modifiers) Mask(Component m)
    {
        var keys = ((IEnumerable)Value(Read(m, "_modifierKeys"))).Cast<object>().Select(Text).ToArray();
        var modifiers = (IDictionary)Value(Read(Read(terrain, "_maskModifiers"), "_modifiers"));
        var offset = (Vector3)Value(Read(terrain, "_gameToWorldOffset"));
        var registered = new JArray();
        foreach (var key in keys)
        {
            var j = new JObject { ["key"] = key, ["registered"] = modifiers.Contains(key) };
            if (modifiers.Contains(key))
            {
                var mod = modifiers[key];
                var d = Value(Read(mod, "Mask"));
                j["maskName"] = Text(Read(mod, "MaskName"));
                j["value"] = FromObject(Read(mod, "Value"));
                j["descriptorType"] = d.GetType().FullName;
                var b = (Bounds)Value(Read(d, "Bounds"));
                j["bounds"] = BoundsValue(b);
                j["worldCenter"] = V(b.center + offset);
                if (d.GetType().FullName == CurveMaskDescriptor)
                {
                    j["radius"] = FromObject(Read(d, "Radius"));
                    j["falloff"] = FromObject(Read(d, "Falloff"));
                }
            }
            registered.Add(j);
        }
        var targets = new JArray();
        foreach (var target in (IEnumerable)Value(Read(m, "maskTargets")))
        {
            if (target == null)
            {
                targets.Add(JValue.CreateNull());
                continue;
            }
            targets.Add(
                new JObject
                {
                    ["kind"] = Text(Read(target, "kind")),
                    ["maskName"] = Text(Read(target, "maskName")),
                    ["value"] = FromObject(Read(target, "value")),
                    ["useCustomStampOffset"] = FromObject(Read(target, "useCustomStampOffset")),
                    ["stampOffset"] = Text(Read(target, "stampOffset")),
                    ["biomeCode"] = Text(Read(target, "biomeCode")),
                }
            );
        }
        var data = new JObject
        {
            ["enabled"] = ((Behaviour)m).enabled,
            ["radius"] = FromObject(Read(m, "radius")),
            ["falloff"] = FromObject(Read(m, "falloff")),
            ["flattenHeightmap"] = FromObject(Read(m, "flattenHeightmap")),
            ["order"] = FromObject(Read(m, "order")),
            ["gameToWorldOffset"] = V(offset),
            ["modifiers"] = registered,
            ["targets"] = targets,
        };
        return (data, registered);
    }

    static JArray LoadedMods()
    {
        var manager = Read(TypeNamed("Model.Database.AssetPackManager"), "Shared");
        var entries = (IEnumerable)Value(Read(manager, "OrderedPacks"));
        var result = new JArray();
        foreach (var entry in entries)
        {
            var store = Read(entry, "Store");
            result.Add(
                new JObject
                {
                    ["identifier"] = Text(Read(store, "Identifier")),
                    ["basePath"] = Text(Read(store, "BasePath")),
                }
            );
        }
        return result;
    }

    static JObject SaveContext()
    {
        var mapEditor = (bool)Value(Read(TypeNamed("Game.ActiveMapDefinition"), "IsEditTarget"));
        var manager = Read(TypeNamed("Game.State.SaveManager"), "Shared");
        if (Absent(manager))
            manager = null;
        var path = manager == null ? null : Read(manager, "RailroadPath") as string;
        if (
            !string.IsNullOrEmpty(path)
            && !Path.GetFullPath(path).StartsWith(Home + @"\Saves\", StringComparison.OrdinalIgnoreCase)
        )
            throw new InvalidOperationException("Save context points outside the isolated Saves directory");
        return new JObject
        {
            ["isEditor"] = mapEditor,
            ["railroadPath"] = path,
            ["loadedSaveSlug"] = manager == null ? null : Text(Read(manager, "LoadedSaveSlug")),
        };
    }

    void Snapshot(SnapshotLabel label)
    {
        try
        {
            Guard();
            if (!ready || !ReferenceEquals(terrain, Read(TypeNamed("Map.Runtime.MapManager"), "Instance")))
                throw new InvalidOperationException("Terrain context changed");
            var board = One(BoardPath, FixtureScene);
            var transformer = Read(TypeNamed("Helpers.WorldTransformer"), "Shared");
            var p = ConvertPosition("WorldToGame", board.position);
            if (label.IsBaseline)
            {
                if (File.Exists(Path.Combine(Folder, "Baseline.json")))
                    throw new InvalidOperationException("Baseline.json exists; baseline capture disabled");
                baselinePoint = p;
            }
            var boardData = Placement(board);
            boardData["matches"] = 1;
            boardData["component"] = RendererCuller;
            boardData["structure"] = "location-sign-v1";
            boardData["rotation"] = Q(board.rotation);
            var eligible =
                board.gameObject.activeInHierarchy
                && ((Behaviour)ComponentAt(board, RendererCuller)).enabled
                && ((Behaviour)ComponentAt(board, CircleMapMask)).enabled
                && !board
                    .GetComponentsInChildren<Component>(true)
                    .Any(c => c == null || (c.GetType().FullName ?? "").StartsWith("Track.", StringComparison.Ordinal));
            boardData["eligible"] = eligible;
            var graph = Read(TypeNamed("Track.Graph"), "Shared");
            var patcher = Patchers().Single();
            var engine = EngineOf(patcher) ?? throw new InvalidOperationException("No engine");
            var (maskData, modifiers) = Mask(ComponentAt(board, CircleMapMask));
            var registeredMasks = modifiers.OfType<JObject>().Where(x => (bool?)x["registered"] == true).ToArray();
            boardData["eligible"] =
                eligible
                && registeredMasks.Length > 0
                && registeredMasks.Length == modifiers.Count
                && registeredMasks.All(x => (string?)x["descriptorType"] == CurveMaskDescriptor);
            var measurementErrors =
                referenceError == null ? new JArray() : new JArray("baseline reference: " + referenceError);
            var data = new JObject
            {
                ["label"] = label.Text,
                ["graphInstanceId"] = RuntimeHelpers.GetHashCode(graph),
                ["engineRuntimeId"] = RuntimeHelpers.GetHashCode(engine),
                ["measurementErrors"] = measurementErrors,
                ["referenceSource"] = referenceSource?.DeepClone(),
                ["origin"] = new JObject
                {
                    ["offset"] = V((Vector3)Value(Read(transformer, "_currentOffset"))),
                    ["gameZero"] = V(ConvertPosition("WorldToGame", Vector3.zero)),
                    ["boardMapToWorldRoundtrip"] = V(ConvertPosition("GameToWorld", p)),
                },
                ["board"] = boardData,
                ["marker"] = Marker(),
                ["culler"] = Culler(ComponentAt(board, RendererCuller)),
                ["mask"] = maskData,
                ["terrain"] = new JObject
                {
                    ["pendingInvalidationCount"] = FromObject(Read(terrain, "PendingInvalidationCount")),
                    ["idle"] = FromObject(Call(terrain, "IsTerrainWorkIdle")),
                },
            };
            data["loadedPacks"] = LoadedMods();
            data["saveContext"] = SaveContext();
            try
            {
                data["generatedTrees"] = SampleTrees();
            }
            catch (Exception ex)
            {
                measurementErrors.Add("generatedTrees: " + ex.GetBaseException().Message);
            }
            Emit("snapshot", data);
            status = label.Text + " recorded";
        }
        catch (Exception e)
        {
            if (ready && GuardStillValid())
                Emit(
                    "snapshot-error",
                    new JObject { ["label"] = label.Text, ["error"] = e.GetBaseException().ToString() }
                );
            status = "Snapshot failed: " + e.GetBaseException().Message;
        }
    }

    JArray SampleTrees()
    {
        if (baselinePoint is not { } baseline)
            throw new InvalidOperationException("Baseline point unavailable");
        var result = new JArray();
        foreach (var mapPoint in new[] { baseline, baseline + new Vector3(5, 0, 0) })
        {
            var point = ConvertPosition("GameToWorld", mapPoint);
            var matches = Terrain
                .activeTerrains.Where(t =>
                    t != null
                    && t.terrainData != null
                    && point.x >= t.transform.position.x
                    && point.z >= t.transform.position.z
                    && point.x < t.transform.position.x + t.terrainData.size.x
                    && point.z < t.transform.position.z + t.terrainData.size.z
                )
                .ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("Terrain match count=" + matches.Length);
            var terrainObject = matches[0];
            var mapTerrain = terrainObject.GetComponent(TypeNamed("Map.Runtime.MapTerrain"));
            var gpui = terrainObject.GetComponent(TypeNamed("Map.Runtime.RailroaderGPUITerrain"));
            if (mapTerrain == null || gpui == null || !ReferenceEquals(Read(mapTerrain, "terrain"), terrainObject))
                throw new InvalidOperationException("Terrain association mismatch");
            var generated = (TreeInstance[]?)Read(mapTerrain, "TreeInstances");
            var handoff = (TreeInstance[]?)Read(gpui, "TreeInstances");
            var loadedTrees = (TreeInstance[]?)Read(gpui, "_treeInstances");
            if (generated == null)
                throw new InvalidOperationException("TreeInstances missing");
            var rows = new List<string>();
            foreach (var tree in generated)
            {
                var world =
                    terrainObject.transform.position + Vector3.Scale(tree.position, terrainObject.terrainData.size);
                var delta = world - point;
                if (delta.x * delta.x + delta.z * delta.z > 400f)
                    continue;
                var mp = ConvertPosition("WorldToGame", world);
                rows.Add(
                    string.Join(
                        ",",
                        new[]
                        {
                            mp.x.ToString("R", CultureInfo.InvariantCulture),
                            mp.y.ToString("R", CultureInfo.InvariantCulture),
                            mp.z.ToString("R", CultureInfo.InvariantCulture),
                            tree.prototypeIndex.ToString(CultureInfo.CurrentCulture),
                            tree.widthScale.ToString("R", CultureInfo.InvariantCulture),
                            tree.heightScale.ToString("R", CultureInfo.InvariantCulture),
                            tree.rotation.ToString("R", CultureInfo.InvariantCulture),
                        }
                    )
                );
            }
            rows.Sort(StringComparer.Ordinal);
            string hash;
            using (var sha = SHA256.Create())
                hash = BitConverter
                    .ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", rows))))
                    .Replace("-", "");
            var relative = point - terrainObject.transform.position;
            var size = terrainObject.terrainData.size;
            var height = terrainObject.terrainData.GetInterpolatedHeight(relative.x / size.x, relative.z / size.z);
            var mapHeight = ConvertPosition(
                "WorldToGame",
                new Vector3(point.x, terrainObject.transform.position.y + height, point.z)
            ).y;
            result.Add(
                new JObject
                {
                    ["interpolatedMapHeight"] = mapHeight,
                    ["localRows"] = new JArray(rows),
                    ["mapPoint"] = V(mapPoint),
                    ["radius"] = 20,
                    ["terrainInstanceId"] = terrainObject.GetInstanceID(),
                    ["generatedCount"] = generated.Length,
                    ["localCount"] = rows.Count,
                    ["localSha256"] = hash,
                    ["handoffSame"] = ReferenceEquals(generated, handoff),
                    ["loadedSame"] = ReferenceEquals(handoff, loadedTrees),
                    ["isLoaded"] = (bool)Value(Read(gpui, "IsTreeInstancesLoaded")),
                    ["managerPresent"] = IsPresent(Read(gpui, "TreeManager")),
                }
            );
        }
        return result;
    }

    void Focus(string path)
    {
        try
        {
            Guard();
            if (!ready)
                throw new InvalidOperationException("Not ready");
            var target = One(path, FixtureScene);
            var cameraType = TypeNamed("CameraSelector");
            var selector = Read(cameraType, "shared");
            var identifier = cameraType.GetNestedType("CameraIdentifier", F);
            var point = ConvertPosition("WorldToGame", target.position);
            Call(selector, "JumpToPoint", point, Quaternion.identity, Enum.Parse(identifier, "Strategy"));
            Emit("camera-focus", new JObject { ["path"] = path, ["mapPosition"] = V(point) });
        }
        catch (Exception e)
        {
            if (ready && GuardStillValid())
                Emit("focus-error", new JObject { ["error"] = e.GetBaseException().Message });
            status = "Focus failed: " + e.GetBaseException().Message;
        }
    }

    void Replay()
    {
        try
        {
            Guard();
            if (!ready)
                throw new InvalidOperationException("Not ready");
            var matches = Patchers().Where(c => c != null).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("Patcher count=" + matches.Length);
            var p = matches[0];
            var engine = EngineOf(p) ?? throw new InvalidOperationException("No engine");
            Emit(
                "replay-start",
                new JObject
                {
                    ["patcherInstanceId"] = p.GetInstanceID(),
                    ["engineIdentity"] = RuntimeHelpers.GetHashCode(engine),
                }
            );
            Call(p, "ApplyScenePatchFiles");
            Emit("replay-end", new JObject { ["engineSame"] = ReferenceEquals(engine, EngineOf(p)) });
            status = "Replay callback completed";
        }
        catch (Exception e)
        {
            if (ready && GuardStillValid())
                Emit("replay-error", new JObject { ["error"] = e.GetBaseException().ToString() });
            status = "Replay failed: " + e.GetBaseException().Message;
        }
    }

    bool HomeValid()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            var ix = Enumerable
                .Range(0, args.Length)
                .Where(i => string.Equals(args[i], "-homedir", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return ix.Length == 1
                && ix[0] + 1 < args.Length
                && Same(args[ix[0] + 1], Home)
                && directory != null
                && Same(directory, Mod);
        }
        catch
        {
            return false;
        }
    }

    static object? Field(object? o, string name)
    {
        for (var t = Value(o).GetType(); t != null; t = t.BaseType)
        {
            var f = t.GetField(name, F | BindingFlags.DeclaredOnly);
            if (f != null)
                return f.GetValue(o);
        }
        return null;
    }

    static JObject Sphere(Vector3 position, float radius) =>
        new()
        {
            ["scenePosition"] = V(position),
            ["mapPosition"] = V(ConvertPosition("WorldToGame", position)),
            ["radius"] = radius,
        };

    static JObject GameCuller(Component c)
    {
        var type = c.GetType().FullName;
        var j = new JObject
        {
            ["path"] = PathOf(c.transform),
            ["type"] = type,
            ["authoredRadius"] = FromObject(Read(c, "radius")),
            ["activeSelf"] = c.gameObject.activeSelf,
            ["activeInHierarchy"] = c.gameObject.activeInHierarchy,
        };
        if (type == SimpleCuller)
        {
            var group = Field(c, "_cullingGroup") as CullingGroup;
            var spheres = Field(c, "_cullingSpheres") as BoundingSphere[];
            j["started"] = group != null;
            if (group != null)
            {
                j["groupEnabled"] = group.enabled;
                j["visible"] = group.IsVisible(0);
                var handler = group.onStateChanged;
                j["handler"] =
                    handler == null ? null : handler.Method.DeclaringType.FullName + "." + handler.Method.Name;
            }
            if (spheres != null && spheres.Length > 0)
                j["sphere"] = Sphere(spheres[0].position, spheres[0].radius);
            return j;
        }
        j["state"] = Text(Field(c, "_cullingState"));
        j["visibleDistanceBand"] = FromObject(Read(c, "visibleDistanceBand"));
        j["manager"] = Text(Field(c, "cullingManagerName"));
        var token = Field(c, "_cullingToken");
        j["tokenPresent"] = token != null;
        if (token != null && !(bool)Value(Read(token, "IsRemoved")))
        {
            var index = Convert.ToInt32(Read(token, "Index"), CultureInfo.CurrentCulture);
            var all = (BoundingSphere[]?)Read(Read(token, "Manager"), "_spheres");
            if (all != null && index >= 0 && index < all.Length)
                j["sphere"] = Sphere(all[index].position, all[index].radius);
        }
        if (type == RendererCuller)
        {
            var list = Field(c, "_cullRenderers") as Renderer[];
            j["renderers"] =
                list == null
                    ? null
                    : new JArray(
                        list.Where(r => r != null)
                            .Select(r => new JObject { ["path"] = PathOf(r.transform), ["enabled"] = r.enabled })
                    );
        }
        else
        {
            j["mode"] = Text(Field(c, "cullingMode"));
            j["listed"] = new JArray(
                Listed(c).Select(g => new JObject { ["path"] = PathOf(g.transform), ["activeSelf"] = g.activeSelf })
            );
        }
        return j;
    }

    static IEnumerable<GameObject> Listed(Component culler) =>
        ((IEnumerable)Value(Read(culler, "gameObjects"))).Cast<GameObject>().Where(g => g != null);

    string? PadMarkerId()
    {
        var id = cullingPadMarkerId.Trim();
        return id.Length == 0 ? null : id;
    }

    Transform CullingTarget(string? padMarkerId) =>
        padMarkerId == null ? One(cullingPath) : OneCrossbuck(cullingPath, padMarkerId);

    void CullingReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var padMarkerId = PadMarkerId();
            var root = CullingTarget(padMarkerId);
            var data = new JObject
            {
                ["evidenceKind"] = "culling-readout",
                ["schemaVersion"] = 1,
                ["label"] = cullingLabel,
                ["padMarkerId"] = padMarkerId,
                ["sequence"] = ++cullingSequence,
                ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["frame"] = Time.frameCount,
                ["gameVersion"] = Application.version,
                ["group"] = Placement(root),
            };
            data["patcherAssemblySha256"] = HashFile(PatcherAssembly);
            var camera = Camera.main;
            if (camera != null)
            {
                data["camera"] = new JObject
                {
                    ["mapPosition"] = V(ConvertPosition("WorldToGame", camera.transform.position)),
                    ["rotation"] = Q(camera.transform.rotation),
                    ["distanceToGroup"] = (camera.transform.position - root.position).magnitude,
                };
            }
            var cullers = new JArray(
                root.GetComponentsInChildren<Component>(true)
                    .Where(c => c != null && c.GetType().FullName is SimpleCuller or RendererCuller or GameObjectCuller)
                    .Select(GameCuller)
            );
            data["cullers"] = cullers;
            var controller =
                TypeNamed("RailroaderScenePatcher.Families.GroupWorld").GetField("culling", F)?.GetValue(null)
                as PartCullingController;
            var own = new JArray();
            var owners = new List<Transform>();
            if (controller != null)
            {
                foreach (var region in controller.Regions(root.gameObject))
                {
                    var owner = region.Owner as GameObject;
                    var centre = region.Centre;
                    if (owner != null)
                        owners.Add(owner.transform);
                    own.Add(
                        new JObject
                        {
                            ["id"] = region.Id,
                            ["owner"] = owner == null ? null : PathOf(owner.transform),
                            ["mapCenter"] = centre == null ? null : new JArray(centre.Cast<double>()),
                            ["radius"] = region.Radius,
                            ["pending"] = region.Pending,
                            ["shows"] = region.Shows,
                            ["ownerMapPosition"] =
                                owner == null ? null : V(ConvertPosition("WorldToGame", owner.transform.position)),
                            ["ownerActiveSelf"] = owner == null ? null : owner.activeSelf,
                            ["ownerActiveInHierarchy"] = owner == null ? null : owner.activeInHierarchy,
                            ["ownerRenderers"] =
                                owner == null
                                    ? null
                                    : new JArray(
                                        owner
                                            .GetComponentsInChildren<Renderer>(true)
                                            .Select(r => new JObject
                                            {
                                                ["path"] = PathOf(r.transform),
                                                ["enabled"] = r.enabled,
                                            })
                                    ),
                        }
                    );
                }
            }
            data["ownSpheres"] = own;
            data["controllerPresent"] = controller != null;
            data["gameObjectCullers"] = new JArray(
                Resources
                    .FindObjectsOfTypeAll<Component>()
                    .Where(c =>
                        c != null
                        && c.GetType().FullName == GameObjectCuller
                        && c.gameObject.scene.IsValid()
                        && c.gameObject.scene.isLoaded
                    )
                    .Select(c => new JObject
                    {
                        ["scene"] = c.gameObject.scene.name,
                        ["path"] = PathOf(c.transform),
                        ["listedPaths"] = new JArray(Listed(c).Select(g => PathOf(g.transform))),
                    })
            );
            if (controller != null)
            {
                data["handedOver"] = new JArray(
                    ((IEnumerable)Value(Call(controller, "HandedOver")))
                        .Cast<object>()
                        .Select(item => new JObject
                        {
                            ["path"] = Read(item, "Item1") is GameObject g && g != null ? PathOf(g.transform) : null,
                            ["culler"] = Read(item, "Item2") is Component k && k != null ? PathOf(k.transform) : null,
                            ["shows"] = FromObject(Read(item, "Item3")),
                        })
                );
            }
            var activity = new JArray();
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Take(600))
            {
                var desired = controller == null ? null : Call(controller, "Desired", t.gameObject);
                var row = new JObject
                {
                    ["path"] = PathOf(t),
                    ["activeSelf"] = t.gameObject.activeSelf,
                    ["activeInHierarchy"] = t.gameObject.activeInHierarchy,
                    ["desired"] = desired == null ? null : JToken.FromObject(desired),
                };
                if (owners.Any(o => o != t && o.IsChildOf(t)))
                {
                    row["components"] = new JArray(
                        t.GetComponents<Component>()
                            .Where(c => c != null && c is not Transform)
                            .Select(c => new JObject
                            {
                                ["type"] = c.GetType().FullName,
                                ["enabled"] = c.GetType().GetProperty("enabled")?.GetValue(c, null) as bool?,
                            })
                    );
                }
                activity.Add(row);
            }
            data["activity"] = activity;
            var path = Path.Combine(Folder, "Evidence", "culling", "readout.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, data.ToString(Formatting.None) + "\n");
            cullingStatus =
                "Readout " + cullingSequence + " written: " + cullers.Count + " cullers, " + own.Count + " own spheres";
        }
        catch (Exception e)
        {
            cullingStatus = "Readout failed: " + e.GetBaseException().Message;
        }
    }

    void ColliderReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var padMarkerId = PadMarkerId();
            var root = CullingTarget(padMarkerId);
            var colliders = root.GetComponentsInChildren<Collider>(true).Where(c => c != null).ToArray();
            var common = new JObject
            {
                ["evidenceKind"] = "collider-readout",
                ["schemaVersion"] = 1,
                ["label"] = cullingLabel,
                ["padMarkerId"] = padMarkerId,
                ["sequence"] = ++colliderSequence,
                ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["frame"] = Time.frameCount,
                ["gameVersion"] = Application.version,
                ["group"] = Placement(root),
                ["count"] = colliders.Length,
            };
            common["patcherAssemblySha256"] = HashFile(PatcherAssembly);
            var path = Path.Combine(Folder, "Evidence", "culling", "colliders.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            if (colliders.Length == 0)
            {
                var row = new JObject(common) { ["event"] = "no-colliders" };
                lines.Add(row.ToString(Formatting.None));
            }
            for (var i = 0; i < colliders.Length; i++)
            {
                var c = colliders[i];
                var body = c.attachedRigidbody;
                var row = new JObject(common);
                row["event"] = "collider";
                row["index"] = i;
                row["path"] = PathOf(c.transform);
                row["type"] = c.GetType().FullName;
                row["enabled"] = c.enabled;
                row["isTrigger"] = c.isTrigger;
                row["activeSelf"] = c.gameObject.activeSelf;
                row["activeInHierarchy"] = c.gameObject.activeInHierarchy;
                row["rigidbody"] =
                    body == null
                        ? null
                        : new JObject
                        {
                            ["path"] = PathOf(body.transform),
                            ["instanceId"] = body.GetInstanceID(),
                            ["isKinematic"] = body.isKinematic,
                        };
                row["bounds"] = new JObject { ["center"] = V(c.bounds.center), ["size"] = V(c.bounds.size) };
                lines.Add(row.ToString(Formatting.None));
            }
            File.AppendAllLines(path, lines);
            cullingStatus = "Collider readout " + colliderSequence + " written: " + colliders.Length + " colliders";
        }
        catch (Exception e)
        {
            cullingStatus = "Collider readout failed: " + e.GetBaseException().Message;
        }
    }

    void SpanReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var root = CullingTarget(PadMarkerId());
            var controllerType = TypeNamed("Track.Crossings.GradeCrossingController");
            var controllers = root.GetComponentsInChildren(controllerType, true).Where(c => c != null).ToArray();
            if (controllers.Length != 1)
                throw new InvalidOperationException("Crossing controller count=" + controllers.Length);
            var controller = controllers[0];
            var graph = Read(TypeNamed("Track.Graph"), "Shared")
                ?? throw new InvalidOperationException("No track graph");
            var common = new JObject
            {
                ["evidenceKind"] = "crossing-span-readout",
                ["schemaVersion"] = 1,
                ["label"] = cullingLabel,
                ["sequence"] = ++spanSequence,
                ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["frame"] = Time.frameCount,
                ["gameVersion"] = Application.version,
                ["mapId"] = ActiveMap(),
                ["controller"] = PathOf(controller.transform),
                ["controllerInstanceId"] = controller.GetInstanceID(),
            };
            common["patcherAssemblySha256"] = HashFile(PatcherAssembly);
            var lines = new List<string>();
            var circuit = 0;
            var count = 0;
            var changed = 0;
            foreach (var set in (IEnumerable)Value(Read(controller, "circuitSets")))
            {
                foreach (var role in SpanRoles)
                {
                    var row = new JObject(common);
                    row["event"] = "span";
                    row["circuit"] = circuit;
                    row["role"] = role;
                    var span = Field(set, role) as Component;
                    if (span == null)
                    {
                        row["missing"] = true;
                        lines.Add(row.ToString(Formatting.None));
                        continue;
                    }
                    try
                    {
                        Span(row, span, graph);
                    }
                    catch (Exception e)
                    {
                        row["error"] = e.GetBaseException().ToString();
                    }
                    if ((bool?)row["unchanged"] == false)
                        changed++;
                    lines.Add(row.ToString(Formatting.None));
                    count++;
                }
                circuit++;
            }
            if (lines.Count == 0)
            {
                var row = new JObject(common) { ["event"] = "no-circuits" };
                lines.Add(row.ToString(Formatting.None));
            }
            var path = Path.Combine(Folder, "Evidence", "crossing", "spans.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllLines(path, lines);
            cullingStatus =
                "Span readout "
                + spanSequence
                + " written: "
                + count
                + " spans in "
                + circuit
                + " circuits"
                + (changed == 0 ? "" : ", " + changed + " CHANGED");
        }
        catch (Exception e)
        {
            cullingStatus = "Span readout failed: " + e.GetBaseException().Message;
        }
    }

    static void Span(JObject row, Component span, object graph)
    {
        var cachedPoints = (IList?)Field(span, "_cachedPoints");
        var cachedSegments = (IList?)Field(span, "_cachedSegments");
        var storedLower = Field(span, "_lower");
        var storedUpper = Field(span, "_upper");
        var before = SpanState(span);
        var points = (IList)Value(cachedPoints);
        var segments = (IList)Value(cachedSegments);
        row["id"] = Text(Field(span, "id"));
        row["path"] = PathOf(span.transform);
        row["instanceId"] = span.GetInstanceID();
        row["isValid"] = FromObject(Read(span, "IsValid"));
        var lower = Read(span, "lower");
        var upper = Read(span, "upper");
        row["lower"] = End(storedLower, lower);
        row["upper"] = End(storedUpper, upper);
        row["cachedRoute"] =
            points.Count == 0
                ? new JObject { ["present"] = false }
                : new JObject
                {
                    ["present"] = true,
                    ["length"] = FromObject(Field(span, "_length")),
                    ["pointCount"] = points.Count,
                    ["segments"] = Segments(segments.Cast<object?>()),
                };
        if (lower != null && upper != null && Field(lower, "segment") != null && Field(upper, "segment") != null)
        {
            var output = new List<Vector3>();
            var listType = typeof(List<>).MakeGenericType(TypeNamed("Track.TrackSegment"));
            var routeSegments = (IList)Activator.CreateInstance(listType);
            var find = TypeNamed("Track.Search.RouteSearchPoints")
                .GetMethods(F)
                .Single(m => m.Name == "FindPoints" && m.GetParameters().Length == 7);
            find.Invoke(
                null,
                [graph, Call(lower, "Clamped"), Call(upper, "Clamped"), 10f, span.name, output, routeSegments]
            );
            var length = 0f;
            for (var i = 0; i < output.Count - 1; i++)
                length += Vector3.Distance(output[i], output[i + 1]);
            row["currentRoute"] = new JObject
            {
                ["length"] = length,
                ["pointCount"] = output.Count,
                ["noRoute"] = output.Count == 0,
                ["segments"] = Segments(routeSegments.Cast<object?>()),
            };
        }
        else
        {
            row["currentRoute"] = new JObject { ["unresolved"] = true };
        }
        var after = SpanState(span);
        row["unchanged"] =
            before == after && Equals(storedLower, Field(span, "_lower")) && Equals(storedUpper, Field(span, "_upper"));
    }

    static JObject End(object? stored, object? resolved)
    {
        var j = new JObject
        {
            ["segmentId"] = Text(Field(stored, "segmentId")),
            ["end"] = Text(Field(stored, "end")),
            ["distance"] = FromObject(Field(stored, "distance")),
            ["resolved"] = resolved != null,
        };
        var segment = resolved == null ? null : Field(resolved, "segment");
        if (segment == null)
            return j;
        j["segmentLength"] = FromObject(Call(segment, "GetLength"));
        j["isValid"] = FromObject(Read(resolved, "IsValid"));
        try
        {
            j["position"] = Position((Vector3)Value(CallDefaults(resolved, "GetPosition")));
        }
        catch (Exception e)
        {
            j["positionError"] = e.GetBaseException().Message;
        }
        var clamped = Call(resolved, "Clamped");
        j["clampedDistance"] = FromObject(Field(clamped, "distance"));
        try
        {
            j["clampedPosition"] = Position((Vector3)Value(CallDefaults(clamped, "GetPosition")));
        }
        catch (Exception e)
        {
            j["clampedPositionError"] = e.GetBaseException().Message;
        }
        return j;
    }

    static JObject Position(Vector3 map) =>
        new() { ["mapPosition"] = V(map), ["scenePosition"] = V(ConvertPosition("GameToWorld", map)) };

    static JArray Segments(IEnumerable<object?> segments) =>
        new(
            segments.Select(s =>
                s == null
                    ? (JToken)JValue.CreateNull()
                    : new JObject { ["id"] = Text(Field(s, "id")), ["length"] = FromObject(Call(s, "GetLength")) }
            )
        );

    static string SpanState(Component span)
    {
        var points = (IList)Value(Field(span, "_cachedPoints"));
        var segments = (IList?)Field(span, "_cachedSegments");
        var culture = CultureInfo.CurrentCulture;
        return points.Count
            + "|"
            + string.Join(
                ",",
                points
                    .Cast<Vector3>()
                    .Select(p =>
                        p.x.ToString("R", culture) + ";" + p.y.ToString("R", culture) + ";" + p.z.ToString("R", culture)
                    )
            )
            + "|"
            + string.Join(",", Items(segments).Select(s => s == null ? "null" : Text(Field(s, "id"))))
            + "|"
            + Convert.ToSingle(Field(span, "_length"), culture).ToString("R", culture);
    }

    static IEnumerable<object?> Items(IList? source) =>
        source?.Cast<object?>() ?? throw new ArgumentNullException(nameof(source));

    static object? CallDefaults(object? o, string name)
    {
        var owner = Value(o);
        var methods = owner
            .GetType()
            .GetMethods(F)
            .Where(m => m.Name == name && m.GetParameters().All(p => p.HasDefaultValue))
            .ToArray();
        if (methods.Length != 1)
            throw new MissingMethodException(name);
        return methods[0]
            .Invoke(
                owner,
                methods[0]
                    .GetParameters()
                    .Select(p =>
                        p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, p.DefaultValue) : p.DefaultValue
                    )
                    .ToArray()
            );
    }

    void PointerReadout()
    {
        try
        {
            var system = EventSystem.current;
            if (system == null)
                throw new InvalidOperationException("No event system");
            var pointer = new PointerEventData(system) { position = Input.mousePosition };
            var hits = new List<RaycastResult>();
            system.RaycastAll(pointer, hits);
            var hovered = hits.Where(h => h.gameObject != null).Select(h => h.gameObject).FirstOrDefault();
            var selected = system.currentSelectedGameObject;
            var data = new JObject
            {
                ["evidenceKind"] = "pointer-readout",
                ["schemaVersion"] = 1,
                ["label"] = cullingLabel,
                ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["frame"] = Time.frameCount,
                ["mouse"] = new JArray(Input.mousePosition.x, Input.mousePosition.y),
                ["screen"] = new JArray(Screen.width, Screen.height),
                ["hovered"] = hovered == null ? null : PathOf(hovered.transform),
                ["selected"] = selected == null ? null : PathOf(selected.transform),
            };
            data["hits"] = new JArray(
                hits.Where(h => h.gameObject != null)
                    .Select(h =>
                    {
                        var hit = h.gameObject;
                        var rect = hit.transform as RectTransform;
                        var clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                        var module = h.module;
                        return new JObject
                        {
                            ["path"] = PathOf(hit.transform),
                            ["layer"] = LayerMask.LayerToName(hit.layer),
                            ["module"] = module == null ? null : module.GetType().FullName,
                            ["depth"] = h.depth,
                            ["sortingOrder"] = h.sortingOrder,
                            ["rect"] =
                                rect == null
                                    ? null
                                    : new JArray(rect.rect.x, rect.rect.y, rect.rect.width, rect.rect.height),
                            ["clickHandler"] =
                                clickHandler == null
                                    ? null
                                    : PathOf(clickHandler.transform)
                                        + " ["
                                        + string.Join(
                                            ",",
                                            clickHandler
                                                .GetComponents<IPointerClickHandler>()
                                                .Select(c => c.GetType().FullName)
                                        )
                                        + "]",
                            ["selectables"] = new JArray(
                                hit.GetComponentsInParent<Selectable>(true)
                                    .Select(c => new JObject
                                    {
                                        ["path"] = PathOf(c.transform),
                                        ["type"] = c.GetType().FullName,
                                        ["enabled"] = c.enabled,
                                        ["activeAndEnabled"] = c.isActiveAndEnabled,
                                        ["interactable"] = c.interactable,
                                        ["interactableInHierarchy"] = c.IsInteractable(),
                                    })
                            ),
                            ["canvasGroups"] = new JArray(
                                hit.GetComponentsInParent<CanvasGroup>(true)
                                    .Where(g => !g.interactable || !g.blocksRaycasts || g.ignoreParentGroups)
                                    .Select(g => new JObject
                                    {
                                        ["path"] = PathOf(g.transform),
                                        ["interactable"] = g.interactable,
                                        ["blocksRaycasts"] = g.blocksRaycasts,
                                        ["ignoreParentGroups"] = g.ignoreParentGroups,
                                    })
                            ),
                        };
                    })
            );
            var path = Path.Combine(Folder, "Evidence", "culling", "pointer.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, data.ToString(Formatting.None) + "\n");
            cullingStatus =
                "Pointer readout written: "
                + hits.Count
                + " hits"
                + (hits.Count == 0 ? "" : ", top " + hits[0].gameObject.name);
        }
        catch (Exception e)
        {
            cullingStatus = "Pointer readout failed: " + e.GetBaseException().Message;
        }
    }

    static JToken Attempt(Func<JToken> read)
    {
        try
        {
            return read();
        }
        catch (Exception e)
        {
            return new JValue("error: " + e.GetBaseException().Message);
        }
    }

    static bool Primitive(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);

    static JToken Shallow(object? o)
    {
        if (o == null)
            return JValue.CreateNull();
        if (o is UnityEngine.Object u)
            return u == null ? JValue.CreateNull() : new JValue(u.name);
        var t = o.GetType();
        if (Primitive(t))
            return JToken.FromObject(o);
        var fields = new JObject();
        foreach (var f in t.GetFields(F).Take(40))
        {
            var v = f.GetValue(o);
            fields[f.Name] =
                v == null ? JValue.CreateNull()
                : Primitive(v.GetType()) ? JToken.FromObject(v)
                : new JValue("<" + v.GetType().Name + ">");
        }
        return new JObject
        {
            ["type"] = t.FullName,
            ["text"] = o.ToString(),
            ["fields"] = fields,
        };
    }

    static JToken Member(object o, string name) => Attempt(() => Shallow(Read(o, name)));

    static JToken KeyValueFor(Component from, string? key)
    {
        if (key == null || key.Length == 0)
            return JValue.CreateNull();
        var kvo = from.GetComponentInParent(TypeNamed("KeyValue.Runtime.KeyValueObject"));
        if (kvo == null)
            return new JObject { ["key"] = key, ["found"] = false };
        var indexer = kvo.GetType()
            .GetProperties(F)
            .FirstOrDefault(p =>
                p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(string)
            )
            ?? throw new MissingMemberException("KeyValueObject string indexer");
        var value = indexer.GetValue(kvo, [key]);
        return new JObject
        {
            ["key"] = key,
            ["found"] = true,
            ["object"] = PathOf(kvo.transform),
            ["valueType"] = value?.GetType().FullName,
            ["text"] = value?.ToString(),
            ["boolValue"] = Attempt(() => Shallow(Read(value, "BoolValue"))),
        };
    }

    static JObject ObjectRow(Transform t)
    {
        var row = new JObject
        {
            ["path"] = PathOf(t),
            ["instanceId"] = t.gameObject.GetInstanceID(),
            ["worldPosition"] = V(t.position),
            ["localPosition"] = V(t.localPosition),
            ["localRotationEuler"] = V(t.localEulerAngles),
            ["activeSelf"] = t.gameObject.activeSelf,
            ["activeInHierarchy"] = t.gameObject.activeInHierarchy,
        };
        var components = new JArray();
        foreach (var c in t.GetComponents<Component>())
        {
            if (c == null)
            {
                components.Add(new JObject { ["type"] = "<missing script>" });
                continue;
            }
            var type = c.GetType().FullName;
            var entry = new JObject { ["type"] = type };
            if (c is Behaviour behaviour)
            {
                entry["enabled"] = behaviour.enabled;
                entry["isActiveAndEnabled"] = behaviour.isActiveAndEnabled;
            }
            else if (c.GetType().GetProperty("enabled")?.GetValue(c, null) is bool plainEnabled)
            {
                entry["enabled"] = plainEnabled;
            }
            if (type == "RollingStock.Controls.KeyValueBoolAnimator")
            {
                entry["key"] = Member(c, "key");
                entry["speed"] = Member(c, "speed");
                entry["invert"] = Member(c, "invert");
                entry["animationClip"] = Member(c, "animationClip");
                entry["nearestKeyValue"] = Attempt(() => KeyValueFor(c, Text(Read(c, "key"))));
            }
            if (type == "RollingStock.CarContentSwapper")
            {
                entry["loadingBoolKey"] = Member(c, "loadingBoolKey");
                entry["maximumSpeedInMph"] = Member(c, "maximumSpeedInMph");
                entry["carTypeFilter"] = Member(c, "carTypeFilter");
                entry["outputContent"] = Member(c, "outputContent");
                entry["rootKeyValue"] = Attempt(() => KeyValueFor(c, Text(Read(c, "loadingBoolKey"))));
            }
            components.Add(entry);
        }
        row["components"] = components;
        return row;
    }

    static JObject ClockValues() =>
        new()
        {
            ["timeScale"] = Time.timeScale,
            ["time"] = Time.time,
            ["frame"] = Time.frameCount,
            ["timeMultiplier"] = Attempt(() => FromObject(Read(TypeNamed("Game.TimeWeather"), "TimeMultiplier"))),
            ["now"] = Attempt(() =>
            {
                var now = Value(Read(TypeNamed("Game.TimeWeather"), "Now"));
                return new JObject
                {
                    ["text"] = now.ToString(),
                    ["hours"] = Attempt(() => FromObject(Read(now, "Hours"))),
                    ["totalHours"] = Attempt(() => FromObject(Read(now, "TotalHours"))),
                };
            }),
        };

    JObject AnimationHeader(string readout) =>
        new()
        {
            ["evidenceKind"] = "animation-readout",
            ["readout"] = readout,
            ["schemaVersion"] = 1,
            ["label"] = animationLabel,
            ["sequence"] = ++animationSequence,
            ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["frame"] = Time.frameCount,
            ["gameVersion"] = Application.version,
        };

    static void AppendAnimation(string directory, JObject data)
    {
        var path = Path.Combine(directory, "Evidence", "animation", "readout.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.AppendAllText(path, data.ToString(Formatting.None) + "\n");
    }

    void ObjectReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var paths = animationPaths.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (paths.Length == 0)
                throw new InvalidOperationException("No object path");
            var objects = new JArray();
            foreach (var path in paths)
            {
                try
                {
                    objects.Add(ObjectRow(One(path)));
                }
                catch (Exception e)
                {
                    objects.Add(new JObject { ["path"] = path, ["error"] = e.GetBaseException().Message });
                }
            }
            var data = AnimationHeader("object");
            data["time"] = ClockValues();
            data["objects"] = objects;
            AppendAnimation(Folder, data);
            animationStatus = "Object readout " + animationSequence + " written: " + objects.Count + " paths";
        }
        catch (Exception e)
        {
            animationStatus = "Object readout failed: " + e.GetBaseException().Message;
        }
    }

    void TimeReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var data = AnimationHeader("time");
            data["time"] = ClockValues();
            AppendAnimation(Folder, data);
            animationStatus = "Time readout " + animationSequence + " written";
        }
        catch (Exception e)
        {
            animationStatus = "Time readout failed: " + e.GetBaseException().Message;
        }
    }

    void PropReadout()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var id = animationPropId.Trim();
            if (id.Length == 0)
                throw new InvalidOperationException("No prop ID");
            var all = Resources
                .FindObjectsOfTypeAll(TypeNamed("Helpers.PropInstance"))
                .OfType<Component>()
                .Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded)
                .ToArray();
            var matches = all.Where(c => Text(Read(c, "identifier")) == id || c.gameObject.name == id).ToArray();
            if (matches.Length != 1)
            {
                throw new InvalidOperationException(
                    "Prop "
                        + id
                        + " match count="
                        + matches.Length
                        + " of "
                        + all.Length
                        + " loaded prop instances; identifier / name: "
                        + string.Join(
                            ", ",
                            all.Select(c => Text(Read(c, "identifier")) + " / " + c.gameObject.name).Distinct().Take(20)
                        )
                );
            }
            var prop = matches[0];
            var transforms = prop.transform.GetComponentsInChildren<Transform>(true);
            var rows = new JArray();
            foreach (var t in transforms.Take(400))
                rows.Add(ObjectRow(t));
            var data = AnimationHeader("prop");
            data["time"] = ClockValues();
            var identifier = Text(Read(prop, "identifier"));
            data["prop"] = new JObject
            {
                ["id"] = id,
                ["matchedBy"] = identifier == id ? "identifier" : "gameObject.name",
                ["identifier"] = identifier,
                ["instanceId"] = prop.GetInstanceID(),
                ["path"] = PathOf(prop.transform),
                ["transformCount"] = transforms.Length,
                ["rowsWritten"] = Math.Min(transforms.Length, 400),
            };
            data["hierarchy"] = rows;
            AppendAnimation(Folder, data);
            animationStatus = "Prop readout " + animationSequence + " written: " + rows.Count + " transforms";
        }
        catch (Exception e)
        {
            animationStatus = "Prop readout failed: " + e.GetBaseException().Message;
        }
    }

    static string BuildCommit()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BuildCommit");
            if (s == null)
                return "unknown";
            using var r = new StreamReader(s);
            return r.ReadToEnd().Trim();
        }
        catch
        {
            return "unknown";
        }
    }

    static Transform? TransformOf(object handle)
    {
        var c = handle as Component;
        if (c != null)
            return c.transform;
        var g = handle as GameObject;
        return g != null ? g.transform : null;
    }

    static JObject InventoryRow(object handle, Transform t)
    {
        var go = t.gameObject;
        var components = new JArray();
        var parents = new JArray();
        foreach (var c in go.GetComponents<Component>())
            components.Add(new JValue(c == null ? "<missing script>" : c.GetType().FullName));
        for (var p = t.parent; p != null; p = p.parent)
            parents.Add(new JValue(p.name));
        return new JObject
        {
            ["path"] = PathOf(t),
            ["scene"] = go.scene.name,
            ["name"] = go.name,
            ["active"] = go.activeInHierarchy,
            ["activeSelf"] = go.activeSelf,
            ["components"] = components,
            ["parentChain"] = parents,
            ["root"] = t.root.name,
            ["worldPosition"] = V(t.position),
            ["handleType"] = handle.GetType().FullName,
        };
    }

    void InventoryDump()
    {
        try
        {
            if (!HomeValid())
                throw new InvalidOperationException("Unexpected home or observer mod");
            var nativeType = TypeNamed("RailroaderScenePatcher.Session.NativeInventory");
            var sceneObjectsType = TypeNamed("RailroaderScenePatcher.Families.NativeSceneObjects");
            var patchers = Patchers().Where(c => c != null).ToArray();
            var inventory = patchers.Length == 1 ? Read(patchers[0], "inventory") as SceneInventory : null;
            var source = "live";
            if (inventory == null)
            {
                source = "fresh";
                const BindingFlags constructorFlags =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var constructor = nativeType.GetConstructors(constructorFlags).Single();
                var native = (IInspectionScene)constructor.Invoke(new object?[constructor.GetParameters().Length]);
                inventory = new SceneInventory(native);
                inventory.Refresh();
            }
            var stale = inventory.IsStale;
            var mapId = string.Join(",", ((IEnumerable)Value(Read(inventory, "maps"))).Cast<object>().Select(Text));
            var entries = inventory.Entries.ToArray();
            var rows = new List<JObject>();
            var listed = new HashSet<object>();
            foreach (var entry in entries)
            {
                var handle = entry.Handle;
                var t = TransformOf(handle);
                listed.Add(handle);
                if (t == null)
                {
                    rows.Add(
                        new JObject
                        {
                            ["evidenceKind"] = "inventory-row",
                            ["listed"] = true,
                            ["error"] = "handle has no transform",
                            ["handleType"] = handle.GetType().FullName,
                        }
                    );
                    continue;
                }
                var identity = entry.Identity;
                var row = InventoryRow(handle, t);
                row["evidenceKind"] = "inventory-row";
                row["listed"] = true;
                row["reason"] = entry.InspectionOnly;
                row["path"] = identity.Path;
                row["scene"] = identity.Scene;
                row["name"] = entry.DisplayName;
                row["patcherActive"] = entry.Active;
                row["family"] = entry.Family;
                row["category"] = entry.CategoryName;
                row["kind"] = entry.Kind is { } kind ? SceneObjectKinds.Name(kind) : null;
                row["structure"] = identity.Structure;
                row["place"] = null;
                var mapPosition = new JArray();
                foreach (var v in entry.Position)
                    mapPosition.Add(v);
                row["mapPosition"] = mapPosition;
                rows.Add(row);
            }
            var keptOut = 0;
            var keptOutRows = new List<JObject>();
            var candidates = Resources
                .FindObjectsOfTypeAll<MonoBehaviour>()
                .Cast<Component>()
                .Concat(((IEnumerable)Value(Call(sceneObjectsType, "ListedTransforms"))).Cast<Component>());
            foreach (var c in candidates)
            {
                if (c == null || !c.gameObject.scene.IsValid() || !c.gameObject.scene.isLoaded)
                    continue;
                if (listed.Contains(c) || listed.Contains(c.gameObject))
                    continue;
                string? family = null;
                string reason;
                try
                {
                    family = (string?)Call(sceneObjectsType, "FamilyOf", c);
                    reason =
                        family == null
                            ? "no family rule"
                            : "family set but not listed (owned-object filter or stale list)";
                }
                catch (Exception e)
                {
                    reason = "family read failed: " + e.GetBaseException().Message;
                }
                var row = InventoryRow(c, c.transform);
                row["evidenceKind"] = "inventory-row";
                row["listed"] = false;
                row["reason"] = reason;
                row["candidateFamily"] = family;
                row["family"] = null;
                row["category"] = null;
                row["kind"] = null;
                row["place"] = null;
                row["candidateType"] = c.GetType().FullName;
                row["sceneRootListed"] = Call(sceneObjectsType, "InScope", c.gameObject, false) is true;
                keptOutRows.Add(row);
                keptOut++;
            }
            var header = new JObject
            {
                ["evidenceKind"] = "inventory-dump",
                ["schemaVersion"] = 1,
                ["sequence"] = ++inventorySequence,
                ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["frame"] = Time.frameCount,
                ["gameVersion"] = Application.version,
                ["buildCommit"] = BuildCommit(),
                ["mapId"] = mapId,
                ["inventorySource"] = source,
                ["inventoryStale"] = stale,
                ["listedCount"] = entries.Length,
                ["keptOutCount"] = keptOut,
            };
            var path = Path.Combine(Folder, "Evidence", "inventory", "inventory.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string> { header.ToString(Formatting.None) };
            foreach (var r in rows.Concat(keptOutRows))
            {
                r["sequence"] = inventorySequence;
                lines.Add(r.ToString(Formatting.None));
            }
            File.AppendAllLines(path, lines);
            inventoryStatus =
                "Inventory dump "
                + inventorySequence
                + " written: "
                + entries.Length
                + " listed, "
                + keptOut
                + " kept out ("
                + source
                + (stale ? ", stale" : "")
                + ")";
        }
        catch (Exception e)
        {
            inventoryStatus = "Inventory dump failed: " + e.GetBaseException().Message;
        }
    }

    void OnGUI()
    {
        if (!windowsShown)
            return;
        if (loaded && HomeValid())
        {
            cullingWindow = GUI.Window(
                0x4933394E,
                cullingWindow,
                id =>
                {
                    GUILayout.Label(cullingStatus);
                    GUILayout.Label("Group path");
                    cullingPath = GUILayout.TextField(cullingPath);
                    GUILayout.Label("Pad marker ID (crossbucks that share a path)");
                    cullingPadMarkerId = GUILayout.TextField(cullingPadMarkerId);
                    GUILayout.Label("Label");
                    cullingLabel = GUILayout.TextField(cullingLabel);
                    if (GUILayout.Button("Culling readout"))
                        CullingReadout();
                    if (GUILayout.Button("Collider readout"))
                        ColliderReadout();
                    if (GUILayout.Button("Crossing span readout"))
                        SpanReadout();
                    GUI.DragWindow(new Rect(0, 0, 10000, 20));
                },
                "Culling readout"
            );
        }
        if (loaded && HomeValid())
        {
            animationWindow = GUI.Window(
                0x49333950,
                animationWindow,
                id =>
                {
                    GUILayout.Label(animationStatus);
                    GUILayout.Label("Object paths (separate with ;)");
                    animationPaths = GUILayout.TextField(animationPaths);
                    GUILayout.Label("Prop ID");
                    animationPropId = GUILayout.TextField(animationPropId);
                    GUILayout.Label("Label");
                    animationLabel = GUILayout.TextField(animationLabel);
                    if (GUILayout.Button("Object readout"))
                        ObjectReadout();
                    if (GUILayout.Button("Time readout"))
                        TimeReadout();
                    if (GUILayout.Button("Prop readout"))
                        PropReadout();
                    GUI.DragWindow(new Rect(0, 0, 10000, 20));
                },
                "Animation readout"
            );
        }
        if (loaded && HomeValid())
        {
            inventoryWindow = GUI.Window(
                0x49333951,
                inventoryWindow,
                id =>
                {
                    GUILayout.Label(inventoryStatus);
                    if (GUILayout.Button("Inventory dump"))
                        InventoryDump();
                    GUI.DragWindow(new Rect(0, 0, 10000, 20));
                },
                "Inventory dump"
            );
        }
        if (!ready)
            return;
        window = GUI.Window(
            0x4933394F,
            window,
            id =>
            {
                GUILayout.Label(status);
                if (GUILayout.Button("Focus board"))
                    Focus(BoardPath);
                if (GUILayout.Button("Focus T-47"))
                    Focus(MilePostPath);
                if (!File.Exists(Path.Combine(Folder, "Baseline.json")) && GUILayout.Button("Snapshot baseline"))
                    Snapshot(SnapshotLabel.Baseline);
                if (GUILayout.Button("Snapshot after"))
                    Snapshot(SnapshotLabel.After);
                if (GUILayout.Button("Snapshot restoration"))
                    Snapshot(SnapshotLabel.Restoration);
                if (GUILayout.Button("Replay application callback once"))
                    Replay();
                GUI.DragWindow(new Rect(0, 0, 10000, 20));
            },
            "Focus, snapshot and replay"
        );
    }
}
