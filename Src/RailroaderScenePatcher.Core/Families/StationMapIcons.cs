// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    public static class StationMapIconRules {
        public const string Family = "Station map icon", Component = "UI.Map.MapIcon", Structure = "station-map-icon-v1";
        public const string RequiredVersion = "0.5.0";
        // Holder path; each child icon is an entry while the holder itself gets no row.
        public const string IconsPath = SceneObjectRules.WorldRoot + "/" + SceneObjectRules.MapLabels + "/" + SceneObjectRules.StationIcons;
        public const string Operations = "Move, rotate, enable, or disable this station map icon."
            + " Edit the station's track span, house, and station agent in the Map Editor.";
        public const string Dependency = "The Map window shows the icon at its position when you enable it.";

        // Presentation-only world icon overlay for selected/placed map icons; never alters activity or map registration.
        public const double WorldIconHeight = 40;
        public static bool ShowsMapIcon(SceneObservation observation) => observation != null && observation.Family == Family;
        public static ScreenRect? WorldIcon(ClipPoint place, ScreenRect view, double aspect) {
            if (!(place.W > 0) || !PlacementMath.IsFinite(place.X) || !PlacementMath.IsFinite(place.Y)) return null;
            if (!(aspect > 0) || !PlacementMath.IsFinite(aspect)) return null;
            double x = view.X + (place.X / place.W + 1) * view.Width / 2, y = view.Y + (1 - place.Y / place.W) * view.Height / 2;
            if (!PlacementMath.IsFinite(x) || !PlacementMath.IsFinite(y)) return null;
            return Centered(x, y, WorldIconHeight, aspect);
        }

        // A world icon's screen rectangle: centred on its object's screen point at a fixed height, as wide as its picture's aspect.
        public static ScreenRect Centered(double x, double y, double height, double aspect) {
            double halfHeight = height / 2, halfWidth = halfHeight * aspect;
            return ScreenRect.FromEdges((float)(x - halfWidth), (float)(y - halfHeight), (float)(x + halfWidth), (float)(y + halfHeight));
        }
    }

    public sealed class MapIconObservation {
        public MapIconObservation(ObjectState root, bool activeInHierarchy, object parent, bool? registered) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            ActiveInHierarchy = activeInHierarchy;
            Parent = parent;
            Registered = registered;
        }
        public ObjectState Root { get; }
        public bool ActiveInHierarchy { get; }
        public object Parent { get; }
        public bool? Registered { get; }
    }

    public sealed class StationMapIconScene : PlacementTargetHandler<MapIconObservation> {
        public StationMapIconScene(
            ITargetWorld<MapIconObservation> world, Capability capability = Capability.Unchecked, GroundMasks masks = null)
            : base(world, capability, masks) { }

        public override FamilyId FamilyId => FamilyId.StationMapIcon;
        protected override string VerifyFailurePrefix => "The station map icon didn't match the edit: ";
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
    }
}
