// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // One candidate of a world choice as the pointer meets it: the centre of its "+" marker on screen, whether that
    // marker is shown, and whether the pointer is inside its frame or on its track ribbon.
    public readonly struct PickTarget {
        public PickTarget(double x, double y, bool marked, bool area) { X = x; Y = y; Marked = marked; Area = area; }
        public double X { get; }
        public double Y { get; }
        public bool Marked { get; }
        public bool Area { get; }
    }
    // A complex that shows as one square marker, as the pointer meets it: where that marker stands and
    // whether the pointer is inside the group's frame, the objects the group holds, as indices into the targets, and
    // those of them that show their own marker and frame: a candidate and the inspected object.
    public sealed class PickGroup {
        public PickGroup(PickTarget target, IReadOnlyList<int> objects, IReadOnlyList<int> own = null, IReadOnlyList<int> unlisted = null, ComplexKind? kind = null, int choiceRoot = -1) {
            Target = target; Objects = objects ?? throw new ArgumentNullException(nameof(objects)); Own = own ?? Array.Empty<int>(); Unlisted = unlisted ?? Array.Empty<int>(); Kind = kind;
            ChoiceRoot = choiceRoot;
        }
        public ComplexKind? Kind { get; }
        public PickTarget Target { get; }
        public IReadOnlyList<int> Objects { get; }
        public IReadOnlyList<int> Own { get; }
        // The candidate that represents the whole complex, or -1 when the choice does not offer it.
        public int ChoiceRoot { get; }
        // Objects of the group that its choice list leaves out, such as the detection spans of a grade-crossing setup.
        // They still take no part on their own unless they show on their own.
        public IReadOnlyList<int> Unlisted { get; }
    }
    // What a click selects among objects and groups: the objects, the winner's first, and the groups it picked, as
    // indices into the groups. The frame of a picked group is the one the pointer marks.
    public sealed class WorldPickResult {
        internal WorldPickResult(IReadOnlyList<int> objects, IReadOnlyList<int> groups, IReadOnlyList<int> hoveredObjects, bool isCrossingSetup) {
            Objects = objects; Groups = groups; HoveredObjects = hoveredObjects; IsCrossingSetup = isCrossingSetup;
        }
        public IReadOnlyList<int> Objects { get; }
        public IReadOnlyList<int> Groups { get; }
        // An offer included because it shares a spot can still be outside the pointer's own hit area.
        public IReadOnlyList<int> HoveredObjects { get; }
        // A single grade-crossing setup was picked, and every offered object is listed by that setup.
        public bool IsCrossingSetup { get; }
    }

    public sealed class ChoiceListLayout {
        internal ChoiceListLayout(ScreenRect viewport, IReadOnlyList<ScreenRect> rows, double scroll, double maxScroll) {
            Viewport = viewport; Rows = rows; Scroll = scroll; MaxScroll = maxScroll;
        }
        public ScreenRect Viewport { get; }
        public IReadOnlyList<ScreenRect> Rows { get; }
        public double Scroll { get; }
        public double MaxScroll { get; }

        public ScreenRect VisibleRow(int index) {
            var row = Rows[index];
            var top = Math.Max(Viewport.Y, row.Y);
            var bottom = Math.Min(Viewport.Bottom, row.Bottom);
            return bottom <= top ? default : ScreenRect.FromEdges((float)row.X, (float)top, (float)row.Right, (float)bottom);
        }
    }

    // Which candidate a click selects, and so which one the pointer marks before the click. One rule for every world
    // choice: Select in world, a replacement object, segment or node, and the snap and follow picks.
    public static class WorldPick {
        // Two markers whose centres are closer than this on screen cannot be told apart by a click: half a marker.
        // The marker is 24 pixels and opaque, and its cross is 10 pixels wide. Closer than 12 pixels the front marker
        // hides more than half of the one behind it and the two crosses touch or overlap, so they read as one "+";
        // from 12 pixels on, each marker shows a half of its own that a click can aim at.
        public const double SameSpot = ObjectMarkingGeometry.MarkerSize / 2;
        static bool OnMarker(PickTarget target, double x, double y) => target.Marked &&
            Math.Abs(target.X - x) <= SameSpot && Math.Abs(target.Y - y) <= SameSpot;
        // The candidates a click at the pointer selects, as indices into targets: none, one, or the candidates of
        // one spot, the nearest first, from which the user chooses in a list.
        //
        // A click on a shown "+" selects the object of that "+": of the markers under the pointer, the one whose
        // centre is nearest. A click on no "+" but inside frames or on a ribbon selects, of those candidates, the one
        // whose "+" is nearest on screen. Distances are screen distances, not world distances. Whatever was selected,
        // every candidate whose shown marker stands on the same spot comes with it: the click cannot tell them apart.
        public static IReadOnlyList<int> Resolve(double x, double y, IReadOnlyList<PickTarget> targets) {
            if (targets == null || targets.Count == 0) return Array.Empty<int>();
            double Distance(int i) { double dx = targets[i].X - x, dy = targets[i].Y - y; return dx * dx + dy * dy; }
            // Loops, not queries: the hover runs this every frame over every candidate.
            var winner = -1;
            for (var pass = 0; pass < 2 && winner < 0; pass++)
                for (var i = 0; i < targets.Count; i++)
                    if (pass == 0 ? OnMarker(targets[i], x, y) : targets[i].Area)
                        if (winner < 0 || Distance(i).CompareTo(Distance(winner)) < 0) winner = i;
            if (winner < 0) return Array.Empty<int>();
            var spot = new List<int>();
            if (targets[winner].Marked)
                for (var i = 0; i < targets.Count; i++) {
                    if (i == winner || !targets[i].Marked) continue;
                    double dx = targets[i].X - targets[winner].X, dy = targets[i].Y - targets[winner].Y;
                    if (dx * dx + dy * dy < SameSpot * SameSpot) spot.Add(i);
                }
            spot.Sort((a, b) => { var order = Distance(a).CompareTo(Distance(b)); return order != 0 ? order : a.CompareTo(b); });
            var result = new int[spot.Count + 1];
            result[0] = winner;
            spot.CopyTo(result, 1);
            return result;
        }
        // The click rule with complexes that show as one. A group's square marker and frame take part as
        // those of one object, in place of its objects other than those that show on their own. Where the rule picks
        // the group, its root comes first, followed by its listed objects in their order; objects and groups that
        // share the winner's spot come with it, and an object is listed once. Without groups this is the rule of one object each.
        public static WorldPickResult Resolve(double x, double y, IReadOnlyList<PickTarget> targets, IReadOnlyList<PickGroup> groups) {
            targets = targets ?? Array.Empty<PickTarget>(); groups = groups ?? Array.Empty<PickGroup>();
            var hidden = new HashSet<int>();
            foreach (var group in groups) foreach (var member in group.Objects) if (!group.Own.Contains(member)) hidden.Add(member);
            // What takes part: the objects that show on their own, then the groups; a group is a negative entry.
            var entries = new List<int>(); var shown = new List<PickTarget>();
            for (var i = 0; i < targets.Count; i++) if (!hidden.Contains(i)) { entries.Add(i); shown.Add(targets[i]); }
            for (var g = 0; g < groups.Count; g++) { entries.Add(-1 - g); shown.Add(groups[g].Target); }
            var hits = Resolve(x, y, shown).Select(index => entries[index]).ToArray();
            var picked = hits.Where(entry => entry < 0).Select(entry => -1 - entry).ToArray();
            var objects = new List<int>();
            bool Listed(PickGroup group, int member) => !group.Unlisted.Contains(member) &&
                (member == group.ChoiceRoot || group.Objects.Contains(member));
            foreach (var entry in hits) {
                if (entry >= 0) {
                    // An overlapping member with its own marker gets its row with the rest of the complex.
                    if (!picked.Any(g => Listed(groups[g], entry)) && !objects.Contains(entry)) objects.Add(entry);
                    continue;
                }
                var group = groups[-1 - entry];
                var root = group.ChoiceRoot;
                if (root >= 0 && root < targets.Count && !group.Unlisted.Contains(root) && !objects.Contains(root)) objects.Add(root);
                foreach (var member in group.Objects) if (member >= 0 && member < targets.Count && !group.Unlisted.Contains(member) && !objects.Contains(member)) objects.Add(member);
            }
            var hovered = objects.Where(i => !hidden.Contains(i) && (targets[i].Area || OnMarker(targets[i], x, y))).ToArray();
            var onlyGroup = picked.Length == 1 ? groups[picked[0]] : null;
            var isCrossingSetup = onlyGroup?.Kind == ComplexKind.GradeCrossingSetup && objects.Count > 0 &&
                objects.All(i => Listed(onlyGroup, i));
            return new WorldPickResult(objects, picked, hovered, isCrossingSetup);
        }
        // Use the space that can show the most of the list, with the click as the anchor when several areas fit.
        public static ScreenRect ChoiceListArea(double x, double y, double width, IReadOnlyList<double> heights,
            IEnumerable<ScreenRect> available) {
            var total = ListHeight(heights);
            return available.Select(area => new { Area = area, View = ListViewport(x, y, width, total, area) })
                .OrderByDescending(item => item.View.Width * item.View.Height)
                .ThenBy(item => Math.Max(0, Math.Max(item.View.X - x, x - item.View.Right)) +
                    Math.Max(0, Math.Max(item.View.Y - y, y - item.View.Bottom)))
                .ThenByDescending(item => item.View.X)
                .Select(item => item.Area).FirstOrDefault();
        }

        static double ListHeight(IReadOnlyList<double> heights) =>
            heights.Sum() + ObjectMarkingGeometry.LabelStack * Math.Max(0, heights.Count - 1);

        static ScreenRect ListViewport(double x, double y, double width, double height, ScreenRect area) {
            const double gap = 16;
            width = Math.Min(width, area.Width);
            height = Math.Min(height, area.Height);
            var left = x + gap + width <= area.Right ? x + gap : x - gap - width;
            left = Math.Max(area.X, Math.Min(left, area.Right - width));
            var top = Math.Max(area.Y, Math.Min(y, area.Bottom - height));
            return ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
        }

        // A bounded viewport beside the click. Row coordinates move with scroll, but only their visible parts take clicks.
        public static ChoiceListLayout ListBeside(double x, double y, double width, IReadOnlyList<double> heights,
            ScreenRect area, double scroll = 0) {
            var total = ListHeight(heights);
            var viewport = ListViewport(x, y, width, total, area);
            var maxScroll = Math.Max(0, total - viewport.Height);
            scroll = Math.Max(0, Math.Min(scroll, maxScroll));
            var top = viewport.Y - scroll;
            var rows = new List<ScreenRect>();
            foreach (var height in heights) {
                rows.Add(ScreenRect.FromEdges((float)viewport.X, (float)top, (float)viewport.Right, (float)(top + height)));
                top += height + ObjectMarkingGeometry.LabelStack;
            }
            return new ChoiceListLayout(viewport, rows, scroll, maxScroll);
        }
    }

    public sealed class WorldPickShield {
        readonly Action resolutionFailed;
        Action click;
        public bool Captured { get; private set; }
        public event Action ChoiceEnded;

        public WorldPickShield() { }
        internal WorldPickShield(Action resolutionFailed) { this.resolutionFailed = resolutionFailed; }

        public bool Press(Func<(bool Hit, Action Apply)> resolve) {
            if (Captured) return true;
            try {
                var result = resolve();
                click = result.Apply;
                return Captured = result.Hit;
            } catch {
                click = null;
                resolutionFailed?.Invoke();
                throw;
            }
        }

        public Action TakeClick() {
            var result = click;
            click = null;
            return result;
        }

        public void ReleasePointer() { Captured = false; }

        internal void EndChoice() {
            Captured = false;
            click = null;
            ChoiceEnded?.Invoke();
        }
    }
}
