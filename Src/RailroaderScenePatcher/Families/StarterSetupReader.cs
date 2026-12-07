// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Reads the game's starter setups: the car placements they hold and the track markers those placements use.
    internal static class StarterSetupReader {
        // The markers that car placements of loaded setups use, read on first use.
        internal static HolderIndex LoadedHolders() => Holders(SceneHierarchy.Loaded);

        internal static HolderIndex Holders(Func<GameObject, bool> include) => HolderIndex.Lazy(() => PlacementMarkers(include));

        static IEnumerable<object> PlacementMarkers(Func<GameObject, bool> include) {
            foreach (var setup in Descriptors(include)) {
                if (setup.placements == null) continue;
                foreach (var placement in setup.placements) {
                    if (placement != null) yield return placement.marker;
                }
            }
        }

        internal static StarterSetups ReadLoaded() => Read(SceneHierarchy.Loaded);

        internal static StarterSetups Read(Func<GameObject, bool> include) {
            var found = new List<StarterCarPlacement>();
            foreach (var setup in Descriptors(include)) AddCarPlacements(setup, found);
            return new StarterSetups(found);
        }

        static IEnumerable<SetupDescriptor> Descriptors(Func<GameObject, bool> include) =>
            Resources.FindObjectsOfTypeAll<SetupDescriptor>().Where(c => c != null && include(c.gameObject));

        static void AddCarPlacements(SetupDescriptor setup, List<StarterCarPlacement> found) {
            var setupName = String.IsNullOrEmpty(setup.identifier) ? setup.gameObject.name : setup.identifier;
            var active = setup.gameObject.activeInHierarchy;
            var placements = setup.placements ?? Array.Empty<SetupDescriptor.CarPlacement>();
            for (var i = 0; i < placements.Length; i++) {
                var placement = placements[i];
                if (placement == null) continue;
                found.Add(new StarterCarPlacement(setupName, active, i, placements.Length,
                    placement.marker, placement.carIdentifier, placement.wreck, placement, () => placement.wreck));
            }
        }
    }
}
