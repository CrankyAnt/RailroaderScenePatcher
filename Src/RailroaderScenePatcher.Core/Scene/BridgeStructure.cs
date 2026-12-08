// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Rail bridges can follow track and hold a construction controller; road bridges use fixed placement.
    public enum BridgeKind { None, Rail, Road }

    // How the hierarchy shows a bridge. Edit rules read only this structural kind, never the category.
    public static class BridgeStructure {
        const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask";
        const string BoxCollider = "UnityEngine.BoxCollider";

        // Separate construction controller references parts under an external RendererCuller with colliders; self-contained
        // groups (e.g., Almond Bridge) keep group edits.
        public static IHierarchyNode ControlledBridge(IHierarchyNode controller) {
            var own = controller.Components;
            if (!own.Contains(SceneObjectRules.ConstructionController) || SceneObjectRules.ScopeExclusion(controller) != null) return null;
            var targets = controller.ConstructionTargets;
            if (targets.Count == 0) return null;
            return SceneObjectRules.Ancestors(targets[0])
                .FirstOrDefault(root => CulledApart(root, controller) && Encloses(root, targets) && ContainsCollider(root));
        }

        internal static BridgeKind KindOf(IHierarchyNode node) {
            if (OwnController(node) || Deck(node)) return BridgeKind.Rail;
            return RoadStructure(node) ? BridgeKind.Road : BridgeKind.None;
        }

        internal static bool RoadStructure(IHierarchyNode node) {
            var own = node.Components;
            if (!own.Contains(SceneObjectRules.RendererCuller) || !own.Contains(RectangleMask)) return false;
            return !own.Contains(SceneObjectRules.ConstructionController);
        }

        // Plate girder deck: BoxCollider root with 5 mesh panels and 2 six-panel end sections.
        internal static bool Deck(IHierarchyNode node) {
            var own = node.Components;
            if (!own.Contains(BoxCollider) || own.Any(type => type != SceneObjectRules.TransformType && type != BoxCollider)) return false;
            var children = node.Children.Where(child => child.Serialized).ToArray();
            return children.Length == 7 && children.Count(MeshPanel) == 5 && children.Count(EndSection) == 2;
        }

        static bool MeshPanel(IHierarchyNode child) {
            var own = child.Components;
            var mesh = own.Contains("UnityEngine.MeshRenderer") && own.Contains("UnityEngine.MeshFilter");
            return mesh && !child.Children.Any(grandchild => grandchild.Serialized);
        }

        static bool EndSection(IHierarchyNode child) {
            var transformOnly = child.Components.All(type => type == SceneObjectRules.TransformType);
            return transformOnly && child.Children.Count(panel => panel.Serialized && MeshPanel(panel)) == 6;
        }

        // Controller and culler on the same root must enclose all construction targets.
        static bool OwnController(IHierarchyNode node) {
            var own = node.Components;
            if (!own.Contains(SceneObjectRules.ConstructionController) || !own.Any(SceneObjectRules.Cullers.Contains)) return false;
            return Encloses(node, node.ConstructionTargets);
        }

        // A renderer-culled root in scope, outside the controller, that the controller doesn't sit below.
        static bool CulledApart(IHierarchyNode root, IHierarchyNode controller) {
            if (Equals(root, controller) || !root.Components.Contains(SceneObjectRules.RendererCuller)) return false;
            if (SceneObjectRules.ScopeExclusion(root) != null) return false;
            return !Below(root, controller) && !Below(controller, root);
        }

        static bool Encloses(IHierarchyNode root, IReadOnlyList<IHierarchyNode> targets) => targets.All(target => Below(target, root));

        static bool Below(IHierarchyNode node, IHierarchyNode above) =>
            SceneObjectRules.Ancestors(node).Any(parent => Equals(parent, above));

        static bool ContainsCollider(IHierarchyNode node) =>
            node.Serialized && (node.Collider || node.Children.Any(ContainsCollider));
    }
}
