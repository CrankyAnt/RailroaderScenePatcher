<!--
SPDX-FileCopyrightText: 2026 CrankyAnt
SPDX-License-Identifier: MIT
-->
# Prototype for mod features

Evidence for [#304](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/304) and its tickets, kept on this branch. The branch has no pull request and is never merged. The spec and the tickets say what to build. This folder shows which facts about the game they rest on.

The code is throwaway: it answers one question at a time, has fixed values in it and no tests. It was built on `main` at 11c64bee and run on 2027-01-01 in Railroader 0.6.3 with Railroader Mod Settings 0.5.0.

"Seen" means observed in the running game. "Code" means read in the code of the game, and not tried.

| Question | Result | Used by |
| --- | --- | --- |
| [Can the settings of a map mod be read?](#reading-the-settings) | Yes, while the map loads | [#336](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/336) |
| [Can one object stand at the place of each mod feature?](#one-object-for-two-mod-features) | Yes, in every state | [#338](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/338) |
| [Can a starter placement follow a setting?](#starter-placement) | Yes, in a new railroad | [#339](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/339) |
| [Does a duplicated crossing detect trains?](#duplicated-crossing) | Yes | [#344](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/344), [#345](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/345) |
| [Can track, objects and ground be hidden in the native map editor?](#hiding-in-the-native-map-editor) | Yes. A switch with one hidden leg isn't solved | [#350](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/350), [#351](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/351) |
| [Does the game's drop-down menu suit the row?](#the-drop-down-menu) | Partly | [#336](https://github.com/CrankyAnt/RailroaderScenePatcher/issues/336) |

## The mod feature row

[mod-feature-row.html](mod-feature-row.html) is a clickable sketch of the row above the tabs, in the size of the compact window. Download it and open it in a browser.

| The row | The list | The feature view |
| --- | --- | --- |
| ![Row with a list, a remove button and an eye](pictures/sketch-row.png) | ![List with Default and two mod features](pictures/sketch-list.png) | ![List with the mod features that the view shows](pictures/sketch-view.png) |

The sketch shows the idea and not the exact form. Where the line comes from in the window is free.

## Reading the settings

`SettingsProbe` builds a data-only script in the scope of the map mod, with `ScriptInterpreterFactory.CreatePackScopedBuilder`. The script calls `modsettings.read` and hands the value back.

Seen:

- On/off settings and choices give the right value, both default and changed. A setting that `dependsOn` or `conflictsWith` blocks gives `false`, and a blocked choice gives its `disabledValue`, while the settings window still shows the saved value.
- The values can be read before the setup of a new game and before the first scene patch file applies. They can't be read when the mods load: `Module 'modsettings' not found`, because Scene Patcher loads before Railroader Mod Settings.
- After **Apply Map Changes**, the script gives the new values and the scene patch file applies again.
- It works in the native map editor. The map mod is known there without being enabled for play.
- Without Railroader Mod Settings, and for a key that doesn't exist, the call throws an exception that can be caught. The player sees nothing.
- The mod load hook runs twice when the native map editor opens, so a hook that is installed there needs a guard.

Not tried: `ModSettings.json` changing while the native map editor is open.

## One object for two mod features

`PartsProbe` picks the entries of the scene patch file by setting before the patcher reads it. The section house in Bryson has a place for the setting `yard` and one for `extra`.

| Both on | `yard` | `extra` | None |
| --- | --- | --- | --- |
| ![Two section houses](pictures/71-both.jpg) | ![One at the yard place](pictures/73-yard-only.jpg) | ![One at the extra place](pictures/74-extra-only.jpg) | ![One at its place in the game](pictures/76-none.jpg) |

Seen: each state was reached with **Apply Map Changes**, and no entry failed. With only `extra` on, the prototype moves the original to that place, so that there is one object.

## Starter placement

The starter locomotive in Bryson has another place for `yard`.

| `yard` on: outside the shed | `yard` off: in the shed |
| --- | --- |
| ![Locomotive outside the shed](pictures/70-starter-yard-on.jpg) | ![Locomotive in the shed](pictures/78-starter-yard-off.jpg) |

Seen: two new company games follow the setting. Not tried: an existing railroad.

Code: the setup of a new game holds a reference to the marker itself. A copy of a starter placement marker is never read.

## Duplicated crossing

| After **Duplicate** | With detection | Train near | Train gone |
| --- | --- | --- | --- |
| ![Copy with a detection problem](pictures/47-placed.jpg) | ![Copy with a detection addition](pictures/52-applied-saved.jpg) | ![Gates and train](pictures/54-train-3.jpg) | ![Gates going up](pictures/54-train-7.jpg) |

Seen:

- The copy starts without detection. After **Add detection**, its gates go down for a train, stay down and go up after it. The bell and the lamps weren't checked.
- The base-game map has 387 track markers. 31 crossings hold crossing pads and two whistle signs each. Three other groups hold track markers, and the outliner shows their signs one by one ([picture](pictures/55-signs.jpg)).
- A copied marker with a new ID and no track gives a warning of the game. A copied marker with the same ID gives no message at all.

Code: a marker registers its ID with the track when it becomes active and removes that ID from every segment when it goes away. Two markers with one ID remove each other's location.

## Hiding in the native map editor

`ViewProbe` puts Harmony prefixes on the methods of `TrackObjectManager` that build track and its ground, and hides map objects with `HiddenMembers`.

| | Shown | Hidden |
| --- | --- | --- |
| Close by | ![Yard track](pictures/20-before-hide.jpg) | ![Yard track hidden, lines stay](pictures/21-hidden.jpg) |
| 54 segments and 34 objects | ![Yard, roads and buildings](pictures/22-wide-shown.jpg) | ![All hidden](pictures/23-wide-hidden.jpg) |

Seen:

- Track, objects, and the ground below track and masks disappear, and come back. The lines and dots of the native map editor stay.
- Hiding adds no Undo step and no unsaved change. After an edit and Save, all files of the map mod are the same with and without hidden things.
- Track stays hidden while a node is moved and after Undo.
- An object that the native map editor builds again comes back into view ([picture](pictures/28-shed-after-reenable.jpg)). It stays hidden only when it is hidden again after `MapObjectSpawner.SpawnOne`.

**Not solved: a switch with one hidden leg.** The prototype hides switches and bumpers by node, so the whole switch disappears, and the other track has a gap there.

Code, as a start for that:

- The track that is drawn comes from `Graph.Visual`, a view over the enabled segments. A switch is drawn where the view has one. A view without the hidden leg could give plain track there.
- Whether a segment is enabled follows from its group and is set again whenever the graph rebuilds its lists, so a change per segment doesn't last.
- Switching a whole group off is state of the game that other functions use too. It can end up in the save of a sandbox railroad.
- Track that is far from the camera is destroyed and built again on return. Hiding the existing objects alone doesn't last either.

Not tried: turntables, bridges, and scene objects.

## The drop-down menu

`MenuProbe` adds five menus to the compact window at 1920 x 1080, with 27 rows and long names.

| After a click on a row | Check mark | Menu |
| --- | --- | --- |
| Nothing | Doesn't change | Stays open |
| `DropdownMenuItem.Configure` on that row | Changes at once | Stays open, keeps its scroll position |
| `DropdownMenu.Configure` with all rows | Changes at once | Loses its height limit and runs off the screen ([picture](pictures/91-c-after.jpg)) |
| Rebuild of the window | Right after opening again | Closes |

Seen:

- The long menu stays on the screen and scrolls ([picture](pictures/82-a-open.jpg)). The wheel doesn't move the camera.
- A submenu opens beside the window ([picture](pictures/96-e-submenu.jpg)). A choice in it closes both menus.
- A click on a row above a track node selects nothing in the native map editor.
- A click outside the open menu closes it and also selects what lies below it in the native map editor ([before](pictures/98-d1-menu-open.jpg), [after](pictures/98-d2-after-outside-click.jpg)).

## Running it

Build the mod as `AGENTS.md` says and install it in a test profile with Railroader Mod Settings 0.5.0 and one of the [test maps](test-maps). Their base is the base-game map.

- `Sp304Parts` is the map mod for the settings, the section house and the starter placement.
- `Sp304Crossing` holds the duplicated crossing with detection.
- `ViewProbe` reads commands such as `hide-track <x> <z> <radius>`, `hide-objects <x> <z> <radius>`, `show-track` and `show-objects` from the file in its `CommandFile` constant.
- All results go to the log of the game, with `[SP304]` in front.
