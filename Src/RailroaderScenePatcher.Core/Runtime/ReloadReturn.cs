// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class ReloadLocation {
        internal ReloadLocation(JObject value, int controller) {
            RequestId = (string)value["id"];
            Point = ((JArray)value["point"]).Values<double>().ToArray();
            Requested = (int?)value["arriving"] == controller;
        }
        public string RequestId { get; }
        public IReadOnlyList<double> Point { get; }
        public bool Requested { get; }
    }
    // Process-lifetime AppDomain handoff using only a BCL string so no mod instances or game objects are retained across reloads.
    public sealed class ReloadReturn {
        readonly string key;
        public ReloadReturn(string key = "crankyant/scene-patcher/editor-return") { this.key = key; }
        public string Capture(string mapId, int originController, double[] point, DateTime now) {
            if (String.IsNullOrEmpty(mapId) || !Finite(point)) throw new ArgumentException("A return needs a map and finite map location");
            var id = Guid.NewGuid().ToString("N");
            Write(new JObject { ["id"] = id, ["map"] = mapId, ["origin"] = originController, ["point"] = new JArray(point),
                ["created"] = now.Ticks, ["expires"] = now.AddMinutes(5).Ticks });
            return id;
        }
        JObject Read() {
            var text = AppDomain.CurrentDomain.GetData(key) as string;
            return text == null ? null : JObject.Parse(text);
        }
        void Write(JObject value) { AppDomain.CurrentDomain.SetData(key, value.ToString(Newtonsoft.Json.Formatting.None)); }
        public ReloadLocation Pending(string mapId, int controller, DateTime now) {
            var value = Read();
            if (value == null) return null;
            if ((string)value["map"] != mapId || Expired(value, now)) {
                Cancel();
                return null;
            }
            return controller == (int)value["origin"] ? null : new ReloadLocation(value, controller);
        }
        public bool Active(DateTime now) {
            var value = Read();
            if (value == null) return false;
            if (Expired(value, now)) {
                Cancel();
                return false;
            }
            return true;
        }
        public bool CanReload(DateTime now, Action<string> feedback) {
            if (!Active(now)) return true;
            feedback?.Invoke(
                "The Map Editor is still returning to your previous location. Wait for it to arrive or time out before reloading again.");
            return false;
        }
        public bool MarkRequested(string requestId, string mapId, int controller, DateTime now) {
            var pending = Pending(mapId, controller, now);
            if (pending == null || pending.RequestId != requestId) return false;
            var value = Read();
            value["arriving"] = controller;
            Write(value);
            return true;
        }
        public bool Complete(string requestId, string mapId, int controller, double[] measured, DateTime now) {
            var pending = Pending(mapId, controller, now);
            if (pending == null || pending.RequestId != requestId || !pending.Requested || !Finite(measured)) return false;
            // Working area is horizontal map position; native terrain loading determines ground height.
            var dx = measured[0] - pending.Point[0];
            var dz = measured[2] - pending.Point[2];
            if (dx * dx + dz * dz > 0.25) return false;
            Cancel();
            return true;
        }
        static bool Expired(JObject value, DateTime now) => now.Ticks < (long)value["created"] || now.Ticks >= (long)value["expires"];
        static bool Finite(double[] point) => point != null && point.Length == 3 && point.All(PlacementMath.IsFinite);
        public void Cancel() { AppDomain.CurrentDomain.SetData(key, null); }
    }
}
