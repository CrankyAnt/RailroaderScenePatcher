// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Offline checks for the GameTest camera helper core: request protocol, view operations and preset storage.
// A fake bridge stands in for CameraSelector/StrategyCameraController. Runs under nl-NL to catch culture bugs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameTestCamera;
using Newtonsoft.Json.Linq;

sealed class FakeBridge : ICameraBridge {
    public string Active = "Strategy"; public CameraView View = new CameraView(4106.889, 529, 5269.223, 70, 20, 40);
    public bool Available = true, Refuse; public int Applies; public string FollowCar;
    public CameraReading Read() {
        if (!Available) throw new InvalidOperationException("no world camera (world not loaded)");
        return new CameraReading { Active = Active, Strategy = View, FollowCar = FollowCar, Eye = new[] { View.X, View.Y + 10, View.Z - 30 }, EyeYaw = View.Yaw, EyePitch = View.Pitch };
    }
    public void Apply(CameraView v) {
        if (!Available) throw new InvalidOperationException("no world camera (world not loaded)");
        if (Refuse) throw new InvalidOperationException("StrategyCameraController.Restore refused the view");
        Applies++; Active = "Strategy"; FollowCar = null; View = v;
    }
}

static class Test {
    static int failed;
    static void Assert(bool ok, string label, string detail = "") { if (!ok) failed++; Console.WriteLine((ok ? "PASS " : "FAIL ") + label + (detail.Length > 0 ? "  [" + detail + "]" : "")); }
    static DateTime now = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
    static string dir; static FakeBridge bridge; static RequestProcessor processor; static List<string> log = new List<string>();
    static string Request(JObject body, string id = null, string fileId = null) {
        id = id ?? Guid.NewGuid().ToString("N");
        body["schemaVersion"] = body["schemaVersion"] ?? 1; body["id"] = body["id"] ?? id; body["issuedUtc"] = body["issuedUtc"] ?? now.AddSeconds(-1).ToString("o", CultureInfo.InvariantCulture);
        var temp = Path.Combine(dir, id + ".tmp"); File.WriteAllText(temp, body.ToString());
        File.Move(temp, Path.Combine(dir, "Camera-" + (fileId ?? id) + ".request.json"));
        return id;
    }
    static JObject Result(string id) { var f = processor.ResultPath(id); return File.Exists(f) ? JObject.Parse(File.ReadAllText(f)) : null; }
    static JObject Do(JObject body) { var id = Request(body); processor.Poll(); return Result(id); }
    static bool Near(JToken view, double x, double y, double z, double yaw, double pitch, double distance) {
        double[] want = { x, y, z, yaw, pitch, distance }; string[] keys = { "x", "y", "z", "yaw", "pitch", "distance" };
        return keys.Select((k, i) => Math.Abs((double)view[k] - want[i]) < 1e-6).All(b => b);
    }
    static bool Rejected(JObject r, string contains) => r != null && (string)r["status"] == "rejected" && ((string)r["error"]).Contains(contains);

