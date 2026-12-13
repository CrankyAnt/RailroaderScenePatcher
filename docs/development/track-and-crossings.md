<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Track and crossings

Railroader behavior that the track marker, span, and grade crossing code depends on. Paths are relative to `Src/RailroaderScenePatcher/`; `Core/` stands for `Src/RailroaderScenePatcher.Core/`.

## Track graph and markers

- `Graph.RemoveNamedLocation` removes a marker ID for every marker that shares it. Remove only the marker's own registration (`Families/TrackMarkerFamily.cs:456`).
- `TrackMarker.OnEnable` registers the marker ID, so a copied marker gets its own ID before it's enabled (`World/ModObjectWorld.cs:189`).
- The resolved `TrackMarker.Location` setter can't hold an unresolved serialized reference. Write the serialized location for a location without a segment (`Railroader/NativeMarkerLocation.cs:22`).
- Native track locations store the distance in single precision. Compare distances with a 1 mm tolerance (`Core/Editing/Bindings.cs:18`).
- The binding lookup radius matches `ObjectsEditor.ReprojectTrackAnchor`, so a pose lands where native anchoring puts it (`Core/Editing/BindingRules.cs:69`).
- A track marker's pose follows its track binding, which can change without a patcher write. Scene evidence takes no box from objects below a marker (`Core/Scene/SceneEvidence.cs:209`).

## Spans and routes

- `TrackSpan` caches its points and doesn't refresh them after Move Node. Crossing detection searches the graph itself, with the native sampler step of 10 (`Families/Crossings/CrossingDetectionTrack.cs:43`, `:50`).
- The game's route search runs from a span's From end, which is the island end for both approach spans (`Core/Families/Crossings/CircuitRoutes.cs:313`).
- The loader creates spans disabled, so the ID and endpoints are set before `OnEnable` registers the span (`Families/Crossings/CrossingCoverageWorld.cs:141`, `:148`).
- Disabling a span removes its graph ID at once, while `Destroy` waits for the end of the frame. Disable a span before you destroy it (`Families/Crossings/CrossingCoverageWorld.cs:163`).
- `GradeCrossingController` loops over its own circuit list instance. Clear and refill that list instead of replacing it (`Families/Crossings/CrossingCoverageWorld.cs:187`).

## Crossing pads and bells

- Crossing pad builders destroy every child of their output container, scene-saved children too. The inventory treats everything below the container as generated (`Core/Scene/HierarchyDependencies.cs:19`, `Session/NativeInventory.cs:487`).
- `TrackCurveMeshBuilder` generates its mesh once, on first visibility, and ignores later rebinds until `Generate` runs again (`Families/Crossings/CrossingPadWorld.cs:301`).
- Native traversal treats landing on a dead end as crossing it. Clamp pad locations so a pad stays on dead-end track (`Families/Crossings/CrossingPadWorld.cs:138`, `:187`).
- `GradeCrossingController` culls mast models by distance, which also silences the bell audio under a far mast. The patcher mirrors those sources (`Railroader/CrossingMastBells.cs:112`).
- An inactive bell player destroys its split clips on disable, while the controller's audio can still be loading. Reconfigure the bell when it's enabled again, and skip audio that hasn't loaded (`Families/Crossings/CrossingBells.cs:105`, `:109`).
- An inactive controller can unload without `OnDestroy`. Load a bell only for an active controller (`Families/Crossings/CrossingBells.cs:167`).
- The game configures the bell when the default audio reference arrives, which overwrites an earlier choice. Apply the choice after that (`Families/Crossings/CrossingBells.cs:226`).
