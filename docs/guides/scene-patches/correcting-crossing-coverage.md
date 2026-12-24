<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Correct the detection coverage of an existing crossing

Change the track that an existing grade crossing detects, or detach a circuit to stop it detecting trains on that track. Use the native map editor or edit `Data/scene-patches.json`.

To cover more tracks, [add detection](adding-crossing-detection.md). To add a mast, [duplicate a crossing mast](duplicating-scene-objects.md#duplicate-a-crossing-mast).

Coverage edits affect only detection at existing crossings.

## Choose the crossing bell sound

Select the crossing controller and open the **Connections** tab. Expand **Map equipment** to see its lights, gates, and bell. A crossing added by a mod lists them under **Crossing equipment**.

Under **Change this crossing**, use **Bell sound** to choose **None** to silence the bell, **Default** for the game's crossing bell, or a Bell definition from the edited mod or one of its loaded dependencies.

Click **Save** in the Map Editor to keep your choice. Use native **Undo** and **Redo** to reverse or repeat the change.

## How a crossing detects trains

Each circuit detects trains on one track. Its circuit route goes from the far end of approach A through the island span to the far end of approach B. A crossing over two tracks needs a circuit for each track. Use the ID of the map's own island span, such as `Pipr`, to identify a native circuit in the scene patch file.

Each circuit has three detection spans:

| Span | What it does |
| --- | --- |
| Approach A and approach B | Each runs from the island span away from the crossing. The crossing checks the car closest to the island span. If it is moving toward the crossing and would arrive within the warning time at its current speed, the lights and bell start, then the gates lower. A stationary car or one moving away leaves the crossing inactive. |
| Island span | Covers the road with a margin on both sides. A stationary or moving car on this span keeps the lights on, the bell ringing, and the gates down. |

Approach A and approach B are interchangeable. Each controller has its own warning times. On the base-game map, the lights and bell start 25 seconds before the train reaches the crossing and the gates lower at 20 seconds. Make each approach span at least as long as the distance a train covers during the lights warning time. **Preview** warns when an approach span is shorter or the island span misses the road.

You can leave a circuit alone, set its track, or detach it.

| Setting | Effect |
| --- | --- |
| Omitted | The circuit keeps its coverage without this modification. |
| Selected tracks | Scene Patcher creates three spans along the circuit route you pick. |
| Detached | The crossing stops evaluating the circuit. |

Pick the track explicitly to include it in detection.

## What stays the same

- The map's original spans for an edited or detached circuit stay registered for anything else that uses them. The crossing stops evaluating those spans. A train on the old circuit route no longer triggers that circuit.
- Circuits you leave alone keep detecting trains in both directions.
- Coverage edits affect detection. To move the crossing equipment, set `placement` in the same modification. A crossing coverage modification accepts no `active`. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup).
- Keep at least one circuit or [detection addition](adding-crossing-detection.md) that detects trains. **Detach** is unavailable for the last circuit that still detects trains. The patcher refuses a scene patch file modification that would detach it and leaves detection as it was. In the editor, a circuit with a span that doesn't fit the track doesn't count as detecting trains. When a scene patch file loads, there is one exception. If the file's other circuits or detection additions lost their track, the modification applies without detection.

## Edit coverage in the native map editor

1. Open **Scene Patcher**. Select the crossing controller under **Grade crossing** in the outliner, or use **Select in world**.
2. On the **Connections** tab, select the circuit row under **At this crossing**. If there's only one circuit, Scene Patcher selects it for you.

   The row identifies the circuit by the map's island span. Look for **Map spans**, **Selected tracks**, or **Detached**, followed by the span count and island span length, for example **Map spans · 3 spans, island 8.33 m**. Expand **Details** below that line to see each span's length and endpoints.
3. Under **Change this crossing**, click **Edit circuit**. The editor opens with the current circuit route and island span. For a detached circuit, it shows the spans that **Clear circuit** restores. If the spans don't lie along one track, or lie along a route that turns back at a switch, the editor says so; pick a start and an end to rebuild them. To change the spans, pick a new start or end, or move or resize the island span. Until you do, the circuit keeps its spans.
4. Under **Circuit route**, pick the two ends of the circuit's track. The editor tells you which step comes next.

   1. Click **Pick start**. Click the track at the far end of one approach, away from the crossing, and click **Confirm**. A white bar across the track marks the start.
   2. Click **Pick end**. Click the track past the crossing, at the far end of the other approach, and click **Confirm**. A pink bar across the track marks the end.

   Scene Patcher finds the circuit route between the two ends with the game's route search, which is the search the game uses for a track span. A thin line marks the route, and the editor lists both ends and the track segments between them. A circuit route passes a switch only from the track that leads into the switch onto a branch, or from a branch back onto that track.

   To change one end, click **Pick start** or **Pick end** again. The other end stays where it is. If the new circuit route still passes through the center of the island span, Scene Patcher keeps the island span in place, taking any values you entered into account. If the approach spans need more room, Scene Patcher moves or shortens the island span. Even if the span stays in place, **Center** can change because it measures the distance from the start of the circuit route. In the compact window, the same buttons are in the footer.

   Pick one track per circuit. A crossing over two tracks needs a circuit for each track.
