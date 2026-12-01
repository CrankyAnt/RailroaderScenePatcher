// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// GameTest helper for ticket #55: creates, on request and only in a clean map-editor session, two test devices beneath the
// Allen crossing controller (BushnellWhittier-MapManager / World/Roads Sylva/Grade Crossing - Allen), cloned from its
// "Signal 1" Wishbone signal:
//   "GameTest Variant Signal"        - renamed lamp and gate objects, primitive meshes, other lamp colours, half gate speed;
//                                      same mechanism (lamp on the lights key, gate on the gates key, Animator and clip,
//                                      lamp material), so the light/gate pattern accepts it;
//   "GameTest Broken Variant Signal" - the same, but its lamp observes the controller's "mode" key, so the pattern rejects it
//                                      for exactly that lamp-key rule.
// The animated "Gate" child and the LOD objects keep their names, so the gate clip still binds. Every created object is
// HideFlags.DontSave; Unity scene objects are never part of the editor's map data (MapEditor.Save writes MapDTO only).
// Nothing is created while the editor has unsaved changes. Devices are destroyed on request and on world unload.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameTestVariant;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using RollingStock.Controls;
using Track;
using Track.Crossings;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class VariantDevicesEntry : IModEntryPoint, IWorldLifecycle {
    GameObject host; VariantDevicesBehaviour behaviour;
    public void OnModLoad(IModContext context) {
        host = new GameObject("GameTest variant devices"); UnityEngine.Object.DontDestroyOnLoad(host);
        behaviour = host.AddComponent<VariantDevicesBehaviour>();
        behaviour.Init(context.ModDirectory);
    }
    public void OnWorldLoad() { if (behaviour != null) behaviour.WorldLoaded = true; }
    public void OnWorldUnload() { if (behaviour != null) behaviour.Unloaded(); }
    public void OnModUnload() { if (behaviour != null) behaviour.Unloaded(); if (host != null) UnityEngine.Object.Destroy(host); }
}

sealed class AllenDevices : IDeviceBridge {
    internal const string Scene = "BushnellWhittier-MapManager", ControllerPath = "World/Roads Sylva/Grade Crossing - Allen", SourceName = "Signal 1";
    internal const string VariantName = "GameTest Variant Signal", BrokenName = "GameTest Broken Variant Signal";
    readonly Action<string> log;
    readonly List<GameObject> created = new List<GameObject>();
    internal AllenDevices(Action<string> log) { this.log = log; }

