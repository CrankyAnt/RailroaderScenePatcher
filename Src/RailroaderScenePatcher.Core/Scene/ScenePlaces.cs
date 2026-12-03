// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // Ordered by naming trust; spatial point precedence uses PositionOrder.
    public enum PlaceSourceKind { MapDataArea, MapDataPassengerStop, StationMapIcon, SceneFolder, RoadsFolder, MapLabel, LocBoard }

    public sealed class PlaceSource {
        public PlaceSource(PlaceSourceKind kind, string name, double[] at = null) { Kind = kind; Name = name; At = at; }
        public PlaceSourceKind Kind { get; }
        public string Name { get; }
        public double[] At { get; }
    }

    public sealed class ScenePlace {
        internal ScenePlace(string name, PlaceSourceKind from) { Name = name; From = from; }
        public string Name { get; }
        public PlaceSourceKind From { get; }
        public IReadOnlyList<string> Names => names;
        public IReadOnlyList<double[]> Points => points;
        public PlaceSourceKind? PointsFrom { get; private set; }
        public double[] MapDataPoint { get; private set; }
        internal readonly List<string> names = new List<string>();
        List<double[]> points = new List<double[]>();
        internal readonly List<string[]> tokens = new List<string[]>();
        readonly Dictionary<PlaceSourceKind, List<double[]>> byKind = new Dictionary<PlaceSourceKind, List<double[]>>();
        readonly List<double[]> mapData = new List<double[]>();
        internal void Add(PlaceSourceKind kind, IEnumerable<double[]> at) {
            if (!byKind.TryGetValue(kind, out var list)) byKind[kind] = list = new List<double[]>();
            list.AddRange(at);
        }
        internal void AddMapData(IEnumerable<double[]> at) => mapData.AddRange(at);
        internal void Settle() {
            var kind = ScenePlaces.PositionOrder.Where(k => byKind.TryGetValue(k, out var list) && list.Count != 0).Cast<PlaceSourceKind?>().FirstOrDefault();
            PointsFrom = kind;
            points = kind == null ? new List<double[]>() : byKind[kind.Value];
            MapDataPoint = mapData.Count == 0 ? null : ScenePlaces.Middle(mapData);
        }
    }

    // Merges place aliases across different trust tiers when one token set contains the other (never within one tier, e.g., Alarka vs Alarka Jct).
    // Callers pass authored map positions for movable sources so edits never shift place origins.
    public sealed class ScenePlaces {
        // Beyond 500 m from authored placement, an object uses its current nearest place.
        public const double Moved = 500;
        public static readonly IReadOnlyList<PlaceSourceKind> PositionOrder = Array.AsReadOnly(new[] {
            PlaceSourceKind.MapLabel, PlaceSourceKind.MapDataArea, PlaceSourceKind.MapDataPassengerStop, PlaceSourceKind.LocBoard,
            PlaceSourceKind.StationMapIcon, PlaceSourceKind.SceneFolder, PlaceSourceKind.RoadsFolder });
        // MapDataArea and MapDataPassengerStop share tier 0 as one naming source.
        public static int NameTier(PlaceSourceKind kind) => kind <= PlaceSourceKind.MapDataPassengerStop ? 0 : (int)kind - 1;
        // Ignore path place names >3000 m from that place (e.g., Whittier Haywood Road Bridge at Nantahala).
        public const double NameReach = 3000;
        // Within 1500 m, the most specific path place name wins over other path names.
        public const double Close = 1500;
        const string Scenery = "World/Large Scenery/", Roads = "World/Roads ", MapLabels = "World/Map Labels/", StationIcons = "World/Map Labels/Station Icons/";
        static readonly Regex Word = new Regex(@"[A-Za-z0-9]+"), StationSuffix = new Regex(@"\s+(Station(\s+Icon)?|Depot)\s*\z", RegexOptions.IgnoreCase), Whitespace = new Regex(@"\s+");
        static readonly Regex NameWord = new Regex(@"[A-Za-z0-9]+(?:['’][A-Za-z0-9]+)*");
        readonly List<ScenePlace> places = new List<ScenePlace>();
        public IReadOnlyList<ScenePlace> All => places;

        // Strip apostrophes so "Barker's" and "Barkers" normalize to the same token.
        public static string[] Tokens(string text) =>
            text == null ? new string[0] : Word.Matches(text.Replace("'", "").Replace("’", "")).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).ToArray();
        static bool Finite(double[] at) => at != null && at.Length >= 2 && !Double.IsNaN(at[0]) && !Double.IsNaN(at[1]) && !Double.IsInfinity(at[0]) && !Double.IsInfinity(at[1]);

        public static ScenePlaces From(IEnumerable<PlaceSource> sources) {
            var found = new ScenePlaces();
            var named = (sources ?? Enumerable.Empty<PlaceSource>()).Where(s => s != null && Tokens(s.Name).Length != 0)
                .GroupBy(s => new { s.Kind, Key = String.Join(" ", Tokens(s.Name)) })
                .Select(g => new { g.Key.Kind, Name = Whitespace.Replace(g.First().Name, " ").Trim(), Points = g.Where(s => Finite(s.At)).Select(s => s.At).ToArray() })
                .OrderBy(g => NameTier(g.Kind)).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Kind).ToArray();
            foreach (var source in named) {
                var tokens = Tokens(source.Name);
                var place = found.places.FirstOrDefault(p => p.tokens.Any(t => t.SequenceEqual(tokens))) ?? found.Holder(tokens, source.Kind);
                if (place == null) found.places.Add(place = new ScenePlace(source.Name, source.Kind));
                if (!place.tokens.Any(t => t.SequenceEqual(tokens))) { place.tokens.Add(tokens); place.names.Add(source.Name); }
                // Loc: boards sit at both ends of a place, so keep every point instead of collapsing to a median.
                if (source.Kind == PlaceSourceKind.LocBoard) place.Add(source.Kind, source.Points);
                else if (source.Points.Length != 0) place.Add(source.Kind, new[] { Middle(source.Points) });
                if (NameTier(source.Kind) == 0) place.AddMapData(source.Points);
            }
            foreach (var place in found.places) place.Settle();
            return found;
        }
        // Merge into a higher-trust place only when the token-subset match is unambiguous.
        ScenePlace Holder(string[] tokens, PlaceSourceKind kind) {
            var candidates = places.Where(p => NameTier(p.From) < NameTier(kind)).Select(p => new { Place = p, Shared = Contains(tokens, p.tokens[0]) ? p.tokens[0].Length : Contains(p.tokens[0], tokens) ? tokens.Length : 0 })
                .Where(c => c.Shared != 0).OrderByDescending(c => c.Shared).Take(2).ToArray();
            return candidates.Length == 0 || (candidates.Length == 2 && candidates[0].Shared == candidates[1].Shared) ? null : candidates[0].Place;
        }
        static bool Contains(string[] all, string[] some) => some.Length != 0 && some.All(all.Contains);
        internal static double[] Middle(IReadOnlyCollection<double[]> points) => new[] { Median(points.Select(p => p[0])), Median(points.Select(p => p[1])) };
        static double Median(IEnumerable<double> values) {
            var s = values.OrderBy(v => v).ToArray();
            return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
        }

        public ScenePlace Named(string text) => Match(Tokens(text), out _, out _);
        ScenePlace Match(string[] words, out int at, out int length) {
            ScenePlace best = null; at = -1; length = 0;
            foreach (var place in places)
                foreach (var name in place.tokens) {
                    if (name.Length <= length || name.Length > words.Length) continue;
                    for (var i = 0; i + name.Length <= words.Length; i++) {
                        var k = 0;
                        while (k < name.Length && words[i + k] == name[k]) k++;
                        if (k == name.Length) { best = place; at = i; length = name.Length; break; }
                    }
                }
            return best;
        }
        public string StripPlaces(string name) {
            if (String.IsNullOrEmpty(name)) return name;
            for (var guard = 0; guard < 4; guard++) {
                // Match tokens without apostrophes so indices align with the stripped string.
                var plain = name.Replace("'", "").Replace("’", "");
                var words = Word.Matches(plain).Cast<Match>().ToArray();
                if (Match(words.Select(m => m.Value.ToLowerInvariant()).ToArray(), out var at, out var length) == null) return name;
                name = (plain.Substring(0, words[at].Index) + plain.Substring(words[at + length - 1].Index + words[at + length - 1].Length)).Trim();
            }
            return name;
        }

        public string NameAt(string name, ScenePlace place) {
            if (place == null) return name;
            var words = NameWord.Matches(name).Cast<Match>().ToArray();
            var tokens = words.Select(w => w.Value.Replace("'", "").Replace("’", "").ToLowerInvariant()).ToArray();
            if (Match(tokens, out var at, out var length) == null)
                return place.Name + " " + name;
            var first = words[at];
            var last = words[at + length - 1];
            return name.Substring(0, first.Index) + place.Name + name.Substring(last.Index + last.Length);
        }

        static double Between(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
        public double Distance(ScenePlace place, double[] at) =>
            place == null || !Finite(at) || place.Points.Count == 0 ? Double.PositiveInfinity : place.Points.Min(p => Between(p, at));
        public static bool IsMoved(double[] at, double[] placedAt) => Finite(at) && Finite(placedAt) && Between(at, placedAt) > Moved;
        public ScenePlace Nearest(double[] at) {
            if (!Finite(at)) return null;
            ScenePlace best = null; var distance = Double.PositiveInfinity;
            foreach (var place in places) { var d = Distance(place, at); if (d < distance) { distance = d; best = place; } }
            return best;
        }
        // Returns places named along path from most specific (object name) upward.
        public IReadOnlyList<ScenePlace> NamedInPath(string path) {
            var found = new List<ScenePlace>();
            if (path == null) return found;
            var segments = path.Split('/');
            for (var i = segments.Length - 1; i >= 0; i--) { var place = Named(segments[i]); if (place != null && !found.Contains(place)) found.Add(place); }
            return found;
        }
        public ScenePlace Of(string path, double[] at, double[] placedAt = null) {
            if (IsMoved(at, placedAt) && Nearest(at) is ScenePlace now) return now;
            // Mod objects sit beside their source in hierarchy, so ignore source place names in their path.
            var named = ModObjects.Within(path) ? new List<ScenePlace>() : NamedInPath(path);
            if (named.Count != 0 && (!Finite(at) || named[0].Points.Count == 0)) return named[0];
            var near = named.FirstOrDefault(p => Distance(p, at) <= Close) ?? named.Where(p => Distance(p, at) <= NameReach).OrderBy(p => Distance(p, at)).FirstOrDefault();
            return near ?? Nearest(at) ?? named.FirstOrDefault();
        }

        public static IEnumerable<PlaceSource> SourcesOf(string path, double[] at) {
            // Ignore mod-duplicated station icons and location signs.
            if (path == null || ModObjects.Within(path)) yield break;
            var name = path.Substring(path.LastIndexOf('/') + 1);
            if (name.StartsWith(SceneClassification.LocPrefix, StringComparison.Ordinal)) { yield return new PlaceSource(PlaceSourceKind.LocBoard, name.Substring(SceneClassification.LocPrefix.Length).Trim(), at); yield break; }
            if (path.StartsWith(StationIcons, StringComparison.Ordinal)) {
                if (path.IndexOf('/', StationIcons.Length) < 0) yield return new PlaceSource(PlaceSourceKind.StationMapIcon, StationSuffix.Replace(name, ""), at);
            } else if (path.StartsWith(MapLabels, StringComparison.Ordinal)) { if (!(path + "/").StartsWith(StationIcons, StringComparison.Ordinal)) yield return new PlaceSource(PlaceSourceKind.MapLabel, First(path, MapLabels.Length), at); }
            else if (path.StartsWith(Scenery, StringComparison.Ordinal)) {
                var folder = First(path, Scenery.Length);
                if (path.Length > Scenery.Length + folder.Length && !SceneClassification.NamesStructure(folder)) yield return new PlaceSource(PlaceSourceKind.SceneFolder, folder, at);
            } else if (path.StartsWith(Roads, StringComparison.Ordinal)) yield return new PlaceSource(PlaceSourceKind.RoadsFolder, First(path, Roads.Length), at);
        }
        static string First(string path, int from) { var slash = path.IndexOf('/', from); return slash < 0 ? path.Substring(from) : path.Substring(from, slash - from); }
    }
}
