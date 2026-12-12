// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene;

/// <summary>
/// The unpatched state of a scene object, read in memory from the live hierarchy: a mod object stands for its source, and the
/// mod objects that scene patches added below an object are left out. Placement and activity aren't characteristics, so
/// moving, rotating, track-following or disabling leaves this view unchanged.
/// </summary>
public static class UnpatchedState {
    const int SourceDepth = 16;

    public static IHierarchyNode Of(IHierarchyNode node) {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (node is View view) return view;
        for (var depth = 0; depth < SourceDepth && node.Source != null; depth++) node = node.Source;
        return new View(node);
    }

    /// <summary>The live node a view stands for, or the node itself when it isn't a view.</summary>
    public static IHierarchyNode Live(IHierarchyNode node) => node is View view ? view.live : node;

    sealed class View : IHierarchyNode {
        internal readonly IHierarchyNode live;
        IHierarchyNode? parent; bool hasParent;
        IReadOnlyList<IHierarchyNode>? children, targets;

        internal View(IHierarchyNode live) { this.live = live; }

        public string Name => live.Name;
        public IHierarchyNode? Parent {
            get {
                if (!hasParent) { hasParent = true; parent = live.Parent == null ? null : new View(live.Parent); }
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
        public IHierarchyNode? Source => null;
        public IReadOnlyList<IHierarchyNode> ConstructionTargets =>
            targets ?? (targets = live.ConstructionTargets.Select(Of).ToArray());
        public string? MarkerId => live.MarkerId;
        public string? MarkerType => live.MarkerType;
        public string? SynchronizedText => live.SynchronizedText;
        public string? ShownText => live.ShownText;
        public int? Layer => live.Layer;
        public IReadOnlyList<IHierarchyNode> Children =>
            children ?? (children = live.Children.Where(child => !child.PatcherOwned).Select(child => (IHierarchyNode)new View(child)).ToArray());

        public override bool Equals(object? obj) => obj is View other ? Equals(live, other.live) : Equals(live, obj);
        public override int GetHashCode() => live.GetHashCode();
    }
}
