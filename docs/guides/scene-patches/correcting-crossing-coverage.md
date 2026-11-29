<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Correct the detection coverage of an existing crossing

Use the native map editor or `Data/scene-patches.json` to change which tracks an existing grade crossing detects or to detach one of its circuits. This guide explains how to move detection from an old route to tracks you choose.

For tracks the crossing does not cover yet, see [add detection for extra tracks at an existing crossing](adding-crossing-detection.md). To add equipment, see [add lights and gates to an existing crossing](adding-crossing-equipment.md) or [add a bell to an existing crossing](adding-crossing-bells.md).

Coverage edits apply only to existing crossings. They don't create crossings or change bells, models, signals, CTC, or interlocking.

## How a crossing detects trains

A crossing controller evaluates one or more circuits. Each circuit has three detection spans: approach A, the island, and approach B. A train in an approach span starts the warning. A train on the island keeps the gates down. The patcher names a map circuit after its original island span, for example **Circuit at Track 1 Island**. Its name stays the same when you move detection. Open **Details** to look up the map's island span ID, such as `Pipr`, for the scene patch file.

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
2. On the **Connections** tab, select the circuit under **Crossing coverage**. The patcher marks its current track in green. For a detached circuit, open **Details** to see its map spans. Click **Edit circuit** to open the form.
3. **Approach A**, **Island**, and **Approach B** each have a **From** and **To** row. Set **Segment**, **Segment end**, and **Distance (m)** for each row. Measure along the segment from the selected end, A or B. Check which end each row uses before changing both distances. A span can cover a route across several segments. For an approach, **From** is the endpoint next to the island. For the island, **From** is the lower end of its span.
4. To fill one endpoint from the world, click **Pick track** in its row, click the track, then click **Confirm**. If the pick gives you only the segment ID, enter the segment end and distance yourself.
5. Click **Preview** below the fields. The patcher checks that the endpoint distances fit their segments and that a route exists between the endpoints of each span. Open **Preview details** to review the proposed spans and the circuits that keep their coverage. Check where the island crosses the road and which track the endpoints designate at each switch.
6. Click **Apply** to use the previewed tracks and return to the crossing summary. Preview again after changing a field.

For a detached circuit, the form starts with the map endpoints. Preview and apply those values to use them as **Selected tracks**, or click **Clear circuit** and **Apply** to restore the underlying coverage.

To stop a circuit detecting trains, click **Detach**, then **Apply**. To restore its coverage without your mod's setting, click **Clear circuit**, then **Apply**. If your draft contains uncommitted field changes, the editor asks whether to discard them. **Remove modification** in the footer returns every circuit of the crossing at once. Native Undo and Redo reverse and repeat each applied change, including the spans the patcher created.

Save writes the coverage to `Data/scene-patches.json` and raises the patcher dependency in `Info.json` to `>=0.5.0`. The game does not save the patcher's spans in map data; the patcher rebuilds them from the scene patch file on every load, so a reload never duplicates them.

A crossing controller reports a problem if one of its circuit spans refers to a track segment that no longer exists, for example after track is removed or rebuilt. The message names the missing segment, the circuit's island span ID, and the affected span's role and ID. Use **Details** to match the island span ID to a circuit under **Crossing coverage**.

To repair the problem, open the controller's **Connections** tab, select the circuit, then click **Edit circuit** to select tracks or detach it. For an addition, select its row and click **Edit detection addition** to select other tracks or delete it. See [add detection for extra tracks at an existing crossing](adding-crossing-detection.md).

If the patcher can't read the track graph, the controller shows one inspection note beginning `Circuit span validity unknown`. It doesn't report a problem with the track.

If an edit fails, the panel reports whether the prior coverage was restored. When cleanup is incomplete, the crossing refuses further edits until **Recheck** in the footer succeeds or the native map editor reloads.

### Detection that no longer fits its track

Moving a track node in the Map Editor keeps the segment IDs, so a span still refers to existing segments. Its stored distances don't move with the track, though. When you inspect a crossing controller, the patcher checks the detection spans of its circuits against the current track for the two faults that the game itself checks or reports:

- **An end outside its track segment**: the stored distance of a span end is longer than its segment, for example after the segment got shorter. The game detects no train on the span.
- **No track route between the span's ends**: the game finds no route from one end of the span to the other. The game logs that the span has no route, gives it length zero, and detects no train on it.

The patcher checks nothing that the game doesn't check. It doesn't check the length of a route that the game accepts, or whether an approach starts next to its island.

For either fault, select the affected circuit or addition on **Connections** and open its editor. Change the tracks, detach the circuit, or delete the addition. Missing segments have their own problem message.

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
          "approachA": { "from": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 308 }, "to": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 550 } },
          "island": { "from": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 292 }, "to": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 308 } },
          "approachB": { "from": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 292 }, "to": { "segment": "SCrankyAntDetection21", "end": "a", "distance": 50 } }
        }
      }
    }
  },
  "dependsOn": []
}
```

The scene, path, and segment in this example are placeholders. Use the scene, path, and circuit IDs from the inspected crossing. The field rules are in the [scene patch file v1](scene-patch-file-v1.md#crossing-coverage).

## Multiplayer, later joins and reconnects

Each player's game applies the coverage to its own crossing when its world loads. In Railroader 0.6.3, a crossing controller computes its detection in each player's own game using that game's own circuits. Whether the crossing's light, gate, and bell keys also reach other players hasn't been determined.

A player who joins later or reconnects loads the map again. The patcher applies each circuit once in the newly loaded world, and the circuits you did not name keep the map's own detection spans. If the coverage fails in one player's game, that game reports it, and the other players keep their coverage. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

These statements are based on the patcher's automated tests and the code of Railroader 0.6.3. They haven't been tested in a multiplayer session.

## Limits

- The patcher does not check whether trains occupy the affected spans, and it applies coverage while a train is parked on them. Coverage edits were validated with the affected spans clear of trains; make edits in scene patch editing with those spans clear.
- A circuit named in the scene patch file must exist on the crossing in the loaded map. A circuit that does not exist, a missing segment, a segment ID that matches more than one segment, and a distance outside its segment are refused before anything changes; other modifications still apply.
- A crossing whose circuits were changed by something other than this patcher, or whose detection spans from the map are no longer registered, is refused until the world reloads.
- Detection was demonstrated on one crossing and build in research; the patcher checks span registration and crossing coverage, not warning time.
