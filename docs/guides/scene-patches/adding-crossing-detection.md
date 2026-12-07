<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Add detection for extra tracks at an existing crossing

When you add track through an existing grade crossing, add a circuit to detect trains on that track. Use the native map editor or edit `Data/scene-patches.json`.

To change or detach a circuit the crossing already has, see [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md). A detection addition changes only which track the existing crossing detects.

## What an addition is

A detection addition is a new circuit at an existing crossing. It has two approach spans and an island span along one track, its circuit route. Scene Patcher registers those spans and adds the circuit after the crossing's native circuits.

The approach spans extend from the island span away from the crossing. When the car closest to the island span is moving toward it and would arrive within the crossing's warning time, the lights and bell start, then the gates lower. The island span covers the road and keeps the gates down while any car is on it. Approach A and approach B are interchangeable. See [how a crossing detects trains](correcting-crossing-coverage.md#how-a-crossing-detects-trains).

A detection addition needs an ID and the starts and ends of its three spans.

| Part | Meaning |
| --- | --- |
| ID | Choose a name that's unique in your mod's scene patch file. The ID stays the same across loads. Other mods can use the same ID for their own additions. |
| Tracks | Name the track segments where the three spans begin and end. |
| Area | Give the distance along the segment for each span's start and end. |

Pick the track and its limits explicitly. The addition detects only the track you specify.

## What stays the same

- To [correct or detach native circuits](correcting-crossing-coverage.md), edit them in the same modification. An addition leaves their spans and order intact.
- The modification accepts no `active`. To move the crossing equipment, set `placement` in the same modification. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup).
- Keep at least one circuit that detects trains. An addition counts, so you can detach every native circuit if you keep an addition.

## Add detection in the native map editor