    static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
    static List<GameObject> At(string scene, string path) {
        var names = path.Split('/'); var found = new List<GameObject>();
        for (int i = 0; i < SceneManager.sceneCount; i++) {
            var s = SceneManager.GetSceneAt(i);
            if (!s.IsValid() || !s.isLoaded || s.name != scene) continue;
            IEnumerable<Transform> level = s.GetRootGameObjects().Select(g => g.transform).Where(t => t.name == names[0]);
            for (int n = 1; n < names.Length; n++) { var name = names[n]; level = level.SelectMany(t => Enumerable.Range(0, t.childCount).Select(t.GetChild)).Where(t => t.name == name).ToList(); }
            found.AddRange(level.Select(t => t.gameObject));
        }
        return found;
    }
    // The controller and its Signal 1 source, or a reason.
    (GameObject controller, GameObject source, string problem) Find() {
        var matches = At(Scene, ControllerPath);
        if (matches.Count != 1) return (null, null, matches.Count + " objects at " + Scene + "/" + ControllerPath);
        var controller = matches[0];
        if (controller.GetComponent<GradeCrossingController>() == null) return (null, null, "no GradeCrossingController at " + ControllerPath);
        var sources = Enumerable.Range(0, controller.transform.childCount).Select(i => controller.transform.GetChild(i).gameObject).Where(g => g.name == SourceName).ToList();
        if (sources.Count != 1) return (controller, null, sources.Count + " children named " + SourceName);
        var source = sources[0];
        if (source.GetComponentsInChildren<KeyValueLampMaterialController>(true).Length != 1 || source.GetComponentsInChildren<KeyValueBoolAnimator>(true).Length != 1) return (controller, null, SourceName + " does not hold exactly one lamp and one gate");
        return (controller, source, null);
    }
    List<GameObject> Existing(GameObject controller) {
        var list = created.Where(g => g != null).ToList();
        if (controller != null) foreach (Transform t in controller.transform) if ((t.name == VariantName || t.name == BrokenName) && (t.gameObject.hideFlags & HideFlags.DontSave) == HideFlags.DontSave && !list.Contains(t.gameObject)) list.Add(t.gameObject);
        return list;
    }
    public SessionState State() {
        var s = new SessionState();
        try { s.Editor = Game.ActiveMapDefinition.IsEditTarget; } catch (Exception) { s.Editor = false; }
        try { var c = Game.MapEditor.MapEditorController.Shared; s.Dirty = c != null && c.isActiveAndEnabled && c.MapEditor != null ? c.MapEditor.IsDirty : (bool?)null; } catch (Exception) { s.Dirty = null; }
        var (controller, source, problem) = Find();
        s.WorldLoaded = SceneManager.sceneCount > 0 && At(Scene, "World").Count > 0;
        s.ControllerFound = controller != null && source != null; s.ControllerProblem = problem;
        s.Present = Existing(controller).Select(g => g.scene.name + "/" + PathOf(g.transform)).ToList();
        return s;
    }
    public JObject Create() {
        var (controller, source, problem) = Find();
        if (problem != null) throw new InvalidOperationException(problem);
        var cube = Primitive(PrimitiveType.Cube); var cylinder = Primitive(PrimitiveType.Cylinder);
        var result = new JObject { ["controller"] = Scene + "/" + ControllerPath, ["source"] = Scene + "/" + ControllerPath + "/" + SourceName };
        var built = new List<GameObject>();
        try {
            var variant = Build(controller, source, VariantName, "GameTest Variant Lamp", "GameTest Variant Gate", null, new Color(0.15f, 0.45f, 1f), 0.5f, 4f, cube, cylinder);
            built.Add(variant.root);
            var broken = Build(controller, source, BrokenName, "GameTest Broken Variant Lamp", "GameTest Broken Variant Gate", "mode", new Color(1f, 0.2f, 0.85f), 0.5f, 8f, cube, cylinder);
            built.Add(broken.root);
            result["devices"] = new JArray(variant.report, broken.report);
        } catch {
            foreach (var g in built) if (g != null) UnityEngine.Object.DestroyImmediate(g);
            throw;
        }
        created.AddRange(built);
        foreach (var d in (JArray)result["devices"]) log("created " + (string)d["path"] + " (model " + (string)d["model"] + ", lamp key '" + (string)d["lampKey"] + "', gate speed " + (string)d["gateSpeed"] + ")");
        return result;
    }
    static Mesh Primitive(PrimitiveType type) {
        var temp = GameObject.CreatePrimitive(type);
        try { return temp.GetComponent<MeshFilter>().sharedMesh; } finally { UnityEngine.Object.DestroyImmediate(temp); }
    }
    (GameObject root, JObject report) Build(GameObject controller, GameObject source, string rootName, string lampName, string gateName, string lampKey, Color on, float speedFactor, float offset, Mesh cube, Mesh cylinder) {
        // Clone under an inactive holder, change it, then move it beneath the controller and enable it, so the lamp and gate
        // initialize once with their final keys and find the controller's key-value object among their parents.
        var holder = new GameObject("GameTest variant holder"); holder.SetActive(false);
        try {
            var root = UnityEngine.Object.Instantiate(source, holder.transform, false);
            root.name = rootName;
            var lamp = root.GetComponentsInChildren<KeyValueLampMaterialController>(true).Single();
            var gate = root.GetComponentsInChildren<KeyValueBoolAnimator>(true).Single();
            var sourceLampKey = lamp.key; var sourceSpeed = gate.speed;
            if (lamp.gameObject != root) lamp.gameObject.name = lampName;
            if (gate.gameObject != root && gate.gameObject != lamp.gameObject) gate.gameObject.name = gateName;
            if (lampKey != null) lamp.key = lampKey;
            foreach (var target in lamp.materialTargets ?? new KeyValueLampMaterialController.MaterialTarget[0]) {
                if (target == null) continue;
                target.lampColorTrue = on; target.lampColorFalse = new Color(on.r * 0.15f, on.g * 0.15f, on.b * 0.15f, 1f);
            }
            gate.speed = sourceSpeed * speedFactor;
            // Swap the meshes: everything beneath an object named "Gate" becomes a cube, the rest a cylinder. Renderers keep
            // their shared materials, so the lamp material stays in use under the lamp targets.
            int cubes = 0, cylinders = 0;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true)) {
                bool underGate = false; for (var t = filter.transform; t != null && t != root.transform; t = t.parent) if (t.name == "Gate") underGate = true;
                filter.sharedMesh = underGate ? cube : cylinder; if (underGate) cubes++; else cylinders++;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags |= HideFlags.DontSave;
            root.transform.SetParent(controller.transform, false);
            root.transform.position = source.transform.position + source.transform.right * offset;
            root.transform.rotation = source.transform.rotation;
            root.SetActive(true);
            Vector3 game; try { game = Helpers.WorldTransformer.WorldToGame(root.transform.position); } catch (Exception) { game = root.transform.position; }
            var report = new JObject {
                ["path"] = root.scene.name + "/" + PathOf(root.transform), ["model"] = gate.gameObject.name,
                ["lamp"] = PathOf(lamp.transform), ["lampKey"] = lamp.key, ["sourceLampKey"] = sourceLampKey,
                ["lampColorTrue"] = new JArray(Math.Round(on.r, 3), Math.Round(on.g, 3), Math.Round(on.b, 3)), ["materialTargets"] = lamp.materialTargets?.Length ?? 0,
                ["gate"] = PathOf(gate.transform), ["gateSpeed"] = gate.speed.ToString("0.###", CultureInfo.InvariantCulture), ["sourceGateSpeed"] = sourceSpeed.ToString("0.###", CultureInfo.InvariantCulture),
                ["animator"] = gate.GetComponent<Animator>() != null, ["clip"] = gate.animationClip != null ? gate.animationClip.name : null,
                ["cubeMeshes"] = cubes, ["cylinderMeshes"] = cylinders, ["gamePosition"] = new JArray(Math.Round(game.x, 3), Math.Round(game.y, 3), Math.Round(game.z, 3)),
                ["dontSave"] = true,
            };
            return (root, report);
        } finally { UnityEngine.Object.Destroy(holder); }
    }
    public IReadOnlyList<string> Remove() {
        var (controller, _, _) = Find();
        var removed = new List<string>();
        foreach (var g in Existing(controller)) { removed.Add(g.scene.name + "/" + PathOf(g.transform)); UnityEngine.Object.DestroyImmediate(g); }
        created.Clear();
        foreach (var r in removed) log("removed " + r);
        return removed;
    }
    internal int Forget() { int n = created.Count(g => g != null); foreach (var g in created) if (g != null) UnityEngine.Object.Destroy(g); created.Clear(); return n; }
}

