// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Unity-free core of the GameTest variant-device helper: the request/response file protocol and the refusal rules.
// Compiled into the helper DLL and into the offline tests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GameTestVariant {
    // What the game reports before a request is executed.
    public sealed class SessionState {
        public bool WorldLoaded, Editor;
        public bool? Dirty;              // MapEditor.IsDirty; null when no editor is running
        public bool ControllerFound;     // exactly one Allen crossing controller with its Signal 1 source
        public string ControllerProblem; // why the controller or source cannot be used, or null
        public List<string> Present = new List<string>(); // paths of helper devices that exist now
    }
    public interface IDeviceBridge {
        SessionState State();
        // Builds both devices beneath the controller and describes them; throws, leaving nothing, when it cannot.
        JObject Create();
        // Destroys every helper device; returns the paths it removed.
        IReadOnlyList<string> Remove();
    }
    public static class Rules {
        // Why a create request must be refused, or null. The devices exist only in a clean editor session, so an editor
        // Save cannot meet them together with authored references to them.
        public static string CreateProblem(SessionState s) {
            if (!s.WorldLoaded) return "no world is loaded";
            if (!s.Editor) return "the helper runs only in the map editor (ActiveMapDefinition.IsEditTarget is false)";
            if (s.Dirty == null) return "the map editor state is not readable";
            if (s.Dirty == true) return "the map editor has unsaved changes; quit without saving (or Save) and open the map again before creating test devices";
            if (!s.ControllerFound) return "the Allen crossing is not usable: " + (s.ControllerProblem ?? "not found");
            if (s.Present.Count > 0) return "the test devices already exist (" + string.Join(", ", s.Present) + "); remove them first";
            return null;
        }
        public static JObject Describe(SessionState s) => new JObject {
            ["worldLoaded"] = s.WorldLoaded, ["editor"] = s.Editor, ["dirty"] = s.Dirty, ["controllerFound"] = s.ControllerFound,
            ["controllerProblem"] = s.ControllerProblem, ["present"] = new JArray(s.Present),
        };
    }
    // Variant-<id>.request.json -> Variant-<id>.result.json, like the GameTest probe and camera helper.
    // Fields: schemaVersion 1, id (32 lowercase hex, equal to the file name), issuedUtc (ISO UTC, at most 10 s old) and
    // action: create, remove or status. No other fields.
    public sealed class RequestProcessor {
        public const double MaxAgeSeconds = 10;
        static readonly string[] Actions = { "create", "remove", "status" };
        readonly string dir; readonly IDeviceBridge bridge; readonly Func<DateTime> clock; readonly Action<string> log;
        public RequestProcessor(string directory, IDeviceBridge bridge, Func<DateTime> clock, Action<string> log) { dir = directory; this.bridge = bridge; this.clock = clock; this.log = log; }
        public string ResultPath(string id) => Path.Combine(dir, "Variant-" + id + ".result.json");
        public int Poll() {
            if (dir == null || !Directory.Exists(dir)) return 0;
            var files = Directory.GetFiles(dir, "Variant-*.request.json").OrderBy(File.GetCreationTimeUtc).ThenBy(f => f, StringComparer.Ordinal).ToArray();
            foreach (var f in files) Handle(f);
            return files.Length;
        }
        void Handle(string file) {
            string id = null;
            try {
                JObject q;
                try {
                    using (var reader = new JsonTextReader(new StreamReader(file, Encoding.UTF8)) { DateParseHandling = DateParseHandling.None }) {
                        q = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                        while (reader.Read()) if (reader.TokenType != JsonToken.Comment) throw new InvalidDataException("trailing request content");
                    }
                    id = q["id"]?.Type == JTokenType.String ? (string)q["id"] : null;
                } finally { File.Delete(file); }
                if (id == null || !Regex.IsMatch(id, "\\A[a-f0-9]{32}\\z") || Path.GetFileName(file) != "Variant-" + id + ".request.json") { id = null; throw new InvalidDataException("request id must be 32 lowercase hex digits and match the file name"); }
                if (File.Exists(ResultPath(id))) { var replay = id; id = null; throw new InvalidDataException("replayed request " + replay); }
                var fields = q.Properties().Select(p => p.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (!fields.SequenceEqual(new[] { "action", "id", "issuedUtc", "schemaVersion" })) throw new InvalidDataException("fields must be exactly action, id, issuedUtc, schemaVersion");
                if (q["schemaVersion"].Type != JTokenType.Integer || (int)q["schemaVersion"] != 1) throw new InvalidDataException("schemaVersion must be 1");
                var action = q["action"].Type == JTokenType.String ? (string)q["action"] : null;
                if (!Actions.Contains(action)) throw new InvalidDataException("action must be create, remove or status");
                if (q["issuedUtc"].Type != JTokenType.String || !DateTime.TryParseExact((string)q["issuedUtc"], "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var issued)) throw new InvalidDataException("issuedUtc must be an ISO 8601 UTC time ending in Z");
                if (Math.Abs((clock() - issued).TotalSeconds) > MaxAgeSeconds) throw new InvalidDataException("stale request (issued " + (string)q["issuedUtc"] + ")");
                var result = Execute(action);
                result["schemaVersion"] = 1; result["status"] = "ok"; result["id"] = id; result["action"] = action; result["utc"] = clock().ToString("o", CultureInfo.InvariantCulture);
                Write(id, result);
                log("request " + id + " " + action + " ok");
            } catch (Exception e) {
                log("request " + (id ?? Path.GetFileName(file)) + " rejected: " + e.Message);
                if (id != null && !File.Exists(ResultPath(id))) {
                    try { Write(id, new JObject { ["schemaVersion"] = 1, ["status"] = "rejected", ["id"] = id, ["error"] = e.Message, ["utc"] = clock().ToString("o", CultureInfo.InvariantCulture) }); }
                    catch (Exception w) { log("could not write rejection for " + id + ": " + w.Message); }
                }
            }
        }
        JObject Execute(string action) {
            var state = bridge.State();
            switch (action) {
                case "status": return new JObject { ["state"] = Rules.Describe(state) };
                case "remove": {
                    if (!state.WorldLoaded) throw new InvalidOperationException("no world is loaded");
                    var removed = bridge.Remove();
                    return new JObject { ["removed"] = new JArray(removed), ["state"] = Rules.Describe(bridge.State()) };
                }
                default: {
                    var problem = Rules.CreateProblem(state);
                    if (problem != null) throw new InvalidOperationException(problem);
                    var created = bridge.Create();
                    created["state"] = Rules.Describe(bridge.State());
                    return created;
                }
            }
        }
        void Write(string id, JObject value) {
            using (var f = new FileStream(ResultPath(id), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var w = new StreamWriter(f, new UTF8Encoding(false))) w.Write(value.ToString(Formatting.None));
        }
    }
}
