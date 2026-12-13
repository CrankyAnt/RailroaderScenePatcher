<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Track and crossings

Railroader behavior that the track marker, span, and grade crossing code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`.

## Track graph and markers

- `Graph.RemoveNamedLocation` removes a marker ID for every marker that shares it. Remove only the marker's own registration (`Families/TrackMarkerFamily.cs:456`).
- `TrackMarker.OnEnable` registers the marker ID, so a copied marker gets its own ID before it's enabled (`World/ModObjectWorld.cs:189`).
- The resolved `TrackMarker.Location` setter can't hold an unresolved serialized reference. Write the serialized location for a location without a segment (`Railroader/NativeMarkerLocation.cs:22`).
- Native track locations store the distance in single precision. Compare distances with a 1 mm tolerance (`Core/Editing/Bindings.cs:18`).
- `Graph.TryGetLocationFromGamePoint` searches only enabled groups, so disabled track yields no binding candidate (`Railroader/NativeTrackPoses.cs:55`).
- `TrackRelativePosition` moves a marker's object to its track pose after track edits too, without a patcher write. Scene evidence therefore ignores bounds below a marker (`Core/Scene/SceneEvidence.cs:209`).

## Spans and routes

- Crossing detection searches the graph with the native span sampler step of 10 (`Families/Crossings/CrossingDetectionTrack.cs:43`, `:50`).
- The game's route search runs from a span's From end, which is the island end for both approach spans (`Core/Families/Crossings/CircuitRoutes.cs:313`).
- The loader creates spans disabled and sets their ID and endpoints before `OnEnable` registers them (`Families/Crossings/CrossingCoverageWorld.cs:141`, `:148`).
- Disabling a span removes its graph ID at once, while `Destroy` waits for the frame end. Disable a span before destroying it (`Families/Crossings/CrossingCoverageWorld.cs:163`).
- `MapEditor.Save` doesn't store `circuitSets`, so the patcher recreates added circuits from the patch file on every load (`Core/Families/Crossings/CrossingCoverage.cs:495`).

## Crossing pads and bells

- Crossing pad builders destroy every child of their output container, scene-saved ones too, so the inventory treats all of it as generated (`Core/Scene/HierarchyDependencies.cs:19`, `Session/NativeInventory.cs:487`).
- `TrackCurveMeshBuilder` generates its mesh when it first turns visible or enters distance band 0 or 1, and ignores later rebinds until `Generate` runs again. `Generate` replaces the renderer array, which the pad signature cache compares by reference (`Families/Crossings/CrossingPadWorld.cs:301`, `:207`).
- Native traversal treats landing on a dead end as crossing it. Clamp pad locations to stay on dead-end track (`Families/Crossings/CrossingPadWorld.cs:138`, `:187`).
- `GradeCrossingController` plays its bell from a child at its own position. The patcher mirrors the controller's bell at copied masts over 25 m away (`Railroader/CrossingMastBells.cs:112`, `Core/Families/Crossings/CrossingMastBell.cs:8`).
- An inactive bell player destroys its split clips on disable, while the controller's audio can still be loading. Reconfigure the bell on enable, and skip unloaded audio (`Families/Crossings/CrossingBells.cs:105`, `:109`).
- An inactive controller can unload without `OnDestroy`. Load a bell only for an active controller (`Families/Crossings/CrossingBells.cs:167`).
- The game configures the bell when the default audio reference arrives, overwriting an earlier choice. Apply the choice afterwards (`Families/Crossings/CrossingBells.cs:226`).