1. Open **Scene Patcher**. Select the crossing controller under **Grade crossing** in the outliner, or use **Select in world**.
2. On the **Connections** tab, under **Change this crossing**, click **Add detection**.
3. In **Detection addition ID**, enter an unused ID or click **Generate**. You can edit the generated ID. An example is `SP_Pk3x9qa`, which starts with your [ID prefix](repairing-duplicate-marker-ids.md#use-your-own-id-prefix) and follows the pattern of the game's span IDs. Editing the prefix here affects only this addition's ID.
4. Under **Circuit route**, click **Pick circuit route**.

   1. Click the far end of approach A on the track and click **Confirm**.
   2. Click the next track segment and click **Confirm**. Repeat in order for each segment before the last one. A thin line marks the segments you confirmed. Through a switch, pick from the track that leads into the switch onto a branch, or from the branch back onto that track.
   3. On the last segment, click the far end of approach B. Click **Confirm**, then **Finish route**.

   To use a whole segment as the circuit route, click it once, click **Confirm**, then click **Finish route**. In the compact window, **Finish route** replaces **Cancel** while you pick segments.

   Add one circuit per track. For two extra tracks, add two circuits.
5. Check the island span. Scene Patcher proposes an island span over the road with a margin on both sides. It centers the span on the crossing pad on the circuit route or, if there is no pad, where the road crosses the track. If the editor finds neither, click **Place island**, click the track where the road crosses it, then click **Confirm**.

   To adjust the span, change **Center** or **Length** under **Island span (m)**. **Center** is the distance from the start of the circuit route. You can also click **Place island** and pick a new center on the track. Both approach spans run from the island span to the far ends of the circuit route, so moving or resizing the island span changes them too. Approach A and approach B are interchangeable.
6. Click **Preview** to check the spans against the game's route search without changing detection. The approach spans appear in blue and the island span appears in gold. Under **Detection spans**, check each span's length and endpoints. The island span might read **Island (8.33 m)**. Preview again after each change.

   When a fault blocks **Apply**, follow the instruction in the preview.

   - If two consecutive segments don't join, pick the circuit route again and include every segment between them.
   - If a segment branches off at a point you've already passed, pick one track and use **Add detection** for the other.
   - If the circuit route goes between branches of a switch, trains can't follow it. Pick through the track that leads into the switch. Preview can report this fault even if you skip the segments between the branches.
   - If the game takes a different track between the ends of a span, pick the track its route search takes or end the circuit route before the other track joins. The game searches for the shortest track between the ends of a span.

   Warnings under **Detection spans** let you apply the circuit. Check what each warning means at the crossing.

   - If the island span misses part of the pad or road, the gates can rise while a car is on that part. Preview gives the location in meters along the circuit route. Move or resize the island span to cover the road.
   - If an approach span is too short, a train at line speed gets less warning. Preview tells you how much track the span lacks. Pick a circuit route that extends farther from the crossing on that side.

   For line speed, Preview uses the lowest limit along the approach span and counts any segment with no limit as 45 mph. Preview uses the crossing controller's own lights warning time. On the base-game map it is 25 seconds, which at 45 mph takes about 503 m of track.
7. Click **Apply** to add the detection. To return to the crossing summary without adding it, click **Close editor**.

To change an addition, select its row under **At this crossing** and click **Edit detection addition** under **Change this crossing**. The editor opens with the current circuit route and island span. Pick a different circuit route or change the island span, then click **Preview** and **Apply**. Scene Patcher keeps the circuit and replaces its spans. The row shows the span count and the island span's length. Expand **Details** to see each span's length and endpoints.

To delete an addition, select its row and click **Edit detection addition**. Click **Delete** to preview the removal, then click **Apply**. Scene Patcher removes the circuit and its spans. The remaining circuits keep their coverage.

Click **Remove modification** in the footer to remove this mod's additions at the crossing and restore the coverage without this modification.

Native Undo and Redo reverse and repeat each applied change. Undo of an addition removes its circuit and spans. Undo of a deletion builds them again.

Click **Save** to write the addition to `Data/scene-patches.json` and set the patcher dependency minimum to `0.5.0` or later in `Info.json`. Scene Patcher builds the circuit and spans from the scene patch file when a world loads. It reuses them if they are still present on a later load.

If an edit fails, the panel tells you whether Scene Patcher restored the previous state. If it couldn't remove a span it added, click **Recheck** in the footer and wait for it to succeed, or reload the Map Editor before trying another edit.

## Write an addition in the scene patch file

In `modifications`, add an entry for the crossing controller. Set its `component` to `Track.Crossings.GradeCrossingController` and its `structure` to `crossing-coverage-v1`. In `relationships.crossingCoverage.additions`, use the addition's ID as the key and its three spans as the value.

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
      "additions": {
        "third-track": {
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

Use your own scene, path, and segment in place of the examples. On this 600 m example segment, `SCrankyAntDetection21`, the island span covers 292 to 308 m from end A. Write each approach span from the island span outward. For each endpoint, set `end` to the segment end that points out of the span and measure `distance` from that end. Use the scene and path from the inspected crossing and the IDs of your own segments. The field rules are in the [scene patch file v1](scene-patch-file-v1.md#detection-additions).

To delete an addition, remove its entry from `additions`. If it was the last entry, remove `additions` too. An empty `additions` object is invalid. To apply another modification first, include its ID in `dependsOn`. The order in the file does not set dependencies.

## Multiplayer, later joins and reconnects

Each player's game builds the addition in its own world when that world loads. In Railroader 0.6.3, each player's crossing controller calculates detection from its local circuits. Synchronization of the light, gate, and bell keys is unverified.

When a player joins later or reconnects and loads the map again, Scene Patcher builds the addition once in the new world with the same ID. If the addition fails in one player's game, that game reports the failure and the other players keep their detection. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

The patcher's automated tests and the Railroader 0.6.3 code cover this behavior. It remains untested in a multiplayer session.

## Limits

- An addition ID may appear in one modification of the scene patch file. If two modifications use the same ID, both fail and the other modifications still apply.
- Each segment ID must match one segment. Each endpoint must be on its segment, and each span must have length. The patcher checks these before changing detection.
- Clear trains from the affected spans before making an edit. Scene Patcher applies the edit even when a train is on a span.
- In the Map Editor, the three spans come from one circuit route and meet at the island span. For spans you write by hand, check that the spans meet at the island span. Scene Patcher checks each span on its own for valid track, registration, and length.
- If another source changed a crossing's circuits, reload the world before editing it.
- Research demonstrated added detection in both directions on one crossing and build. **Preview** calculates warning distance from the lights warning time and line speed. Check timing in play to see how the crossing warns a moving train.
