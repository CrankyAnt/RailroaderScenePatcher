// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // The categories and bridge kinds of scene objects, as the window names them.
    public static class SceneObjectCategories {
        public const string Stations = "Stations";
        public const string Platform = "Platform";
        public const string Lights = "Lights";
        public const string Signs = "Signs";
        public const string GradeCrossing = "Grade crossing";
        public const string Bridge = "Bridge";
        public const string StorageDisplay = "Storage display";
        public const string Water = "Water";
        public const string IndustryProps = "Industry props";
        public const string LoadingDocks = "Loading docks";
        public const string TracksideProps = "Trackside props";
        public const string OtherProps = "Other props";
        public const string Unclassified = "Unclassified";
        public const string RailBridges = "Rail bridges";
        public const string RoadBridges = "Road bridges";
        public const string BridgeFamily = "Bridge";
        public const string ConstructionFamily = "Bridge construction scenery";
        // Scene objects in group position with no model or function in the game.
        public static readonly IReadOnlyList<string> WithoutFunction = Array.AsReadOnly(new[] { "World/Large Scenery/Almond/Cube" });
    }
}