public sealed class VariantDevicesBehaviour : MonoBehaviour {
    const string Tag = "[GameTest VariantDevices] ";
    internal bool WorldLoaded;
    AllenDevices devices; RequestProcessor processor; string logPath; float nextPoll;
    public void Init(string modDirectory) {
        logPath = Path.Combine(modDirectory, "VariantDevices.log");
        devices = new AllenDevices(Log);
        var config = Path.Combine(modDirectory, "VariantDevices.config.json");
        try {
            if (!File.Exists(config)) { Log("no VariantDevices.config.json; requests disabled"); return; }
            var c = JObject.Parse(File.ReadAllText(config));
            if (!c.Properties().Select(p => p.Name).SequenceEqual(new[] { "requestDirectory" })) throw new InvalidDataException("config fields must be exactly requestDirectory");
            var dir = (string)c["requestDirectory"];
            if (!Path.IsPathRooted(dir ?? "") || !Directory.Exists(dir)) throw new DirectoryNotFoundException("request directory missing: " + dir);
            processor = new RequestProcessor(Path.GetFullPath(dir), devices, () => DateTime.UtcNow, Log);
            Log("configured; requests in " + dir);
        } catch (Exception e) { LogError("configuration failed, requests disabled: " + e.Message); }
    }
    void Log(string m) { Debug.Log(Tag + m); Append(m); }
    void LogError(string m) { Debug.LogError(Tag + m); Append("ERROR " + m); }
    void Append(string m) { try { File.AppendAllText(logPath, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + m + "\n"); } catch (Exception) { } }
    internal void Unloaded() {
        WorldLoaded = false;
        try { var n = devices?.Forget() ?? 0; if (n > 0) Log("world unload: destroyed " + n + " test devices"); } catch (Exception e) { LogError("unload cleanup failed: " + e.Message); }
    }
    void Update() {
        if (processor == null || !WorldLoaded || Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + 0.25f;
        try { processor.Poll(); } catch (Exception e) { LogError("request polling failed: " + e.Message); }
    }
}
