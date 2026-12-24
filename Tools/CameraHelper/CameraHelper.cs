// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Cameras;
using Helpers;
using Map.Runtime;
using Model.Database;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using Track;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CameraHelper;

sealed class GameCameraBridge : ICameraBridge, ICameraDriveBridge
{
    FieldInfo? movementInput,
        angleY,
        angleX,
        distance;

    static FieldInfo Field(string name)
    {
        var f = typeof(StrategyCameraController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (f == null)
            throw new MissingFieldException("StrategyCameraController." + name + " is not in this game build");
        return f;
    }

    public void Drive(CameraView hold, double vx, double vz)
    {
        var sel = Selector();
        if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy)
            throw new InvalidOperationException(
                "the strategy camera is not active (active: " + sel.CurrentCameraIdentifier + ")"
            );
        var controller = sel.strategyCamera;
        var input = movementInput;
        var yaw = angleY;
        var pitch = angleX;
        var range = distance;
        if (input == null || yaw == null || pitch == null || range == null)
        {
            angleY = yaw = Field("_angleY");
            angleX = pitch = Field("_angleX");
            distance = range = Field("_distance");
            movementInput = input = Field("_movementInput");
        }
        if (!(Time.timeScale > 0f))
            throw new InvalidOperationException("game time is paused, so the game's own camera movement does not run");
        float perUnit =
            50f * controller.distanceToSpeed.Evaluate((float)hold.Distance) * Time.fixedDeltaTime * Time.timeScale;
        if (!(perUnit > 1e-6f))
            throw new InvalidOperationException(
                "the game's camera speed at distance "
                    + hold.Distance.ToString(CultureInfo.InvariantCulture)
                    + " is zero"
            );
        var world = new Vector3((float)vx, 0f, (float)vz) / perUnit;
        var local = Quaternion.Inverse(Quaternion.Euler(0f, controller.transform.rotation.eulerAngles.y, 0f)) * world;
        yaw.SetValue(controller, (float)hold.Yaw);
        pitch.SetValue(controller, (float)hold.Pitch);
        range.SetValue(controller, (float)hold.Distance);
        input.SetValue(controller, local);
    }

    public void StopDrive()
    {
        var input = movementInput;
        var sel = CameraSelector.shared;
        if (input == null || sel == null)
            return;
        var strategy = sel.strategyCamera;
        if (strategy != null)
            input.SetValue(strategy, Vector3.zero);
    }

    static CameraSelector Selector()
    {
        var s = CameraSelector.shared;
        var strategy = s == null ? null : s.strategyCamera;
        if (s == null || strategy == null)
            throw new InvalidOperationException("no world camera (world not loaded)");
        return s;
    }

    public CameraReading Read()
    {
        var sel = Selector();
        var strategy = sel.strategyCamera;
        var state = strategy.CaptureState();
        var r = new CameraReading { Active = sel.CurrentCameraIdentifier.ToString(), FollowCar = state.FollowCarId };
        if (string.IsNullOrEmpty(state.FollowCarId))
        {
            r.Strategy = new CameraView(
                state.GamePosition.x,
                state.GamePosition.y,
                state.GamePosition.z,
                CameraMath.NormalizeYaw(state.AngleY),
                state.AngleX,
                state.Distance
            );
        }
        else
        {
            var g = WorldTransformer.WorldToGame(strategy.GroundPosition);
            r.Strategy = new CameraView(
                g.x,
                g.y,
                g.z,
                CameraMath.NormalizeYaw(strategy.CameraContainer.rotation.eulerAngles.y),
                state.AngleX,
                state.Distance
            );
        }
        var eye = sel.CurrentCameraPosition;
        r.Eye = new double[] { eye.x, eye.y, eye.z };
        var cam = Camera.main;
        if (cam != null)
        {
            var e = cam.transform.rotation.eulerAngles;
            r.EyeYaw = e.y;
            r.EyePitch = e.x > 180 ? e.x - 360 : e.x;
            var at = WorldTransformer.WorldToGame(cam.transform.position);
            r.Lens = new CameraLens(at.x, at.y, at.z, r.EyeYaw, r.EyePitch, cam.fieldOfView, cam.aspect);
        }
        return r;
    }

