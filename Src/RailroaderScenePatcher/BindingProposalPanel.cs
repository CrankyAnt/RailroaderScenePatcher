// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core;
using Track;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher {
    public sealed partial class PatcherBehaviour {
        void DrawBindingProposal(UIPanelBuilder builder, string[] fields, string block) {
            var marker = selected?.MarkerLocation;
            if (String.IsNullOrWhiteSpace(marker?.Segment) || !(selected.Handle is GameObject source) || source == null) return;
            var graph = Graph.Shared;
            if (graph != null) {
                var segment = graph.GetSegment(marker.Segment);
                if (segment != null && marker.Distance <= segment.GetLength() + 0.001) return;
            } else if (selected.MarkerLocationStatus != ReferenceStatus.Missing) return;

            Section(builder, "Track location proposal");
            if (graph == null) {
                PlainLabel(builder, "The track graph is unavailable. You can enter the track location manually.");
                return;
            }
            var point = NativeInventory.MapPosition(source.transform);
            BindingProposal proposal;
            try { proposal = BindingProposal.Find(ProjectBinding(graph, point)); }
            catch (Exception e) {
                PatcherLog.Debug("Couldn't look up a track binding proposal: " + PatcherLog.Reason(e, useBaseException: true));
                PlainLabel(builder, "The patcher couldn't check the track near this marker. You can enter the track location manually.");
                return;
            }
            if (proposal.Candidates.Count == 0) {
                PlainLabel(builder, "No enabled track is within 25 m of this marker. Enter the track location manually or select a segment in the world.");
                return;
            }
            PlainLabel(builder, proposal.Candidates.Count == 1
                ? "Use this location to fill the fields."
                : "Several track locations fit. Choose one to fill the fields.");
            foreach (var at in proposal.Candidates) {
                PlainLabel(builder, Breakable(ReferenceReadout.Location(at, ReferenceStatus.Observed)));
                ActButton(builder, Slot("Use location", "Fill the fields with this track location.", block, () => {
                    fields[0] = at.Segment;
                    fields[1] = at.End;
                    fields[2] = CommandBand.Number(at.Distance);
                    presentation?.RequestRefresh();
                }));
            }
        }

        static IEnumerable<(TrackLocation Location, double Offset)> ProjectBinding(Graph graph, Vector3 point) {
            foreach (var segment in graph.EnabledSegments) {
                if (!graph.TryGetLocationFromPoint(segment, point, BindingProposal.LookupRadius, out var location)) continue;
                var offset = Vector3.Distance(graph.GetPosition(location), point);
                yield return (new TrackLocation(segment.id, "a", Math.Round(location.distance, 3)), offset);
            }
        }
    }
}
