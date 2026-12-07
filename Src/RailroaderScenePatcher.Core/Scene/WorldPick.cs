// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    public readonly struct PickTarget {
        public PickTarget(double x, double y, bool marked, bool area) {
            X = x;
            Y = y;
            Marked = marked;
            Area = area;
        }

        public double X { get; }
        public double Y { get; }
        public bool Marked { get; }
        public bool Area { get; }
    }

    public sealed class PickGroup {
        public PickGroup(
            PickTarget target, IReadOnlyList<int> objects, IReadOnlyList<int> own = null, ComplexKind? kind = null, int choiceRoot = -1) {
            Target = target;
            Objects = objects ?? throw new ArgumentNullException(nameof(objects));
            Own = own ?? Array.Empty<int>();
            Kind = kind;
            ChoiceRoot = choiceRoot;
        }

        public ComplexKind? Kind { get; }
        public PickTarget Target { get; }
        public IReadOnlyList<int> Objects { get; }
        public IReadOnlyList<int> Own { get; }
        public int ChoiceRoot { get; }
    }

    public sealed class WorldPickResult {
        internal WorldPickResult(
            IReadOnlyList<int> objects, IReadOnlyList<int> groups, IReadOnlyList<int> hoveredObjects, bool isCrossingSetup) {
            Objects = objects;
            Groups = groups;
            HoveredObjects = hoveredObjects;
            IsCrossingSetup = isCrossingSetup;
        }

        public IReadOnlyList<int> Objects { get; }
        public IReadOnlyList<int> Groups { get; }
        // Same-spot offers can include targets outside the pointer's own hit area.
        public IReadOnlyList<int> HoveredObjects { get; }
        public bool IsCrossingSetup { get; }
    }

    // What the pointer picks among the marked objects and complexes on screen.
    public static class WorldPick {
        // 12 px = half a 24 px marker; closer markers overlap crosses and cannot be aimed apart.
        public const double SameSpot = MarkerShapes.MarkerSize / 2;

        // Shown "+" markers beat frame/ribbon areas; gathers all shown markers within SameSpot by screen distance.
        public static IReadOnlyList<int> Resolve(double x, double y, IReadOnlyList<PickTarget> targets) {
            if (targets == null || targets.Count == 0) return Array.Empty<int>();
            double Distance(int i) {
                var dx = targets[i].X - x;
                var dy = targets[i].Y - y;
                return dx * dx + dy * dy;
            }
            // Loops, not queries: the hover runs this every frame over every candidate.
            int Nearest(bool markers) {
                var nearest = -1;
                for (var i = 0; i < targets.Count; i++) {
                    var hit = markers ? OnMarker(targets[i], x, y) : targets[i].Area;
                    if (!hit) continue;
                    if (nearest < 0 || Distance(i).CompareTo(Distance(nearest)) < 0) nearest = i;
                }
                return nearest;
            }
            int ByDistance(int a, int b) {
                var order = Distance(a).CompareTo(Distance(b));
                return order != 0 ? order : a.CompareTo(b);
            }
            var winner = Nearest(markers: true);
            if (winner < 0) winner = Nearest(markers: false);
            if (winner < 0) return Array.Empty<int>();
            var spot = MarkersOnSameSpot(targets, winner);
            spot.Sort(ByDistance);
            var result = new int[spot.Count + 1];
            result[0] = winner;
            spot.CopyTo(result, 1);
            return result;
        }

        // Complex-aware pick: groups replace non-Own members; picked groups expand to ChoiceRoot then listed members.
        public static WorldPickResult Resolve(double x, double y, IReadOnlyList<PickTarget> targets, IReadOnlyList<PickGroup> groups) {
            targets = targets ?? Array.Empty<PickTarget>();
            groups = groups ?? Array.Empty<PickGroup>();
            var hidden = HiddenMembers(groups);
            // Encode groups as negative indices (-1 - g) in the shared candidate list.
            var entries = new List<int>();
            var shown = new List<PickTarget>();
            for (var i = 0; i < targets.Count; i++) {
                if (hidden.Contains(i)) continue;
                entries.Add(i);
                shown.Add(targets[i]);
            }
            for (var g = 0; g < groups.Count; g++) {
                entries.Add(GroupEntry(g));
                shown.Add(groups[g].Target);
            }
            var hits = Resolve(x, y, shown)
                .Select(index => entries[index])
                .ToArray();
            var picked = hits
                .Where(IsGroupEntry)
                .Select(GroupIndex)
                .ToArray();
            var objects = ListedObjects(hits, picked, groups, targets.Count);
            var hovered = objects
                .Where(i => !hidden.Contains(i) && (targets[i].Area || OnMarker(targets[i], x, y)))
                .ToArray();
            var onlyGroup = picked.Length == 1 ? groups[picked[0]] : null;
            var onlyCrossingSetupPicked = onlyGroup?.Kind == ComplexKind.GradeCrossingSetup;
            var isCrossingSetup = onlyCrossingSetupPicked && objects.Count > 0 && objects.All(i => Listed(onlyGroup, i));
            return new WorldPickResult(objects, picked, hovered, isCrossingSetup);
        }

        static bool OnMarker(PickTarget target, double x, double y) =>
            target.Marked && Math.Abs(target.X - x) <= SameSpot && Math.Abs(target.Y - y) <= SameSpot;

        // The other shown markers closer than SameSpot to a marked winner, in index order.
        static List<int> MarkersOnSameSpot(IReadOnlyList<PickTarget> targets, int winner) {
            var spot = new List<int>();
            if (!targets[winner].Marked) return spot;
            for (var i = 0; i < targets.Count; i++) {
                if (i == winner || !targets[i].Marked) continue;
                var dx = targets[i].X - targets[winner].X;
                var dy = targets[i].Y - targets[winner].Y;
                if (dx * dx + dy * dy < SameSpot * SameSpot) spot.Add(i);
            }
            return spot;
        }

        // Members that a complex's own marker does not show stay hidden behind the complex.
        static HashSet<int> HiddenMembers(IReadOnlyList<PickGroup> groups) {
            var hidden = new HashSet<int>();
            foreach (var group in groups) {
                foreach (var member in group.Objects) {
                    if (!group.Own.Contains(member)) hidden.Add(member);
                }
            }
            return hidden;
        }

        // Objects in hit order: a hit object once, a picked complex as its choice root and then its members.
        static List<int> ListedObjects(int[] hits, int[] picked, IReadOnlyList<PickGroup> groups, int targetCount) {
            var objects = new List<int>();
            void AddOnce(int index) {
                if (index >= 0 && index < targetCount && !objects.Contains(index)) objects.Add(index);
            }
            foreach (var entry in hits) {
                if (!IsGroupEntry(entry)) {
                    // Skip own-marker members already listed through a picked complex.
                    var listedByPick = picked.Any(g => Listed(groups[g], entry));
                    if (!listedByPick) AddOnce(entry);
                    continue;
                }
                var group = groups[GroupIndex(entry)];
                AddOnce(group.ChoiceRoot);
                foreach (var member in group.Objects) AddOnce(member);
            }
            return objects;
        }

        static bool Listed(PickGroup group, int member) => member == group.ChoiceRoot || group.Objects.Contains(member);

        static int GroupEntry(int group) => -1 - group;

        static bool IsGroupEntry(int entry) => entry < 0;

        static int GroupIndex(int entry) => -1 - entry;
    }
}
