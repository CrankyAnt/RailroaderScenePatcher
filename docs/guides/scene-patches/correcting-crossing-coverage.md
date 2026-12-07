<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Correct the detection coverage of an existing crossing

Use the native map editor or `Data/scene-patches.json` to change which tracks an existing grade crossing detects or to detach one of its circuits. This guide explains how to move detection from an old route to tracks you choose.

To cover more tracks, [add detection](adding-crossing-detection.md). To add a mast, [duplicate a crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast).

Coverage edits apply only to existing crossings. They don't create crossings or change models, signals, CTC, or interlocking.

## Choose the crossing bell sound

Select the crossing controller and open the **Connections** tab. Expand **Map equipment** to see the crossing's lights, gates, and bell.

In **Bell sound** under **Change this crossing**, select **None** to silence the bell or **Default** to use the game's crossing bell. You can also select a Bell definition from the mod you're editing or one of its loaded dependencies.

Click **Save** in the Map Editor to keep your choice. Native Undo and Redo reverse and reapply the choice like other edits.

## How a crossing detects trains

A crossing controller evaluates one or more circuits. Each circuit has three detection spans: approach A, the island, and approach B. A train in an approach span starts the warning. A train on the island keeps the gates down. The patcher names each circuit by the ID of the map's own island span, such as `Pipr`, which identifies that circuit in the map.

Each circuit has one of three coverage settings:

| Setting | Effect |
| --- | --- |
| Omitted | The circuit keeps its coverage. This mod does not touch it. |
| Selected tracks | The circuit covers the tracks you name. The patcher creates its own three spans for them. |
| Detached | The crossing stops evaluating the circuit. |

The patcher never assigns coverage by proximity. The crossing detects a nearby track only when you select it.

## What stays the same

- The map's own detection spans for a corrected or detached circuit stay registered and unchanged. A track that used to trigger the crossing still exists and other consumers still see its spans. The crossing stops evaluating them, so a train on the old route no longer starts the warning.
- Circuits you do not edit keep their coverage and keep working in both travel directions.
- A coverage edit doesn't move or change the crossing object, its equipment, or its activity. A crossing-coverage modification accepts no `active`. A `placement` in the same modification moves the grade-crossing setup as a whole and leaves its detection unchanged. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup).
- At least one circuit or [detection addition](adding-crossing-detection.md) keeps detection. Detaching every circuit of a crossing without an addition is refused, also when earlier edits or modifications already detached the others. In the native map editor, **Detach** is unavailable for the last covered circuit and its tooltip says why; a scene patch file that would detach it fails that modification and leaves the coverage unchanged.

## Edit coverage in the native map editor

1. Open the Scene Patcher panel and inspect the crossing controller. Select it under **Grade crossing** in the outliner or click **Select in world** to select it in the world.
2. On the **Connections** tab, select the circuit row under **At this crossing**. If there's only one circuit, Scene Patcher selects it for you.

   The row identifies the circuit by the map's island span and shows its status as **Map spans**, **Selected tracks**, or **Detached**. Expand **Details** to inspect its three spans and endpoints.
3. Under **Change this crossing**, click **Edit circuit**. For a detached circuit, the editor shows the map's endpoints.
4. Set the **From** and **To** endpoints for **Approach A**, **Island**, and **Approach B**. For each approach, **From** is the endpoint nearer the island. For **Island**, **From** is its lower endpoint. The span covers the route between its endpoints, which can be on different segments.

   For each endpoint, enter the segment ID in **Segment**, `A` or `B` in **Segment end**, and the distance in **Distance (m)**. The distance counts from the end you enter. To set an endpoint from the world, click **Pick track** beside it, click the track, then click **Confirm**. This fills in the segment and the distance from end A to where you clicked. The other endpoint keeps its values. You can pick a segment another span uses.
5. Click **Preview** and review the proposed routes in the world and the message in the tab. The crossing's coverage stays as it was. Click **Preview** again after changing any field.

   **Preview** first rewrites each span you changed in the form the game uses. For each approach, **From** becomes the endpoint nearer the island. Each endpoint gets the segment end that points out of the span, and its distance counts from that end. The endpoints stay in the same places. A span you didn't change keeps its endpoints.
6. Click **Apply** to use the previewed coverage, or click **Close editor** to return to the crossing summary without applying the change.

If the coverage of a native or edited circuit would stay the same, **Preview** tells you so and **Apply** stays inactive. For a detached circuit, click **Preview** and **Apply** with the map's endpoints to save them as selected tracks. The crossing detects trains on those tracks again. To restore the map's own detection, click **Clear circuit**, then click **Apply**.

To detach a circuit, click **Detach** in its editor. When the preview is ready, the row shows **Detached** and the endpoint fields close. If the preview marks tracks in the world, check that they belong to the selected circuit. Click **Apply** to stop detection on that circuit.

To restore a circuit's coverage without this mod, click **Clear circuit**, then click **Apply**. To restore coverage for all circuits at this crossing, click **Remove modification** in the footer. Native Undo and Redo reverse and reapply each change, including changes to the spans Scene Patcher created.

Save writes the coverage to `Data/scene-patches.json` and raises the patcher dependency in `Info.json` to `>=0.5.0`. The game does not save the patcher's spans in map data; the patcher rebuilds them from the scene patch file on every load, so a reload never duplicates them.

