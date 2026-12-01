// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Offline checks for the GameTest variant-device helper core: request protocol and refusal rules, with a fake bridge.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameTestVariant;
using Newtonsoft.Json.Linq;

sealed class FakeBridge : IDeviceBridge {
    public SessionState Next = new SessionState { WorldLoaded = true, Editor = true, Dirty = false, ControllerFound = true };
    public int Creates, Removes; public bool FailCreate;
    public SessionState State() => new SessionState { WorldLoaded = Next.WorldLoaded, Editor = Next.Editor, Dirty = Next.Dirty, ControllerFound = Next.ControllerFound, ControllerProblem = Next.ControllerProblem, Present = new List<string>(Next.Present) };
    public JObject Create() {
        if (FailCreate) throw new InvalidOperationException("Signal 1 does not hold exactly one lamp and one gate");
        Creates++;
        Next.Present = new List<string> { "BushnellWhittier-MapManager/World/Roads Sylva/Grade Crossing - Allen/GameTest Variant Signal", "BushnellWhittier-MapManager/World/Roads Sylva/Grade Crossing - Allen/GameTest Broken Variant Signal" };
        return new JObject { ["devices"] = new JArray(Device(Next.Present[0], "GameTest Variant", "lights", "0.5"), Device(Next.Present[1], "GameTest Broken Variant", "mode", "1")) };
    }
    static JObject Device(string path, string stem, string key, string speed) => new JObject { ["path"] = path, ["model"] = "Gate", ["lamp"] = stem + " Lamp", ["lampKey"] = key, ["sourceLampKey"] = "lights",
        ["gate"] = stem + " Gate", ["gateSpeed"] = speed, ["sourceGateSpeed"] = "1", ["animator"] = true, ["clip"] = "CrossingGate", ["cubeMeshes"] = 2, ["cylinderMeshes"] = 6, ["gamePosition"] = new JArray(4106.889, 529, 5269.223), ["dontSave"] = true };
    public IReadOnlyList<string> Remove() { Removes++; var r = Next.Present; Next.Present = new List<string>(); return r; }
}

static class Test {
    static int failed;
    static void Assert(bool ok, string label, string detail = "") { if (!ok) failed++; Console.WriteLine((ok ? "PASS " : "FAIL ") + label + (detail.Length > 0 ? "  [" + detail + "]" : "")); }
    static DateTime now = new DateTime(2026, 11, 13, 16, 0, 0, DateTimeKind.Utc);
    static string dir; static RequestProcessor processor; static FakeBridge bridge; static readonly List<string> log = new List<string>();
    static string Request(string action, JObject extra = null, string id = null, string issued = null) {
        id = id ?? Guid.NewGuid().ToString("N");
        var body = new JObject { ["schemaVersion"] = 1, ["id"] = id, ["issuedUtc"] = issued ?? now.AddSeconds(-1).ToString("o", CultureInfo.InvariantCulture), ["action"] = action };
        if (extra != null) foreach (var p in extra.Properties()) body[p.Name] = p.Value;
        var temp = Path.Combine(dir, id + ".tmp"); File.WriteAllText(temp, body.ToString()); File.Move(temp, Path.Combine(dir, "Variant-" + id + ".request.json"));
        return id;
    }
    static JObject Result(string id) { var f = processor.ResultPath(id); return File.Exists(f) ? JObject.Parse(File.ReadAllText(f)) : null; }
    static JObject Do(string action, JObject extra = null, string issued = null) { var id = Request(action, extra, null, issued); processor.Poll(); return Result(id); }
    static bool Rejected(JObject r, string contains) => r != null && (string)r["status"] == "rejected" && ((string)r["error"]).Contains(contains);

