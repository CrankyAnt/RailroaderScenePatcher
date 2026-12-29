# Changelog

This changelog lists notable changes, newest first.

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