    public CameraView Shown()
    {
        var sel = Selector();
        if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy)
            throw new InvalidOperationException(
                "the strategy camera is not active (active: " + sel.CurrentCameraIdentifier + ")"
            );
        var container = sel.strategyCamera.CameraContainer;
        var eye = WorldTransformer.WorldToGame(container.position);
        Vector3 look = container.forward,
            up = container.up;
        double yaw = Math.Atan2(look.x * up.y - up.x * look.y, look.z * up.y - up.z * look.y) * 180 / Math.PI,
            pitch = Math.Atan2(-look.y, up.y) * 180 / Math.PI;
        return CameraMath.Seen(
            eye.x,
            eye.y,
            eye.z,
            CameraMath.NormalizeYaw(yaw),
            pitch,
            sel.strategyCamera.CaptureState().Distance
        );
    }

    public bool Focused => GameWindow.Focused;

    public PointerPlace? Pointer() => GameWindow.Pointer();

    public bool MovePointer(double fromLeft, double fromTop) => GameWindow.MovePointer(fromLeft, fromTop);

    public void Apply(CameraView v)
    {
        var sel = Selector();
        var position = new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy)
        {
            sel.ZoomToPoint(position);
            if (sel.CurrentCameraIdentifier != CameraSelector.CameraIdentifier.Strategy)
                throw new InvalidOperationException(
                    "the game did not select the strategy camera (active: " + sel.CurrentCameraIdentifier + ")"
                );
        }
        if (
            !sel.strategyCamera.Restore(
                new StrategyCameraState(position, null, (float)v.Distance, (float)v.Pitch, (float)v.Yaw)
            )
        )
            throw new InvalidOperationException("StrategyCameraController.Restore refused the view");
    }

    public SceneHit? Hit(CameraLens lens, double[] direction)
    {
        var solid = Cast(lens, direction, out var ray, out var hit);
        if (!solid || hit.collider.gameObject.layer == LayerMask.NameToLayer("Terrain"))
        {
            var thin = ThinThings.Find(
                ray.origin,
                ray.direction,
                solid ? hit.distance : FarMeters,
                LayerMask.GetMask(NotPointedAt) | LayerMask.GetMask("TransparentFX", "Water", "Track")
            );
            if (thin is { } found)
                return Named(found.Thing, ray.GetPoint(found.Distance), found.Distance, true);
        }
        return solid ? Named(hit.collider.transform, hit.point, hit.distance, false) : null;
    }

    public SceneHit? SolidHit(CameraLens lens, double[] direction) =>
        Cast(lens, direction, out _, out var hit)
            ? Named(hit.collider.transform, hit.point, hit.distance, false)
            : null;

    static bool Cast(CameraLens lens, double[] direction, out Ray ray, out RaycastHit hit)
    {
        ray = new Ray(
            WorldTransformer.GameToWorld(new Vector3((float)lens.X, (float)lens.Y, (float)lens.Z)),
            new Vector3((float)direction[0], (float)direction[1], (float)direction[2])
        );
        return Physics.Raycast(
            ray,
            out hit,
            FarMeters,
            ~LayerMask.GetMask(NotPointedAt),
            QueryTriggerInteraction.Ignore
        );
    }

    static SceneHit Named(Transform thing, Vector3 point, float distance, bool byBox)
    {
        var at = WorldTransformer.WorldToGame(point);
        var parent = thing.parent;
        var name = parent == null ? thing.name : parent.name + "/" + thing.name;
        return new SceneHit(name, at.x, at.y, at.z, distance, byBox);
    }

    public void LoadSurroundings()
    {
        var map = MapManager.Instance;
        if (map != null)
            map.UpdateVisibleTilesForPosition(Selector().CurrentCameraPosition);
    }

    public string? Loading()
    {
        var map = MapManager.Instance;
        if (map != null && (map.PendingInvalidationCount > 0 || !map.IsTerrainWorkIdle()))
            return "ground";
        var track = TrackObjectManager.Instance;
        if (track != null && track.HasPendingWork)
            return "track";
        var assets = AssetPackManager.Shared;
        return assets != null && AssetLoads?.GetValue(assets) is ICollection<Task> { Count: > 0 }
            ? "buildings and other objects"
            : null;
    }

    public CameraPicture Capture()
    {
        var screen = ScreenCapture.CaptureScreenshotAsTexture();
        if (screen == null)
            throw new InvalidOperationException("the game gave no picture of its window");
        Texture2D? small = null;
        try
        {
            var scale = Math.Min(1.0, MaxPictureSide / (double)Math.Max(screen.width, screen.height));
            int width = (int)Math.Round(screen.width * scale),
                height = (int)Math.Round(screen.height * scale);
            small = new Texture2D(width, height, TextureFormat.RGBA32, false);
            small.SetPixels32(PictureScale.Reduce(screen.GetPixels32(), screen.width, screen.height, width, height));
            return new CameraPicture(small.EncodeToJPG(90), width, height);
        }
        finally
        {
            UnityEngine.Object.Destroy(screen);
            if (small != null)
                UnityEngine.Object.Destroy(small);
        }
    }

    const int MaxPictureSide = 1280;
    const float FarMeters = 20000f;
    static readonly string[] NotPointedAt = { "UI", "Map", "Character", "Ignore Raycast" };
    static readonly FieldInfo? AssetLoads = typeof(AssetPackManager).GetField(
        "_pendingAssetLoads",
        BindingFlags.Instance | BindingFlags.NonPublic
    );
}

