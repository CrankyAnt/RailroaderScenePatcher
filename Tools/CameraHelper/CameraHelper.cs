// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// GameTest camera helper: sets the strategy camera exactly from an in-game panel (F8) and from script requests.
// Test tooling only; it never touches the patcher UI, never selects or moves scene objects, and only uses the
// game's own camera API in game coordinates (Railroader 0.6.2 build 26335745):
//   CameraSelector.shared.CurrentCameraIdentifier / CurrentCameraPosition / ZoomToPoint (selects the strategy camera)
//   StrategyCameraController.CaptureState() / Restore(StrategyCameraState) (game position, distance, angleX, angleY)
//   Helpers.WorldTransformer.WorldToGame for a followed car's ground point.
// An input-driven route (Request-FlightCheck.ps1 -Drive input) also writes the strategy camera's private movement
// input and view fields by reflection, so the game's own fixed-step camera movement flies the route.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Cameras;
using GameTestCamera;
using Helpers;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class CameraHelperEntry : IModEntryPoint, IWorldLifecycle {
    GameObject host; CameraHelperBehaviour behaviour;
    public void OnModLoad(IModContext context) {
        host = new GameObject("GameTest camera helper"); UnityEngine.Object.DontDestroyOnLoad(host);
        behaviour = host.AddComponent<CameraHelperBehaviour>();
        behaviour.Init(context.ModDirectory);
    }
    public void OnWorldLoad() { if (behaviour != null) behaviour.WorldLoaded = true; }
    public void OnWorldUnload() { if (behaviour != null) behaviour.Unloaded(); }
    public void OnModUnload() { if (host != null) UnityEngine.Object.Destroy(host); }
}

// Reads and sets the camera through the game's API.
sealed class GameCameraBridge : ICameraBridge, ICameraDriveBridge {
    // StrategyCameraController.Update reads the movement keys into _movementInput every frame, and its fixed-step
    // UpdateCameraPosition turns that into movement: velocity eased towards distanceToSpeed(distance) * fixedDeltaTime
    // * input, ground target moved by 50 * fixedDeltaTime * velocity and snapped to the ground, rig moved through its
    // rigidbody. Writing the input after Update makes the next fixed steps fly it exactly as held keys do.
    FieldInfo movementInput, angleY, angleX, distance;
    static FieldInfo Field(string name) {
        var f = typeof(StrategyCameraController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (f == null) throw new MissingFieldException("StrategyCameraController." + name + " is not in this game build");
        return f;
    }
    public void Drive(CameraView hold, double vx, double vz) {
        var sel = Selector();
        if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy) throw new InvalidOperationException("the strategy camera is not active (active: " + sel.CurrentCameraIdentifier + ")");
        var controller = sel.strategyCamera;
        if (movementInput == null) { angleY = Field("_angleY"); angleX = Field("_angleX"); distance = Field("_distance"); movementInput = Field("_movementInput"); }
        if (!(Time.timeScale > 0f)) throw new InvalidOperationException("game time is paused, so the game's own camera movement does not run");
        // Metres per second of ground-target movement for one unit of movement input.
        float perUnit = 50f * controller.distanceToSpeed.Evaluate((float)hold.Distance) * Time.fixedDeltaTime * Time.timeScale;
        if (!(perUnit > 1e-6f)) throw new InvalidOperationException("the game's camera speed at distance " + hold.Distance.ToString(CultureInfo.InvariantCulture) + " is zero");
        var world = new Vector3((float)vx, 0f, (float)vz) / perUnit;
        // The game turns its input from the rig's heading to the world; turn the wanted velocity the other way.
        var local = Quaternion.Inverse(Quaternion.Euler(0f, controller.transform.rotation.eulerAngles.y, 0f)) * world;
        angleY.SetValue(controller, (float)hold.Yaw); angleX.SetValue(controller, (float)hold.Pitch); distance.SetValue(controller, (float)hold.Distance);
        movementInput.SetValue(controller, local);
    }
    public void StopDrive() {
        var sel = CameraSelector.shared;
        if (movementInput != null && sel != null && sel.strategyCamera != null) movementInput.SetValue(sel.strategyCamera, Vector3.zero);
    }
    static CameraSelector Selector() {
        var s = CameraSelector.shared;
        if (s == null || s.strategyCamera == null) throw new InvalidOperationException("no world camera (world not loaded)");
        return s;
    }
    public CameraReading Read() {
        var sel = Selector(); var strategy = sel.strategyCamera;
        var state = strategy.CaptureState();
        var r = new CameraReading { Active = sel.CurrentCameraIdentifier.ToString(), FollowCar = state.FollowCarId };
        if (string.IsNullOrEmpty(state.FollowCarId)) {
            r.Strategy = new CameraView(state.GamePosition.x, state.GamePosition.y, state.GamePosition.z, CameraMath.NormalizeYaw(state.AngleY), state.AngleX, state.Distance);
        } else {
            // While following a car the state is car-relative; report the absolute ground point and yaw instead.
            var g = WorldTransformer.WorldToGame(strategy.GroundPosition);
            r.Strategy = new CameraView(g.x, g.y, g.z, CameraMath.NormalizeYaw(strategy.CameraContainer.rotation.eulerAngles.y), state.AngleX, state.Distance);
        }
        var eye = sel.CurrentCameraPosition; r.Eye = new double[] { eye.x, eye.y, eye.z };
        var cam = Camera.main;
        if (cam != null) { var e = cam.transform.rotation.eulerAngles; r.EyeYaw = e.y; r.EyePitch = e.x > 180 ? e.x - 360 : e.x; }
        return r;
    }
    public void Apply(CameraView v) {
        var sel = Selector();
        var position = new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy) {
            sel.ZoomToPoint(position);
            if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy) throw new InvalidOperationException("the game did not select the strategy camera (active: " + sel.CurrentCameraIdentifier + ")");
        }
        if (!sel.strategyCamera.Restore(new StrategyCameraState(position, null, (float)v.Distance, (float)v.Pitch, (float)v.Yaw))) throw new InvalidOperationException("StrategyCameraController.Restore refused the view");
    }
}

