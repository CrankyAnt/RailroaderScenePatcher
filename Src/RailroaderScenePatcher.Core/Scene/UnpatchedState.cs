// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The unpatched state of a scene object, read in memory from the live hierarchy: a mod object stands for its source,
    // and the mod objects that scene patches added below an object are left out. Placement and activity are no
    // characteristics, so moving, rotating, track-following or disabling leaves this view unchanged.
    public static class UnpatchedState {
        // Longest chain of mod objects followed to the scene object they were duplicated from.
        const int SourceDepth = 16;

        public static IHierarchyNode Of(IHierarchyNode node) {
            if (node == null) return null;
            if (node is View view) return view;
            for (var depth = 0; depth < SourceDepth && node.Source != null; depth++) {
                node = node.Source;
            }
            return new View(node);
        }

        // The live node a view stands for; the node itself when it is no view.
        public static IHierarchyNode Live(IHierarchyNode node) => node is View view ? view.live : node;

        sealed class View : IHierarchyNode {
            internal readonly IHierarchyNode live;
            IHierarchyNode parent;
            bool hasParent;
            IReadOnlyList<IHierarchyNode> children;
            IReadOnlyList<IHierarchyNode> targets;

            internal View(IHierarchyNode live) {
                this.live = live;
            }

            public string Name => live.Name;
            public IHierarchyNode Parent {
                get {
                    if (hasParent) return parent;
                    hasParent = true;
                    parent = live.Parent == null ? null : new View(live.Parent);
                    return parent;
                }
            }
            public IReadOnlyList<string> Components => live.Components;
            public bool Physical => live.Physical;
            public bool Serialized => live.Serialized;
            public bool HasFamily => live.HasFamily;
            public bool LodLevel => live.LodLevel;
            public bool Animated => live.Animated;
            public bool DirectionalLight => live.DirectionalLight;
            public bool Collider => live.Collider;
            public bool PatcherOwned => live.PatcherOwned;
            public IHierarchyNode Source => null;
            public IReadOnlyList<IHierarchyNode> ConstructionTargets => targets ?? (targets = ViewTargets());
            public string MarkerId => live.MarkerId;
            public string MarkerType => live.MarkerType;
            public string SynchronizedText => live.SynchronizedText;
            public string ShownText => live.ShownText;
            public int? Layer => live.Layer;
            public IReadOnlyList<IHierarchyNode> Children => children ?? (children = ViewChildren());

            public override bool Equals(object obj) => obj is View other ? Equals(live, other.live) : Equals(live, obj);
            public override int GetHashCode() => live.GetHashCode();

            // A construction target that is a mod object stands for its source, like every node of the unpatched state.
            IHierarchyNode[] ViewTargets() => live.ConstructionTargets
                .Select(target => target == null ? null : Of(target))
                .ToArray();

            // The mod objects that scene patches added below the object are left out.
            IHierarchyNode[] ViewChildren() => live.Children
                .Where(child => !child.PatcherOwned)
                .Select(child => (IHierarchyNode)new View(child))
                .ToArray();
        }
    }
}
