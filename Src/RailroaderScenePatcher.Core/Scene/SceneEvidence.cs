// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Game data the name-free rules read besides the hierarchy, in map coordinates, read before any patch moves an object.
    public interface ISceneEvidence {
        // Axis-aligned box of the node's own serialized renderers and colliders, or null.
        SceneBox BoxOf(IHierarchyNode node);
        // Catalogue tags of the node's PropInstance, or null.
        IReadOnlyList<string> PropTags(IHierarchyNode node);
        // Ops spans, as the game's own span points, typed by the industry component or passenger stop that lists them.
        IReadOnlyList<SpanEvidence> Spans { get; }
        // Every track segment curve as sampled points.
        IReadOnlyList<TrackEvidence> Track { get; }
    }
    public sealed class SceneBox {
        public SceneBox(double[] min, double[] max) { Min = min; Max = max; }
        public double[] Min { get; }
        public double[] Max { get; }
        public double Foot => Math.Max(Max[0] - Min[0], Max[2] - Min[2]);
        public double Height => Max[1] - Min[1];
        internal bool Holds(double[] p) => p[0] >= Min[0] && p[0] <= Max[0] && p[2] >= Min[2] && p[2] <= Max[2];
        internal double Distance(double[] p) => Distance(p[0], p[0], p[2], p[2]);
        internal double Distance(double x0, double x1, double z0, double z1) =>
            Math.Sqrt(Square(Math.Max(Math.Max(Min[0] - x1, 0), x0 - Max[0])) + Square(Math.Max(Math.Max(Min[2] - z1, 0), z0 - Max[2])));
        static double Square(double v) => v * v;
        internal static SceneBox Union(SceneBox a, SceneBox b) => a == null ? b : b == null ? a
            : new SceneBox(new[] { Math.Min(a.Min[0], b.Min[0]), Math.Min(a.Min[1], b.Min[1]), Math.Min(a.Min[2], b.Min[2]) },
                new[] { Math.Max(a.Max[0], b.Max[0]), Math.Max(a.Max[1], b.Max[1]), Math.Max(a.Max[2], b.Max[2]) });
    }
    public sealed class SpanEvidence {
        const double Step = 1;
        readonly double x0 = Double.PositiveInfinity, x1 = Double.NegativeInfinity, z0 = Double.PositiveInfinity, z1 = Double.NegativeInfinity;
        // Points along the span's own extent, filled in to at most 1 m apart so a box between two points still measures.
        public SpanEvidence(string kind, IReadOnlyList<double[]> points) {
            Kind = kind;
            var filled = new List<double[]>();
            for (var i = 0; i < points.Count; i++) {
                var p = points[i];
                if (i > 0) {
                    var q = points[i - 1];
                    var count = (int)Math.Ceiling(Math.Sqrt(Math.Pow(p[0] - q[0], 2) + Math.Pow(p[2] - q[2], 2)) / Step);
                    for (var k = 1; k < count; k++) filled.Add(new[] { q[0] + (p[0] - q[0]) * k / count, q[1] + (p[1] - q[1]) * k / count, q[2] + (p[2] - q[2]) * k / count });
                }
                filled.Add(p);
                x0 = Math.Min(x0, p[0]); x1 = Math.Max(x1, p[0]); z0 = Math.Min(z0, p[2]); z1 = Math.Max(z1, p[2]);
            }
            Points = filled;
        }
        public string Kind { get; }
        public IReadOnlyList<double[]> Points { get; }
        internal double Distance(SceneBox box, double reach) =>
            Points.Count == 0 || box.Distance(x0, x1, z0, z1) > reach ? Double.PositiveInfinity : Points.Min(box.Distance);
    }
    // One track segment as sampled points, with its extent, so a box far from the segment skips its points.
    public sealed class TrackEvidence {
        readonly double x0 = Double.PositiveInfinity, x1 = Double.NegativeInfinity, z0 = Double.PositiveInfinity, z1 = Double.NegativeInfinity;
        public TrackEvidence(IReadOnlyList<double[]> points) {
            Points = points;
            foreach (var p in points) { x0 = Math.Min(x0, p[0]); x1 = Math.Max(x1, p[0]); z0 = Math.Min(z0, p[2]); z1 = Math.Max(z1, p[2]); }
        }
        public IReadOnlyList<double[]> Points { get; }
        internal bool Within(SceneBox box, double reach) => Points.Count != 0 && box.Distance(x0, x1, z0, z1) <= reach;
    }

    // Name-free traits of a scene object's serialized subtree.
    public sealed class SceneTraits {
        public SceneBox Box;
        public int Renderers, Lights;
        public bool Collider, Clock, NameBoard, StationProp, SmallProp;
        // The sign kind the boards' shown text or names give (SceneObjectRules.WordKind), or null; read only by the
        // single-board rule, so it is worked out on first read.
        IHierarchyNode source;
        bool signKindRead;
        string signKind;
        public string SignKind { get { if (!signKindRead) { signKind = source == null ? null : SceneObjectRules.WordKind(source); signKindRead = true; } return signKind; } }
        // Nearest distance from the box to a span of each kind, for spans within 30 m.
        public readonly Dictionary<string, double> Near = new Dictionary<string, double>(StringComparer.Ordinal);
        // Carried rail length over the box, and the nearest distance from the box to any rail, for rails within 30 m.
        public double CarriedTrack, Track = Double.PositiveInfinity;

        const double SpanReach = 30, TrackStep = 2;

        public double Nearest(IEnumerable<string> kinds) => kinds.Select(kind => Near.TryGetValue(kind, out var d) ? d : Double.PositiveInfinity).DefaultIfEmpty(Double.PositiveInfinity).Min();

        public static SceneTraits Of(IHierarchyNode node, ISceneEvidence evidence, bool relations = true) {
            var t = new SceneTraits { source = node };
            var boxes = new List<SceneBox>();
            Walk(node, t, evidence, boxes, false);
            if (!relations || evidence == null || t.Box == null) return t;
            foreach (var span in evidence.Spans) {
                var d = span.Distance(t.Box, SpanReach);
                if (d <= SpanReach && (!t.Near.TryGetValue(span.Kind, out var known) || d < known)) t.Near[span.Kind] = d;
            }
            // Track carried: rail points over a part whose top lies just under the rail (from 0.7 m below to 0.1 m above it).
            // Only the segments that come within reach of the box are walked point by point.
            foreach (var segment in evidence.Track.Where(segment => segment.Within(t.Box, SpanReach)))
                foreach (var p in segment.Points) {
                    if (t.Box.Holds(p) && boxes.Any(b => b.Holds(p) && b.Max[1] >= p[1] - 0.7 && b.Max[1] <= p[1] + 0.1)) t.CarriedTrack += TrackStep;
                    var d = t.Box.Distance(p);
                    if (d <= SpanReach && d < t.Track) t.Track = d;
                }
            return t;
        }
        static void Walk(IHierarchyNode node, SceneTraits t, ISceneEvidence evidence, List<SceneBox> boxes, bool underMarker) {
            if (!node.Serialized) return;
            var own = node.Components;
            // A track marker's pose follows its track binding, which can change without a Scene Patcher write: no box from it.
            underMarker |= own.Contains(SceneObjectRules.Marker);
            if (own.Any(type => type != null && type.EndsWith("Renderer", StringComparison.Ordinal) && type != "UnityEngine.CanvasRenderer" && !SceneObjectRules.EffectRenderers.Contains(type))) t.Renderers++;
            if (own.Contains("UnityEngine.Light")) t.Lights++;
            t.Collider |= node.Collider;
            t.Clock |= own.Contains("RollingStock.ClockController");
            t.NameBoard |= own.Contains(SceneObjectRules.TextSynchronizer) && !own.Contains(SceneObjectRules.Marker) && !String.IsNullOrWhiteSpace(node.SynchronizedText)
                && !Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _);
            if (evidence != null) {
                var box = underMarker ? null : evidence.BoxOf(node);
                if (box != null) { boxes.Add(box); t.Box = SceneBox.Union(t.Box, box); }
                var tags = evidence.PropTags(node);
                if (tags != null) { t.StationProp |= tags.Contains("station"); t.SmallProp |= tags.Contains("small"); }
            }
            foreach (var child in node.Children) Walk(child, t, evidence, boxes, underMarker);
        }
    }

    // Ordered name-free rules for scene objects that no component rule decided.
    public static class TraitRules {
        public const double LampFoot = 3, PlatformHeight = 3, PlatformFoot = 4, BoardFoot = 1, BoardLow = 1.5, BoardHigh = 3.5, PassengerReach = 6, RepairReach = 10, LoadingReach = 15, DockReach = 3, TrackReach = 10, CarriedLength = 4;
        public const string FlagStops = "Flag stops", Depots = "Depots", LampPosts = "Lamp posts", Spotlights = "Spotlights";
        // Span kinds where a placed car is loaded or unloaded and then collected, team tracks included (Model.Ops.TeamTrack
        // is an IndustryComponent that loads or unloads like the others); not interchanges or construction deliveries.
        public static readonly IReadOnlyList<string> LoadingKinds = Array.AsReadOnly(new[] { "IndustryLoader", "IndustryUnloader", "InterchangedIndustryLoader", "FormulaicIndustryComponent", "TeleportLoadingIndustry", "IndustrySeller", "TeamTrack" });
        static readonly string[] PassengerKinds = { "PassengerStop" }, RepairKinds = { "RepairTrack" };

        public static SceneClass Lights(SceneTraits t) => SceneClassification.Class(SceneObjectCategories.Lights, t.Renderers == 0 ? Spotlights : LampPosts);
        public static SceneClass Station(SceneTraits t) => t.StationProp || t.Clock || t.NameBoard
            ? SceneClassification.Class(SceneObjectCategories.Stations, t.StationProp && t.SmallProp ? FlagStops : Depots) : null;

        // Returns the class and the rule that decided it.
        public static (SceneClass Class, string Rule) Decide(SceneTraits t) {
            var box = t.Box;
            if (t.StationProp) return (Station(t), "prop tag station");
            if (Station(t) != null) return (Station(t), "station clock or name board");
            if (t.Lights != 0 && (box == null || box.Foot <= LampFoot)) return (Lights(t), "light on a small footprint");
            if (box == null) return (null, null);
            if (t.Renderers == 1 && t.Lights == 0 && !t.Collider && box.Foot <= BoardFoot && box.Height >= BoardLow && box.Height <= BoardHigh)
                return (SceneClassification.Class(SceneObjectCategories.Signs, t.SignKind ?? SceneClassification.OtherSigns), "single board");
            var loading = t.Nearest(LoadingKinds) <= LoadingReach;
            // A dock touches the car it serves: its box reaches the span within about a car's width, not a building's reach.
            if (t.Collider && t.Lights == 0 && box.Height <= PlatformHeight && box.Foot >= PlatformFoot && t.CarriedTrack < CarriedLength)
                return t.Nearest(LoadingKinds) <= DockReach ? (SceneClassification.Class(SceneObjectCategories.LoadingDocks, null), "low walkable collider on a loading span")
                    : (SceneClassification.Class(SceneObjectCategories.Platform, null), "low walkable collider");
            if (t.Nearest(PassengerKinds) <= PassengerReach) return (SceneClassification.Class(SceneObjectCategories.Stations, Depots), "passenger stop span");
            // A prop serves the track it stands by: repair tracks before loading spans, because roundhouse floors also hold loading spans.
            if (t.Nearest(RepairKinds) <= RepairReach) return (SceneClassification.Class(SceneObjectCategories.TracksideProps, null), "repair track span");
            if (loading) return (SceneClassification.Class(SceneObjectCategories.IndustryProps, null), "loading span");
            if (t.CarriedTrack >= CarriedLength) return (SceneClassification.Class(SceneObjectCategories.Bridge, SceneObjectCategories.RailBridges), "carries track");
            if (t.Track <= TrackReach) return (SceneClassification.Class(SceneObjectCategories.TracksideProps, null), "beside the track");
            return (SceneClassification.Class(SceneObjectCategories.OtherProps, null), "away from the track");
        }
    }
}