internal static class PictureScale
{
    public static Color32[] Reduce(Color32[] source, int fromWidth, int fromHeight, int width, int height)
    {
        var result = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            int top = y * fromHeight / height,
                bottom = (y + 1) * fromHeight / height;
            for (int x = 0; x < width; x++)
            {
                int left = x * fromWidth / width,
                    right = (x + 1) * fromWidth / width;
                int r = 0,
                    g = 0,
                    b = 0,
                    count = (bottom - top) * (right - left);
                for (int row = top; row < bottom; row++)
                for (int i = row * fromWidth + left; i < row * fromWidth + right; i++)
                {
                    r += source[i].r;
                    g += source[i].g;
                    b += source[i].b;
                }
                result[y * width + x] = new Color32((byte)(r / count), (byte)(g / count), (byte)(b / count), 255);
            }
        }
        return result;
    }
}

internal sealed class CameraHelperBehaviour : MonoBehaviour
{
    const string Tag = "[GameTest CameraHelper] ";
    const int WindowId = 0x47434148;
    static readonly string[] ConfigFields = { "requestDirectory" };
    static readonly string[] AngleSteps = { "10% (36°)", "25% (90°)", "free" };
    CameraCommands? commands;
    RequestProcessor? processor;
    string? logPath;
    string title = "Camera helper (F8)";
    bool capturing;
    float nextPoll,
        nextRead;
    bool shown;
    Rect window = new Rect(12, 0, 340, 0);
    JObject? current;
    string status = "";
    readonly string[] fields = { "", "", "", "", "", "" };
    static readonly string[] FieldNames = { "x", "y", "z", "yaw", "pitch", "distance" };
    int angleStep;
    string freeAngle = "15";
    string moveDistance = "10";
    string presetName = "";
    Vector2 presetScroll;
    GameObject? canvasRoot;
    RectTransform? shield;
    GUIStyle? noticeStyle;

    public void Init(string modDirectory)
    {
        logPath = Path.Combine(modDirectory, "CameraHelper.log");
        var created = new CameraCommands(
            new GameCameraBridge(),
            new PresetStore(Path.Combine(modDirectory, "camera-presets.json")),
            () => DateTime.UtcNow
        );
        commands = created;
        try
        {
            var version = (string?)JObject.Parse(File.ReadAllText(Path.Combine(modDirectory, "Info.json")))["version"];
            if (version == null)
                throw new InvalidDataException("Info.json has no version");
            title = "Camera helper " + version + " (F8)";
            var dir = RequestDirectory(modDirectory);
            processor = new RequestProcessor(
                dir,
                created,
                () => DateTime.UtcNow,
                () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency,
                Log,
                version
            );
            Log("version " + version + " loaded; requests in " + dir + "; presets in " + created.Presets.Path);
        }
        catch (Exception e)
        {
            LogError("configuration failed, script requests disabled: " + e.Message);
        }
    }

