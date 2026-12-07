// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // How the hierarchy shows a grade crossing: an object with a crossing controller (protected), or an object holding
    // crossing pads with only whistle signs and crossbucks beside them (unprotected).
    public static class CrossingStructure {
        public static bool CrossingMayShareHolder(IHierarchyNode controller) {
            var holder = controller?.Parent;
            if (holder == null) return true;
            var own = holder.Components;
            if (own.Contains(SceneObjectRules.WorldTransformer) || own.Contains(SceneObjectRules.AreaProgression)) return false;
            return holder.Parent?.Components.Contains(SceneObjectRules.WorldTransformer) != true;
        }

        public static string CrossingKind(string family) =>
            family == SceneFamilies.CrossingController ? SceneClassification.ProtectedCrossings : SceneClassification.UnprotectedCrossings;

        internal static bool Protected(IHierarchyNode node) => node.Components.Contains(SceneObjectRules.CrossingController);

        internal static bool Pad(IHierarchyNode node) => node.Components.Contains(SceneObjectRules.PadBuilder);

        internal static bool MarkerObject(IHierarchyNode node) => node.Components.Contains(SceneObjectRules.Marker);

        internal static bool Crossbuck(IHierarchyNode node) => !node.HasFamily && node.Components.Contains(SceneObjectRules.RendererCuller);

        // Unprotected crossing: >=1 crossing pad and only whistle signs or crossbucks beside it.
        internal static bool Unprotected(IHierarchyNode node) =>
            node.Children.Any(Pad) && node.Children.All(child => Pad(child) || MarkerObject(child) || Crossbuck(child));

        internal static bool IsCrossing(IHierarchyNode node) => Protected(node) || Unprotected(node);

        // Single distinct pad marker ID across the crossing's pads, or null if missing/ambiguous.
        internal static string PadMarkerId(IHierarchyNode crossing) {
            var ids = crossing.Children
                .Where(Pad)
                .Select(pad => pad.MarkerId)
                .Where(id => !String.IsNullOrEmpty(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return ids.Length == 1 ? ids[0] : null;
        }

        // An object without a family that holds crossings, and road bridges beside them, and nothing else.
        internal static bool GroupHolder(IHierarchyNode node) {
            if (node.HasFamily || !node.Children.Any(IsCrossing)) return false;
            return node.Children.All(child => IsCrossing(child) || BridgeStructure.RoadStructure(child));
        }

        // Under a controller, or beside the one controller of a folder it may share (as OutlinerGrouping joins crossing parts).
        internal static bool Signalled(IHierarchyNode node) {
            for (var at = node; at != null; at = at.Parent) {
                if (Protected(at)) return true;
            }
            var controllers = node.Parent?.Children
                .Where(Protected)
                .Take(2)
                .ToArray();
            return controllers?.Length == 1 && CrossingMayShareHolder(controllers[0]);
        }
    }
}
