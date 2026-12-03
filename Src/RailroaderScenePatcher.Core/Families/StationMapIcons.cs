// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Which scene objects are station map icons, and the texts of their family.
    public static class StationMapIconRules {
        public const string Family = "Station map icon", Component = "UI.Map.MapIcon", Structure = "station-map-icon-v1", RequiredVersion = "0.5.0";
        // The holder that holds the station map icons. Each icon in it is an entry of
        // the family, and the holder itself gets no row.
        public const string IconsPath = SceneObjectRules.WorldRoot + "/" + SceneObjectRules.MapLabels + "/" + SceneObjectRules.StationIcons;
        public const string Operations = "Move, rotate, enable, or disable this station map icon. Edit the station's track span, house, and station agent in the Map Editor.";
        public const string Dependency = "Map window: the map shows the icon at its position. Enabling the icon registers it with the map.";

        // The map draws a station map icon only on its own layer, which the world camera does not show. While a station
        // map icon is selected, and while a duplicated one is being placed, the world shows the map's icon instead:
        // centred on its place, WorldIconHeight pixels high. It is presentation only: it reads nothing but the place and
        // changes neither the icon's activity nor its registration with the map, so a switch of the game, such as
        // progression, stays as it is. A switched-off icon shows it too, so the modder can place it.
        public const double WorldIconHeight = 40;
        // Whether the world shows the map's icon for this object while it is selected or being placed: a station map icon.
        public static bool ShowsMapIcon(SceneObservation observation) => observation != null && observation.Family == Family;
        // Where the map's icon is drawn on screen, in top-left pixels: centred on its place, projected to clip coordinates,
        // WorldIconHeight high and aspect (the icon image's width over its height) times as wide. Null when the place lies
        // behind the camera or its projection is not finite.
        public static ScreenRect? WorldIcon(ClipPoint place, ScreenRect view, double aspect) {
            if (!(place.W > 0) || !PlacementMath.IsFinite(place.X) || !PlacementMath.IsFinite(place.Y) || !(aspect > 0) || !PlacementMath.IsFinite(aspect)) return null;
            double x = view.X + (place.X / place.W + 1) * view.Width / 2, y = view.Y + (1 - place.Y / place.W) * view.Height / 2;
            if (!PlacementMath.IsFinite(x) || !PlacementMath.IsFinite(y)) return null;
            double halfHeight = WorldIconHeight / 2, halfWidth = halfHeight * aspect;
            return ScreenRect.FromEdges((float)(x - halfWidth), (float)(y - halfHeight), (float)(x + halfWidth), (float)(y + halfHeight));
        }
    }

    // A station map icon as the capability reads it: its own placement and activity in map coordinates, the object it
    // stands in, whether it is active with its parents, and whether the map has it registered. Registered is null while
    // the game has no map to register it with.
    public sealed class MapIconObservation {
        public MapIconObservation(ObjectState root, bool activeInHierarchy, object parent, bool? registered) {
            Root = root ?? throw new ArgumentNullException(nameof(root)); ActiveInHierarchy = activeInHierarchy; Parent = parent; Registered = registered;
        }
        public ObjectState Root { get; }
        public bool ActiveInHierarchy { get; }
        public object Parent { get; }
        public bool? Registered { get; }
    }

    // Station map icons: places and enables or disables one map icon below World/Map Labels/Station Icons. The map draws
    // the icon where its object stands; the icon registers with the map when it is enabled and leaves it when it is
    // disabled. Native map data, such as the station's track span, house and station agent, is not touched.
    public sealed class StationMapIconScene : PlacementTargetHandler<MapIconObservation> {
        public StationMapIconScene(ITargetWorld<MapIconObservation> world, Capability capability = Capability.Unchecked, GroundMasks masks = null)
            : base(world, capability, masks) { }

        protected override string ComponentType => StationMapIconRules.Component;
        protected override string StructureId => StationMapIconRules.Structure;
        protected override string MinimumVersion => StationMapIconRules.RequiredVersion;
        protected override string VerifyFailurePrefix => "The station map icon did not verify: ";
        protected override ObjectState RootOf(MapIconObservation observation) => observation.Root;

        protected override void PreflightObserved(object target, MapIconObservation current) {
            if (!PlacementMath.IsFinitePosition(current.Root.Placement))
                throw new RefusalException(RefusalCode.State, "The station map icon's map coordinates are unavailable.");
        }

        protected override bool CanRestore(MapIconObservation current, MapIconObservation captured) =>
            ReferenceEquals(current.Parent, captured.Parent);

        protected override string VerifyExtra(object target, MapIconObservation before, MapIconObservation after, bool restoring) {
            if (!ReferenceEquals(after.Parent, before.Parent)) return "it no longer stands in the same object";
            if (after.ActiveInHierarchy && after.Registered == false) return "the map does not have the enabled icon registered";
            return null;
        }

        // Whether a modification of this target needs the station map icon capability, whether or not it is available.
        public static bool Requires(TargetIdentity target) =>
            VersionRequirement.For(target, StationMapIconRules.Structure, StationMapIconRules.Component, StationMapIconRules.RequiredVersion) != null;
    }
}