    static string RequestDirectory(string modDirectory)
    {
        var config = Path.Combine(modDirectory, "CameraHelper.config.json");
        if (!File.Exists(config))
            return Directory.CreateDirectory(Path.Combine(modDirectory, "Requests")).FullName;
        var c = JObject.Parse(File.ReadAllText(config));
        if (!c.Properties().Select(p => p.Name).SequenceEqual(ConfigFields))
            throw new InvalidDataException("config fields must be exactly requestDirectory");
        var dir = (string?)c["requestDirectory"];
        if (dir == null || !Path.IsPathRooted(dir) || !Directory.Exists(dir))
            throw new DirectoryNotFoundException("request directory missing: " + dir);
        return Path.GetFullPath(dir);
    }

    void Log(string message)
    {
        Debug.Log(Tag + message);
        Append(message);
    }

    void LogError(string message)
    {
        Debug.LogError(Tag + message);
        Append("ERROR " + message);
    }

    void Append(string message)
    {
        try
        {
            if (logPath != null)
                File.AppendAllText(
                    logPath,
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + message + "\n"
                );
        }
        catch (Exception) { }
    }

    internal void Loaded()
    {
        if (processor != null)
            processor.WorldLoaded = true;
    }

    internal void Unloaded()
    {
        if (processor != null)
            processor.WorldLoaded = false;
        try
        {
            processor?.Abort("world unloaded");
        }
        catch (Exception e)
        {
            LogError("path abort failed: " + e.Message);
        }
    }

    void Update()
    {
        if (processor != null)
        {
            try
            {
                processor.Tick(Time.frameCount);
                if (processor.PictureDue && !capturing)
                    StartCoroutine(CaptureAfterDrawing(processor));
            }
            catch (Exception e)
            {
                LogError("path tick failed: " + e.Message);
            }
        }
        if (Input.GetKeyDown(KeyCode.F8))
        {
            shown = !shown;
            if (shown)
            {
                Refresh();
                FillFields();
            }
        }
        if (processor != null && Time.unscaledTime >= nextPoll)
        {
            nextPoll = Time.unscaledTime + 0.25f;
            try
            {
                processor.Poll();
            }
            catch (Exception e)
            {
                LogError("request polling failed: " + e.Message);
            }
        }
        if (shown && Time.unscaledTime >= nextRead)
        {
            nextRead = Time.unscaledTime + 0.2f;
            Refresh();
        }
        UpdateShield();
    }

    IEnumerator CaptureAfterDrawing(RequestProcessor due)
    {
        capturing = true;
        yield return new WaitForEndOfFrame();
        capturing = false;
        if (due.PictureDue)
            due.EndOfFrame();
    }

    void LateUpdate()
    {
        if (processor != null)
        {
            try
            {
                processor.LateTick(Time.frameCount);
            }
            catch (Exception e)
            {
                LogError("route tick failed: " + e.Message);
            }
        }
    }

    void Refresh()
    {
        var c = commands;
        if (c == null)
            return;
        try
        {
            current = c.Get();
        }
        catch (Exception e)
        {
            current = null;
            status = e.Message;
        }
    }

    static double ViewValue(JObject view, string key) =>
        (double)(view[key] ?? throw new InvalidDataException("camera view lacks " + key));

    static JObject View(JObject reading) =>
        reading["view"] as JObject ?? throw new InvalidDataException("camera reading lacks a view");

    void FillFields()
    {
        if (current == null)
            return;
        var v = View(current);
        for (int i = 0; i < 6; i++)
            fields[i] = ViewValue(v, FieldNames[i]).ToString(i < 3 ? "0.###" : "0.##", CultureInfo.InvariantCulture);
    }

