// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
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
}