public sealed class CameraHelperBehaviour : MonoBehaviour {
    const string Tag = "[GameTest CameraHelper] ";
    const int WindowId = 0x47434148;
    internal bool WorldLoaded;
    CameraCommands commands; RequestProcessor processor; string logPath;
    float nextPoll, nextRead;
    bool shown; Rect window = new Rect(12, 0, 340, 0);
    JObject current; string status = "";
    readonly string[] fields = { "", "", "", "", "", "" };
    static readonly string[] FieldNames = { "x", "y", "z", "yaw", "pitch", "distance" };
    int angleStep; string freeAngle = "15"; string moveDistance = "10"; string presetName = "";
    Vector2 presetScroll;
    GameObject canvasRoot; RectTransform shield;

    public void Init(string modDirectory) {
        logPath = Path.Combine(modDirectory, "CameraHelper.log");
        commands = new CameraCommands(new GameCameraBridge(), new PresetStore(Path.Combine(modDirectory, "camera-presets.json")), () => DateTime.UtcNow);
        var config = Path.Combine(modDirectory, "CameraHelper.config.json");
        try {
            if (File.Exists(config)) {
                var c = JObject.Parse(File.ReadAllText(config));
                if (!c.Properties().Select(p => p.Name).SequenceEqual(new[] { "requestDirectory" })) throw new InvalidDataException("config fields must be exactly requestDirectory");
                var dir = (string)c["requestDirectory"];
                if (!Path.IsPathRooted(dir ?? "") || !Directory.Exists(dir)) throw new DirectoryNotFoundException("request directory missing: " + dir);
                processor = new RequestProcessor(Path.GetFullPath(dir), commands, () => DateTime.UtcNow, Log);
                Log("configured; requests in " + dir + "; presets in " + commands.Presets.Path);
            } else Log("no CameraHelper.config.json; script requests disabled, panel available (F8)");
        } catch (Exception e) { LogError("configuration failed, script requests disabled: " + e.Message); }
    }
    void Log(string message) { Debug.Log(Tag + message); Append(message); }
    void LogError(string message) { Debug.LogError(Tag + message); Append("ERROR " + message); }
    void Append(string message) { try { if (logPath != null) File.AppendAllText(logPath, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + message + "\n"); } catch (Exception) { } }