    // --serve <requestDir> <seconds> [dirty]: answers real requests with the fake bridge (for Request-VariantDevices.ps1 tests).
    static int Serve(string requestDir, double seconds, bool dirty) {
        var fake = new FakeBridge(); fake.Next.Dirty = dirty;
        var p = new RequestProcessor(requestDir, fake, () => DateTime.UtcNow, m => Console.WriteLine("serve: " + m));
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until) { p.Poll(); System.Threading.Thread.Sleep(10); }
        return 0;
    }
    static int Main(string[] args) {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("nl-NL");
        if ((args.Length == 3 || args.Length == 4) && args[0] == "--serve") return Serve(args[1], double.Parse(args[2], CultureInfo.InvariantCulture), args.Length == 4 && args[3] == "dirty");
        dir = Path.Combine(args[0], "requests"); Directory.CreateDirectory(dir);
        bridge = new FakeBridge();
        processor = new RequestProcessor(dir, bridge, () => now, m => log.Add(m));

        var r = Do("status");
        Assert((string)r["status"] == "ok" && (bool)r["state"]["editor"] && !(bool)r["state"]["dirty"] && ((JArray)r["state"]["present"]).Count == 0, "status reports the editor, clean state and no devices");
        r = Do("create");
        Assert((string)r["status"] == "ok" && ((JArray)r["devices"]).Count == 2 && ((JArray)r["state"]["present"]).Count == 2 && bridge.Creates == 1, "create builds both devices in a clean editor session");
        Assert((string)r["devices"][1]["lampKey"] == "mode", "the broken device's lamp key is reported");
        Assert(Rejected(Do("create"), "already exist") && bridge.Creates == 1, "a second create is refused while the devices exist");
        r = Do("remove");
        Assert((string)r["status"] == "ok" && ((JArray)r["removed"]).Count == 2 && ((JArray)r["state"]["present"]).Count == 0, "remove destroys both and reports them");
        r = Do("remove");
        Assert((string)r["status"] == "ok" && ((JArray)r["removed"]).Count == 0, "remove with nothing present succeeds and removes nothing");

        // Refusals for create.
        bridge.Next.Dirty = true;
        Assert(Rejected(Do("create"), "unsaved changes") && bridge.Creates == 1, "create is refused while the editor has unsaved changes");
        bridge.Next.Dirty = null;
        Assert(Rejected(Do("create"), "not readable"), "create is refused when the editor state cannot be read");
        bridge.Next.Dirty = false; bridge.Next.Editor = false;
        Assert(Rejected(Do("create"), "only in the map editor"), "create is refused outside the map editor");
        bridge.Next.Editor = true; bridge.Next.ControllerFound = false; bridge.Next.ControllerProblem = "0 objects at BushnellWhittier-MapManager/World/Roads Sylva/Grade Crossing - Allen";
        Assert(Rejected(Do("create"), "Allen crossing is not usable: 0 objects"), "create is refused when the Allen controller is missing");
        bridge.Next.ControllerFound = true; bridge.Next.ControllerProblem = null; bridge.Next.WorldLoaded = false;
        Assert(Rejected(Do("create"), "no world is loaded") && Rejected(Do("remove"), "no world is loaded"), "create and remove are refused without a world");
        bridge.Next.WorldLoaded = true; bridge.FailCreate = true;
        Assert(Rejected(Do("create"), "exactly one lamp and one gate") && bridge.Next.Present.Count == 0, "a failing build is reported and leaves nothing");
        bridge.FailCreate = false;
        bridge.Next.Dirty = true;
        Assert((string)Do("remove")["status"] == "ok", "remove is allowed while the editor is dirty");
        Assert((bool)Do("status")["state"]["dirty"], "status shows the dirty state");
        bridge.Next.Dirty = false;

        // Protocol.
        Assert(Rejected(Do("make"), "action must be"), "unknown action is rejected");
        Assert(Rejected(Do("create", new JObject { ["extra"] = 1 }), "fields must be exactly"), "extra field is rejected");
        Assert(Rejected(Do("status", null, now.AddSeconds(-30).ToString("o", CultureInfo.InvariantCulture)), "stale request"), "stale request is rejected");
        var first = Do("status"); var firstId = (string)first["id"]; var text = File.ReadAllText(processor.ResultPath(firstId));
        Request("create", null, firstId); processor.Poll();
        Assert(File.ReadAllText(processor.ResultPath(firstId)) == text && log.Last().Contains("replayed") && bridge.Creates == 1, "a replayed id leaves the earlier result and creates nothing");
        var other = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(dir, "Variant-" + other + ".request.json"), "{\"schemaVersion\":1,\"id\":\"" + Guid.NewGuid().ToString("N") + "\",\"issuedUtc\":\"2026-11-13T15:59:59Z\",\"action\":\"status\"}");
        processor.Poll();
        Assert(Result(other) == null && log.Last().Contains("match the file name") && Directory.GetFiles(dir, "*.request.json").Length == 0, "an id that differs from the file name gets no result and is removed");
        Assert(new RequestProcessor(Path.Combine(args[0], "absent"), bridge, () => now, m => { }).Poll() == 0, "a missing request directory is ignored");

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed;
    }
}