    void Run(string label, Func<JObject> action)
    {
        if (processor != null && processor.Busy)
        {
            status = label + " ignored: a camera request is running";
            return;
        }
        try
        {
            var result = action();
            current = result;
            status = label + ": " + (string?)result["line"];
            var adj = result["adjusted"] as JArray;
            if (adj != null && adj.Count > 0)
                status += " (" + string.Join("; ", adj.Select(a => (string?)a)) + ")";
            Log("panel " + label + " -> " + (string?)result["line"]);
        }
        catch (Exception e)
        {
            status = label + " failed: " + e.Message;
            LogError("panel " + label + " failed: " + e.Message);
        }
    }

    double AngleStep()
    {
        if (angleStep == 0)
            return 36;
        if (angleStep == 1)
            return 90;
        return
            double.TryParse(freeAngle, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && CameraMath.Finite(d)
            ? d
            : throw new FormatException("free angle is not a number");
    }

    static double Parse(string s, string name) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && CameraMath.Finite(d)
            ? d
            : throw new FormatException(name + " is not a number (use '.' as decimal separator)");

    void OnGUI()
    {
        if (processor?.Notice is { } notice)
        {
            noticeStyle ??= new GUIStyle(GUI.skin.box)
            {
                fontSize = 32,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white },
            };
            GUI.Label(new Rect(Screen.width / 2f - 330, 60, 660, 60), notice, noticeStyle);
        }
        if (!shown)
            return;
        if (window.height <= 0)
            window = new Rect(12, Mathf.Max(12, Screen.height - 640), 340, 600);
        window = GUILayout.Window(WindowId, window, Draw, title);
        window.x = Mathf.Clamp(window.x, 0, Mathf.Max(0, Screen.width - window.width));
        window.y = Mathf.Clamp(window.y, 0, Mathf.Max(0, Screen.height - 40));
    }

