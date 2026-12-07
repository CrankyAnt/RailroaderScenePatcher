// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System;
using Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Text that changes when a pad's curves or the track around it change, to the millimetre.
    internal static class PadCurveText {
        // Walks the track graph from the pad's segment and writes each segment's curve and each node's connections.
        sealed class Walk {
            readonly Graph graph;
            readonly StringBuilder text = new StringBuilder();
            readonly HashSet<TrackSegment> visited = new HashSet<TrackSegment>();

            internal Walk(Graph graph) {
                this.graph = graph;
            }

            internal string Text => text.ToString();

            internal void Segment(TrackSegment segment) {
                visited.Add(segment);
                text.Append(segment.id).Append('=');
                AppendCurve(text, segment.Curve);
                text.Append(';');
            }

            internal void Reach(TrackNode node, float remaining, TrackSegment from) {
                if (node == null || remaining <= 0) return;
                var segments = graph.SegmentsConnectedTo(node).ToList();
                var ids = segments.Select(s => s == null ? "missing" : s.id);
                text.Append('[').Append(node.id).Append(':').Append(String.Join(",", ids)).Append(']');
                foreach (var next in segments) {
                    if (next == null || ReferenceEquals(next, from) || visited.Contains(next)) continue;
                    Segment(next);
                    Reach(next.GetOtherNode(node), remaining - next.GetLength(), next);
                }
            }
        }

        // One entry per curve.
        internal static string Curves(IEnumerable<BezierCurve> curves) {
            var text = new StringBuilder();
            foreach (var curve in curves) {
                AppendCurve(text, curve);
                text.Append(';');
            }
            return text.ToString();
        }

        // The cached curves of the segments and the node connections within reach of each end of the start segment;
        // builds no curves.
        internal static string Neighbourhood(Graph graph, TrackSegment start, float reachA, float reachB) {
            var walk = new Walk(graph);
            walk.Segment(start);
            walk.Reach(start.a, reachA, start);
            walk.Reach(start.b, reachB, start);
            return walk.Text;
        }

        static void AppendCurve(StringBuilder text, BezierCurve curve) {
            text.Append(Millimetres(curve.P0)).Append(' ')
                .Append(Millimetres(curve.P1)).Append(' ')
                .Append(Millimetres(curve.P2)).Append(' ')
                .Append(Millimetres(curve.P3)).Append(' ')
                .Append(Millimetres(curve._up0)).Append(' ')
                .Append(Millimetres(curve._up3)).Append(' ');
        }

        static string Millimetres(Vector3 v) {
            var parts = new[] { v.x, v.y, v.z }.Select(x => Math.Round(x, 3).ToString("0.000", CultureInfo.InvariantCulture));
            return String.Join(",", parts);
        }
    }
}