5. Check the island span. Scene Patcher proposes an island span over the road with a margin on both sides. It centers the span on the crossing pad on the circuit route or, if there is no pad, where the road crosses the track. If the editor finds neither, click **Place island**, click the track where the road crosses it, then click **Confirm**.

   To adjust the span, change **Center** or **Length** under **Island span (m)**. **Center** is the distance from the start of the circuit route. You can also click **Place island** and pick a new center on the track. Both approach spans run from the island span to the far ends of the circuit route, so moving or resizing the island span changes them too. Approach A and approach B are interchangeable.
6. Click **Preview** to check the spans against the game's route search without changing detection. The approach spans appear in blue and the island span appears in gold. Under **Detection spans**, check each span's length and endpoints. The island span might read **Island (8.33 m)**. Preview again after each change.

   When a fault blocks **Apply**, follow the instruction in the preview.

   - If the game finds no route between the start and the end, click **Pick start** or **Pick end** and click the track again. Both ends must be on one line of track that a train can run along without reversing: not on the two branches of one switch, not on separate tracks, and not too far apart. For a second track, use **Add detection**.
   - If the route between the start and the end turns back at a switch, no train can run it: it goes from one branch of the switch onto the other. The fault names the two segments where it turns back. Click **Pick start** or **Pick end**, then click the track that leads into that switch instead of one of its branches.
   - If the circuit route starts and ends at the same point, pick one of the ends again, farther from the crossing.
   - If the circuit route is too short for an island span, pick one of the ends again, farther from the crossing. The route needs at least 3 m.
   - If the game takes a different track between the ends of a span, pick the start or the end again, on the track its route search takes or before the other track joins. The game searches for the shortest track between the ends of a span.

   Warnings under **Detection spans** let you apply the circuit. Check what each warning means at the crossing.

   - If the island span misses part of the pad or road, the gates can rise while a car is on that part. Preview gives the location in meters along the circuit route. Move or resize the island span to cover the road.
   - If an approach span is too short, a train at line speed gets less warning. Preview tells you how much track the span lacks. The warning names the button for that side: click **Pick start** or **Pick end**, then click the track farther from the crossing.
   - If a warning says that Scene Patcher couldn't read or check something, Preview didn't make that check. Check that part of the crossing yourself.

   For line speed, Preview uses the lowest limit along the approach span and counts any segment with no limit as 45 mph. Preview uses the crossing controller's own lights warning time. On the base-game map it is 25 seconds, which at 45 mph takes about 503 m of track.

   Some circuits on the base-game map already trigger warnings, including an approach span at Allen and an island span at Andrews. You can still apply those circuits.
7. Click **Apply** to use the previewed coverage. To return to the crossing summary without applying it, click **Close editor**.

If a native or edited circuit already has the previewed coverage, **Apply** stays unavailable and the preview says why. To make a detached circuit detect trains again, click **Preview** and **Apply** with the spans that the editor shows. The circuit uses them as selected tracks. To clear this mod's change, use **Clear circuit**.

To detach a circuit, click **Detach** in its editor. When the preview is ready, the row shows **Still attached until you click Apply**. The circuit route and island span controls close. If the preview marks track in the world, check that it belongs to the selected circuit. Click **Apply** to stop detection on the circuit.

To restore a circuit's coverage without this mod, click **Clear circuit**. Check the preview of the circuit route, island span values, and spans in the world, then click **Apply**. If the mod has nothing to clear, the preview shows the current circuit route and island span. If you changed the circuit route or the island span without applying it, **Detach** and **Clear circuit** ask before they discard your values. To restore coverage for all circuits at this crossing, click **Remove modification** in the footer. Native **Undo** and **Redo** reverse and reapply each change, including changes to spans that Scene Patcher created.

Click **Save** to write the coverage to `Data/scene-patches.json` and set the patcher dependency minimum to `0.5.0` or later in `Info.json`. Scene Patcher rebuilds its spans from the scene patch file when a world loads without duplicating them.

