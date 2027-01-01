# Changelog

This changelog lists notable changes, newest first.

## 1.2.0 - 2027-01-01

**Players.** You need the Scene Patcher version a mod requires or a newer one.

**Map modders.** Mods made with an earlier version of Scene Patcher keep working without an update.

When you save a mod in 1.2.0, Scene Patcher raises the required version only if the mod uses something that needs 1.2.0.

### Editor overhaul

This release redesigns the Scene Patcher window so editing takes less work. (Thanks to [Katertje](https://www.nexusmods.com/railroader/users/146926923) for feedback.)

- Editing takes fewer clicks. Select an object or a whole group in the world, then drag, type, or select a track.
- Changes apply at once, with **Apply** removed for most edits. Crossing circuits still use **Apply**.
- Four fixed tabs show only controls that work for the selected object, with a **Repair** button for each problem.
- The compact window uses the same tabs and keeps its own position and height.
- The Map Editor stays usable while an object is selected.
- Hold left Alt to turn **Select in world** on until release. Change the key in **Preferences > Mods** or **Bindings**.
- The Map Editor's deselect key (default O) also clears Scene Patcher's selection and turns **Select in world** off.
- Removed Guided mode, **Confirm**, **Clear activity**, and **Preview** for crossing circuits.

### Fixes

- A disabled station building no longer stays visible in play after you move one of the station's parts.
- Outliner searches for words such as "whittier" no longer list every object on the base-game map.
- After you undo a replacement ID, you can edit signs and other track markers without reloading the map.
- Track clicks for **Snap**, **Follow**, and **Track** now work while the terrain brush or **Tiles** is active in the Map Editor.
- "In progress..." no longer covers the Scene Patcher window for several seconds after a track edit in the Map Editor.
- The outliner no longer goes empty for a moment after track edits, Undo, or Redo.
- Pressing Esc while **Duplicate** is open now cancels **Duplicate** instead of opening the pause menu.
- In the Scene Patcher window, Esc restores an active field's old value or closes a list instead of opening the pause menu.
- Clicking a move arrow or rotate ring no longer moves or rotates an object slightly or counts as an edit. Drag instead.
- Move arrows, rotate rings, and the crossing pad's track arrow now reappear on their own after **Wait** in the clock window.
- Crossing markers, and sometimes other object markers, no longer jump out of place briefly while the camera is still.
- Opening the outliner in a taller compact window no longer shrinks the tab. The outliner now appears below the tab.
- The compact window now opens at the right size after a UI scale change without a game restart.
- **Follow** no longer shows "Nothing" while you select another track.
- Undo no longer names a track after you set an object to follow a node.

## 1.1.0 - 2026-12-29

### New features

- Added milestone support. Link objects to a milestone so they appear or disappear when it starts, during construction or when it's completed. Players need version 1.1.0 for mods that use this. See [Milestones](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/Milestones) on the Wiki.
- Added two Wiki pages about milestones and updated the existing pages.

### Fixes and performance

- Fixed messages that stayed in the window after Undo or Redo.
- Fixed a **Fit** warning that appeared while all names were already visible.
- Fixed a track label that stayed in the world after you canceled the choice.
- Improved the performance of tracks, frames and markers drawn in the world.

## 1.0.0 - 2026-12-25

First release.

- Change signs, light poles, crossings, bridges, stations and other objects that Railroader's Map Editor can't edit. Railroad signals (CTC) aren't supported yet.
- Move objects, turn them off or copy them to another place.
- Let objects such as bridges and signs follow the track.
- Build your own crossings or edit existing ones, including the road surface, crossbucks, gates, bell and train detection.
- See which objects a track change broke, and link them to the new track.
- Choose where the first cars and the player start in a new game.
- Use Scene Patcher together with RR Editor Tools. Tested with version 0.24.1.

The [Scene Patcher Wiki](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki) shows every task step by step.