A crossing controller reports a problem if one of its circuit spans refers to a track segment that no longer exists, for example after track is removed or rebuilt. The message names the missing segment and identifies the circuit by its name on the **Connections** tab and the span by its role and ID, such as `Circuit Pipr Approach A span Pdlh`.

To repair the problem, open the controller's **Connections** tab and select tracks for the circuit or detach it, as described above. If the span belongs to a [detection addition](adding-crossing-detection.md), such as `Detection addition siding Island span …`, select other tracks for the addition or delete it.

If the patcher can't read the track graph, the controller shows one inspection note beginning `Circuit span validity unknown`. It doesn't report a problem with the track.

If an edit fails, the panel reports whether the prior coverage was restored. When cleanup is incomplete, the crossing refuses further edits until **Recheck** in the footer succeeds or the native map editor reloads.

### Detection that no longer fits its track

Moving a track node in the Map Editor keeps the segment IDs, so a span still refers to existing segments. Its stored distances don't move with the track, though. When you inspect a crossing controller, the patcher checks the detection spans of its circuits against the current track for the two faults that the game itself checks or reports:

- **An end outside its track segment**: the stored distance of a span end is longer than its segment, for example after the segment got shorter. The game detects no train on the span.
- **No track route between the span's ends**: the game finds no route from one end of the span to the other. The game logs that the span has no route, gives it length zero, and detects no train on it.

The patcher checks nothing that the game doesn't check. It doesn't check the length of a route that the game accepts, or whether an approach starts next to its island.

Each fault is a problem with a plain explanation and its repair route: on the **Connections** tab, click **Edit circuit** and select tracks for the circuit or detach it, or click **Edit detection addition** and select other tracks for the addition or delete it. A span on a segment that no longer exists is reported once, as described above, and not as a fault.

After a track node moves, the game keeps the route it already built for a span until the span is edited or the world loads again. The patcher checks the route on the current track, which is the route the game builds after a repair or the next load.

A crossing controller that the patcher can't edit, such as a crossing object with a missing script, has no repair route. All its circuit findings, a missing span included, appear under **Information** on the **Object** tab with the reason, and not as problems.

The checks read only the current scene: the patcher stores no earlier positions or distances, and inspecting changes nothing. Whether the island still covers the road is not checked; compare it with the world.

## Write coverage in the scene patch file

Target the crossing controller with `component` set to `Track.Crossings.GradeCrossingController` and `structure` set to `crossing-coverage-v1`. In `relationships.crossingCoverage.circuits`, key each circuit you set by the ID of the map's own island span. Put the modification itself under its ID in `modifications`:

```json
"cover-bryson-everett": {
  "target": {
    "scene": "BushnellWhittier",
    "path": "World/Crossings/Bryson Everett",
    "component": "Track.Crossings.GradeCrossingController",
    "structure": "crossing-coverage-v1"
  },
  "relationships": {
    "crossingCoverage": {
      "circuits": {
        "Pipr": {
          "approachA": { "from": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 308 }, "to": { "segment": "SCrankyAntDetection21", "end": "b", "distance": 50 } },
          "island": { "from": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 292 }, "to": { "segment": "SCrankyAntDetection21", "end": "b", "distance": 292 } },
          "approachB": { "from": { "segment": "SCrankyAntDetection21", "end": "b", "distance": 308 }, "to": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 50 } }
        }
      }
    }
  },
  "dependsOn": []
}
```

The scene, path, and segment in this example are placeholders. In this example, `SCrankyAntDetection21` is 600 m long and the island lies 292 to 308 m from its end A. Each span is written in the form the game uses: each approach starts at the island and runs away from it, and each `end` is the segment end that points out of the span, with `distance` counted from that end. Use the scene, path, and circuit IDs from the inspected crossing. The field rules are in the [scene patch file v1](scene-patch-file-v1.md#crossing-coverage).

## Multiplayer, later joins and reconnects

Each player's game applies the coverage to its own crossing when its world loads. In Railroader 0.6.3, a crossing controller computes its detection in each player's own game using that game's own circuits. Whether the crossing's light, gate, and bell keys also reach other players hasn't been determined.

A player who joins later or reconnects loads the map again. The patcher applies each circuit once in the newly loaded world, and the circuits you did not name keep the map's own detection spans. If the coverage fails in one player's game, that game reports it, and the other players keep their coverage. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

These statements are based on the patcher's automated tests and the code of Railroader 0.6.3. They haven't been tested in a multiplayer session.

## Limits

- The patcher does not check whether trains occupy the affected spans, and it applies coverage while a train is parked on them. Coverage edits were validated with the affected spans clear of trains; make edits in scene patch editing with those spans clear.
- A circuit named in the scene patch file must exist on the crossing in the loaded map. A circuit that does not exist, a missing segment, a segment ID that matches more than one segment, and a distance outside its segment are refused before anything changes; other modifications still apply.
- A crossing whose circuits were changed by something other than this patcher, or whose detection spans from the map are no longer registered, is refused until the world reloads.
- Detection was demonstrated on one crossing and build in research; the patcher checks span registration and crossing coverage, not warning time.
