// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Which scene objects are signs by their own characteristics, and of which kind.
    public static class SceneSigns {
        public const string StationSigns = "Station signs";
        public const string YardLimitSigns = "Yard limit signs";
        public const string CtcSigns = "CTC signs";
        const string SpeedSigns = "Speed signs";
        const string TextSigns = "Text signs";
        const string PaintedSigns = "Painted signs";
        const string WhistleSigns = "Whistle signs";
        const string TextRenderer = "TMPro.TextMeshPro";

        public static bool LocationSign(IHierarchyNode node) {
            var own = node.Components;
            var culledMask = own.Contains(SceneObjectRules.RendererCuller) && own.Contains(SceneObjectRules.CircleMask);
            return culledMask && !own.Contains(SceneObjectRules.Marker);
        }

        // The sign the node is by its own components, or null.
        internal static SceneClass OwnSign(IHierarchyNode node) {
            if (LocationSign(node)) return Sign(SceneClassification.LocationSigns);
            var own = node.Components;
            var marker = own.Contains(SceneObjectRules.Marker);
            var generic = marker && node.MarkerType == "Generic";
            if (Synchronized(node)) {
                if (!marker && !SceneObjectRules.HoldsGroundMask(own)) return Sign(StationSigns);
                if (generic && SpeedSign(node)) return Sign(SpeedSigns);
            }
            return generic ? MarkerSign(node) : null;
        }

        // A visible track marker is a sign: with a text renderer its text is live, without one its face is painted.
        // A painted board that a grade crossing holds is that crossing's whistle board; elsewhere its words may tell its kind.
        internal static SceneClass MarkerSign(IHierarchyNode node) {
            var types = SceneObjectRules.SerializedComponents(node);
            if (!types.Any(Draws)) return null;
            var text = types.Contains(TextRenderer);
            if (!text && HeldByCrossing(node)) return Sign(WhistleSigns);
            return Sign(NameFallback.SignKind(node) ?? (text ? TextSigns : PaintedSigns));
        }

        static SceneClass Sign(string kind) => SceneClassification.Class(SceneObjectCategories.Signs, kind);

        static bool Synchronized(IHierarchyNode node) =>
            node.Components.Contains(SceneObjectRules.TextSynchronizer) && !String.IsNullOrWhiteSpace(node.SynchronizedText);

        // A culled board whose synchronized text is a number.
        static bool SpeedSign(IHierarchyNode node) {
            var own = node.Components;
            if (!own.Contains(SceneObjectRules.RendererCuller) || SceneObjectRules.HoldsGroundMask(own)) return false;
            return Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        }

        static bool Draws(string type) {
            if (type == SceneObjectRules.RendererCuller) return true;
            var renderer = type != null && type.EndsWith("Renderer", StringComparison.Ordinal);
            return renderer && !SceneObjectRules.EffectRenderers.Contains(type);
        }

        static bool HeldByCrossing(IHierarchyNode node) => node.Parent != null && CrossingStructure.IsCrossing(node.Parent);
    }
}
