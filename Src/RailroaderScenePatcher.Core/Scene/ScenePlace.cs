// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // One place with every name its sources give it and the points it stands at.
    public sealed class ScenePlace {
        readonly List<string> names = new List<string>();
        // The words of each name, the first being those of the place's own name.
        readonly List<string[]> tokens = new List<string[]>();
        readonly Dictionary<PlaceSourceKind, List<double[]>> byKind = new Dictionary<PlaceSourceKind, List<double[]>>();
        readonly List<double[]> mapData = new List<double[]>();
        List<double[]> points = new List<double[]>();

        internal ScenePlace(string name, PlaceSourceKind from) {
            Name = name;
            From = from;
        }

        public string Name { get; }
        public PlaceSourceKind From { get; }
        public IReadOnlyList<string> Names => names;
        public IReadOnlyList<double[]> Points => points;
        public PlaceSourceKind? PointsFrom { get; private set; }
        public double[] MapDataPoint { get; private set; }

        internal IReadOnlyList<string[]> Tokens => tokens;

        internal bool IsNamed(string[] words) => tokens.Any(name => name.SequenceEqual(words));

        internal void AddName(string name, string[] words) {
            if (IsNamed(words)) return;
            tokens.Add(words);
            names.Add(name);
        }

        internal void Add(PlaceSourceKind kind, IEnumerable<double[]> at) {
            if (!byKind.TryGetValue(kind, out var list)) {
                list = new List<double[]>();
                byKind[kind] = list;
            }
            list.AddRange(at);
        }

        internal void AddMapData(IEnumerable<double[]> at) => mapData.AddRange(at);

        // Takes the points of the most precise kind that has any, once every source is added.
        internal void Settle() {
            var kind = ScenePlaces.PositionOrder
                .Where(k => byKind.TryGetValue(k, out var list) && list.Count != 0)
                .Cast<PlaceSourceKind?>()
                .FirstOrDefault();
            PointsFrom = kind;
            points = kind == null ? new List<double[]>() : byKind[kind.Value];
            MapDataPoint = mapData.Count == 0 ? null : ScenePlaces.Middle(mapData);
        }
    }
}
