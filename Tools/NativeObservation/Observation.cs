// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;

public sealed class ObservationEntry : IModEntryPoint, IWorldLifecycle {
    GameObject host; Observation probe;
    public void OnModLoad(IModContext context) { host = new GameObject("Issue39 observation"); UnityEngine.Object.DontDestroyOnLoad(host); probe = host.AddComponent<Observation>(); probe.Init(context.ModDirectory); }
    public void OnWorldLoad() { probe.WorldLoad(); }
    public void OnWorldUnload() { probe.WorldUnload(); }
    public void OnModUnload() { if (host != null) UnityEngine.Object.Destroy(host); }
}
// How a buffered attempt trace is tied to a world load. It uses no Unity type, so a recorded observations.jsonl can be
// replayed through it outside the game.
public static class TraceLoad {
    // A trace captured outside a load names none. Its sourceLoadId can be a JSON null or a string value that is null,
    // which is what assigning a null string to a JObject member gives; both count as unassigned.
    public static bool Unassigned(JObject trace) => trace != null && String.IsNullOrEmpty((string)trace["sourceLoadId"]);
    // Gives an unassigned trace the load it was captured for, marked as assigned at the observer's world-load callback.
    public static void Assign(JObject trace, string loadId) {
        if (!Unassigned(trace) || String.IsNullOrEmpty(loadId)) return;
        trace["sourceLoadId"] = loadId; trace["sourceLifecycle"] = "active-world"; trace["assignedAtWorldLoad"] = true;
    }
    // The event a buffered trace is written as once the observer is ready for the load.
    public static string Event(JObject trace, string loadId) => (string)trace?["sourceLoadId"] == loadId ? "attempt-trace" : "unassigned-attempt-trace";
}
public sealed class Observation : MonoBehaviour {
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Home = @"C:\TMP\RailroaderMapResearch\RuntimeHome";
    const string Mod = Home + @"\Mods\Issue39Observation";
    const string BoardPath = "World/Signs/Loc: Sylva Int";
    string directory, file, loadId, mapId, railroaderHash, observerHash, patcherHash, coreHash, referenceError; JObject referenceSource; string status = "Waiting for isolated fixture";
    bool loaded, ready, tracingSnapshot; Vector3? baselinePoint; long sequence; readonly List<JObject> buffered = new List<JObject>(); object terrain; EventInfo tileEvent; Action<Bounds> tileHandler;
    Rect window = new Rect(740, 30, 380, 290);
    public void Init(string path) { directory = path; Application.logMessageReceived += Log; }
    // The patcher applies its scene patch files in its own world-load callback, which the game calls before this
    // observer's, because the observer depends on the patcher. The traces buffered since the last world unload belong to
    // this load: they get its load ID, and assignedAtWorldLoad marks that they arrived before this callback.
    public void WorldLoad() {
        Unsubscribe(); loaded = true; ready = false; mapId = null; loadId = Guid.NewGuid().ToString("N"); baselinePoint = null; referenceSource = null; referenceError = null;
        foreach (var trace in buffered) TraceLoad.Assign(trace, loadId);
    }
    public void WorldUnload() { if (ready && GuardStillValid()) Emit("world-unload", new JObject()); loaded = false; ready = false; Unsubscribe(); buffered.Clear(); }
    void OnDestroy() { Application.logMessageReceived -= Log; Unsubscribe(); }
    // Attempt traces are recorded on any map in the isolated home; snapshots, tiles, focus and replay need the fixture map.
    const string FixtureMap = "crankyant/fixed-placement-fixture-map";
    static string ActiveMap() => Convert.ToString(Read(TypeNamed("Game.ActiveMapDefinition"), "Identifier"));
    void GuardHome() { if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod"); }
    void Guard() { GuardHome(); if (ActiveMap() != FixtureMap) throw new InvalidOperationException("Unexpected map"); }
    static int? EngineRuntimeId() { try { var patcher = Resources.FindObjectsOfTypeAll(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour")).OfType<Component>().SingleOrDefault(c => c != null); var engine = patcher == null ? null : Read(Read(patcher, "World"), "Engine"); return engine == null ? (int?)null : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(engine); } catch { return null; } }
    static string HashFile(string path) { using (var sha = System.Security.Cryptography.SHA256.Create()) using (var stream = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""); }
    static bool IsPresent(object value) => value is UnityEngine.Object native ? native != null : value != null;
    void LoadReference() {
        var path = Path.Combine(directory, "Baseline.json"); if (!File.Exists(path)) return;
        try {
            var wrapper = JObject.Parse(File.ReadAllText(path)); var snapshot = wrapper["snapshot"] as JObject; var board = snapshot?["board"] as JObject; var pos = board?["mapPosition"] as JArray;
            if ((int?)wrapper["schemaVersion"] != 1 || (string)snapshot?["event"] != "snapshot" || (string)snapshot?["label"] != "baseline" || (string)snapshot?["mapId"] != "crankyant/fixed-placement-fixture-map" || (int?)board?["matches"] != 1 || (bool?)board?["eligible"] != true || (string)board?["scene"] != "BushnellWhittier-MapManager" || (string)board?["path"] != BoardPath || (string)board?["component"] != "Helpers.Culling.RendererCuller" || (string)board?["structure"] != "location-sign-v1" || pos == null || pos.Count != 3 || pos.Any(x => x.Type != JTokenType.Float && x.Type != JTokenType.Integer) || String.IsNullOrEmpty((string)snapshot?["loadId"]) || snapshot?["sequence"] == null || snapshot?["processId"] == null) throw new InvalidDataException("Baseline snapshot identity or coordinates are invalid");
            var point = new Vector3((float)pos[0], (float)pos[1], (float)pos[2]); if (Single.IsNaN(point.x) || Single.IsInfinity(point.x) || Single.IsNaN(point.y) || Single.IsInfinity(point.y) || Single.IsNaN(point.z) || Single.IsInfinity(point.z)) throw new InvalidDataException("Non-finite baseline position");
            baselinePoint = point; referenceSource = new JObject { ["loadId"] = snapshot["loadId"].DeepClone(), ["sequence"] = snapshot["sequence"].DeepClone(), ["processId"] = snapshot["processId"].DeepClone(), ["graphInstanceId"] = snapshot["graphInstanceId"]?.DeepClone(), ["boardSceneHandle"] = board["sceneHandle"]?.DeepClone(), ["boardInstanceId"] = board["instanceId"]?.DeepClone(), ["mapPosition"] = pos.DeepClone() };
        } catch (Exception e) { baselinePoint = null; referenceError = e.GetBaseException().Message; }
    }
    bool GuardStillValid() { try { GuardHome(); return true; } catch { return false; } }
    static bool Same(string a, string b) => String.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    void Update() {
        if (loaded && Input.GetKeyDown(KeyCode.F8) && HomeValid()) PointerReadout();
        if (!loaded || ready) return;
        try {
            GuardHome(); terrain = Read(TypeNamed("Map.Runtime.MapManager"), "Instance"); if (terrain == null) return; mapId = ActiveMap(); var fixture = mapId == FixtureMap;
            tileEvent = terrain.GetType().GetEvent("OnTileBuilt", F); if (tileEvent == null || tileEvent.EventHandlerType != typeof(Action<Bounds>)) throw new MissingMemberException("OnTileBuilt");
            if (railroaderHash == null) { var game = HashFile(TypeNamed("Game.ActiveMapDefinition").Assembly.Location); var observer = HashFile(Assembly.GetExecutingAssembly().Location); var patcher = HashFile(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour").Assembly.Location); railroaderHash = game; observerHash = observer; patcherHash = patcher; coreHash = HashFile(TypeNamed("RailroaderScenePatcher.Core.Runtime.PatchEngine").Assembly.Location); } if (fixture) LoadReference(); file = Path.Combine(directory, "Evidence", loadId, "observations.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (fixture) { tileHandler = TileBuilt; tileEvent.AddEventHandler(terrain, tileHandler); } else tileEvent = null; ready = true;
            Emit("world-ready", new JObject { ["path"] = file, ["fixtureMap"] = fixture, ["engineRuntimeId"] = EngineRuntimeId(), ["gameVersion"] = Application.version, ["referenceSource"] = referenceSource == null ? null : referenceSource.DeepClone(), ["referenceError"] = referenceError }); foreach (var trace in buffered) Emit(TraceLoad.Event(trace, loadId), trace); buffered.Clear(); status = !fixture ? "Recording attempt traces on " + mapId + ". Snapshots need the fixture map." : referenceError == null ? "Ready. Record each phase explicitly." : "Invalid baseline reference: " + referenceError;
        } catch (Exception e) { status = "Waiting: " + e.GetBaseException().Message; }
    }
    void Unsubscribe() { if (tileEvent != null && terrain != null && tileHandler != null) tileEvent.RemoveEventHandler(terrain, tileHandler); tileEvent = null; tileHandler = null; terrain = null; }
    void TileBuilt(Bounds b) { try { Guard(); Emit("tile-built", new JObject { ["mapBounds"] = BoundsValue(b) }); } catch (Exception e) { status = e.GetBaseException().Message; } }
    // The patcher writes each engine stage as a debug line while its debug option is on: "Attempt trace: " and one JSON
    // object, inside the game's log line, which ends with the line's properties.
    const string AttemptTrace = "Attempt trace: ";
    static JObject TracePayload(string condition) { var at = condition.IndexOf(AttemptTrace, StringComparison.Ordinal); if (at < 0) return null; try { using (var reader = new JsonTextReader(new StringReader(condition.Substring(at + AttemptTrace.Length)))) return JObject.Load(reader); } catch { return null; } }
    void Log(string condition, string stack, LogType type) { if (condition == null || condition.IndexOf(AttemptTrace, StringComparison.Ordinal) < 0) return; var json = TracePayload(condition); var trace = new JObject { ["message"] = condition, ["trace"] = json?.DeepClone(), ["logType"] = type.ToString(), ["sourceFrame"] = Time.frameCount, ["sourceUtc"] = DateTime.UtcNow.ToString("O"), ["sourceLoadId"] = loaded ? (JToken)loadId : JValue.CreateNull(), ["sourceLifecycle"] = loaded ? "active-world" : "unassigned", ["engineRuntimeId"] = json?["engineRuntimeId"]?.DeepClone() }; if (!ready) { buffered.Add(trace); return; } try { GuardHome(); Emit("attempt-trace", trace); if (!tracingSnapshot && json != null && mapId == FixtureMap) { var stage = (string)json["stage"]; if (stage == "mutation" || stage == "applied" || stage == "restore-request" || stage == "restore-result") { tracingSnapshot = true; try { Snapshot("trace-" + stage); } finally { tracingSnapshot = false; } } } } catch (Exception e) { status = e.GetBaseException().Message; } }
    void Emit(string kind, JObject data) { data["schemaVersion"] = 1; data["evidenceKind"] = "native-observation"; data["railroaderSha256"] = railroaderHash; data["installedAssemblySha256"] = observerHash; data["patcherAssemblySha256"] = patcherHash; data["coreAssemblySha256"] = coreHash; data["event"] = kind; data["sequence"] = ++sequence; data["loadId"] = loadId; data["frame"] = Time.frameCount; data["processId"] = System.Diagnostics.Process.GetCurrentProcess().Id; data["mapId"] = mapId; data["utc"] = DateTime.UtcNow.ToString("O"); File.AppendAllText(file, data.ToString(Formatting.None) + "\n"); }
    static Type TypeNamed(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).First(t => t != null);
    static object Read(object o, string name) { var t = o as Type ?? o.GetType(); var instance = o is Type ? null : o; for (; t != null; t = t.BaseType) { var p = t.GetProperty(name, F | BindingFlags.DeclaredOnly); if (p != null) return p.GetValue(instance, null); var f = t.GetField(name, F | BindingFlags.DeclaredOnly); if (f != null) return f.GetValue(instance); } throw new MissingMemberException(name); }
    static object Call(object o, string name, params object[] args) { var t = o as Type ?? o.GetType(); var methods = t.GetMethods(F).Where(m => m.Name == name && m.GetParameters().Length == args.Length).ToArray(); if (methods.Length != 1) throw new MissingMethodException(name); return methods[0].Invoke(o is Type ? null : o, args); }
    static Vector3 ConvertPosition(string method, Vector3 p) => (Vector3)Call(TypeNamed("Helpers.WorldTransformer"), method, p);
    static JArray V(Vector3 v) => new JArray(v.x, v.y, v.z);
    static JArray Q(Quaternion q) => new JArray(q.x, q.y, q.z, q.w);
    static JObject BoundsValue(Bounds b) => new JObject { ["center"] = V(b.center), ["size"] = V(b.size), ["min"] = V(b.min), ["max"] = V(b.max) };
    static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
    static Transform One(string path, string scene = null) { var a = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t != null && t.gameObject.scene.IsValid() && t.gameObject.scene.isLoaded && (scene == null || t.gameObject.scene.name == scene) && PathOf(t) == path).ToArray(); if (a.Length != 1) throw new InvalidOperationException(path + " match count=" + a.Length); return a[0]; }
    // The one loaded object at a path whose crossbuck target carries this pad marker ID, as the patcher gives it to a
    // crossbuck that shares its path with other crossbucks, such as the three below World/Roads Bryson/Old River Rd.
    static Transform OneCrossbuck(string path, string padMarkerId) {
        var world = TypeNamed("RailroaderScenePatcher.Families.NativeSceneObjects");
        var a = Resources.FindObjectsOfTypeAll<Transform>().Where(t => t != null && t.gameObject.scene.IsValid() && t.gameObject.scene.isLoaded && PathOf(t) == path).ToArray();
        var b = a.Where(t => Convert.ToString(Call(world, "TargetPadMarkerId", t.gameObject)) == padMarkerId).ToArray();
        if (b.Length != 1) throw new InvalidOperationException(path + " with pad marker " + padMarkerId + " match count=" + b.Length + " of " + a.Length + " at the path");
        return b[0];
    }
    static JObject Placement(Transform t) => new JObject { ["instanceId"] = t.gameObject.GetInstanceID(), ["scene"] = t.gameObject.scene.name, ["sceneHandle"] = t.gameObject.scene.handle.ToString(), ["path"] = PathOf(t), ["parent"] = t.parent == null ? null : PathOf(t.parent), ["parentId"] = t.parent == null ? (int?)null : t.parent.gameObject.GetInstanceID(), ["worldPosition"] = V(t.position), ["worldRotation"] = Q(t.rotation), ["localPosition"] = V(t.localPosition), ["localRotation"] = Q(t.localRotation), ["localScale"] = V(t.localScale), ["lossyScale"] = V(t.lossyScale), ["mapPosition"] = V(ConvertPosition("WorldToGame", t.position)), ["activeSelf"] = t.gameObject.activeSelf, ["activeInHierarchy"] = t.gameObject.activeInHierarchy };
    static Component ComponentAt(Transform t, string type) => t.GetComponents<Component>().Single(c => c != null && c.GetType().FullName == type);
    JObject Marker() {
        var t = One("World/Mile Posts/T-47"); var post = ComponentAt(t, "Helpers.MilePost"); if (Convert.ToString(Read(post, "prefix")) != "T" || (bool)Read(post, "origin") || Convert.ToDouble(Read(post, "mileage")) != 47.0) throw new InvalidOperationException("Unexpected T-47 post identity"); var m = (Component)Read(post, "TrackMarker"); var id = Convert.ToString(Read(m, "id")); var markerCount = Resources.FindObjectsOfTypeAll(m.GetType()).OfType<Component>().Count(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded && Convert.ToString(Read(c, "id")) == "Mnau"); if (id != "Mnau" || markerCount != 1) throw new InvalidOperationException("Unexpected marker identity or match count " + markerCount); var sync = (Component)Read(post, "_textSynchronizer");
        var location = Read(m, "Location"); var serial = Read(m, "_location"); var graph = Read(TypeNamed("Track.Graph"), "Shared"); var buckets = (IDictionary)Read(graph, "_namedLocationsBySegmentId"); var entries = new JArray();
        foreach (DictionaryEntry bucket in buckets) foreach (DictionaryEntry entry in (IDictionary)bucket.Value) if (Convert.ToString(entry.Key) == id) entries.Add(new JObject { ["bucket"] = Convert.ToString(bucket.Key), ["objectMatches"] = ReferenceEquals(Read(entry.Value, "ObjectValue"), m), ["locationMatches"] = Equals(Read(entry.Value, "Location"), location) });
        return new JObject { ["matches"] = markerCount, ["pose"] = Placement(m.transform), ["postPose"] = Placement(t), ["postInstanceId"] = post.GetInstanceID(), ["prefix"] = "T", ["origin"] = false, ["mileage"] = JToken.FromObject(Read(post, "mileage")), ["text"] = Convert.ToString(Read(sync, "text")), ["markerInstanceId"] = m.GetInstanceID(), ["id"] = id, ["enabled"] = ((Behaviour)m).enabled, ["segmentId"] = Convert.ToString(Read(serial, "segmentId")), ["distance"] = JToken.FromObject(Read(serial, "distance")), ["end"] = Convert.ToString(Read(serial, "end")), ["location"] = Convert.ToString(location), ["registrations"] = entries };
    }
    JObject Culler(Component c) {
        var token = Read(c, "_cullingToken"); var j = new JObject { ["enabled"] = ((Behaviour)c).enabled, ["radius"] = JToken.FromObject(Read(c, "radius")), ["tokenPresent"] = token != null };
        if (token == null) return j; var index = Convert.ToInt32(Read(token, "<Index>k__BackingField")); var removed = (bool)Read(token, "<IsRemoved>k__BackingField"); var manager = Read(token, "Manager"); var spheres = (BoundingSphere[])Read(manager, "_spheres"); var count = (int)Read(manager, "_sphereCount");
        j["index"] = index; j["removed"] = removed; j["managerInstanceId"] = manager is UnityEngine.Object u ? (int?)u.GetInstanceID() : null; j["sphereCount"] = count; j["member"] = !removed && index >= 0 && index < count && index < spheres.Length;
        if ((bool)j["member"]) j["sphere"] = new JObject { ["position"] = V(spheres[index].position), ["radius"] = spheres[index].radius }; return j;
    }
    JObject Mask(Component m) {
        var keys = ((IEnumerable)Read(m, "_modifierKeys")).Cast<object>().Select(Convert.ToString).ToArray(); var modifiers = (IDictionary)Read(Read(terrain, "_maskModifiers"), "_modifiers"); var offset = (Vector3)Read(terrain, "_gameToWorldOffset"); var registered = new JArray();
        foreach (var key in keys) { var j = new JObject { ["key"] = key, ["registered"] = modifiers.Contains(key) }; if (modifiers.Contains(key)) { var mod = modifiers[key]; var d = Read(mod, "Mask"); j["maskName"] = Convert.ToString(Read(mod, "MaskName")); j["value"] = JToken.FromObject(Read(mod, "Value")); j["descriptorType"] = d.GetType().FullName; var b = (Bounds)Read(d, "Bounds"); j["bounds"] = BoundsValue(b); j["worldCenter"] = V(b.center + offset); if (d.GetType().FullName == "Map.Runtime.CurveMaskDescriptor") { j["radius"] = JToken.FromObject(Read(d, "Radius")); j["falloff"] = JToken.FromObject(Read(d, "Falloff")); } } registered.Add(j); }
        var targets = new JArray(); foreach (var target in (IEnumerable)Read(m, "maskTargets")) { if (target == null) { targets.Add(JValue.CreateNull()); continue; } targets.Add(new JObject { ["kind"] = Convert.ToString(Read(target, "kind")), ["maskName"] = Convert.ToString(Read(target, "maskName")), ["value"] = JToken.FromObject(Read(target, "value")), ["useCustomStampOffset"] = JToken.FromObject(Read(target, "useCustomStampOffset")), ["stampOffset"] = Convert.ToString(Read(target, "stampOffset")), ["biomeCode"] = Convert.ToString(Read(target, "biomeCode")) }); }
        return new JObject { ["enabled"] = ((Behaviour)m).enabled, ["radius"] = JToken.FromObject(Read(m, "radius")), ["falloff"] = JToken.FromObject(Read(m, "falloff")), ["flattenHeightmap"] = JToken.FromObject(Read(m, "flattenHeightmap")), ["order"] = JToken.FromObject(Read(m, "order")), ["gameToWorldOffset"] = V(offset), ["modifiers"] = registered, ["targets"] = targets };
    }
    JArray LoadedMods() {
        var manager = Read(TypeNamed("Model.Database.AssetPackManager"), "Shared");
        var entries = (IEnumerable)Read(manager, "OrderedPacks");
        var result = new JArray();
        foreach (var entry in entries) {
            var store = Read(entry, "Store");
            result.Add(new JObject { ["identifier"] = Convert.ToString(Read(store, "Identifier")), ["basePath"] = Convert.ToString(Read(store, "BasePath")) });
        }
        return result;
    }
    JObject SaveContext() {
        var mapEditor = (bool)Read(TypeNamed("Game.ActiveMapDefinition"), "IsEditTarget");
        var manager = Read(TypeNamed("Game.State.SaveManager"), "Shared");
        var path = manager == null ? null : Read(manager, "RailroadPath") as string;
        if (!String.IsNullOrEmpty(path) && !Path.GetFullPath(path).StartsWith(Home + @"\Saves\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Save context points outside the isolated Saves directory");
        return new JObject { ["isEditor"] = mapEditor, ["railroadPath"] = path, ["loadedSaveSlug"] = manager == null ? null : Convert.ToString(Read(manager, "LoadedSaveSlug")) };
    }
    void Snapshot(string label) {
        try { Guard(); if (!ready || !ReferenceEquals(terrain, Read(TypeNamed("Map.Runtime.MapManager"), "Instance"))) throw new InvalidOperationException("Terrain context changed"); var board = One(BoardPath, "BushnellWhittier-MapManager"); var transformer = Read(TypeNamed("Helpers.WorldTransformer"), "Shared"); var p = ConvertPosition("WorldToGame", board.position); if (label == "baseline") { if (File.Exists(Path.Combine(directory, "Baseline.json"))) throw new InvalidOperationException("Baseline.json exists; baseline capture disabled"); baselinePoint = p; } var boardData = Placement(board); boardData["matches"] = 1; boardData["component"] = "Helpers.Culling.RendererCuller"; boardData["structure"] = "location-sign-v1"; boardData["rotation"] = Q(board.rotation); boardData["eligible"] = board.gameObject.activeInHierarchy && ((Behaviour)ComponentAt(board, "Helpers.Culling.RendererCuller")).enabled && ((Behaviour)ComponentAt(board, "Map.Runtime.MaskComponents.CircleMapMask")).enabled && !board.GetComponentsInChildren<Component>(true).Any(c => c == null || (c.GetType().FullName ?? "").StartsWith("Track.", StringComparison.Ordinal)); var graph = Read(TypeNamed("Track.Graph"), "Shared"); var patcherType = TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour"); var patcher = Resources.FindObjectsOfTypeAll(patcherType).OfType<Component>().Single(); var engine = Read(Read(patcher, "World"), "Engine"); if (engine == null) throw new InvalidOperationException("No engine"); var maskData = Mask(ComponentAt(board, "Map.Runtime.MaskComponents.CircleMapMask")); var registeredMasks = ((JArray)maskData["modifiers"]).OfType<JObject>().Where(x => (bool)x["registered"]).ToArray(); boardData["eligible"] = (bool)boardData["eligible"] && registeredMasks.Length > 0 && registeredMasks.Length == ((JArray)maskData["modifiers"]).Count && registeredMasks.All(x => (string)x["descriptorType"] == "Map.Runtime.CurveMaskDescriptor"); var data = new JObject { ["label"] = label, ["graphInstanceId"] = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(graph), ["engineRuntimeId"] = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(engine), ["measurementErrors"] = referenceError == null ? new JArray() : new JArray("baseline reference: " + referenceError), ["referenceSource"] = referenceSource == null ? null : referenceSource.DeepClone(), ["origin"] = new JObject { ["offset"] = V((Vector3)Read(transformer, "_currentOffset")), ["gameZero"] = V(ConvertPosition("WorldToGame", Vector3.zero)), ["boardMapToWorldRoundtrip"] = V(ConvertPosition("GameToWorld", p)) }, ["board"] = boardData, ["marker"] = Marker(), ["culler"] = Culler(ComponentAt(board, "Helpers.Culling.RendererCuller")), ["mask"] = maskData, ["terrain"] = new JObject { ["pendingInvalidationCount"] = JToken.FromObject(Read(terrain, "PendingInvalidationCount")), ["idle"] = JToken.FromObject(Call(terrain, "IsTerrainWorkIdle")) } }; data["loadedPacks"] = LoadedMods(); data["saveContext"] = SaveContext(); try { data["generatedTrees"] = SampleTrees(); } catch (Exception ex) { ((JArray)data["measurementErrors"]).Add("generatedTrees: " + ex.GetBaseException().Message); } Emit("snapshot", data); status = label + " recorded"; }
        catch (Exception e) { if (ready && GuardStillValid()) Emit("snapshot-error", new JObject { ["label"] = label, ["error"] = e.GetBaseException().ToString() }); status = "Snapshot failed: " + e.GetBaseException().Message; }
    }
    JArray SampleTrees() {
        if (!baselinePoint.HasValue) throw new InvalidOperationException("Baseline point unavailable");
        var result = new JArray();
        foreach (var mapPoint in new[] { baselinePoint.Value, baselinePoint.Value + new Vector3(5, 0, 0) }) {
            var point = ConvertPosition("GameToWorld", mapPoint); var matches = Terrain.activeTerrains.Where(t => t != null && t.terrainData != null && point.x >= t.transform.position.x && point.z >= t.transform.position.z && point.x < t.transform.position.x + t.terrainData.size.x && point.z < t.transform.position.z + t.terrainData.size.z).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Terrain match count=" + matches.Length);
            var terrainObject = matches[0]; var mapTerrain = terrainObject.GetComponent(TypeNamed("Map.Runtime.MapTerrain")); var gpui = terrainObject.GetComponent(TypeNamed("Map.Runtime.RailroaderGPUITerrain"));
            if (mapTerrain == null || gpui == null || !ReferenceEquals(Read(mapTerrain, "terrain"), terrainObject)) throw new InvalidOperationException("Terrain association mismatch");
            var generated = (TreeInstance[])Read(mapTerrain, "TreeInstances"); var handoff = (TreeInstance[])Read(gpui, "TreeInstances"); var loadedTrees = (TreeInstance[])Read(gpui, "_treeInstances"); if (generated == null) throw new InvalidOperationException("TreeInstances missing");
            var rows = new List<string>(); foreach (var tree in generated) { var world = terrainObject.transform.position + Vector3.Scale(tree.position, terrainObject.terrainData.size); var delta = world - point; if (delta.x * delta.x + delta.z * delta.z > 400f) continue; var mp = ConvertPosition("WorldToGame", world); rows.Add(string.Join(",", new[] { mp.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture), mp.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture), mp.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture), tree.prototypeIndex.ToString(), tree.widthScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture), tree.heightScale.ToString("R", System.Globalization.CultureInfo.InvariantCulture), tree.rotation.ToString("R", System.Globalization.CultureInfo.InvariantCulture) })); }
            rows.Sort(StringComparer.Ordinal); string hash; using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows)))).Replace("-", "");
            var relative = point - terrainObject.transform.position; var height = terrainObject.terrainData.GetInterpolatedHeight(relative.x / terrainObject.terrainData.size.x, relative.z / terrainObject.terrainData.size.z); var mapHeight = ConvertPosition("WorldToGame", new Vector3(point.x, terrainObject.transform.position.y + height, point.z)).y; result.Add(new JObject { ["interpolatedMapHeight"] = mapHeight, ["localRows"] = new JArray(rows), ["mapPoint"] = V(mapPoint), ["radius"] = 20, ["terrainInstanceId"] = terrainObject.GetInstanceID(), ["generatedCount"] = generated.Length, ["localCount"] = rows.Count, ["localSha256"] = hash, ["handoffSame"] = ReferenceEquals(generated, handoff), ["loadedSame"] = ReferenceEquals(handoff, loadedTrees), ["isLoaded"] = (bool)Read(gpui, "IsTreeInstancesLoaded"), ["managerPresent"] = IsPresent(Read(gpui, "TreeManager")) });
        }
        return result;
    }
    void Focus(string path) {
        try {
            Guard(); if (!ready) throw new InvalidOperationException("Not ready");
            var target = One(path, "BushnellWhittier-MapManager"); var cameraType = TypeNamed("CameraSelector");
            var selector = Read(cameraType, "shared");
            var identifier = cameraType.GetNestedType("CameraIdentifier", F);
            var point = ConvertPosition("WorldToGame", target.position);
            Call(selector, "JumpToPoint", point, Quaternion.identity, Enum.Parse(identifier, "Strategy"));
            Emit("camera-focus", new JObject { ["path"] = path, ["mapPosition"] = V(point) });
        } catch (Exception e) { if (ready && GuardStillValid()) Emit("focus-error", new JObject { ["error"] = e.GetBaseException().Message }); status = "Focus failed: " + e.GetBaseException().Message; }
    }
    void Replay() { try { Guard(); if (!ready) throw new InvalidOperationException("Not ready"); var type = TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour"); var matches = Resources.FindObjectsOfTypeAll(type).OfType<Component>().Where(c => c != null).ToArray(); if (matches.Length != 1) throw new InvalidOperationException("Patcher count=" + matches.Length); var p = matches[0]; var engine = Read(Read(p, "World"), "Engine"); if (engine == null) throw new InvalidOperationException("No engine"); Emit("replay-start", new JObject { ["patcherInstanceId"] = p.GetInstanceID(), ["engineIdentity"] = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(engine) }); Call(p, "ApplyScenePatchFiles"); Emit("replay-end", new JObject { ["engineSame"] = ReferenceEquals(engine, Read(Read(p, "World"), "Engine")) }); status = "Replay callback completed"; } catch (Exception e) { if (ready && GuardStillValid()) Emit("replay-error", new JObject { ["error"] = e.GetBaseException().ToString() }); status = "Replay failed: " + e.GetBaseException().Message; } }
    // The culling readout serves any map in the isolated home: it needs the home and the observer's mod folder, not the
    // fixed-placement fixture. It writes Evidence/culling/readout.jsonl under the mod folder.
    string cullingPath = "World/Large Scenery/Whittier/Whittier Saw Mill", cullingPadMarkerId = "", cullingLabel = "", cullingStatus = "No readout yet"; long cullingSequence;
    Rect cullingWindow = new Rect(740, 330, 380, 270); long colliderSequence;
    bool HomeValid() {
        try {
            var args = Environment.GetCommandLineArgs(); var ix = Enumerable.Range(0, args.Length).Where(i => String.Equals(args[i], "-homedir", StringComparison.OrdinalIgnoreCase)).ToArray();
            return ix.Length == 1 && ix[0] + 1 < args.Length && Same(args[ix[0] + 1], Home) && Same(directory, Mod);
        } catch { return false; }
    }
    static object Field(object o, string name) { for (var t = o.GetType(); t != null; t = t.BaseType) { var f = t.GetField(name, F | BindingFlags.DeclaredOnly); if (f != null) return f.GetValue(o); } return null; }
    JObject Sphere(Vector3 position, float radius) => new JObject { ["scenePosition"] = V(position), ["mapPosition"] = V(ConvertPosition("WorldToGame", position)), ["radius"] = radius };
    // One game culler: the radius the scene gives it, the sphere it holds, and whether that sphere is visible.
    JObject GameCuller(Component c) {
        var type = c.GetType().FullName; var j = new JObject { ["path"] = PathOf(c.transform), ["type"] = type, ["authoredRadius"] = JToken.FromObject(Read(c, "radius")), ["activeSelf"] = c.gameObject.activeSelf, ["activeInHierarchy"] = c.gameObject.activeInHierarchy };
        if (type == "Helpers.SimpleCuller") {
            var group = Field(c, "_cullingGroup") as CullingGroup; var spheres = Field(c, "_cullingSpheres") as BoundingSphere[];
            j["started"] = group != null;
            if (group != null) { j["groupEnabled"] = group.enabled; j["visible"] = group.IsVisible(0); j["handler"] = group.onStateChanged == null ? null : group.onStateChanged.Method.DeclaringType.FullName + "." + group.onStateChanged.Method.Name; }
            if (spheres != null && spheres.Length > 0) j["sphere"] = Sphere(spheres[0].position, spheres[0].radius);
            return j;
        }
        j["state"] = Convert.ToString(Field(c, "_cullingState")); j["visibleDistanceBand"] = JToken.FromObject(Read(c, "visibleDistanceBand")); j["manager"] = Convert.ToString(Field(c, "cullingManagerName"));
        var token = Field(c, "_cullingToken"); j["tokenPresent"] = token != null;
        if (token != null && !(bool)Read(token, "IsRemoved")) { var index = Convert.ToInt32(Read(token, "Index")); var all = (BoundingSphere[])Read(Read(token, "Manager"), "_spheres"); if (all != null && index >= 0 && index < all.Length) j["sphere"] = Sphere(all[index].position, all[index].radius); }
        if (type == "Helpers.Culling.RendererCuller") { var list = Field(c, "_cullRenderers") as Renderer[]; j["renderers"] = list == null ? null : new JArray(list.Where(r => r != null).Select(r => new JObject { ["path"] = PathOf(r.transform), ["enabled"] = r.enabled })); }
        else { j["mode"] = Convert.ToString(Field(c, "cullingMode")); j["listed"] = new JArray(((IEnumerable)Read(c, "gameObjects")).Cast<GameObject>().Where(g => g != null).Select(g => new JObject { ["path"] = PathOf(g.transform), ["activeSelf"] = g.activeSelf })); }
        return j;
    }
    void CullingReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var padMarkerId = cullingPadMarkerId.Trim();
            var root = padMarkerId.Length == 0 ? One(cullingPath) : OneCrossbuck(cullingPath, padMarkerId);
            var data = new JObject { ["evidenceKind"] = "culling-readout", ["schemaVersion"] = 1, ["label"] = cullingLabel, ["padMarkerId"] = padMarkerId.Length == 0 ? null : padMarkerId, ["sequence"] = ++cullingSequence, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount, ["gameVersion"] = Application.version, ["group"] = Placement(root) };
            data["patcherAssemblySha256"] = HashFile(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour").Assembly.Location);
            var camera = Camera.main; if (camera != null) data["camera"] = new JObject { ["mapPosition"] = V(ConvertPosition("WorldToGame", camera.transform.position)), ["rotation"] = Q(camera.transform.rotation), ["distanceToGroup"] = (camera.transform.position - root.position).magnitude };
            data["cullers"] = new JArray(root.GetComponentsInChildren<Component>(true).Where(c => c != null && (c.GetType().FullName == "Helpers.SimpleCuller" || c.GetType().FullName == "Helpers.Culling.RendererCuller" || c.GetType().FullName == "Helpers.Culling.GameObjectCuller")).Select(GameCuller));
            // The own spheres of moved parts, as the patcher's own-culling controller reports them.
            var controller = TypeNamed("RailroaderScenePatcher.Families.GroupWorld").GetField("culling", F)?.GetValue(null);
            var own = new JArray(); var owners = new List<Transform>();
            if (controller != null)
                foreach (var region in (IEnumerable)Call(controller, "Regions", root.gameObject)) {
                    var owner = Read(region, "Owner") as GameObject; var centre = Read(region, "Centre") as IEnumerable; if (owner != null) owners.Add(owner.transform);
                    own.Add(new JObject { ["id"] = Convert.ToString(Read(region, "Id")), ["owner"] = owner == null ? null : PathOf(owner.transform), ["mapCenter"] = centre == null ? null : new JArray(centre.Cast<double>()), ["radius"] = JToken.FromObject(Read(region, "Radius")), ["pending"] = JToken.FromObject(Read(region, "Pending")), ["shows"] = JToken.FromObject(Read(region, "Shows")),
                        ["ownerMapPosition"] = owner == null ? null : V(ConvertPosition("WorldToGame", owner.transform.position)), ["ownerActiveSelf"] = owner == null ? (bool?)null : owner.activeSelf, ["ownerActiveInHierarchy"] = owner == null ? (bool?)null : owner.activeInHierarchy,
                        ["ownerRenderers"] = owner == null ? null : new JArray(owner.GetComponentsInChildren<Renderer>(true).Select(r => new JObject { ["path"] = PathOf(r.transform), ["enabled"] = r.enabled })) });
                }
            data["ownSpheres"] = own; data["controllerPresent"] = controller != null;
            // Every game-object culler of the loaded scenes with the path of each object it lists, and the objects the
            // patcher took out of a list for a moved part, with the culler they belong to.
            data["gameObjectCullers"] = new JArray(Resources.FindObjectsOfTypeAll<Component>().Where(c => c != null && c.GetType().FullName == "Helpers.Culling.GameObjectCuller" && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded)
                .Select(c => new JObject { ["scene"] = c.gameObject.scene.name, ["path"] = PathOf(c.transform), ["listedPaths"] = new JArray(((IEnumerable)Read(c, "gameObjects")).Cast<GameObject>().Where(g => g != null).Select(g => PathOf(g.transform))) }));
            if (controller != null) data["handedOver"] = new JArray(((IEnumerable)Call(controller, "HandedOver")).Cast<object>().Select(item => new JObject { ["path"] = Read(item, "Item1") is GameObject g && g != null ? PathOf(g.transform) : null, ["culler"] = Read(item, "Item2") is Component k && k != null ? PathOf(k.transform) : null, ["shows"] = JToken.FromObject(Read(item, "Item3")) }));
            // Activity of the root and every object below it, with the value the patcher holds as desired, if any.
            var activity = new JArray();
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Take(600)) {
                var desired = controller == null ? null : Call(controller, "Desired", t.gameObject);
                var row = new JObject { ["path"] = PathOf(t), ["activeSelf"] = t.gameObject.activeSelf, ["activeInHierarchy"] = t.gameObject.activeInHierarchy, ["desired"] = desired == null ? null : JToken.FromObject(desired) };
                // The components directly on each object between the top scene object and a moved part with its own sphere.
                if (owners.Any(o => o != t && o.IsChildOf(t))) row["components"] = new JArray(t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => new JObject { ["type"] = c.GetType().FullName, ["enabled"] = c.GetType().GetProperty("enabled")?.GetValue(c, null) as bool? }));
                activity.Add(row);
            }
            data["activity"] = activity;
            var path = Path.Combine(directory, "Evidence", "culling", "readout.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, data.ToString(Formatting.None) + "\n");
            cullingStatus = "Readout " + cullingSequence + " written: " + ((JArray)data["cullers"]).Count + " cullers, " + own.Count + " own spheres";
        } catch (Exception e) { cullingStatus = "Readout failed: " + e.GetBaseException().Message; }
    }
    // Every Collider below the culling target, enabled or not, with its type, trigger flag, attached Rigidbody and world
    // bounds. It uses the same target identity as the culling readout (group path, optional pad marker ID) and writes one
    // row per collider to Evidence/culling/colliders.jsonl, or one no-colliders row when the target has none.
    void ColliderReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var padMarkerId = cullingPadMarkerId.Trim();
            var root = padMarkerId.Length == 0 ? One(cullingPath) : OneCrossbuck(cullingPath, padMarkerId);
            var colliders = root.GetComponentsInChildren<Collider>(true).Where(c => c != null).ToArray();
            var common = new JObject { ["evidenceKind"] = "collider-readout", ["schemaVersion"] = 1, ["label"] = cullingLabel, ["padMarkerId"] = padMarkerId.Length == 0 ? null : padMarkerId, ["sequence"] = ++colliderSequence, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount, ["gameVersion"] = Application.version, ["group"] = Placement(root), ["count"] = colliders.Length };
            common["patcherAssemblySha256"] = HashFile(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour").Assembly.Location);
            var path = Path.Combine(directory, "Evidence", "culling", "colliders.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            if (colliders.Length == 0) { var row = new JObject(common); row["event"] = "no-colliders"; lines.Add(row.ToString(Formatting.None)); }
            for (var i = 0; i < colliders.Length; i++) {
                var c = colliders[i]; var body = c.attachedRigidbody; var row = new JObject(common);
                row["event"] = "collider"; row["index"] = i; row["path"] = PathOf(c.transform); row["type"] = c.GetType().FullName; row["enabled"] = c.enabled; row["isTrigger"] = c.isTrigger;
                row["activeSelf"] = c.gameObject.activeSelf; row["activeInHierarchy"] = c.gameObject.activeInHierarchy;
                row["rigidbody"] = body == null ? null : new JObject { ["path"] = PathOf(body.transform), ["instanceId"] = body.GetInstanceID(), ["isKinematic"] = body.isKinematic };
                row["bounds"] = new JObject { ["center"] = V(c.bounds.center), ["size"] = V(c.bounds.size) };
                lines.Add(row.ToString(Formatting.None));
            }
            File.AppendAllLines(path, lines);
            cullingStatus = "Collider readout " + colliderSequence + " written: " + colliders.Length + " colliders";
        } catch (Exception e) { cullingStatus = "Collider readout failed: " + e.GetBaseException().Message; }
    }
    // The detection spans of the one grade-crossing controller at or below the culling target, one row per span to
    // Evidence/crossing/spans.jsonl. A span's Length getter builds its cached route when the cache is empty
    // (TrackSpan.UpdateCachedPointsIfNeeded), so the readout never calls it. It reads the cache fields as they are, which
    // is the route the running game uses, and measures the route the game would build now with the same call the span
    // makes (RouteSearchPoints.FindPoints from the clamped ends, step 10, into lists of its own). The readout checks that
    // the stored ends and the cached route are the same before and after it, and records that check.
    long spanSequence;
    void SpanReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var padMarkerId = cullingPadMarkerId.Trim();
            var root = padMarkerId.Length == 0 ? One(cullingPath) : OneCrossbuck(cullingPath, padMarkerId);
            var controllerType = TypeNamed("Track.Crossings.GradeCrossingController");
            var controllers = root.GetComponentsInChildren(controllerType, true).Where(c => c != null).ToArray();
            if (controllers.Length != 1) throw new InvalidOperationException("Crossing controller count=" + controllers.Length);
            var controller = controllers[0];
            var graph = Read(TypeNamed("Track.Graph"), "Shared") ?? throw new InvalidOperationException("No track graph");
            var common = new JObject { ["evidenceKind"] = "crossing-span-readout", ["schemaVersion"] = 1, ["label"] = cullingLabel, ["sequence"] = ++spanSequence, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount, ["gameVersion"] = Application.version, ["mapId"] = ActiveMap(), ["controller"] = PathOf(controller.transform), ["controllerInstanceId"] = controller.GetInstanceID() };
            common["patcherAssemblySha256"] = HashFile(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour").Assembly.Location);
            var lines = new List<string>(); var circuit = 0; var count = 0; var changed = 0;
            foreach (var set in (IEnumerable)Read(controller, "circuitSets")) {
                foreach (var role in new[] { "approachA", "island", "approachB" }) {
                    var row = new JObject(common); row["event"] = "span"; row["circuit"] = circuit; row["role"] = role;
                    var span = Field(set, role) as Component;
                    if (span == null) { row["missing"] = true; lines.Add(row.ToString(Formatting.None)); continue; }
                    try { Span(row, span, graph); } catch (Exception e) { row["error"] = e.GetBaseException().ToString(); }
                    if ((bool?)row["unchanged"] == false) changed++;
                    lines.Add(row.ToString(Formatting.None)); count++;
                }
                circuit++;
            }
            if (lines.Count == 0) { var row = new JObject(common); row["event"] = "no-circuits"; lines.Add(row.ToString(Formatting.None)); }
            var path = Path.Combine(directory, "Evidence", "crossing", "spans.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllLines(path, lines);
            cullingStatus = "Span readout " + spanSequence + " written: " + count + " spans in " + circuit + " circuits" + (changed == 0 ? "" : ", " + changed + " CHANGED");
        } catch (Exception e) { cullingStatus = "Span readout failed: " + e.GetBaseException().Message; }
    }
    void Span(JObject row, Component span, object graph) {
        var points = (IList)Field(span, "_cachedPoints"); var segments = (IList)Field(span, "_cachedSegments");
        var storedLower = Field(span, "_lower"); var storedUpper = Field(span, "_upper");
        var before = SpanState(span);
        row["id"] = Convert.ToString(Field(span, "id")); row["path"] = PathOf(span.transform); row["instanceId"] = span.GetInstanceID();
        row["isValid"] = JToken.FromObject(Read(span, "IsValid"));
        var lower = Read(span, "lower"); var upper = Read(span, "upper");
        row["lower"] = End(storedLower, lower); row["upper"] = End(storedUpper, upper);
        // The cached route: what the game uses until a span end is set or the world loads again. An empty cache is
        // reported as such; the game builds it at its next read.
        row["cachedRoute"] = points.Count == 0 ? new JObject { ["present"] = false } : new JObject { ["present"] = true, ["length"] = JToken.FromObject(Field(span, "_length")), ["pointCount"] = points.Count, ["segments"] = Segments(segments.Cast<object>()) };
        if (lower != null && upper != null && Field(lower, "segment") != null && Field(upper, "segment") != null) {
            var output = new List<Vector3>(); var listType = typeof(List<>).MakeGenericType(TypeNamed("Track.TrackSegment")); var routeSegments = (IList)Activator.CreateInstance(listType);
            var find = TypeNamed("Track.Search.RouteSearchPoints").GetMethods(F).Single(m => m.Name == "FindPoints" && m.GetParameters().Length == 7);
            find.Invoke(null, new[] { graph, Call(lower, "Clamped"), Call(upper, "Clamped"), (object)10f, span.name, output, routeSegments });
            var length = 0f; for (var i = 0; i < output.Count - 1; i++) length += Vector3.Distance(output[i], output[i + 1]);
            row["currentRoute"] = new JObject { ["length"] = length, ["pointCount"] = output.Count, ["noRoute"] = output.Count == 0, ["segments"] = Segments(routeSegments.Cast<object>()) };
        } else row["currentRoute"] = new JObject { ["unresolved"] = true };
        var after = SpanState(span);
        row["unchanged"] = before == after && Equals(storedLower, Field(span, "_lower")) && Equals(storedUpper, Field(span, "_upper"));
    }
    // The stored end as the span holds it, and the resolved end with its segment length and its position, stored and
    // clamped onto the segment, in map coordinates and in scene coordinates.
    JObject End(object stored, object resolved) {
        var j = new JObject { ["segmentId"] = Convert.ToString(Field(stored, "segmentId")), ["end"] = Convert.ToString(Field(stored, "end")), ["distance"] = JToken.FromObject(Field(stored, "distance")), ["resolved"] = resolved != null };
        var segment = resolved == null ? null : Field(resolved, "segment");
        if (segment == null) return j;
        j["segmentLength"] = JToken.FromObject(Call(segment, "GetLength"));
        j["isValid"] = JToken.FromObject(Read(resolved, "IsValid"));
        try { j["position"] = Position((Vector3)CallDefaults(resolved, "GetPosition")); } catch (Exception e) { j["positionError"] = e.GetBaseException().Message; }
        var clamped = Call(resolved, "Clamped");
        j["clampedDistance"] = JToken.FromObject(Field(clamped, "distance"));
        try { j["clampedPosition"] = Position((Vector3)CallDefaults(clamped, "GetPosition")); } catch (Exception e) { j["clampedPositionError"] = e.GetBaseException().Message; }
        return j;
    }
    JObject Position(Vector3 map) => new JObject { ["mapPosition"] = V(map), ["scenePosition"] = V(ConvertPosition("GameToWorld", map)) };
    static JArray Segments(IEnumerable<object> segments) => new JArray(segments.Select(s => s == null ? (JToken)JValue.CreateNull() : new JObject { ["id"] = Convert.ToString(Field(s, "id")), ["length"] = JToken.FromObject(Call(s, "GetLength")) }));
    // The cache identity and content of a span, compared before and after a readout.
    static string SpanState(Component span) {
        var points = (IList)Field(span, "_cachedPoints"); var segments = (IList)Field(span, "_cachedSegments");
        return points.Count + "|" + String.Join(",", points.Cast<Vector3>().Select(p => p.x.ToString("R") + ";" + p.y.ToString("R") + ";" + p.z.ToString("R"))) + "|" + String.Join(",", segments.Cast<object>().Select(s => s == null ? "null" : Convert.ToString(Field(s, "id")))) + "|" + Convert.ToSingle(Field(span, "_length")).ToString("R");
    }
    // Calls the one method of that name whose parameters all have defaults, with those defaults.
    static object CallDefaults(object o, string name) {
        var methods = o.GetType().GetMethods(F).Where(m => m.Name == name && m.GetParameters().All(p => p.HasDefaultValue)).ToArray();
        if (methods.Length != 1) throw new MissingMethodException(name);
        return methods[0].Invoke(o, methods[0].GetParameters().Select(p => p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, p.DefaultValue) : p.DefaultValue).ToArray());
    }
    // Every UI object under the mouse pointer, top hit first, as the event system raycasts a click there: for each, its
    // selectables with their enabled and interactable state and the parent canvas groups that can block them. Bound to
    // F8 so the pointer can stay on the control. It writes Evidence/culling/pointer.jsonl under the mod folder.
    void PointerReadout() {
        try {
            var system = UnityEngine.EventSystems.EventSystem.current;
            if (system == null) throw new InvalidOperationException("No event system");
            var pointer = new UnityEngine.EventSystems.PointerEventData(system) { position = Input.mousePosition };
            var hits = new List<UnityEngine.EventSystems.RaycastResult>(); system.RaycastAll(pointer, hits);
            var data = new JObject { ["evidenceKind"] = "pointer-readout", ["schemaVersion"] = 1, ["label"] = cullingLabel, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount,
                ["mouse"] = new JArray(Input.mousePosition.x, Input.mousePosition.y), ["screen"] = new JArray(Screen.width, Screen.height),
                ["hovered"] = system.currentSelectedGameObject == null ? null : PathOf(system.currentSelectedGameObject.transform) };
            data["hits"] = new JArray(hits.Where(h => h.gameObject != null).Select(h => {
                var rect = h.gameObject.transform as RectTransform;
                var clickHandler = UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(h.gameObject);
                return new JObject { ["path"] = PathOf(h.gameObject.transform), ["layer"] = LayerMask.LayerToName(h.gameObject.layer), ["module"] = h.module == null ? null : h.module.GetType().FullName, ["depth"] = h.depth, ["sortingOrder"] = h.sortingOrder,
                    ["rect"] = rect == null ? null : new JArray(rect.rect.x, rect.rect.y, rect.rect.width, rect.rect.height),
                    ["clickHandler"] = clickHandler == null ? null : PathOf(clickHandler.transform) + " [" + String.Join(",", clickHandler.GetComponents<UnityEngine.EventSystems.IPointerClickHandler>().Select(c => c.GetType().FullName)) + "]",
                    ["selectables"] = new JArray(h.gameObject.GetComponentsInParent<UnityEngine.UI.Selectable>(true).Select(c => new JObject { ["path"] = PathOf(c.transform), ["type"] = c.GetType().FullName, ["enabled"] = c.enabled, ["activeAndEnabled"] = c.isActiveAndEnabled, ["interactable"] = c.interactable, ["interactableInHierarchy"] = c.IsInteractable() })),
                    ["canvasGroups"] = new JArray(h.gameObject.GetComponentsInParent<CanvasGroup>(true).Where(g => !g.interactable || !g.blocksRaycasts || g.ignoreParentGroups).Select(g => new JObject { ["path"] = PathOf(g.transform), ["interactable"] = g.interactable, ["blocksRaycasts"] = g.blocksRaycasts, ["ignoreParentGroups"] = g.ignoreParentGroups })) };
            }));
            var path = Path.Combine(directory, "Evidence", "culling", "pointer.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, data.ToString(Formatting.None) + "\n");
            cullingStatus = "Pointer readout written: " + hits.Count + " hits" + (hits.Count == 0 ? "" : ", top " + hits[0].gameObject.name);
        } catch (Exception e) { cullingStatus = "Pointer readout failed: " + e.GetBaseException().Message; }
    }
    // Animation and prop readout. The object readout takes scene object paths separated by ';' (exactly one loaded match
    // each) and writes the transform, activity and every component with its enabled state. A KeyValueBoolAnimator adds its
    // key and that key's value in the nearest KeyValueObject above; a CarContentSwapper adds its loadingBoolKey,
    // maximumSpeedInMph, carTypeFilter and outputContent, and the value of its loading key. The time readout writes the game
    // clock. The prop readout finds the PropInstance whose identifier or GameObject name is the prop ID and dumps its child
    // hierarchy. Everything goes to Evidence/animation/readout.jsonl under the mod folder.
    string animationPaths = "World/Large Scenery/Robinson Gap Mine/Coal Loader;World/Large Scenery/Bryson/Bryson Depot/Clock Simple", animationPropId = "aj-coal-loader-mine", animationLabel = "", animationStatus = "No readout yet";
    long animationSequence; Rect animationWindow = new Rect(1130, 30, 380, 340);
    static JToken Attempt(Func<JToken> read) { try { return read(); } catch (Exception e) { return new JValue("error: " + e.GetBaseException().Message); } }
    static bool Primitive(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);
    // A value as a readout shows it: a Unity object by name, a primitive as it is, anything else by type, text and its primitive fields.
    static JToken Shallow(object o) {
        if (o == null) return JValue.CreateNull();
        if (o is UnityEngine.Object u) return u == null ? (JToken)JValue.CreateNull() : new JValue(u.name);
        var t = o.GetType(); if (Primitive(t)) return JToken.FromObject(o);
        var fields = new JObject();
        foreach (var f in t.GetFields(F).Take(40)) { var v = f.GetValue(o); fields[f.Name] = v == null ? (JToken)JValue.CreateNull() : Primitive(v.GetType()) ? JToken.FromObject(v) : new JValue("<" + v.GetType().Name + ">"); }
        return new JObject { ["type"] = t.FullName, ["text"] = o.ToString(), ["fields"] = fields };
    }
    static JToken Member(object o, string name) => Attempt(() => Shallow(Read(o, name)));
    // The value of a key in the nearest KeyValueObject at or above the component, read through its string indexer.
    static JToken KeyValueFor(Component from, string key) {
        if (String.IsNullOrEmpty(key)) return JValue.CreateNull();
        var kvo = from.GetComponentInParent(TypeNamed("KeyValue.Runtime.KeyValueObject")) as Component;
        if (kvo == null) return new JObject { ["key"] = key, ["found"] = false };
        var indexer = kvo.GetType().GetProperties(F).FirstOrDefault(p => p.GetIndexParameters().Length == 1 && p.GetIndexParameters()[0].ParameterType == typeof(string));
        if (indexer == null) throw new MissingMemberException("KeyValueObject string indexer");
        var value = indexer.GetValue(kvo, new object[] { key });
        return new JObject { ["key"] = key, ["found"] = true, ["object"] = PathOf(kvo.transform), ["valueType"] = value == null ? null : value.GetType().FullName, ["text"] = value == null ? null : value.ToString(), ["boolValue"] = Attempt(() => Shallow(Read(value, "BoolValue"))) };
    }
    // One transform row: its placement and every component on it, with the animation fields of the two game types.
    static JObject ObjectRow(Transform t) {
        var row = new JObject { ["path"] = PathOf(t), ["instanceId"] = t.gameObject.GetInstanceID(), ["worldPosition"] = V(t.position), ["localPosition"] = V(t.localPosition), ["localRotationEuler"] = V(t.localEulerAngles), ["activeSelf"] = t.gameObject.activeSelf, ["activeInHierarchy"] = t.gameObject.activeInHierarchy };
        var components = new JArray();
        foreach (var c in t.GetComponents<Component>()) {
            if (c == null) { components.Add(new JObject { ["type"] = "<missing script>" }); continue; }
            var type = c.GetType().FullName; var entry = new JObject { ["type"] = type };
            if (c is Behaviour behaviour) { entry["enabled"] = behaviour.enabled; entry["isActiveAndEnabled"] = behaviour.isActiveAndEnabled; }
            else if (c.GetType().GetProperty("enabled")?.GetValue(c, null) is bool plainEnabled) entry["enabled"] = plainEnabled;
            if (type == "RollingStock.Controls.KeyValueBoolAnimator") {
                entry["key"] = Member(c, "key"); entry["speed"] = Member(c, "speed"); entry["invert"] = Member(c, "invert"); entry["animationClip"] = Member(c, "animationClip");
                entry["nearestKeyValue"] = Attempt(() => KeyValueFor(c, Convert.ToString(Read(c, "key"))));
            }
            if (type == "RollingStock.CarContentSwapper") {
                entry["loadingBoolKey"] = Member(c, "loadingBoolKey"); entry["maximumSpeedInMph"] = Member(c, "maximumSpeedInMph"); entry["carTypeFilter"] = Member(c, "carTypeFilter"); entry["outputContent"] = Member(c, "outputContent");
                entry["rootKeyValue"] = Attempt(() => KeyValueFor(c, Convert.ToString(Read(c, "loadingBoolKey"))));
            }
            components.Add(entry);
        }
        row["components"] = components; return row;
    }
    static JObject ClockValues() => new JObject {
        ["timeScale"] = Time.timeScale, ["time"] = Time.time, ["frame"] = Time.frameCount,
        ["timeMultiplier"] = Attempt(() => JToken.FromObject(Read(TypeNamed("Game.TimeWeather"), "TimeMultiplier"))),
        ["now"] = Attempt(() => { var now = Read(TypeNamed("Game.TimeWeather"), "Now"); return new JObject { ["text"] = now.ToString(), ["hours"] = Attempt(() => JToken.FromObject(Read(now, "Hours"))), ["totalHours"] = Attempt(() => JToken.FromObject(Read(now, "TotalHours"))) }; })
    };
    JObject AnimationHeader(string readout) => new JObject { ["evidenceKind"] = "animation-readout", ["readout"] = readout, ["schemaVersion"] = 1, ["label"] = animationLabel, ["sequence"] = ++animationSequence, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount, ["gameVersion"] = Application.version };
    static void AppendAnimation(string directory, JObject data) { var path = Path.Combine(directory, "Evidence", "animation", "readout.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.AppendAllText(path, data.ToString(Formatting.None) + "\n"); }
    void ObjectReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var paths = animationPaths.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (paths.Length == 0) throw new InvalidOperationException("No object path");
            var objects = new JArray();
            foreach (var path in paths) {
                try { objects.Add(ObjectRow(One(path))); }
                catch (Exception e) { objects.Add(new JObject { ["path"] = path, ["error"] = e.GetBaseException().Message }); }
            }
            var data = AnimationHeader("object"); data["time"] = ClockValues(); data["objects"] = objects;
            AppendAnimation(directory, data);
            animationStatus = "Object readout " + animationSequence + " written: " + objects.Count + " paths";
        } catch (Exception e) { animationStatus = "Object readout failed: " + e.GetBaseException().Message; }
    }
    void TimeReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var data = AnimationHeader("time"); data["time"] = ClockValues();
            AppendAnimation(directory, data);
            animationStatus = "Time readout " + animationSequence + " written";
        } catch (Exception e) { animationStatus = "Time readout failed: " + e.GetBaseException().Message; }
    }
    void PropReadout() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var id = animationPropId.Trim(); if (id.Length == 0) throw new InvalidOperationException("No prop ID");
            var all = Resources.FindObjectsOfTypeAll(TypeNamed("Helpers.PropInstance")).OfType<Component>().Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded).ToArray();
            var matches = all.Where(c => Convert.ToString(Read(c, "identifier")) == id || c.gameObject.name == id).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Prop " + id + " match count=" + matches.Length + " of " + all.Length + " loaded prop instances; identifier / name: " + String.Join(", ", all.Select(c => Convert.ToString(Read(c, "identifier")) + " / " + c.gameObject.name).Distinct().Take(20)));
            var prop = matches[0]; var transforms = prop.transform.GetComponentsInChildren<Transform>(true); var rows = new JArray();
            foreach (var t in transforms.Take(400)) rows.Add(ObjectRow(t));
            var data = AnimationHeader("prop"); data["time"] = ClockValues();
            data["prop"] = new JObject { ["id"] = id, ["matchedBy"] = Convert.ToString(Read(prop, "identifier")) == id ? "identifier" : "gameObject.name", ["identifier"] = Convert.ToString(Read(prop, "identifier")), ["instanceId"] = prop.GetInstanceID(), ["path"] = PathOf(prop.transform), ["transformCount"] = transforms.Length, ["rowsWritten"] = Math.Min(transforms.Length, 400) };
            data["hierarchy"] = rows;
            AppendAnimation(directory, data);
            animationStatus = "Prop readout " + animationSequence + " written: " + rows.Count + " transforms";
        } catch (Exception e) { animationStatus = "Prop readout failed: " + e.GetBaseException().Message; }
    }
    // Inventory dump. The patcher's inventory is read through reflection, as the other readouts reach the patcher. Listed rows
    // are the entries of the patcher's SceneInventory: the live one of PatcherBehaviour when it exists, else a fresh whole scan
    // that uses the same NativeInventory. Kept-out rows are the loaded components of the patcher's discovery sources that no
    // listed row covers; the patcher gives no reason for them, so the reason is the family rule's result. Each dump appends a
    // header line and one row per object to Evidence/inventory/inventory.jsonl under the mod folder.
    string inventoryStatus = "No dump yet"; long inventorySequence; Rect inventoryWindow = new Rect(1130, 380, 380, 140);
    static string BuildCommit() {
        try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BuildCommit")) { if (s == null) return "unknown"; using (var r = new StreamReader(s)) return r.ReadToEnd().Trim(); } }
        catch { return "unknown"; }
    }
    static JToken Tok(object value) => value == null ? (JToken)JValue.CreateNull() : JToken.FromObject(value);
    static Transform TransformOf(object handle) { var c = handle as Component; if (c != null) return c.transform; var g = handle as GameObject; return g != null ? g.transform : null; }
    static JObject InventoryRow(object handle, Transform t) {
        var go = t.gameObject; var components = new JArray(); var parents = new JArray();
        foreach (var c in go.GetComponents<Component>()) components.Add(new JValue(c == null ? "<missing script>" : c.GetType().FullName));
        for (var p = t.parent; p != null; p = p.parent) parents.Add(new JValue(p.name));
        return new JObject { ["path"] = PathOf(t), ["scene"] = go.scene.name, ["name"] = go.name, ["active"] = go.activeInHierarchy, ["activeSelf"] = go.activeSelf, ["components"] = components, ["parentChain"] = parents, ["root"] = t.root.name, ["worldPosition"] = V(t.position), ["handleType"] = handle.GetType().FullName };
    }
    void InventoryDump() {
        try {
            if (!HomeValid()) throw new InvalidOperationException("Unexpected home or observer mod");
            var nativeType = TypeNamed("RailroaderScenePatcher.Session.NativeInventory");
            var sceneObjectsType = TypeNamed("RailroaderScenePatcher.Families.NativeSceneObjects");
            var patchers = Resources.FindObjectsOfTypeAll(TypeNamed("RailroaderScenePatcher.Session.PatcherBehaviour")).OfType<Component>().Where(c => c != null).ToArray();
            var inventory = patchers.Length == 1 ? Read(Read(patchers[0], "Scan"), "Inventory") : null;
            var source = "live";
            if (inventory == null) {
                source = "fresh";
                const BindingFlags constructorFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var native = nativeType.GetConstructors(constructorFlags).Single().Invoke(new object[] { null });
                inventory = TypeNamed("RailroaderScenePatcher.Core.Scene.SceneInventory").GetConstructors(constructorFlags).Single().Invoke(new object[] { native });
                Call(inventory, "Refresh");
            }
            var stale = (bool)Read(inventory, "IsStale");
            var mapId = String.Join(",", ((IEnumerable)Read(inventory, "maps")).Cast<object>().Select(v => Convert.ToString(v)));
            var entries = ((IEnumerable)Read(inventory, "Entries")).Cast<object>().ToArray();
            var rows = new List<JObject>(); var listed = new HashSet<object>();
            foreach (var entry in entries) {
                var handle = Read(entry, "Handle"); var t = TransformOf(handle); listed.Add(handle);
                if (t == null) { rows.Add(new JObject { ["evidenceKind"] = "inventory-row", ["listed"] = true, ["error"] = "handle has no transform", ["handleType"] = handle.GetType().FullName }); continue; }
                var identity = Read(entry, "Identity");
                var row = InventoryRow(handle, t);
                row["evidenceKind"] = "inventory-row"; row["listed"] = true; row["reason"] = null;
                row["path"] = Tok(Read(identity, "Path")); row["scene"] = Tok(Read(identity, "Scene")); row["name"] = Tok(Read(entry, "DisplayName")); row["patcherActive"] = Tok(Read(entry, "Active"));
                row["family"] = Tok(Read(entry, "Family")); row["category"] = Tok(Read(entry, "Category")); row["kind"] = Tok(Read(identity, "Structure")); row["place"] = null;
                var mapPosition = new JArray(); foreach (var v in (IEnumerable)Read(entry, "Position")) mapPosition.Add(Tok(v)); row["mapPosition"] = mapPosition;
                rows.Add(row);
            }
            var keptOut = 0; var keptOutRows = new List<JObject>();
            var candidates = Resources.FindObjectsOfTypeAll<MonoBehaviour>().Cast<Component>()
                .Concat(((IEnumerable)Call(sceneObjectsType, "ListedTransforms")).Cast<Component>());
            foreach (var c in candidates) {
                if (c == null || !c.gameObject.scene.IsValid() || !c.gameObject.scene.isLoaded) continue;
                if (listed.Contains(c) || listed.Contains(c.gameObject)) continue;
                string family = null, reason;
                try { family = (string)Call(sceneObjectsType, "FamilyOf", c); reason = family == null ? "no family rule" : "family set but not listed (owned-object filter or stale list)"; }
                catch (Exception e) { reason = "family read failed: " + e.GetBaseException().Message; }
                var root = c.transform.root.name;
                var row = InventoryRow(c, c.transform);
                row["evidenceKind"] = "inventory-row"; row["listed"] = false; row["reason"] = reason; row["candidateFamily"] = family;
                row["family"] = null; row["category"] = null; row["kind"] = null; row["place"] = null;
                row["candidateType"] = c.GetType().FullName; row["sceneRootListed"] = Call(sceneObjectsType, "ScopeExclusion", c.gameObject, false) == null;
                keptOutRows.Add(row); keptOut++;
            }
            var header = new JObject { ["evidenceKind"] = "inventory-dump", ["schemaVersion"] = 1, ["sequence"] = ++inventorySequence, ["utc"] = DateTime.UtcNow.ToString("O"), ["frame"] = Time.frameCount, ["gameVersion"] = Application.version, ["buildCommit"] = BuildCommit(), ["mapId"] = mapId, ["inventorySource"] = source, ["inventoryStale"] = stale, ["listedCount"] = entries.Length, ["keptOutCount"] = keptOut };
            var path = Path.Combine(directory, "Evidence", "inventory", "inventory.jsonl"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string> { header.ToString(Formatting.None) };
            foreach (var r in rows.Concat(keptOutRows)) { r["sequence"] = inventorySequence; lines.Add(r.ToString(Formatting.None)); }
            File.AppendAllLines(path, lines);
            inventoryStatus = "Inventory dump " + inventorySequence + " written: " + entries.Length + " listed, " + keptOut + " kept out (" + source + (stale ? ", stale" : "") + ")";
        } catch (Exception e) { inventoryStatus = "Inventory dump failed: " + e.GetBaseException().Message; }
    }
    void OnGUI() {
        if (loaded && HomeValid())
            cullingWindow = GUI.Window(0x4933394E, cullingWindow, id => {
                GUILayout.Label(cullingStatus);
                GUILayout.Label("Group path"); cullingPath = GUILayout.TextField(cullingPath);
                GUILayout.Label("Pad marker ID (crossbucks that share a path)"); cullingPadMarkerId = GUILayout.TextField(cullingPadMarkerId);
                GUILayout.Label("Label"); cullingLabel = GUILayout.TextField(cullingLabel);
                if (GUILayout.Button("Culling readout")) CullingReadout();
                if (GUILayout.Button("Collider readout")) ColliderReadout();
                if (GUILayout.Button("Crossing span readout")) SpanReadout();
                GUI.DragWindow(new Rect(0, 0, 10000, 20));
            }, "Culling readout");
        if (loaded && HomeValid())
            animationWindow = GUI.Window(0x49333950, animationWindow, id => {
                GUILayout.Label(animationStatus);
                GUILayout.Label("Object paths (separate with ;)"); animationPaths = GUILayout.TextField(animationPaths);
                GUILayout.Label("Prop ID"); animationPropId = GUILayout.TextField(animationPropId);
                GUILayout.Label("Label"); animationLabel = GUILayout.TextField(animationLabel);
                if (GUILayout.Button("Object readout")) ObjectReadout();
                if (GUILayout.Button("Time readout")) TimeReadout();
                if (GUILayout.Button("Prop readout")) PropReadout();
                GUI.DragWindow(new Rect(0, 0, 10000, 20));
            }, "Animation readout");
        if (loaded && HomeValid())
            inventoryWindow = GUI.Window(0x49333951, inventoryWindow, id => {
                GUILayout.Label(inventoryStatus);
                if (GUILayout.Button("Inventory dump")) InventoryDump();
                GUI.DragWindow(new Rect(0, 0, 10000, 20));
            }, "Inventory dump");
        if (!ready) return;
        window = GUI.Window(0x4933394F, window, id => {
            GUILayout.Label(status);
            if (GUILayout.Button("Focus board")) Focus(BoardPath);
            if (GUILayout.Button("Focus T-47")) Focus("World/Mile Posts/T-47");
            if (!File.Exists(Path.Combine(directory, "Baseline.json")) && GUILayout.Button("Snapshot baseline")) Snapshot("baseline");
            if (GUILayout.Button("Snapshot after")) Snapshot("after");
            if (GUILayout.Button("Snapshot restoration")) Snapshot("restoration");
            if (GUILayout.Button("Replay application callback once")) Replay();
            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }, "Issue 39 observation");
    }
}
