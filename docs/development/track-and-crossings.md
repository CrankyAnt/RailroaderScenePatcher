<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Track and crossings

Railroader behavior that the track marker, span, and grade crossing code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`.

## Track graph and markers

- `Graph.RemoveNamedLocation` removes a marker ID for every marker that shares it. Remove only the marker's own registration (`Families/TrackMarkerFamily.cs:456`).
- `TrackMarker.OnEnable` registers the marker ID, so a copied marker gets its own ID before it's enabled (`World/ModObjectWorld.cs:189`).
- The resolved `TrackMarker.Location` setter can't hold an unresolved serialized reference. Write the serialized location for a location without a segment (`Railroader/NativeMarkerLocation.cs:22`).
- Native track locations store the distance in single precision. Compare distances with a 1 mm tolerance (`Core/Editing/Bindings.cs:18`).
- `Graph.TryGetLocationFromGamePoint` searches only segments in enabled groups, so track in a disabled group yields no binding candidate (`Railroader/NativeTrackPoses.cs:55`).

## Spans and routes

- Crossing detection searches the graph with the native span sampler step of 10 (`Families/Crossings/CrossingDetectionTrack.cs:43`, `:50`).
- The game's route search runs from a span's From end, which is the island end for both approach spans (`Core/Families/Crossings/CircuitRoutes.cs:313`).
- The loader creates spans disabled, so the ID and endpoints are set before `OnEnable` registers the span (`Families/Crossings/CrossingCoverageWorld.cs:141`, `:148`).
- Disabling a span removes its graph ID at once, while `Destroy` waits for the end of the frame. Disable a span before you destroy it (`Families/Crossings/CrossingCoverageWorld.cs:163`).
- `MapEditor.Save` doesn't store `circuitSets`, so the patcher recreates added circuits from the patch file on every load (`Core/Families/Crossings/CrossingCoverage.cs:495`).

## Crossing pads and bells

- Crossing pad builders destroy every child of their output container, scene-saved children too. The inventory treats everything below the container as generated (`Core/Scene/HierarchyDependencies.cs:19`, `Session/NativeInventory.cs:487`).
- `TrackCurveMeshBuilder` generates its mesh once, when it first turns visible or enters distance band 0 or 1, and ignores later rebinds until `Generate` runs again. `Generate` replaces the renderer array, which the pad signature cache compares by reference (`Families/Crossings/CrossingPadWorld.cs:301`, `:207`).
- Native traversal treats landing on a dead end as crossing it. Clamp pad locations so a pad stays on dead-end track (`Families/Crossings/CrossingPadWorld.cs:138`, `:187`).
- `GradeCrossingController` creates its bell player as a child at its own position, so a copied mast more than 25 m from its controller would be silent. The patcher plays the bell at such a mast (`Railroader/CrossingMastBells.cs:112`, `Core/Families/Crossings/CrossingMastBell.cs:8`).
- An inactive bell player destroys its split clips on disable, while the controller's audio can still be loading. Reconfigure the bell when it's enabled again, and skip audio that hasn't loaded (`Families/Crossings/CrossingBells.cs:105`, `:109`).
- An inactive controller can unload without `OnDestroy`. Load a bell only for an active controller (`Families/Crossings/CrossingBells.cs:167`).
- The game configures the bell when the default audio reference arrives, which overwrites an earlier choice. Apply the choice after that (`Families/Crossings/CrossingBells.cs:226`).
