// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Which renderers outline their object, and which box a renderer outlines.
    public static class RendererOutlines {
        static readonly string[] EffectRenderers = {
            "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer", "UnityEngine.LineRenderer", "UnityEngine.TrailRenderer",
            "UnityEngine.BillboardRenderer"
        };

        // Outlines follow serialized visibility, ignoring runtime distance culling; static-batched renderers lose their mesh
        // when culled, so transform last-shown local bounds to current world space.
        public static IReadOnlyList<WorldPoint> RendererBox(bool shows, IReadOnlyList<WorldPoint> visible, IReadOnlyList<WorldPoint> own,
            IReadOnlyList<WorldPoint> kept, Func<WorldPoint, WorldPoint> toWorld) {
            if (shows) return visible;
            if (own != null) return own;
            if (kept == null || toWorld == null) return null;
            return kept.Select(toWorld).ToArray();
        }

        // chain runs from the renderer's object up to the scene root.
        public static bool Outlines(bool rendererEnabled, bool heldByCuller, IEnumerable<MarkingLink> chain) {
            if (!rendererEnabled && !heldByCuller) return false;
            return chain == null || chain.All(link => link.ActiveSelf || link.OffThroughCuller);
        }

        // Effects (particles, VFX, lines, trails, billboards, volumetric light beams) extend past the object and are excluded.
        public static ObjectMarkingBoxKind KindOf(string rendererType, IReadOnlyList<string> componentTypes, bool shadowsOnly,
            int lodLevel) {
            var type = rendererType ?? "";
            if (Array.IndexOf(EffectRenderers, type) >= 0) return ObjectMarkingBoxKind.Effect;
            if (componentTypes != null && componentTypes.Any(IsBeam)) return ObjectMarkingBoxKind.Effect;
            if (shadowsOnly) return ObjectMarkingBoxKind.ShadowsOnly;
            return lodLevel > 0 ? ObjectMarkingBoxKind.LowerLod : ObjectMarkingBoxKind.Mesh;
        }

        static bool IsBeam(string component) => component != null && component.StartsWith("VLB.BeamGeometry", StringComparison.Ordinal);
    }

    // One object on the chain from a renderer or collider up to the scene root, as outlining sees it.
    public readonly struct MarkingLink {
        public MarkingLink(bool activeSelf, bool offThroughCuller) {
            ActiveSelf = activeSelf;
            OffThroughCuller = offThroughCuller;
        }

        public bool ActiveSelf { get; }
        public bool OffThroughCuller { get; }
    }
}