    // --serve <requestDir> <presetFile> <seconds>: answers real requests with the fake bridge (for Request-Camera.ps1 tests).
    static int Serve(string requestDir, string presetFile, double seconds) {
        var fake = new FakeBridge();
        var p = new RequestProcessor(requestDir, new CameraCommands(fake, new PresetStore(presetFile), () => DateTime.UtcNow), () => DateTime.UtcNow, m => Console.WriteLine("serve: " + m));
        var until = DateTime.UtcNow.AddSeconds(seconds);
        int frame = 0;
        while (DateTime.UtcNow < until) { p.Poll(); p.Tick(++frame); System.Threading.Thread.Sleep(10); }
        return 0;
    }
    static int Main(string[] args) {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("nl-NL");
        if (args.Length == 4 && args[0] == "--serve") return Serve(args[1], args[2], double.Parse(args[3], CultureInfo.InvariantCulture));
        dir = Path.Combine(args[0], "requests"); Directory.CreateDirectory(dir);
        var presetPath = Path.Combine(args[0], "camera-presets.json");
        bridge = new FakeBridge();
        var commands = new CameraCommands(bridge, new PresetStore(presetPath), () => now);
        processor = new RequestProcessor(dir, commands, () => now, m => log.Add(m));

        // get
        var r = Do(new JObject { ["action"] = "get" });
        Assert((string)r["status"] == "ok" && (string)r["action"] == "get" && (string)r["camera"] == "Strategy" && Near(r["view"], 4106.889, 529, 5269.223, 70, 20, 40) && bridge.Applies == 0, "get returns the view without changing it");
        Assert((string)r["line"] == "camera x=4106.889 y=529 z=5269.223 yaw=70 pitch=20 distance=40", "view line uses '.' decimals under nl-NL", (string)r["line"]);
        Assert(r["eye"] is JArray eye && eye.Count == 3 && r["utc"] != null && (string)r["id"] != null, "result carries eye position, id and time");

        // set
        r = Do(new JObject { ["action"] = "set", ["x"] = 4300.5, ["y"] = 529.25, ["z"] = 5340.75, ["yaw"] = 250, ["pitch"] = 35, ["distance"] = 60 });
        Assert((string)r["status"] == "ok" && Near(r["view"], 4300.5, 529.25, 5340.75, 250, 35, 60) && Near(r["requested"], 4300.5, 529.25, 5340.75, 250, 35, 60) && ((JArray)r["adjusted"]).Count == 0, "set applies the exact view and returns it");
        r = Do(new JObject { ["action"] = "set", ["x"] = 1, ["y"] = 2, ["z"] = 3, ["yaw"] = -90, ["pitch"] = 120, ["distance"] = 0.5 });
        Assert(Near(r["view"], 1, 2, 3, 270, 90, 1) && Near(r["requested"], 1, 2, 3, -90, 120, 0.5) && ((JArray)r["adjusted"]).Count == 2, "set clamps pitch and distance to the game's limits and normalizes yaw", string.Join("; ", r["adjusted"]));
        bridge.Active = "Fly"; bridge.FollowCar = "C1";
        r = Do(new JObject { ["action"] = "set", ["x"] = 10, ["y"] = 20, ["z"] = 30, ["yaw"] = 0, ["pitch"] = 20, ["distance"] = 40 });
        Assert((string)r["camera"] == "Strategy" && r["followCar"].Type == JTokenType.Null, "set from the fly camera switches to the strategy camera and stops following");

        // relative operations
        bridge.View = new CameraView(100, 529, 200, 350, 20, 40);
        r = Do(new JObject { ["action"] = "rotate", ["degrees"] = 36 });
        Assert(Near(r["view"], 100, 529, 200, 26, 20, 40), "rotate adds degrees and wraps yaw");
        r = Do(new JObject { ["action"] = "rotate", ["degrees"] = -90 });
        Assert(Math.Abs((double)r["view"]["yaw"] - 296) < 1e-9, "rotate by a negative step");
        r = Do(new JObject { ["action"] = "tilt", ["degrees"] = -45 });
        Assert(Math.Abs((double)r["view"]["pitch"] - -25) < 1e-9, "tilt changes pitch");
        r = Do(new JObject { ["action"] = "tilt", ["degrees"] = -90 });
        Assert(Math.Abs((double)r["view"]["pitch"] - -30) < 1e-9 && ((JArray)r["adjusted"]).Count == 1, "tilt beyond the limit is clamped and reported");
        r = Do(new JObject { ["action"] = "zoom", ["factor"] = 0.75 });
        Assert(Math.Abs((double)r["view"]["distance"] - 30) < 1e-9, "zoom multiplies the distance");
        Assert(Rejected(Do(new JObject { ["action"] = "zoom", ["factor"] = 0 }), "zoom factor"), "zoom factor 0 is rejected");
        bridge.View = new CameraView(100, 529, 200, 90, 20, 40);
        r = Do(new JObject { ["action"] = "move", ["distance"] = 10 });
        Assert(Near(r["view"], 110, 529, 200, 90, 20, 40), "move goes along the view direction (yaw 90 = +x)");
        bridge.View = new CameraView(100, 529, 200, 0, 20, 40);
        r = Do(new JObject { ["action"] = "move", ["distance"] = -5 });
        Assert(Near(r["view"], 100, 529, 195, 0, 20, 40), "move back at yaw 0 = -z");

        // presets
        bridge.View = new CameraView(4106.889, 529, 5269.223, 70, 20, 40);
        r = Do(new JObject { ["action"] = "save-preset", ["name"] = "crossing east" });
        Assert((string)r["status"] == "ok" && (string)r["preset"] == "crossing east" && File.Exists(presetPath), "save-preset stores the current view");
        Do(new JObject { ["action"] = "save-preset", ["name"] = "A-first" });
        bridge.View = new CameraView(0, 0, 0, 0, 0, 10);
        r = Do(new JObject { ["action"] = "preset", ["name"] = "crossing east" });
        Assert((string)r["status"] == "ok" && Near(r["view"], 4106.889, 529, 5269.223, 70, 20, 40) && (string)r["preset"] == "crossing east", "preset recalls the saved view");
        var reopened = new PresetStore(presetPath);
        Assert(string.Join("|", reopened.Names()) == "A-first|crossing east", "presets persist in the JSON file, sorted by name");
        var file = JObject.Load(new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(presetPath))) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None });
        Assert((int)file["schemaVersion"] == 1 && (double)file["presets"]["crossing east"]["yaw"] == 70 && (string)file["presets"]["crossing east"]["savedUtc"] == now.ToString("o", CultureInfo.InvariantCulture) && !File.ReadAllText(presetPath).Contains("\r"), "preset file layout");
        bridge.View = new CameraView(0, 0, 0, 0, 0, 10);
        Do(new JObject { ["action"] = "save-preset", ["name"] = "crossing east" });
        Assert(reopened.Names().Count == 2 && Math.Abs(reopened.Get("crossing east").Distance - 10) < 1e-9, "saving an existing name replaces it");
        Assert(Rejected(Do(new JObject { ["action"] = "preset", ["name"] = "missing" }), "no preset named 'missing'"), "unknown preset is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "save-preset", ["name"] = "../escape" }), "preset name"), "preset name with a path is rejected");
        var good = File.ReadAllText(presetPath);
        File.WriteAllText(presetPath, "{ broken");
        Assert(Rejected(Do(new JObject { ["action"] = "save-preset", ["name"] = "x" }), "left untouched") && File.ReadAllText(presetPath) == "{ broken", "corrupt preset file is reported and never overwritten");
        File.WriteAllText(presetPath, "{\"schemaVersion\":1,\"presets\":{\"half\":{\"x\":1,\"y\":2}}}");
        Assert(Rejected(Do(new JObject { ["action"] = "preset", ["name"] = "half" }), "incomplete or invalid"), "incomplete preset is rejected");
        File.WriteAllText(presetPath, good);

        // game failures
        bridge.Refuse = true;
        Assert(Rejected(Do(new JObject { ["action"] = "rotate", ["degrees"] = 10 }), "Restore refused"), "a refused Restore is reported");
        bridge.Refuse = false; bridge.Available = false;
        Assert(Rejected(Do(new JObject { ["action"] = "get" }), "no world camera"), "no world camera is reported");
        bridge.Available = true;

        // protocol
        int applies = bridge.Applies;
        Assert(Rejected(Do(new JObject { ["action"] = "set", ["x"] = 1, ["y"] = 2, ["z"] = 3, ["yaw"] = 0, ["pitch"] = 0 }), "fields for 'set' must be exactly"), "missing argument is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "get", ["extra"] = 1 }), "fields for 'get'"), "extra field is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "rotate", ["degrees"] = "36" }), "degrees must be a number"), "string instead of number is rejected");
        var nan = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(dir, "Camera-" + nan + ".request.json"), "{\"schemaVersion\":1,\"id\":\"" + nan + "\",\"issuedUtc\":\"2026-11-13T11:59:59Z\",\"action\":\"rotate\",\"degrees\":NaN}");
        processor.Poll();
        Assert(Rejected(Result(nan), "must be finite"), "NaN is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "fly" }), "unknown action"), "unknown action is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "get", ["schemaVersion"] = 2 }), "schemaVersion"), "wrong schema version is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "get", ["issuedUtc"] = now.AddSeconds(-30).ToString("o", CultureInfo.InvariantCulture) }), "stale request"), "stale request is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "get", ["issuedUtc"] = "13-11-2026 12:00" }), "ISO 8601"), "non-ISO time is rejected");
        Assert(bridge.Applies == applies, "no rejected request changed the camera");
        var other = Guid.NewGuid().ToString("N"); var mismatch = Request(new JObject { ["action"] = "get" }, fileId: other); processor.Poll();
        Assert(Result(mismatch) == null && Result(other) == null && log.Last().Contains("match the file name") && Directory.GetFiles(dir, "*.request.json").Length == 0, "id that differs from the file name gets no result and the request is removed");
        var dupId = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(dir, "Camera-" + dupId + ".request.json"), "{\"schemaVersion\":1,\"id\":\"" + dupId + "\",\"id\":\"" + dupId + "\",\"issuedUtc\":\"2026-11-13T11:59:59Z\",\"action\":\"get\"}");
        processor.Poll();
        Assert(Result(dupId) == null && log.Last().Contains("rejected"), "duplicate keys are rejected");
        var trailing = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(dir, "Camera-" + trailing + ".request.json"), "{\"schemaVersion\":1,\"id\":\"" + trailing + "\",\"issuedUtc\":\"2026-11-13T11:59:59Z\",\"action\":\"get\"} {}");
        processor.Poll();
        Assert(Result(trailing) == null && log.Last().Contains("rejected") && !File.Exists(Path.Combine(dir, "Camera-" + trailing + ".request.json")), "trailing content is rejected", log.Last());
        var first = Do(new JObject { ["action"] = "get" }); var firstId = (string)first["id"]; var firstText = File.ReadAllText(processor.ResultPath(firstId));
        Request(new JObject { ["action"] = "rotate", ["degrees"] = 90 }, firstId); applies = bridge.Applies; processor.Poll();
        Assert(File.ReadAllText(processor.ResultPath(firstId)) == firstText && bridge.Applies == applies && log.Last().Contains("replayed"), "a replayed id leaves the earlier result and the camera unchanged");
        bridge.View = new CameraView(0, 0, 0, 0, 20, 40);
        var a = Request(new JObject { ["action"] = "rotate", ["degrees"] = 10 }); System.Threading.Thread.Sleep(20);
        var b = Request(new JObject { ["action"] = "rotate", ["degrees"] = 20 });
        int count = processor.Poll();
        Assert(count == 2 && Math.Abs((double)Result(a)["view"]["yaw"] - 10) < 1e-9 && Math.Abs((double)Result(b)["view"]["yaw"] - 30) < 1e-9, "several requests run in creation order");
        Assert(new RequestProcessor(Path.Combine(args[0], "absent"), commands, () => now, m => { }).Poll() == 0, "a missing request directory is ignored");

        // Camera path (lag check): fixed schedule, applied per frame by Tick, start view restored at the end.
        var steps = CameraMath.Path(new CameraView(0, 0, 0, 10, 20, 40), 360, 4, 0.5, 2);
        Assert(steps.Count == 8 && Math.Abs(steps[0].Yaw - 100) < 1e-9 && Math.Abs(steps[3].Yaw - 370) < 1e-9 && Math.Abs(steps[4].Distance - 40 * Math.Sqrt(0.5)) < 1e-9 && Math.Abs(steps[5].Distance - 20) < 1e-9 && Math.Abs(steps[7].Distance - 40) < 1e-9, "path: rotate steps, then zoom in to the factor and back");
        bridge.View = new CameraView(0, 0, 0, 10, 20, 40); var t0 = now;
        var pid = Request(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 4, ["zoomFactor"] = 0.5, ["zoomSteps"] = 2, ["stepSeconds"] = 0.25 });
        processor.Poll();
        Assert(processor.PathRunning && Result(pid) == null, "a path request starts the path and answers when it ends");
        Assert(Rejected(Do(new JObject { ["action"] = "get" }), "busy: camera path"), "other requests are rejected while a path runs");
        now = t0.AddSeconds(0.1); processor.Tick(100); Assert(Math.Abs(bridge.View.Yaw - 10) < 1e-9, "no step before its time");
        now = t0.AddSeconds(0.25); processor.Tick(101); Assert(Math.Abs(bridge.View.Yaw - 100) < 1e-9, "step 1 at 0.25 s");
        now = t0.AddSeconds(0.6); processor.Tick(102); Assert(Math.Abs(bridge.View.Yaw - 190) < 1e-9, "step 2 at 0.5 s, applied 100 ms late");
        now = t0.AddSeconds(0.6); processor.Tick(103); Assert(Math.Abs(bridge.View.Yaw - 190) < 1e-9, "a second tick in the same slot applies nothing");
        now = t0.AddSeconds(1.3); processor.Tick(104); Assert(Math.Abs(bridge.View.Distance - 40 * Math.Sqrt(0.5)) < 1e-6 && Math.Abs(bridge.View.Yaw - 10) < 1e-9, "a late frame applies the latest due step (zoom in)");
        now = t0.AddSeconds(2.0); processor.Tick(105);
        var pr = Result(pid);
        Assert(!processor.PathRunning && pr != null && (string)pr["status"] == "ok" && (int)pr["steps"] == 8 && (int)pr["applied"] == 4 && (int)pr["skipped"] == 4, "path ends after the last step with applied and skipped counts", pr?.ToString(Newtonsoft.Json.Formatting.None).Substring(0, 160));
        Assert(Math.Abs((double)pr["maxLateMs"] - 100) < 1e-6 && Math.Abs((double)pr["plannedSeconds"] - 2) < 1e-9 && Math.Abs((double)pr["durationSeconds"] - 2) < 1e-9 && ((JArray)pr["schedule"]).Count == 4 && (int)pr["schedule"][0][3] == 101, "path result: lateness, planned and actual duration, per-step schedule with frames");
        Assert(Near(pr["view"], 0, 0, 0, 10, 20, 40) && Near(pr["startView"], 0, 0, 0, 10, 20, 40), "the start view is restored at the end");
        now = t0.AddSeconds(3);
        Assert(Rejected(Do(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 0, ["zoomFactor"] = 0.5, ["zoomSteps"] = 2, ["stepSeconds"] = 0.25 }), "rotateSteps must be an integer"), "path with zero steps is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 1.5, ["zoomFactor"] = 0.5, ["zoomSteps"] = 2, ["stepSeconds"] = 0.25 }), "rotateSteps must be an integer"), "path with a fractional step count is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 36, ["zoomFactor"] = 0.5, ["zoomSteps"] = 2, ["stepSeconds"] = 0.001 }), "stepSeconds"), "path with a too short step is rejected");
        Assert(Rejected(Do(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 36, ["zoomFactor"] = 0, ["zoomSteps"] = 2, ["stepSeconds"] = 0.25 }), "zoomFactor"), "path with zoom factor 0 is rejected");
        var aid = Request(new JObject { ["action"] = "path", ["rotateDegrees"] = 360, ["rotateSteps"] = 36, ["zoomFactor"] = 0.5, ["zoomSteps"] = 8, ["stepSeconds"] = 0.25 }); processor.Poll();
        now = now.AddSeconds(0.5); processor.Tick(200); processor.Abort("world unloaded");
        var ar = Result(aid);
        Assert(!processor.PathRunning && (string)ar["status"] == "incomplete" && (string)ar["error"] == "world unloaded" && (int)ar["applied"] == 1, "a world unload ends the path as incomplete with its progress");
        var fid = Request(new JObject { ["action"] = "path", ["rotateDegrees"] = 90, ["rotateSteps"] = 2, ["zoomFactor"] = 1, ["zoomSteps"] = 0, ["stepSeconds"] = 0.25 }); processor.Poll();
        bridge.Refuse = true; now = now.AddSeconds(0.3); processor.Tick(300); bridge.Refuse = false;
        var fr = Result(fid);
        Assert(!processor.PathRunning && (string)fr["status"] == "incomplete" && ((string)fr["error"]).Contains("Restore refused"), "a refused step ends the path as incomplete");
        processor.Tick(301); Assert(!processor.PathRunning, "Tick without a path does nothing");

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed;
    }
}