If you remove or rebuild track, a circuit span can refer to a missing segment. **Problems** lists one problem for each circuit or detection addition with spans off the track. It names the circuit as it appears on the **Connections** tab, the spans that can't detect trains, and each segment that is missing or too short.

On the controller's **Connections** tab, pick a new start or end for the circuit or detach it. If the span belongs to a [detection addition](adding-crossing-detection.md), pick a new start or end for the addition or delete it. You can't detach or delete the last circuit that detects trains, or the only circuit left, so pick new tracks for it.

You can make these repairs right after the track edit, without reloading, and repair circuits one at a time. Each row under **At this crossing** says when a circuit has spans that don't fit the track. You can still do this after Save and reload, for a crossing of the map and for a crossing that your mod duplicated. Until you repair a circuit that uses selected tracks, or a detection addition, it stays at the crossing without detecting trains. The crossing keeps its place and its other settings. If no other circuit detects trains, the crossing's lights and gates don't react to trains.

If Scene Patcher can't read the track graph, it shows one note beginning `The patcher couldn't check whether the circuit spans are valid`. It needs the track graph to report problems with the spans.

If an edit fails, the panel tells you whether Scene Patcher restored the previous coverage. If it reports incomplete cleanup, click **Recheck** in the footer and wait for it to succeed, or reload the Map Editor before trying another edit.

### Detection that no longer fits its track

Moving a track node keeps the segment IDs and each span's stored distances. A distance that was valid before the move can fall outside its segment afterward. When you inspect a crossing controller, Scene Patcher checks the existing spans against the current track for two faults the game checks or reports.

- If a span ends outside its segment, for example after the segment gets shorter, the game detects no trains on the span.
- If the game finds no route between the span's ends, it logs the fault, gives the span zero length, and detects no trains on it.

Inspection uses the game's checks for existing circuit spans. To check for short approaches or an island span that misses the road, click **Preview** in the circuit editor. The editor builds a newly picked circuit with approach spans that start at its island span.

To fix either fault, open **Connections**. Click **Edit circuit** to pick a new start or end or to detach the circuit. Click **Edit detection addition** to pick a new start or end for the addition or to delete it. You can't detach or delete the last circuit that detects trains, or the only circuit left, so pick new tracks for it.

After you move a track node, the game keeps the span's existing route until you edit the span or reload the world. Scene Patcher checks the current track, which the game will use after the repair or reload.

For a crossing controller that Scene Patcher can't edit, for example because a script is missing, see **Information** on the **Object** tab. It lists all findings about its circuits, including missing spans, and explains why the editor can't repair the crossing.

Inspection reads the current scene without editing it or storing earlier positions and distances. To check whether the island span still covers the road, click **Edit circuit** and **Preview**.

## Write coverage in the scene patch file

In `modifications`, add an entry for the crossing controller. Set its `component` to `Track.Crossings.GradeCrossingController` and its `structure` to `crossing-coverage-v1`. In `relationships.crossingCoverage.circuits`, use the ID of the map's own island span as the key for each circuit you set.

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

Use your own scene, path, and segment in place of the examples. On this 600 m example segment, `SCrankyAntDetection21`, the island span covers 292 to 308 m from end A. Write each approach span from the island span outward. For each endpoint, set `end` to the segment end that points out of the span and measure `distance` from that end. Use the scene, path, and circuit IDs from the inspected crossing. The field rules are in the [scene patch file v1](scene-patch-file-v1.md#crossing-coverage).

## Multiplayer, later joins and reconnects

Each player's game applies the coverage to its own crossing when its world loads. In Railroader 0.6.3, each player's crossing controller calculates detection from its local circuits. Synchronization of the light, gate, and bell keys is unverified.

When a player joins later or reconnects and loads the map again, Scene Patcher applies each circuit change once in the new world. The other circuits keep the map's spans. If a change fails in one player's game, that game reports it and the other players keep their coverage. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

The patcher's automated tests and the Railroader 0.6.3 code cover this behavior. It remains untested in a multiplayer session.

## Limits

- Clear trains from the affected spans before editing detection. Scene Patcher applies coverage even if a train is on the affected track. Validation covered edits with the spans clear.
- Use a circuit that exists at this crossing. Each segment ID must match one segment and each span endpoint must be within its segment. The patcher refuses a modification that fails any of these checks before changing anything. Other modifications still apply. A circuit in the file whose track is gone when the world loads is an exception. It stays without detecting trains, **Problems** lists it, and the modification's other settings apply.
- Reload the world before editing a crossing whose circuits another source changed or whose native detection spans are no longer registered.
- Research demonstrated detection on one crossing and build. **Preview** calculates the warning distance from line speed and the lights warning time. Actual timing depends on train speed. A train faster than line speed gets less warning.
