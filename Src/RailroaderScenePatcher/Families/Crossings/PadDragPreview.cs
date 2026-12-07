// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Runs native Generate on a temporary container so native culling previews while preserving original mesh/graph state for Cancel.
    internal sealed class PadDragPreview : IPadBindingPreview {
        readonly TrackCurveMeshBuilder builder;
        readonly Transform container;
        readonly GameObject temporary;
        readonly Renderer[] originalRenderers;
        readonly (Renderer Renderer, bool ForceOff)[] visibility;
        readonly Vector3 center;
        readonly float radius;
        Mesh previewMesh;

        internal PadDragPreview(TrackCurveMeshBuilder builder) {
            this.builder = builder;
            CrossingAccess.RequirePadPreviewMembers();
            container = CrossingAccess.MeshContainer(builder);
            if (container == null) throw new InvalidOperationException("The pad builder has no mesh container.");
            originalRenderers = CrossingAccess.Renderers(builder);
            visibility = container.GetComponentsInChildren<Renderer>(true)
                .Select(r => (r, r.forceRenderingOff))
                .ToArray();
            center = CrossingAccess.BoundsCenterLocal(builder);
            radius = CrossingAccess.BoundsRadius(builder);
            temporary = new GameObject("CrankyAnt Scene Patcher pad preview") { hideFlags = HideFlags.HideAndDontSave };
            temporary.transform.SetParent(container, false);
        }

        public void Rebuild(TrackLocation location) {
            var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
            var segment = graph.GetSegment(location.Segment);
            if (segment == null) throw new InvalidOperationException("The pad's track segment is unavailable");
            var trackPoint = new Location(segment, (float)location.Distance, TrackSegment.End.A).Clamped();
            var length = CrossingAccess.Width(builder);
            var previousMesh = previewMesh;
            previewMesh = null;
            try {
                var curves = CrossingAccess.GetCurvesFromLocation(trackPoint, length / 2);
                CrossingAccess.SetMeshContainer(builder, temporary.transform);
                CrossingAccess.GenerateCurves(builder, curves);
                var renderer = CrossingAccess.Renderers(builder)?.SingleOrDefault();
                previewMesh = renderer?.GetComponent<MeshFilter>()?.sharedMesh;
                if (previewMesh == null) throw new InvalidOperationException("The game didn't generate the pad's geometry.");
                HideOriginals();
                CrossingPadWorld.QueueCulling(builder);
            } catch (ArgumentException inner) when (inner.Message.Contains(CrossingPadWorld.ShortTrack)) {
                throw new InvalidOperationException(PadDistance.CannotBuild(location, length), inner);
            } finally {
                if (previousMesh != null) UnityEngine.Object.Destroy(previousMesh);
            }
        }

        public void Dispose() {
            try {
                if (builder != null) RestoreBuilder();
            } finally {
                if (temporary != null) {
                    temporary.SetActive(false);
                    UnityEngine.Object.Destroy(temporary);
                }
                RestoreVisibility();
                if (previewMesh != null) UnityEngine.Object.Destroy(previewMesh);
            }
        }

        void HideOriginals() {
            foreach (var item in visibility) {
                if (item.Renderer != null) item.Renderer.forceRenderingOff = true;
            }
        }

        void RestoreVisibility() {
            foreach (var item in visibility) {
                if (item.Renderer != null) item.Renderer.forceRenderingOff = item.ForceOff;
            }
        }

        // Puts the builder's container, renderers, bounds and culling sphere back as they were before the preview.
        void RestoreBuilder() {
            CrossingAccess.SetMeshContainer(builder, container);
            CrossingAccess.SetRenderers(builder, originalRenderers);
            CrossingAccess.SetBoundsCenterLocal(builder, center);
            CrossingAccess.SetBoundsRadius(builder, radius);
            var culling = CrossingAccess.CullingToken(builder);
            if (culling != null && !culling.IsRemoved) culling.UpdatePosition(builder.transform.position + center, radius);
            CrossingPadWorld.QueueCulling(builder);
        }
    }
}
