<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Add detection for extra tracks at an existing crossing

When you add a track through an existing grade crossing, add detection so the crossing can detect trains on that track. You can do this in the native map editor or in `Data/scene-patches.json`.

To move a circuit from an old route to another track, or to detach a circuit, see [correct the detection coverage of an existing crossing](correcting-crossing-coverage.md). Adding detection doesn't create a crossing or change lights, gates, bells, models, signals, CTC, or interlocking.

## What an addition is

A crossing controller evaluates circuits, each with an approach A span, an island span, and an approach B span along one track, its circuit route. A detection addition is another circuit with three spans of its own. The patcher builds it, registers its spans in the track graph, and adds it after the controller's native circuits.

The approach spans run from the island span away from the crossing. A car on one that moves toward the crossing turns on the lights and bell, and later lowers the gates, when it would reach the crossing within the crossing's warning time. The island span covers the road; while any car is on it, the gates stay down. Approach A and approach B are interchangeable. See [how a crossing detects trains](correcting-crossing-coverage.md#how-a-crossing-detects-trains).

Define an addition with an ID, tracks, and an area:

| Part | Meaning |
| --- | --- |
| ID | A name you choose. It is unique in your mod's scene patch file and stays the same across loads. Another mod can use the same ID without affecting yours. |
| Tracks | The track segments the three spans lie on. You name each segment. |
| Area | The distances along those segments where each span starts and ends. |

You must specify the tracks and area. The patcher doesn't choose them from nearby track, and an addition detects only tracks you name.

## What stays the same

- The crossing's native circuits keep their spans, their order, and their function. You can still [correct or detach them](correcting-crossing-coverage.md) in the same modification.
- Adding detection doesn't move or change the crossing object, its equipment, or its activity. The modification accepts no `active`. A `placement` in the same modification moves the grade-crossing setup as a whole and leaves its detection unchanged. See [move or rotate the whole grade-crossing setup](moving-crossing-equipment.md#move-or-rotate-the-whole-grade-crossing-setup).
- The crossing keeps at least one circuit or addition that detects trains. An addition counts, so you can detach every native circuit while an addition remains. Deleting the last one is refused.

## Add detection in the native map editor

