// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    // Shared held-part state: held parts record placement relative to their frame's initial pose so frame moves carry them.
    public sealed class PartHolds {
        static readonly double[] Still = { 0, 0, 0, 1 };
        readonly Dictionary<object, Placement> held = new Dictionary<object, Placement>(ByIdentity.Instance);
        readonly Dictionary<object, object> groups = new Dictionary<object, object>(ByIdentity.Instance);
        readonly Dictionary<object, Placement> serialized = new Dictionary<object, Placement>(ByIdentity.Instance);
        readonly HashSet<object> tops = new HashSet<object>(ByIdentity.Instance);
        // Track followers keep map placement via reconciliation rather than relative frame carries.
        readonly HashSet<object> followers = new HashSet<object>(ByIdentity.Instance);
        readonly HashSet<object> separate = new HashSet<object>(ByIdentity.Instance);
        readonly Dictionary<object, Placement> references = new Dictionary<object, Placement>(ByIdentity.Instance);
        internal Placement Of(object part) => held.TryGetValue(part, out var placement) ? placement : null;
        internal object GroupOf(object part) => groups.TryGetValue(part, out var group) ? group : null;
        internal Placement SerializedOf(object part) => serialized.TryGetValue(part, out var placement) ? placement : null;
        internal bool Follows(object part) => part != null && followers.Contains(part);
        internal bool Contains(object part) => part != null && held.ContainsKey(part);
        internal static Placement PlacementOf(IGroupWorld world, object handle) =>
            world.PlacementOf(handle) ?? world.Observe(handle).Root.Placement;
        static Placement Copy(Placement placement) =>
            new Placement((double[])placement.Position.Clone(), (double[])placement.Rotation.Clone());

        // placement is frame-relative (or map coords for separate parts/followers); top marks a top scene object in a frame.
        internal void Set(object part, Placement placement, object group = null, Placement scene = null, bool top = false,
            bool separatePart = false) {
            if (placement == null) {
                Forget(part);
                return;
            }
            held[part] = Copy(placement);
            if (group != null) groups[part] = group;
            if (scene != null) {
                serialized[part] = scene;
            } else {
                serialized.Remove(part);
            }
            Mark(tops, part, top);
            Mark(followers, part, placement.Following != null);
            Mark(separate, part, separatePart);
        }

        static void Mark(HashSet<object> set, object part, bool member) {
            if (member) {
                set.Add(part);
            } else {
                set.Remove(part);
            }
        }

        void Forget(object part) {
            held.Remove(part);
            groups.Remove(part);
            serialized.Remove(part);
            tops.Remove(part);
            followers.Remove(part);
            separate.Remove(part);
        }

        internal void Remember(IGroupWorld world, object frame) {
            if (frame != null) Reference(world, frame);
        }

        // Mod-object frames originate at zero; nested frames compose relative to their parent frame's reference.
        internal Placement Reference(IGroupWorld world, object frame) {
            if (references.TryGetValue(frame, out var known)) return known;
            var modObject = world.ModObjectOf(frame);
            if (modObject != null && ReferenceEquals(modObject, frame)) {
                return references[frame] = Copy(new Placement(new double[3], Still));
            }
            var above = world.FrameAbove(frame) ?? modObject;
            var now = PlacementOf(world, frame);
            var reference = above == null ? now : GroupChecks.Carried(PlacementOf(world, above), Reference(world, above), now);
            return references[frame] = Copy(reference);
        }

        internal Placement InMap(IGroupWorld world, object frame, Placement recorded) =>
            GroupChecks.Carried(Reference(world, frame), PlacementOf(world, frame), recorded);

        internal Placement Recorded(IGroupWorld world, object frame, Placement inMap) =>
            GroupChecks.Carried(PlacementOf(world, frame), Reference(world, frame), inMap);

        // Parts without a known serialized placement are treated as moved so they receive own culling spheres.
        internal IReadOnlyList<object> Moved(IGroupWorld world, object group, GroupObservation observed, object except = null) {
            var moved = new List<object>();
            foreach (var pair in Below(world, group)) {
                if (ReferenceEquals(pair.Key, except)) continue;
                var scene = SerializedOf(pair.Key);
                var now = GroupChecks.InParent(observed, pair.Key);
                if (scene == null || now == null || !GroupChecks.SamePlacement(scene, now)) moved.Add(pair.Key);
            }
            return moved;
        }

        internal void Prune(IGroupWorld world) {
            foreach (var gone in held.Keys.Where(part => !world.Alive(part)).ToList()) Set(gone, null);
            foreach (var gone in references.Keys.Where(frame => !world.Alive(frame)).ToList()) references.Remove(gone);
        }

        // Ordered parent-before-child so outer holds apply before inner ones.
        internal IReadOnlyList<KeyValuePair<object, Placement>> Below(IGroupWorld world, object above) {
            Prune(world);
            var below = held.Where(pair => world.Below(pair.Key, above)).ToList();
            var ordered = new List<KeyValuePair<object, Placement>>();
            while (below.Count != 0) {
                var next = below.First(pair => !below.Any(other => !ReferenceEquals(other.Key, pair.Key)
                    && world.Below(pair.Key, other.Key)));
                ordered.Add(next);
                below.Remove(next);
            }
            return ordered;
        }

        internal void Reassert(IGroupWorld world, object above) {
            foreach (var pair in Below(world, above)) {
                var keepsMapPlacement = followers.Contains(pair.Key) || separate.Contains(pair.Key);
                var placement = keepsMapPlacement ? pair.Value : InMap(world, GroupOf(pair.Key) ?? above, pair.Value);
                if (tops.Contains(pair.Key)) {
                    world.SetPlacement(pair.Key, placement);
                } else {
                    world.SetPartPlacement(pair.Key, placement);
                }
            }
        }
    }
}
