// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Name-free traits of a scene object's serialized subtree.
    public sealed class SceneTraits {
        const double SpanReach = 30;
        const double TrackStep = 2;

        readonly Dictionary<string, double> near = new Dictionary<string, double>(StringComparer.Ordinal);
        IHierarchyNode source;
        bool signKindRead;
        string signKind;

        public SceneBox Box { get; private set; }
        public int Renderers { get; private set; }
        public int Lights { get; private set; }
        public bool Collider { get; private set; }
        public bool Clock { get; private set; }
        public bool NameBoard { get; private set; }
        public bool StationProp { get; private set; }
        public bool SmallProp { get; private set; }
        // Nearest distance from the box to a span of each kind, for spans within 30 m.
        public IReadOnlyDictionary<string, double> Near => near;
        // Carried rail length over the box, and the nearest distance from the box to any rail, for rails within 30 m.
        public double CarriedTrack { get; private set; }
        public double Track { get; private set; } = Double.PositiveInfinity;

        // The sign kind the boards' shown text or names give (the name fallback), or null; read only by the single-board
        // rule, so it is worked out on first read.
        public string SignKind {
            get {
                if (signKindRead) return signKind;
                signKind = source == null ? null : NameFallback.SignKind(source);
                signKindRead = true;
                return signKind;
            }
        }

        public double Nearest(IEnumerable<string> kinds) =>
            kinds
                .Select(NearestOf)
                .DefaultIfEmpty(Double.PositiveInfinity)
                .Min();

        public static SceneTraits Of(IHierarchyNode node, ISceneEvidence evidence, bool relations = true) {
            var traits = new SceneTraits { source = node };
            var boxes = new List<SceneBox>();
            traits.Walk(node, evidence, boxes, false);
            if (!relations || evidence == null || traits.Box == null) return traits;
            // The grid hands over the spans and segments that can come within reach, in list order; the checks below decide.
            var grid = EvidenceGrid.Of(evidence);
            traits.MeasureSpans(grid, evidence.Spans);
            traits.MeasureTrack(grid, evidence.Track, boxes);
            return traits;
        }

        double NearestOf(string kind) => near.TryGetValue(kind, out var distance) ? distance : Double.PositiveInfinity;

        void Walk(IHierarchyNode node, ISceneEvidence evidence, List<SceneBox> boxes, bool underMarker) {
            if (!node.Serialized) return;
            var own = node.Components;
            // A track marker's pose follows its track binding, which can change without a Scene Patcher write: no box from it.
            underMarker |= own.Contains(SceneObjectRules.Marker);
            if (own.Any(DrawsGeometry)) Renderers++;
            if (own.Contains(SceneObjectRules.Light)) Lights++;
            Collider |= node.Collider;
            Clock |= own.Contains("RollingStock.ClockController");
            NameBoard |= ShowsName(node);
            if (evidence != null) ReadEvidence(node, evidence, boxes, underMarker);
            foreach (var child in node.Children) Walk(child, evidence, boxes, underMarker);
        }

        void ReadEvidence(IHierarchyNode node, ISceneEvidence evidence, List<SceneBox> boxes, bool underMarker) {
            var box = underMarker ? null : evidence.BoxOf(node);
            if (box != null) {
                boxes.Add(box);
                Box = SceneBox.Union(Box, box);
            }
            var tags = evidence.PropTags(node);
            if (tags == null) return;
            StationProp |= tags.Contains("station");
            SmallProp |= tags.Contains("small");
        }

        void MeasureSpans(EvidenceGrid grid, IReadOnlyList<SpanEvidence> spans) {
            foreach (var i in grid.SpansNear(Box, SpanReach)) {
                var span = spans[i];
                var distance = span.Distance(Box, SpanReach);
                if (distance <= SpanReach) KeepNearest(span.Kind, distance);
            }
        }

        void KeepNearest(string kind, double distance) {
            if (!near.TryGetValue(kind, out var known) || distance < known) near[kind] = distance;
        }

        // Track carried: rail points over a part whose top lies just under the rail (from 0.7 m below to 0.1 m above it).
        // Only the segments that come within reach of the box are walked point by point.
        void MeasureTrack(EvidenceGrid grid, IReadOnlyList<TrackEvidence> track, List<SceneBox> boxes) {
            foreach (var i in grid.TrackNear(Box, SpanReach)) {
                var segment = track[i];
                if (!segment.Within(Box, SpanReach)) continue;
                foreach (var rail in segment.Points) MeasureRail(rail, boxes);
            }
        }

        void MeasureRail(double[] rail, List<SceneBox> boxes) {
            if (Box.Holds(rail) && boxes.Any(box => Carries(box, rail))) CarriedTrack += TrackStep;
            var distance = Box.Distance(rail);
            if (distance <= SpanReach && distance < Track) Track = distance;
        }

        static bool Carries(SceneBox box, double[] rail) => box.Holds(rail) && box.Max[1] >= rail[1] - 0.7 && box.Max[1] <= rail[1] + 0.1;

        static bool DrawsGeometry(string type) {
            if (type == null || !type.EndsWith("Renderer", StringComparison.Ordinal)) return false;
            return type != "UnityEngine.CanvasRenderer" && !SceneObjectRules.EffectRenderers.Contains(type);
        }

        // A board whose synchronized text is a name, not a number.
        static bool ShowsName(IHierarchyNode node) {
            var own = node.Components;
            if (!own.Contains(SceneObjectRules.TextSynchronizer) || own.Contains(SceneObjectRules.Marker)) return false;
            var text = node.SynchronizedText;
            return !String.IsNullOrWhiteSpace(text) && !Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        }
    }
}
