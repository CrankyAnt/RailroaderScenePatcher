// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // Ordered by naming trust; spatial point precedence uses PositionOrder.
    public enum PlaceSourceKind { MapDataArea, MapDataPassengerStop, StationMapIcon, SceneFolder, RoadsFolder, MapLabel, LocBoard }

    // A name the world gives a place, with the map position it stands at when known.
    public sealed class PlaceSource {
        public PlaceSource(PlaceSourceKind kind, string name, double[] at = null) {
            Kind = kind;
            Name = name;
            At = at;
        }

        public PlaceSourceKind Kind { get; }
        public string Name { get; }
        public double[] At { get; }
    }

    // Merges place aliases across different trust tiers when one token set contains the other (never within one tier,
    // e.g., Alarka vs Alarka Jct). Callers pass map positions in the unpatched state for movable sources so edits never
    // shift place origins.
    public sealed class ScenePlaces {
        // Beyond 500 m from its placement in the unpatched state, an object uses its current nearest place.
        public const double Moved = 500;
        // Ignore path place names >3000 m from that place (e.g., Whittier Haywood Road Bridge at Nantahala).
        public const double NameReach = 3000;
        // Within 1500 m, the most specific path place name wins over other path names.
        public const double Close = 1500;

        public static readonly IReadOnlyList<PlaceSourceKind> PositionOrder = Array.AsReadOnly(new[] {
            PlaceSourceKind.MapLabel, PlaceSourceKind.MapDataArea, PlaceSourceKind.MapDataPassengerStop, PlaceSourceKind.LocBoard,
            PlaceSourceKind.StationMapIcon, PlaceSourceKind.SceneFolder, PlaceSourceKind.RoadsFolder });

        const string Scenery = "World/Large Scenery/";
        const string Roads = "World/Roads ";
        const string MapLabels = "World/Map Labels/";
        const string StationIcons = "World/Map Labels/Station Icons/";
        static readonly Regex Word = new Regex(@"[A-Za-z0-9]+");
        static readonly Regex NameWord = new Regex(@"[A-Za-z0-9]+(?:['’][A-Za-z0-9]+)*");
        static readonly Regex StationSuffix = new Regex(@"\s+(Station(\s+Icon)?|Depot)\s*\z", RegexOptions.IgnoreCase);
        static readonly Regex Whitespace = new Regex(@"\s+");

        readonly List<ScenePlace> places = new List<ScenePlace>();

        public IReadOnlyList<ScenePlace> All => places;

        // MapDataArea and MapDataPassengerStop share tier 0 as one naming source.
        public static int NameTier(PlaceSourceKind kind) => kind <= PlaceSourceKind.MapDataPassengerStop ? 0 : (int)kind - 1;

        // Strip apostrophes so "Barker's" and "Barkers" normalize to the same token.
        public static string[] Tokens(string text) {
            if (text == null) return new string[0];
            return Word.Matches(WithoutApostrophes(text))
                .Cast<Match>()
                .Select(match => match.Value.ToLowerInvariant())
                .ToArray();
        }

        public static ScenePlaces From(IEnumerable<PlaceSource> sources) {
            var found = new ScenePlaces();
            foreach (var source in NamedSources(sources)) found.Add(source);
            foreach (var place in found.places) place.Settle();
            return found;
        }

        public static bool IsMoved(double[] at, double[] placedAt) => Finite(at) && Finite(placedAt) && Between(at, placedAt) > Moved;

        // A folder that is itself a listed object (tops) is a structure, not a place.
        public static IEnumerable<PlaceSource> SourcesOf(string path, double[] at, ISet<string> tops = null) {
            var source = SourceOf(path, at, tops);
            if (source != null) yield return source;
        }

        public ScenePlace Named(string text) => Match(Tokens(text), out _, out _);

        // The name with the place name it holds replaced by the place's own name, or with the place's name before it.
        public string NameAt(string name, ScenePlace place) {
            if (place == null) return name;
            var words = NameWord.Matches(name).Cast<Match>().ToArray();
            var tokens = words.Select(word => WithoutApostrophes(word.Value).ToLowerInvariant()).ToArray();
            if (Match(tokens, out var at, out var length) == null) return $"{place.Name} {name}";
            var first = words[at];
            var last = words[at + length - 1];
            return name.Substring(0, first.Index) + place.Name + name.Substring(last.Index + last.Length);
        }

        public double Distance(ScenePlace place, double[] at) {
            if (place == null || !Finite(at) || place.Points.Count == 0) return Double.PositiveInfinity;
            return place.Points.Min(point => Between(point, at));
        }

        public ScenePlace Nearest(double[] at) {
            if (!Finite(at)) return null;
            ScenePlace best = null;
            var distance = Double.PositiveInfinity;
            foreach (var place in places) {
                var d = Distance(place, at);
                if (d < distance) {
                    distance = d;
                    best = place;
                }
            }
            return best;
        }

        // Returns places named along path from most specific (object name) upward.
        public IReadOnlyList<ScenePlace> NamedInPath(string path) {
            var found = new List<ScenePlace>();
            if (path == null) return found;
            var segments = path.Split('/');
            for (var i = segments.Length - 1; i >= 0; i--) {
                var place = Named(segments[i]);
                if (place != null && !found.Contains(place)) found.Add(place);
            }
            return found;
        }

        public ScenePlace Of(string path, double[] at, double[] placedAt = null) {
            if (IsMoved(at, placedAt) && Nearest(at) is ScenePlace now) return now;
            // Mod objects sit beside their source in hierarchy, so ignore source place names in their path.
            var named = ModObjects.Within(path) ? new List<ScenePlace>() : NamedInPath(path);
            if (named.Count != 0 && (!Finite(at) || named[0].Points.Count == 0)) return named[0];
            var close = named.FirstOrDefault(place => Distance(place, at) <= Close);
            var near = close ?? named
                .Where(place => Distance(place, at) <= NameReach)
                .OrderBy(place => Distance(place, at))
                .FirstOrDefault();
            return near ?? Nearest(at) ?? named.FirstOrDefault();
        }

        internal static double[] Middle(IReadOnlyCollection<double[]> points) =>
            new[] { Median(points.Select(p => p[0])), Median(points.Select(p => p[1])) };

        // One source per kind and name, in naming trust order.
        static NamedSource[] NamedSources(IEnumerable<PlaceSource> sources) =>
            (sources ?? Enumerable.Empty<PlaceSource>())
                .Where(source => source != null && Tokens(source.Name).Length != 0)
                .GroupBy(source => new { source.Kind, Key = String.Join(" ", Tokens(source.Name)) })
                .Select(same => new NamedSource(same.Key.Kind, same))
                .OrderBy(source => NameTier(source.Kind))
                .ThenBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(source => source.Kind)
                .ToArray();

        void Add(NamedSource source) {
            var words = Tokens(source.Name);
            var place = places.FirstOrDefault(p => p.IsNamed(words)) ?? Holder(words, source.Kind);
            if (place == null) {
                place = new ScenePlace(source.Name, source.Kind);
                places.Add(place);
            }
            place.AddName(source.Name, words);
            // Loc: boards sit at both ends of a place, so keep every point instead of collapsing to a median.
            if (source.Kind == PlaceSourceKind.LocBoard) place.Add(source.Kind, source.Points);
            else if (source.Points.Length != 0) place.Add(source.Kind, new[] { Middle(source.Points) });
            if (NameTier(source.Kind) == 0) place.AddMapData(source.Points);
        }

        // Merge into a higher-trust place only when the token-subset match is unambiguous.
        ScenePlace Holder(string[] words, PlaceSourceKind kind) {
            var candidates = places
                .Where(place => NameTier(place.From) < NameTier(kind))
                .Select(place => (Place: place, Shared: SharedLength(words, place.Tokens[0])))
                .Where(candidate => candidate.Shared != 0)
                .OrderByDescending(candidate => candidate.Shared)
                .Take(2)
                .ToArray();
            if (candidates.Length == 0) return null;
            var ambiguous = candidates.Length == 2 && candidates[0].Shared == candidates[1].Shared;
            return ambiguous ? null : candidates[0].Place;
        }

        // The length of the shorter name where one name holds all words of the other, or 0.
        static int SharedLength(string[] words, string[] name) {
            if (Contains(words, name)) return name.Length;
            return Contains(name, words) ? words.Length : 0;
        }

        static bool Contains(string[] all, string[] some) => some.Length != 0 && some.All(all.Contains);

        // The place whose name is the longest run of the words, with where that run starts and its length.
        ScenePlace Match(string[] words, out int at, out int length) {
            ScenePlace best = null;
            at = -1;
            length = 0;
            foreach (var place in places) {
                foreach (var name in place.Tokens) {
                    if (name.Length <= length || name.Length > words.Length) continue;
                    var found = IndexOf(words, name);
                    if (found < 0) continue;
                    best = place;
                    at = found;
                    length = name.Length;
                }
            }
            return best;
        }

        static int IndexOf(string[] words, string[] name) {
            for (var i = 0; i + name.Length <= words.Length; i++) {
                var k = 0;
                while (k < name.Length && words[i + k] == name[k]) k++;
                if (k == name.Length) return i;
            }
            return -1;
        }

        static PlaceSource SourceOf(string path, double[] at, ISet<string> tops) {
            // Ignore mod-duplicated station icons and location signs.
            if (path == null || ModObjects.Within(path)) return null;
            var name = HierarchyPaths.Last(path);
            if (name.StartsWith(SceneClassification.LocPrefix, StringComparison.Ordinal)) {
                var place = name.Substring(SceneClassification.LocPrefix.Length).Trim();
                return new PlaceSource(PlaceSourceKind.LocBoard, place, at);
            }
            if (path.StartsWith(StationIcons, StringComparison.Ordinal)) {
                var isIcon = path.IndexOf('/', StationIcons.Length) < 0;
                return isIcon ? new PlaceSource(PlaceSourceKind.StationMapIcon, StationSuffix.Replace(name, ""), at) : null;
            }
            if (path.StartsWith(MapLabels, StringComparison.Ordinal)) {
                var holdsStationIcons = (path + "/").StartsWith(StationIcons, StringComparison.Ordinal);
                return holdsStationIcons ? null : new PlaceSource(PlaceSourceKind.MapLabel, First(path, MapLabels.Length), at);
            }
            if (path.StartsWith(Scenery, StringComparison.Ordinal)) {
                var folder = First(path, Scenery.Length);
                var below = path.Length > Scenery.Length + folder.Length;
                var isStructure = tops?.Contains(Scenery + folder) == true;
                return below && !isStructure ? new PlaceSource(PlaceSourceKind.SceneFolder, folder, at) : null;
            }
            if (!path.StartsWith(Roads, StringComparison.Ordinal)) return null;
            return new PlaceSource(PlaceSourceKind.RoadsFolder, First(path, Roads.Length), at);
        }

        // The path segment that starts at from.
        static string First(string path, int from) {
            var slash = path.IndexOf('/', from);
            return slash < 0 ? path.Substring(from) : path.Substring(from, slash - from);
        }

        static string WithoutApostrophes(string text) => text.Replace("'", "").Replace("’", "");

        static bool Finite(double[] at) => at != null && at.Length >= 2 && Finite(at[0]) && Finite(at[1]);

        static bool Finite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);

        static double Between(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));

        static double Median(IEnumerable<double> values) {
            var sorted = values.OrderBy(v => v).ToArray();
            var middle = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        }

        // The sources of one kind that give one name: the name as first written, and their finite points.
        sealed class NamedSource {
            internal readonly PlaceSourceKind Kind;
            internal readonly string Name;
            internal readonly double[][] Points;

            internal NamedSource(PlaceSourceKind kind, IEnumerable<PlaceSource> same) {
                Kind = kind;
                Name = Whitespace.Replace(same.First().Name, " ").Trim();
                Points = same.Where(source => Finite(source.At)).Select(source => source.At).ToArray();
            }
        }
    }
}
