// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Ordered name-free rules for scene objects that no component rule decided.
    public static class TraitRules {
        public const double LampFoot = 3;
        public const double PlatformHeight = 3;
        public const double PlatformFoot = 4;
        public const double BoardFoot = 1;
        public const double BoardLow = 1.5;
        public const double BoardHigh = 3.5;
        public const double PassengerReach = 6;
        public const double RepairReach = 10;
        public const double LoadingReach = 15;
        public const double DockReach = 3;
        public const double TrackReach = 10;
        public const double CarriedLength = 4;
        public const string FlagStops = "Flag stops";
        public const string Depots = "Depots";
        public const string LampPosts = "Lamp posts";
        public const string Spotlights = "Spotlights";

        // Span kinds where a placed car is loaded or unloaded and then collected, team tracks included (Model.Ops.TeamTrack
        // is an IndustryComponent that loads or unloads like the others); not interchanges or construction deliveries.
        public static readonly IReadOnlyList<string> LoadingKinds = Array.AsReadOnly(new[] {
            "IndustryLoader",
            "IndustryUnloader",
            "InterchangedIndustryLoader",
            "FormulaicIndustryComponent",
            "TeleportLoadingIndustry",
            "IndustrySeller",
            "TeamTrack",
        });

        static readonly string[] PassengerKinds = { "PassengerStop" };
        static readonly string[] RepairKinds = { "RepairTrack" };

        public static SceneClass Lights(SceneTraits t) =>
            SceneClassification.Class(SceneObjectCategories.Lights, t.Renderers == 0 ? Spotlights : LampPosts);

        public static SceneClass Station(SceneTraits t) {
            if (!t.StationProp && !t.Clock && !t.NameBoard) return null;
            return SceneClassification.Class(SceneObjectCategories.Stations, t.StationProp && t.SmallProp ? FlagStops : Depots);
        }

        // Returns the class and the rule that decided it.
        public static (SceneClass Class, string Rule) Decide(SceneTraits t) {
            var box = t.Box;
            if (t.StationProp) return (Station(t), "prop tag station");
            if (Station(t) != null) return (Station(t), "station clock or name board");
            if (t.Lights != 0 && (box == null || box.Foot <= LampFoot)) return (Lights(t), "light on a small footprint");
            if (box == null) return (null, null);
            if (SingleBoard(t, box)) {
                return Decided(SceneObjectCategories.Signs, t.SignKind ?? SceneClassification.OtherSigns, "single board");
            }
            if (WalkableCollider(t, box)) return WalkableClass(t);
            if (t.Nearest(PassengerKinds) <= PassengerReach) {
                return Decided(SceneObjectCategories.Stations, Depots, "passenger stop span");
            }
            // A prop serves the track it stands by: repair tracks before loading spans, because roundhouse floors also hold
            // loading spans.
            if (t.Nearest(RepairKinds) <= RepairReach) return Decided(SceneObjectCategories.TracksideProps, null, "repair track span");
            if (t.Nearest(LoadingKinds) <= LoadingReach) return Decided(SceneObjectCategories.IndustryProps, null, "loading span");
            if (t.CarriedTrack >= CarriedLength) {
                return Decided(SceneObjectCategories.Bridge, SceneObjectCategories.RailBridges, "carries track");
            }
            if (t.Track <= TrackReach) return Decided(SceneObjectCategories.TracksideProps, null, "beside the track");
            return Decided(SceneObjectCategories.OtherProps, null, "away from the track");
        }

        static (SceneClass Class, string Rule) Decided(string category, string kind, string rule) =>
            (SceneClassification.Class(category, kind), rule);

        // One renderer without light or collider on a narrow, head-high box.
        static bool SingleBoard(SceneTraits t, SceneBox box) {
            if (t.Renderers != 1 || t.Lights != 0 || t.Collider) return false;
            return box.Foot <= BoardFoot && box.Height >= BoardLow && box.Height <= BoardHigh;
        }

        // A low, wide collider without lights that carries no track.
        static bool WalkableCollider(SceneTraits t, SceneBox box) {
            if (!t.Collider || t.Lights != 0) return false;
            return box.Height <= PlatformHeight && box.Foot >= PlatformFoot && t.CarriedTrack < CarriedLength;
        }

        // A dock touches the car it serves: its box reaches the span within about a car's width, not a building's reach.
        static (SceneClass Class, string Rule) WalkableClass(SceneTraits t) {
            if (t.Nearest(LoadingKinds) <= DockReach) {
                return Decided(SceneObjectCategories.LoadingDocks, null, "low walkable collider on a loading span");
            }
            return Decided(SceneObjectCategories.Platform, null, "low walkable collider");
        }
    }
}