1. Open the Scene Patcher panel and inspect the crossing controller. Select it under **Grade crossing** in the outliner or click **Select in world** to select it in the world.
2. On the **Connections** tab, under **Change this crossing**, click **Add detection**.
3. Type an ID in **Detection addition ID**, or click **Generate** to fill the field with an unused ID, such as `SP_Pk3x9qa`. You can edit the generated ID. Like a generated marker ID, it starts with your [ID prefix](repairing-duplicate-marker-ids.md#use-your-own-id-prefix); the rest follows the style of the game's own detection span IDs. Changing the prefix in a detection addition ID doesn't change the prefix that Scene Patcher remembers.
4. Under **Circuit route**, click **Pick circuit route**. A circuit detects trains on one track, so pick that track once, from one end of the route to the other:

   1. Click the track where the route starts, then click **Confirm**. This click is the far end of approach A.
   2. Click each next track segment in order and click **Confirm** after each one. A thin line on the track shows what you picked. You can pick through a switch, from the track that leads into it onto one of its branches or back.
   3. Click the last segment where the route ends, click **Confirm**, then click **Finish route**. This click is the far end of approach B.

   For a route on one track segment, click that segment once, click **Confirm**, then click **Finish route**. The route then covers the whole segment. In the compact window, **Finish route** takes the place of **Cancel** while you pick the route.

   A crossing over two tracks has a circuit for each track. Pick one track per circuit, and add a second detection addition for a second track.
5. Check the island span. The patcher proposes one that covers the road with a margin. It centers the island span on the crossing pad on the route. Without a pad on the route it uses the place where a road crosses the route. Without either, the editor says that no crossing pad or road lies on the route: click **Place island**, click the route where the road crosses it, then click **Confirm**.

   To move or resize the island span, change **Center** and **Length** under **Island span (m)**, or click **Place island** and click another place on the route. **Center** counts in meters from the start of the route. Both approach spans start at the island span and run to the far ends of the route, so they follow each change. Approach A and approach B are interchangeable.
6. Click **Preview**. Preview is a dry run of **Apply**: it derives the three spans, checks them against the game's route search, and changes nothing. The world shows both approach spans in blue and the island span in gold, and **Detection spans** lists each span with its length and endpoints, such as **Island (8.33 m)**. Click **Preview** again after each change.

   Preview names each fault that blocks **Apply** and says what to do:

   - A gap: two track segments you picked one after the other don't join. Pick the route again and include every segment between them.
   - A fork: a segment leaves the route at a place the route has already passed. Pick the route along one track and use **Add detection** for the other.
   - A step from one branch of a switch to the other, also when you skip the track segments between the two branches. No train can run that way. Pick the route through the track that leads into the switch.
   - A route that the game's route search doesn't follow. The game takes the shortest track between the two ends of a span. Pick the route along that track, or end the route before the other track joins.

   Preview also warns about two faults that the game accepts. A warning doesn't block **Apply**. The warnings appear under **Detection spans**:

   - The island span doesn't cover the crossing pad or the road on the circuit route. Preview names where the pad or the road lies, in meters along the circuit route. A car that stands on the uncovered part of the road doesn't hold the gates down, so they can rise while it's there. Move or resize the island span to cover the road.
   - An approach span is shorter than the distance that a train covers at line speed in the crossing's lights warning time. Preview names how much shorter it is. A train at line speed then gets the lights, the bell, and the gates late. Pick a circuit route that runs further from the crossing on that side.

   Line speed is the lowest track speed limit along the approach span, or 45 mph where no track sets one. The lights warning time is the crossing controller's own setting; on the base-game map it's 25 seconds, which at 45 mph is about 503 m.
7. Click **Apply** to use the previewed tracks, or click **Close editor** to return to the crossing summary without applying the change.

To change an addition's tracks, select its row under **At this crossing**, then click **Edit detection addition** under **Change this crossing**. The editor opens with the addition's current circuit route and island span, and **Apply** stays inactive until you pick another route or move or resize the island span. Make the change, click **Preview**, then click **Apply**. The patcher replaces the spans and keeps the circuit. The row shows the number of spans and the island span's length. To inspect each span's length and endpoints, expand **Details** in its row.

To delete an addition, select its row and click **Edit detection addition**. Click **Delete** to preview the removal, then click **Apply**. The patcher removes the circuit from the crossing and unregisters and removes its spans. Other additions and the native circuits keep their coverage.

**Remove modification** in the footer deletes every addition of the crossing and returns its native circuits to the coverage they have without your mod.

Native Undo and Redo reverse and repeat each applied change. Undo of an addition removes its circuit and spans. Undo of a deletion builds them again.

Save writes the addition to `Data/scene-patches.json` and raises the patcher dependency in `Info.json` to `>=0.5.0`. The game does not save the added circuit or its spans in map data. The patcher builds them from the scene patch file on every load, and a repeated load reuses what it already built.

If an edit fails, the panel reports whether the prior state was restored. When the patcher cannot remove a span it built, the crossing refuses further edits until **Recheck** in the footer succeeds or the native map editor reloads.

## Write an addition in the scene patch file

Target the crossing controller with `component` set to `Track.Crossings.GradeCrossingController` and `structure` set to `crossing-coverage-v1`. In `relationships.crossingCoverage.additions`, use the addition's ID as a key and its three spans as the value. Put the modification itself under its ID in `modifications`:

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

The scene, path, and segment in this example are placeholders. In this example, `SCrankyAntDetection21` is 600 m long and the island lies 292 to 308 m from its end A. Each span is written in the form the game uses: each approach starts at the island and runs away from it, and each `end` is the segment end that points out of the span, with `distance` counted from that end. Use the scene and path from the inspected crossing and the IDs of your own segments. The field rules are in the [scene patch file v1](scene-patch-file-v1.md#detection-additions).

To delete an addition, remove its member from `additions`. If it was the last one, remove `additions` too, because an empty `additions` object is invalid. An addition exists only while the scene patch file lists it. To make one modification wait for another, name it in `dependsOn`. The order of the keys in the file has no effect.

## Multiplayer, later joins and reconnects

Each player's game builds the addition in its own world when that world loads. In Railroader 0.6.3, a crossing controller computes its detection in each player's own game using that game's own circuits. Whether the crossing's light, gate, and bell keys also reach other players hasn't been determined.

A player who joins later or reconnects loads the map again. The patcher builds the addition once in the newly loaded world, under the same addition ID, and nothing of the earlier session stays behind. If the addition fails in one player's game, that game reports it, and the other players keep their detection. See [application on each peer](scene-patch-file-v1.md#application-on-each-peer).

These statements are based on the patcher's automated tests and the code of Railroader 0.6.3. They haven't been tested in a multiplayer session.

## Limits

- An addition ID may appear in one modification of the scene patch file. If two modifications use the same ID, both fail and the other modifications still apply.
- A missing segment, a segment ID that matches more than one segment, a distance outside its segment, and a span without length are refused before anything changes.
- The patcher does not check whether trains occupy the affected spans. Make edits in scene patch editing with those spans clear.
- In the native map editor, the three spans come from one circuit route, so they meet at the island span. The patcher does not check this for spans that you write in `Data/scene-patches.json` by hand. There it checks that each span resolves, registers, and covers track.
- A crossing whose circuits were changed by something other than this patcher is refused until the world reloads.
- Research demonstrated added detection in both directions on one crossing and build. **Preview** compares each approach span with the distance covered in the lights warning time at line speed. It doesn't measure the timing in play.