    internal void Unloaded() {
        WorldLoaded = false;
        try { processor?.Abort("world unloaded"); } catch (Exception e) { LogError("path abort failed: " + e.Message); }
    }
    void Update() {
        if (processor != null && WorldLoaded) { try { processor.Tick(Time.frameCount); } catch (Exception e) { LogError("path tick failed: " + e.Message); } }
        if (Input.GetKeyDown(KeyCode.F8)) { shown = !shown; if (shown) { Refresh(); FillFields(); } }
        if (processor != null && WorldLoaded && Time.unscaledTime >= nextPoll) {
            nextPoll = Time.unscaledTime + 0.25f;
            try { processor.Poll(); } catch (Exception e) { LogError("request polling failed: " + e.Message); }
        }
        if (shown && Time.unscaledTime >= nextRead) { nextRead = Time.unscaledTime + 0.2f; Refresh(); }
        UpdateShield();
    }
    void LateUpdate() {
        if (processor != null && WorldLoaded) { try { processor.LateTick(Time.frameCount); } catch (Exception e) { LogError("route tick failed: " + e.Message); } }
    }
    void Refresh() { try { current = commands.Get(); } catch (Exception e) { current = null; status = e.Message; } }
    void FillFields() {
        if (current == null) return;
        var v = (JObject)current["view"];
        for (int i = 0; i < 6; i++) fields[i] = ((double)v[FieldNames[i]]).ToString(i < 3 ? "0.###" : "0.##", CultureInfo.InvariantCulture);
    }
    void Run(string label, Func<JObject> action) {
        if (processor != null && processor.PathRunning) { status = label + " ignored: a camera path or route is running"; return; }
        try { current = action(); status = label + ": " + (string)current["line"]; var adj = current["adjusted"] as JArray; if (adj != null && adj.Count > 0) status += " (" + string.Join("; ", adj.Select(a => (string)a)) + ")"; Log("panel " + label + " -> " + (string)current["line"]); }
        catch (Exception e) { status = label + " failed: " + e.Message; LogError("panel " + label + " failed: " + e.Message); }
    }
    double AngleStep() {
        if (angleStep == 0) return 36; if (angleStep == 1) return 90;
        return double.TryParse(freeAngle, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && CameraMath.Finite(d) ? d : throw new FormatException("free angle is not a number");
    }
    static double Parse(string s, string name) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && CameraMath.Finite(d) ? d : throw new FormatException(name + " is not a number (use '.' as decimal separator)");

    void OnGUI() {
        if (!shown) return;
        if (window.height <= 0) window = new Rect(12, Mathf.Max(12, Screen.height - 640), 340, 600);
        window = GUILayout.Window(WindowId, window, Draw, "GameTest camera (F8)");
        window.x = Mathf.Clamp(window.x, 0, Mathf.Max(0, Screen.width - window.width));
        window.y = Mathf.Clamp(window.y, 0, Mathf.Max(0, Screen.height - 40));
    }
    void Draw(int id) {
        if (current != null) {
            var v = (JObject)current["view"];
            GUILayout.Label("Camera " + (string)current["camera"] + ((string)current["followCar"] != null ? ", following " + (string)current["followCar"] : ""));
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Target {0:0.##}, {1:0.##}, {2:0.##}", (double)v["x"], (double)v["y"], (double)v["z"]));
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Yaw {0:0.#}  Pitch {1:0.#}  Distance {2:0.#}", (double)v["yaw"], (double)v["pitch"], (double)v["distance"]));
        } else GUILayout.Label("No camera: " + status);
        GUILayout.Space(4);
        for (int i = 0; i < 6; i++) { GUILayout.BeginHorizontal(); GUILayout.Label(FieldNames[i], GUILayout.Width(60)); fields[i] = GUILayout.TextField(fields[i]); GUILayout.EndHorizontal(); }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Fill from current")) FillFields();
        if (GUILayout.Button("Apply")) Run("apply", () => commands.Set(new CameraView(Parse(fields[0], "x"), Parse(fields[1], "y"), Parse(fields[2], "z"), Parse(fields[3], "yaw"), Parse(fields[4], "pitch"), Parse(fields[5], "distance"))));
        GUILayout.EndHorizontal();
        GUILayout.Space(4);
        GUILayout.BeginHorizontal(); GUILayout.Label("Angle step", GUILayout.Width(70)); angleStep = GUILayout.Toolbar(angleStep, new[] { "10% (36°)", "25% (90°)", "free" }); GUILayout.EndHorizontal();
        if (angleStep == 2) { GUILayout.BeginHorizontal(); GUILayout.Label("degrees", GUILayout.Width(70)); freeAngle = GUILayout.TextField(freeAngle); GUILayout.EndHorizontal(); }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Rotate left")) Run("rotate left", () => commands.Rotate(-AngleStep()));
        if (GUILayout.Button("Rotate right")) Run("rotate right", () => commands.Rotate(AngleStep()));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Tilt up")) Run("tilt up", () => commands.Tilt(-AngleStep()));
        if (GUILayout.Button("Tilt down")) Run("tilt down", () => commands.Tilt(AngleStep()));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Zoom in 10%")) Run("zoom in 10%", () => commands.Zoom(0.9));
        if (GUILayout.Button("in 25%")) Run("zoom in 25%", () => commands.Zoom(0.75));
        if (GUILayout.Button("out 10%")) Run("zoom out 10%", () => commands.Zoom(1.1));
        if (GUILayout.Button("out 25%")) Run("zoom out 25%", () => commands.Zoom(1.25));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Move", GUILayout.Width(40)); moveDistance = GUILayout.TextField(moveDistance, GUILayout.Width(60));
        if (GUILayout.Button("Forward")) Run("move forward", () => commands.Move(Parse(moveDistance, "move distance")));
        if (GUILayout.Button("Back")) Run("move back", () => commands.Move(-Parse(moveDistance, "move distance")));
        GUILayout.EndHorizontal();
        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        presetName = GUILayout.TextField(presetName);
        if (GUILayout.Button("Save preset", GUILayout.Width(100))) Run("save preset " + presetName, () => commands.SavePreset(presetName.Trim()));
        GUILayout.EndHorizontal();
        IReadOnlyList<string> names;
        try { names = commands.Presets.Names(); } catch (Exception e) { names = new string[0]; GUILayout.Label(e.Message); }
        presetScroll = GUILayout.BeginScrollView(presetScroll, GUILayout.Height(90));
        foreach (var n in names) if (GUILayout.Button(n)) { var name = n; Run("preset " + name, () => commands.Preset(name)); FillFields(); }
        GUILayout.EndScrollView();
        if (GUILayout.Button("Copy view")) {
            if (current != null) { GUIUtility.systemCopyBuffer = (string)current["line"]; status = "copied: " + (string)current["line"]; Log("copied " + (string)current["line"]); }
        }
        GUILayout.Label(status);
        GUI.DragWindow(new Rect(0, 0, 10000, 22));
    }

    // A transparent UI-layer raycast target under the panel, so GameInput.IsMouseOverUI is true over it and clicks
    // or scrolls on the panel do not reach editor picking, terrain tools or the strategy camera.
    void UpdateShield() {
        try {
            if (canvasRoot == null) {
                if (EventSystem.current == null) return;
                var layer = Layers.UI; if (layer < 0 || layer > 31) return;
                canvasRoot = new GameObject("GameTest camera helper pointer region", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                canvasRoot.layer = layer; canvasRoot.transform.SetParent(transform, false);
                var canvas = canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 32759; canvas.scaleFactor = 1;
                var region = new GameObject("panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                region.layer = layer; region.transform.SetParent(canvasRoot.transform, false);
                var image = region.GetComponent<Image>(); image.color = Color.clear; image.raycastTarget = true;
                region.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
                shield = (RectTransform)region.transform;
                shield.anchorMin = shield.anchorMax = shield.pivot = Vector2.zero;
            }
            shield.gameObject.SetActive(shown);
            if (shown) { shield.anchoredPosition = new Vector2(window.x, Screen.height - window.y - window.height); shield.sizeDelta = new Vector2(window.width, window.height); }
        } catch (Exception e) { LogError("pointer region unavailable; panel clicks may reach the world: " + e.Message); canvasRoot = null; shown = false; }
    }
    void OnDestroy() { if (canvasRoot != null) Destroy(canvasRoot); }
}
