// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class TargetIdentity {
        public const string PadMarkerMember = "padMarkerId";
        public const string MarkerIdMember = "markerId";
        public const string MapPositionMember = "mapPosition";
        // Meter tolerance for single-precision mapPosition keys; never a nearest-object search radius.
        public const double MapPositionTolerance = 0.05;
        public const string PadMarkerNotAccepted =
            "Use padMarkerId only for a crossbuck at an unprotected crossing when more than one crossbuck shares its path. "
            + WindowGuidance.RemovePadMarkerId;
        internal const string Invalid = "Invalid or unsupported target";

        internal TargetIdentity() { }

        public TargetIdentity(string scene, string path, string component, string structure = null, string padMarkerId = null) {
            Scene = scene;
            Path = path;
            Component = component;
            Structure = structure;
            PadMarkerId = padMarkerId;
        }

        public string Scene { get; internal set; }
        public string Path { get; internal set; }
        public string Component { get; internal set; }
        public string Structure { get; internal set; }
        // Disambiguates crossbucks sharing a hierarchy path (e.g. Old River Rd); Path remains the raw hierarchy path.
        public string PadMarkerId { get; internal set; }
        // Disambiguates non-crossbuck targets sharing path and component (markerId or x/z mapPosition); null when unique.
        public string MarkerId { get; set; }
        public double[] MapPosition { get; set; }

        public bool Keyed => MarkerId != null || MapPosition != null;

        public string Label {
            get {
                var padMarker = PadMarkerId == null ? "" : $" (pad marker {PadMarkerId})";
                var marker = MarkerId == null ? "" : $" (marker {MarkerId})";
                var position = MapPosition == null ? "" : $" (at {ShownNumber.Text(MapPosition[0])}, {ShownNumber.Text(MapPosition[1])})";
                return $"{Scene}/{Path}{padMarker}{marker}{position} [{Component}]";
            }
        }

        internal string Text {
            get {
                var position = MapPosition == null ? "" : $"{ShownNumber.Text(MapPosition[0])},{ShownNumber.Text(MapPosition[1])}";
                return $"{Scene}|{ModObjects.Canonical(Path)}|{Component}|{Structure}|{PadMarkerId}|{MarkerId}|{position}";
            }
        }

        // Allows at most one disambiguator (markerId or mapPosition), never alongside padMarkerId.
        internal static TargetIdentity Parse(JObject target) {
            if (target == null || !HasValidMembers(target)) throw new InvalidOperationException(Invalid);
            var position = ParseMapPosition(target[MapPositionMember]);
            var keys = new object[] { target[PadMarkerMember], target[MarkerIdMember], position };
            if (keys.Count(key => key != null) > 1) throw new InvalidOperationException(Invalid);
            return new TargetIdentity {
                Scene = (string)target["scene"],
                Path = (string)target["path"],
                Component = (string)target["component"],
                Structure = (string)target["structure"],
                PadMarkerId = (string)target[PadMarkerMember],
                MarkerId = (string)target[MarkerIdMember],
                MapPosition = position
            };
        }

        // The identity a target member names; null when the member is no valid target.
        internal static TargetIdentity TryParse(JObject target) {
            try {
                return Parse(target);
            } catch (InvalidOperationException) {
                return null;
            }
        }

        static bool HasValidMembers(JObject target) {
            var named = PatchJson.NonBlankString(target, "scene")
                && PatchJson.NonBlankString(target, "path")
                && PatchJson.NonBlankString(target, "component");
            var structure = target["structure"];
            return ScenePatchSchema.Only(target, ScenePatchSchema.Target)
                && named
                && (structure == null || structure.Type == JTokenType.String)
                && AbsentOrNonBlank(target, PadMarkerMember)
                && AbsentOrNonBlank(target, MarkerIdMember);
        }

        static bool AbsentOrNonBlank(JObject target, string member) => target[member] == null || PatchJson.NonBlankString(target, member);

        static double[] ParseMapPosition(JToken token) {
            if (token == null) return null;
            var values = token as JArray;
            if (values == null || values.Count != 2 || !values.All(PatchJson.IsNumber)) throw new InvalidOperationException(Invalid);
            var position = values.Select(value => (double)value).ToArray();
            if (!position.All(PlacementMath.IsFinite)) throw new InvalidOperationException(Invalid);
            return position;
        }

        internal static bool SameObject(JObject target, TargetIdentity identity) {
            if (target == null || identity == null) return false;
            return SameObject(TryParse(target), identity);
        }

        public static bool SameObject(TargetIdentity a, TargetIdentity b) {
            if (a == null || b == null) return false;
            var sameHolder = a.Scene == b.Scene && ModObjects.SamePath(a.Path, b.Path) && a.Component == b.Component;
            return sameHolder && a.PadMarkerId == b.PadMarkerId && SameKey(a, b);
        }

        static bool SameKey(TargetIdentity a, TargetIdentity b) {
            if (a.MarkerId != b.MarkerId) return false;
            if (a.MapPosition == null || b.MapPosition == null) return a.MapPosition == null && b.MapPosition == null;
            return TargetKeys.Matches(a.MapPosition, b.MapPosition);
        }

        internal static bool SameText(TargetIdentity a, TargetIdentity b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            var sameNames = SameOrBothEmpty(a.Scene, b.Scene)
                && SameOrBothEmpty(a.Component, b.Component)
                && SameOrBothEmpty(a.Structure, b.Structure)
                && SameOrBothEmpty(a.PadMarkerId, b.PadMarkerId)
                && SameOrBothEmpty(a.MarkerId, b.MarkerId);
            if (!sameNames || !ModObjects.SamePath(a.Path, b.Path)) return false;
            if (a.MapPosition == null || b.MapPosition == null) return a.MapPosition == null && b.MapPosition == null;
            return ShownNumber.Text(a.MapPosition[0]) == ShownNumber.Text(b.MapPosition[0])
                && ShownNumber.Text(a.MapPosition[1]) == ShownNumber.Text(b.MapPosition[1]);
        }

        static bool SameOrBothEmpty(string a, string b) => (a ?? "") == (b ?? "");

        internal TargetIdentity Unkeyed() => new TargetIdentity(Scene, Path, Component, Structure, PadMarkerId);

        internal TargetIdentity At(string path) =>
            new TargetIdentity(Scene, path, Component, Structure, PadMarkerId) { MarkerId = MarkerId, MapPosition = MapPosition };

        internal JObject ToJson() {
            var value = new JObject { ["scene"] = Scene, ["path"] = Path, ["component"] = Component };
            if (Structure != null) value["structure"] = Structure;
            if (PadMarkerId != null) value[PadMarkerMember] = PadMarkerId;
            if (MarkerId != null) value[MarkerIdMember] = MarkerId;
            if (MapPosition != null) value[MapPositionMember] = new JArray(MapPosition[0], MapPosition[1]);
            return value;
        }
    }
}
