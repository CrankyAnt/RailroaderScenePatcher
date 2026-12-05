// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    public enum ComplexKind { GradeCrossingSetup, SceneObject, RailBridgeConstruction }
    public enum GroupShows { Objects, MarkerAndFrame, MarkerOnly }

    public sealed class GroupObject {
        public GroupObject(object node, IEnumerable<object> above, bool crossingController = false, bool trackMarker = false, bool trackSpan = false, bool topSceneObject = false,
            bool childObject = false, bool constructionController = false, IEnumerable<object> targets = null, IEnumerable<IEnumerable<object>> targetsAbove = null, object crossing = null) {
            Node = node ?? throw new ArgumentNullException(nameof(node));
            Above = above ?? Enumerable.Empty<object>();
            CrossingController = crossingController; TrackMarker = trackMarker; TrackSpan = trackSpan; TopSceneObject = topSceneObject;
            ChildObject = childObject; ConstructionController = constructionController;
            Targets = targets == null ? Array.Empty<object>() : targets.Where(target => target != null).ToArray();
            TargetsAbove = targetsAbove == null ? Array.Empty<IReadOnlyList<object>>() : targetsAbove.Select(a => (IReadOnlyList<object>)(a == null ? Array.Empty<object>() : a.ToArray())).ToArray();
            Crossing = crossing;
        }
        // Crossing anchor for a crossbuck/pad without a controller (shared parents include pad marker ID); null otherwise.
        public object Crossing { get; }
        public object Node { get; }
        public IEnumerable<object> Above { get; }
        public bool TopSceneObject { get; }
        public bool ChildObject { get; }
        public bool ConstructionController { get; }
        public IReadOnlyList<object> Targets { get; }
        // Ancestors per target (nearest first); non-inventory targets bind to their nearest inventory ancestor (e.g., bridge steel/abutments).
        public IReadOnlyList<IReadOnlyList<object>> TargetsAbove { get; }
        public bool CrossingController { get; }
        // Non-pad track markers under a crossing controller are whistle signs (no dedicated game component).
        public bool TrackMarker { get; }
        public bool TrackSpan { get; }
    }

    public sealed class Complex {
        internal Complex(ComplexKind kind, object anchor, IReadOnlyList<int> members, IReadOnlyList<int> listed, int root) { Kind = kind; Anchor = anchor; Members = members; Listed = listed; Root = root; }
        public ComplexKind Kind { get; }
        public object Anchor { get; }
        public IReadOnlyList<int> Members { get; }
        // Excludes invisible detection spans from choice lists and frames while keeping them in Members.
        public IReadOnlyList<int> Listed { get; }
        // Top scene object with parts (-1 if none); represents the group beyond GroupDistance and hides among parts closer in.
        public int Root { get; }
    }

    public static class Complexes {
        // Outermost group wins; bridge constructions take switched targets, crossings drop whistle signs, and synchronizers do not group piles.
        public static IReadOnlyList<Complex> Of(IReadOnlyList<GroupObject> objects) {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            var crossings = new HashSet<object>(objects.Where(o => o != null && o.CrossingController).Select(o => o.Node));
            var tops = new HashSet<object>(objects.Where(o => o != null && o.TopSceneObject).Select(o => o.Node));
            var switched = new Dictionary<object, object>();
            foreach (var controller in objects.Where(o => o != null && o.ConstructionController))
                foreach (var target in controller.Targets) if (!switched.ContainsKey(target)) switched[target] = controller.Node;
            // Non-inventory targets attach only their nearest inventory ancestor to the construction, not its siblings.
            var nodes = new HashSet<object>(objects.Where(o => o != null).Select(o => o.Node));
            var holders = new Dictionary<object, object>();
            foreach (var controller in objects.Where(o => o != null && o.ConstructionController))
                for (var t = 0; t < controller.Targets.Count && t < controller.TargetsAbove.Count; t++) {
                    if (nodes.Contains(controller.Targets[t])) continue;
                    var holder = controller.TargetsAbove[t].FirstOrDefault(node => node != null && nodes.Contains(node));
                    if (holder != null && !holders.ContainsKey(holder)) holders[holder] = controller.Node;
                }
            var members = new Dictionary<KeyValuePair<ComplexKind, object>, List<int>>();
            var order = new List<KeyValuePair<ComplexKind, object>>();
            for (var index = 0; index < objects.Count; index++) {
                var item = objects[index];
                if (item == null) continue;
                KeyValuePair<ComplexKind, object>? key = null;
                if (item.ConstructionController) key = new KeyValuePair<ComplexKind, object>(ComplexKind.RailBridgeConstruction, item.Node);
                else if (switched.Count != 0) {
                    object controller = switched.TryGetValue(item.Node, out var own) ? own : null;
                    foreach (var node in item.Above) if (node != null && switched.TryGetValue(node, out var outer)) controller = outer;
                    if (controller == null && holders.TryGetValue(item.Node, out var held)) controller = held;
                    if (controller != null) key = new KeyValuePair<ComplexKind, object>(ComplexKind.RailBridgeConstruction, controller);
                }
                // Controllerless crossings group only when no crossing controller sits above them.
                if (key == null && item.Crossing != null && !ContainsAny(item.Above, crossings))
                    key = new KeyValuePair<ComplexKind, object>(ComplexKind.GradeCrossingSetup, item.Crossing);
                if (key == null) {
                    object root = crossings.Contains(item.Node) || tops.Contains(item.Node) ? item.Node : null;
                    var below = false;
                    // Above runs nearest-first, so the last match is the outermost root.
                    foreach (var node in item.Above) if (node != null && (crossings.Contains(node) || tops.Contains(node))) { root = node; below = true; }
                    if (root == null || (below && item.TrackMarker && crossings.Contains(root))) continue;
                    key = new KeyValuePair<ComplexKind, object>(crossings.Contains(root) ? ComplexKind.GradeCrossingSetup : ComplexKind.SceneObject, root);
                }
                if (!members.TryGetValue(key.Value, out var list)) { members[key.Value] = list = new List<int>(); order.Add(key.Value); }
                list.Add(index);
            }
            return order.Where(key => members[key].Count > 1).Select(key => {
                var held = members[key];
                var root = key.Key == ComplexKind.SceneObject && held.Any(i => objects[i].ChildObject) ? held.Cast<int?>().FirstOrDefault(i => ReferenceEquals(objects[i.Value].Node, key.Value) || Equals(objects[i.Value].Node, key.Value)) ?? -1 : -1;
                return new Complex(key.Key, key.Value, held.AsReadOnly(), held.Where(i => !objects[i].TrackSpan).ToArray(), root);
            }).ToArray();
        }
        static bool ContainsAny(IEnumerable<object> nodes, HashSet<object> set) {
            foreach (var node in nodes) if (node != null && set.Contains(node)) return true;
            return false;
        }
        public static string SkippedLine(string root, string reason) => "The patcher couldn't finish preparing a group of scene objects at " + (root ?? "an unknown path") + ": " + (reason ?? "no reason given");

        // Metres from camera to group bounds; beyond this, show one marker/frame instead of individual objects.
        public const double GroupDistance = 125;
        public static GroupShows Shows(double distance) =>
            !(distance > GroupDistance) ? GroupShows.Objects : distance <= ObjectMarkingGeometry.FrameDistance ? GroupShows.MarkerAndFrame : GroupShows.MarkerOnly;
        // Group root shows only as a candidate or inspected object so parts take over within GroupDistance.
        public static bool ShowsOwn(GroupShows group, bool candidate, bool inspected, bool root = false) => (!root && group == GroupShows.Objects) || candidate || inspected;
        // Root stands for the group only when the choice also offers at least one part.
        public static bool RootStands(int root, IReadOnlyList<int> members) => root >= 0 && members != null && members.Contains(root) && members.Any(m => m != root);
        // Group members use group-bounds distance while the group frame shows, so member frames still render inside it.
        public static double OwnFrameDistance(GroupShows group) =>
            group == GroupShows.MarkerAndFrame ? Double.PositiveInfinity : ObjectMarkingGeometry.FrameDistance;
    }

    public sealed class GroupSkips {
        readonly HashSet<string> logged = new HashSet<string>(StringComparer.Ordinal);
        readonly Action<string> log;
        public GroupSkips(Action<string> log) { this.log = log ?? throw new ArgumentNullException(nameof(log)); }
        public void Skip(string root, string reason) {
            var line = Complexes.SkippedLine(root, reason);
            if (logged.Add(line)) log(line);
        }
        // Computes root lazily only when a read fails so normal frames pay no path-building cost.
        public T Read<T>(Func<string> root, Func<T> read) where T : class {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (read == null) throw new ArgumentNullException(nameof(read));
            try {
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripUnreadableGroup(root);
#endif
                return read();
            } catch (Exception e) { Skip(RootOrNull(root), "its objects could not be read: " + PatcherLog.Reason(e, useBaseException: true)); return null; }
        }
        public bool ReadParts(Func<string> root, Action read) {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (read == null) throw new ArgumentNullException(nameof(read));
            try {
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripUnreadableParts(root);
#endif
                read();
                return true;
            } catch (Exception e) { Skip(RootOrNull(root), "its parts could not be read: " + PatcherLog.Reason(e, useBaseException: true)); return false; }
        }
        static string RootOrNull(Func<string> root) { try { return root(); } catch { return null; } }
    }
}