    void Draw(int id)
    {
        var c = commands;
        if (c == null)
            return;
        var reading = current;
        if (reading != null)
        {
            var v = View(reading);
            GUILayout.Label(
                "Camera "
                    + (string?)reading["camera"]
                    + ((string?)reading["followCar"] != null ? ", following " + (string?)reading["followCar"] : "")
            );
            GUILayout.Label(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Target {0:0.##}, {1:0.##}, {2:0.##}",
                    ViewValue(v, "x"),
                    ViewValue(v, "y"),
                    ViewValue(v, "z")
                )
            );
            GUILayout.Label(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Yaw {0:0.#}  Pitch {1:0.#}  Distance {2:0.#}",
                    ViewValue(v, "yaw"),
                    ViewValue(v, "pitch"),
                    ViewValue(v, "distance")
                )
            );
        }
        else
            GUILayout.Label("No camera: " + status);
        GUILayout.Space(4);
        for (int i = 0; i < 6; i++)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(FieldNames[i], GUILayout.Width(60));
            fields[i] = GUILayout.TextField(fields[i]);
            GUILayout.EndHorizontal();
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Fill from current"))
            FillFields();
        if (GUILayout.Button("Apply"))
            Run("apply", () =>
                c.Change(
                    new CameraChange
                    {
                        X = Parse(fields[0], "x"),
                        Y = Parse(fields[1], "y"),
                        Z = Parse(fields[2], "z"),
                        Yaw = Parse(fields[3], "yaw"),
                        Pitch = Parse(fields[4], "pitch"),
                        Distance = Parse(fields[5], "distance"),
                    }
                )
            );
        GUILayout.EndHorizontal();
        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Angle step", GUILayout.Width(70));
        angleStep = GUILayout.Toolbar(angleStep, AngleSteps);
        GUILayout.EndHorizontal();
        if (angleStep == 2)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("degrees", GUILayout.Width(70));
            freeAngle = GUILayout.TextField(freeAngle);
            GUILayout.EndHorizontal();
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Rotate left"))
            Run("rotate left", () => c.Change(new CameraChange { Orbit = -AngleStep() }));
        if (GUILayout.Button("Rotate right"))
            Run("rotate right", () => c.Change(new CameraChange { Orbit = AngleStep() }));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Tilt up"))
            Run("tilt up", () => c.Change(new CameraChange { Tilt = -AngleStep() }));
        if (GUILayout.Button("Tilt down"))
            Run("tilt down", () => c.Change(new CameraChange { Tilt = AngleStep() }));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Zoom in 10%"))
            Run("zoom in 10%", () => c.Change(new CameraChange { DistanceFactor = 0.9 }));
        if (GUILayout.Button("in 25%"))
            Run("zoom in 25%", () => c.Change(new CameraChange { DistanceFactor = 0.75 }));
        if (GUILayout.Button("out 10%"))
            Run("zoom out 10%", () => c.Change(new CameraChange { DistanceFactor = 1.1 }));
        if (GUILayout.Button("out 25%"))
            Run("zoom out 25%", () => c.Change(new CameraChange { DistanceFactor = 1.25 }));
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Move", GUILayout.Width(40));
        moveDistance = GUILayout.TextField(moveDistance, GUILayout.Width(60));
        if (GUILayout.Button("Forward"))
            Run("move forward", () => c.Change(new CameraChange { Forward = Parse(moveDistance, "move distance") }));
        if (GUILayout.Button("Back"))
            Run("move back", () => c.Change(new CameraChange { Forward = -Parse(moveDistance, "move distance") }));
        GUILayout.EndHorizontal();
        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        presetName = GUILayout.TextField(presetName);
        if (GUILayout.Button("Save preset", GUILayout.Width(100)))
            Run("save preset " + presetName, () => c.SavePreset(presetName.Trim()));
        GUILayout.EndHorizontal();
        IReadOnlyList<string> names;
        try
        {
            names = c.Presets.Names();
        }
        catch (Exception e)
        {
            names = Array.Empty<string>();
            GUILayout.Label(e.Message);
        }
        presetScroll = GUILayout.BeginScrollView(presetScroll, GUILayout.Height(90));
        foreach (var n in names)
            if (GUILayout.Button(n))
            {
                var name = n;
                Run("preset " + name, () => c.Change(new CameraChange { Preset = name }));
                FillFields();
            }
        GUILayout.EndScrollView();
        if (GUILayout.Button("Copy view"))
        {
            var copied = current;
            if (copied != null)
            {
                GUIUtility.systemCopyBuffer = (string?)copied["line"];
                status = "copied: " + (string?)copied["line"];
                Log("copied " + (string?)copied["line"]);
            }
        }
        GUILayout.Label(status);
        GUI.DragWindow(new Rect(0, 0, 10000, 22));
    }

    void UpdateShield()
    {
        try
        {
            var root = canvasRoot;
            var area = shield;
            if (root == null)
            {
                if (EventSystem.current == null)
                    return;
                var layer = Layers.UI;
                if (layer < 0 || layer > 31)
                    return;
                root = new GameObject(
                    "GameTest camera helper pointer region",
                    typeof(RectTransform),
                    typeof(Canvas),
                    typeof(GraphicRaycaster)
                );
                canvasRoot = root;
                root.layer = layer;
                root.transform.SetParent(transform, false);
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32759;
                canvas.scaleFactor = 1;
                var region = new GameObject("panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                region.layer = layer;
                region.transform.SetParent(root.transform, false);
                var image = region.GetComponent<Image>();
                image.color = Color.clear;
                image.raycastTarget = true;
                region.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
                area = (RectTransform)region.transform;
                shield = area;
                area.anchorMin = area.anchorMax = area.pivot = Vector2.zero;
            }
            if (area == null)
                throw new InvalidOperationException("the pointer region shield is missing");
            area.gameObject.SetActive(shown);
            if (shown)
            {
                area.anchoredPosition = new Vector2(window.x, Screen.height - window.y - window.height);
                area.sizeDelta = new Vector2(window.width, window.height);
            }
        }
        catch (Exception e)
        {
            LogError("pointer region unavailable; panel clicks may reach the world: " + e.Message);
            var lost = canvasRoot;
            if (lost != null)
                Destroy(lost);
            canvasRoot = null;
            shown = false;
        }
    }

    void OnDestroy()
    {
        var root = canvasRoot;
        if (root != null)
            Destroy(root);
    }
}
