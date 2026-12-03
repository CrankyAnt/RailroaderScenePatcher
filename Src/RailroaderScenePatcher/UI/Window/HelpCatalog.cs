// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    internal static class HelpCatalog {
        internal sealed class HelpText {
            internal string Title, Intro;
            internal string[][] Terms, Guides;
        }

        internal static readonly Dictionary<string, HelpText> Regions = new Dictionary<string, HelpText> {
            ["main"] = new HelpText { Title = "Scene Patcher help", Intro = "Use Scene Patcher to edit scene objects, then click Save in the Map Editor.",
                Terms = new[] {
                    new[] { "Save", "Click Save in the Map Editor to write the map data. Save also writes the scene patch file (Data/scene-patches.json) and the patcher dependency in Info.json. Save never reloads the map." },
                    new[] { "Title bar", "Reset layout restores the window position and outliner width. Session details shows information about this editing session. Click Compact window to switch to the narrow side rail. Click Full window to switch back." },
                    new[] { "Clear", "Click Clear or select the inspected object's row again to end the inspection and cancel any pending world choice, gizmo, or snap. Applied changes stay. During the Values or Review step in Guided mode, either action is available only while a world choice is pending. It cancels the choice and keeps the target and draft. To cancel the task, return to Inspector. With the pointer over this window, press Escape to close an open choice list first. Press Escape again to cancel a drag, a pending world choice, a gizmo, or a snap, one action per press. Escape keeps the inspection and guided task." },
                    new[] { "Undo and Redo", "Every completed edit here is one Undo step. Use Undo and Redo in the Map Editor." },
                    new[] { "Refresh", "Click Refresh to read the scene again without changing it. Do this after an edit, Undo, or Redo in the Map Editor. The patcher refuses edits while the inventory is stale." },
                    new[] { "Map Editor reload", "Reloading the Map Editor clears the Undo and Redo history. Leaving the Map Editor discards unsaved work." },
                    new[] { "Current, Stale, Paused, Saved, Unsaved, Blocked", "The lamps above the outliner show whether the inventory is up to date and whether you need to save. If you see Paused, follow the instructions in Version choice, Repair, or Import before inspecting objects. Blocked means Save is unavailable. Hover over a lamp for details." },
                    new[] { "* and +", "* marks an object this mod changes. + marks an object this mod adds. The Unsaved lamp tells you when to save." },
                    new[] { "Footer", "In the full window, Remove modification, Recheck, and Guide appear below the messages on every tab. The compact window shows Recheck and Guide only on the Changes tab. Remove modification is available only in the full window. Each tab's own actions appear at the bottom of that tab." },
                    new[] { "Failed edit", "A refused edit changes nothing. If an edit fails after it starts, the patcher restores the object to its previous state. If the patcher can't verify the restoration, the message tells you what remains. You can edit again once Recheck succeeds or you reload the Map Editor. Click Guide to open the guide for the action that failed." } },
                Guides = new[] { new[] { "Modder manual", "modder-manual.md" }, new[] { "Guided tasks", "completing-guided-tasks.md" }, new[] { "Scene patch file reference", "scene-patch-file-v1.md" } } },
            ["outliner"] = new HelpText { Title = "Outliner", Intro = "Find an object in the outliner or select it in the world to inspect it.",
                Terms = new[] {
                    new[] { "Search", "Search by name, path, family, binding ID, dependency, problem, category, kind, place, or crossing." },
                    new[] { "By category", "The first view icon lists objects by category, then by kind and place. When objects in a category share a kind, they appear under that kind. For example, Bridge can list Rail bridges and Road bridges, and Sign can list Speed signs and Whistle signs." },
                    new[] { "By place", "The second view icon lists objects by where they stand, with the same categories and kinds under each place. With no search or filter, the outliner lists every place the game names, even places with no objects." },
                    new[] { "Place", "The outliner uses the place named in the object's name or hierarchy path. Otherwise, it uses the nearest place the game names." },
                    new[] { "Changed", "Lists objects this mod changes (*) or adds (+). If the patcher refuses a modification, the row shows × instead. Open the object's Changes tab for the reason." },
                    new[] { "Disabled", "Lists objects that are themselves switched off, whether or not their parents are active. Problems usually leaves them out. See the exception for starter placement markers below." },
                    new[] { "Problems", "Lists objects with detected problems you can repair here. Each of those objects has a ! marker. For example, the game may need a binding it can't use, a binding may refer to a segment that no longer exists, or the game may be unable to use a crossing detection span. Edit limits and things the inspection couldn't read are separate from detected problems. This filter leaves out objects that are themselves switched off. A starter placement marker can still appear here if the game uses it and its track location has a problem. Even without a detected problem, an object may be in the wrong place or use the wrong track." },
                    new[] { "Groups and crossings", "The outliner lists a group's parts and a crossing controller's lights, gates, bells, pads, and detection spans beneath their respective rows. For a crossing without a controller, its crossbucks and pads appear beneath a single row. Select that row to move or rotate the whole crossing on the Placement tab, or click Focus to go to the crossing." },
                    new[] { "Spawn point", "Players can start at a scene spawn point, teleport to it, or return to it after rescue. Edit native spawns in the Map Editor's Spawns category." },
                    new[] { StarterPlacements.Family, "An active new-game setup uses these markers' track locations to place its starting cars. The marker's own position has no effect. Click Focus to move the camera to where the cars stand." },
                    new[] { StationMapIconRules.Family, "These icons show stations on the map. After moving a station in the Map Editor, move its icon to the station's new location." },
                    new[] { "Inspection only", "The patcher has no edit for this kind of object yet, and the Map Editor doesn't edit it. The outliner lists it under its category with no problem marker. The Object tab explains why it isn't supported yet." },
                    new[] { InventoryPresentationState.NoEditableObjectsTerm, "The outliner shows this message when every scene object the patcher checks for editing is one the game creates while the map is running. The patcher can't edit any objects on this map." },
                    new[] { "Dimmed rows", "A group row is dimmed when its parts match the search but the group itself doesn't." },
                    new[] { "Focus", "Moves the camera to the inspected object, the starting point of a car placement, or the selected crossing." },
                    new[] { "Fit names", "Sets the column width to fit most names. Drag the divider to adjust the width." } },
                Guides = new[] { new[] { "Inspecting objects", "inspect-scene-objects.md" }, new[] { "Selecting in the world", "select-world-targets.md" } } },
            [ScenePatcherUi.ObjectTab] = new HelpText { Title = "Object", Intro = "Before you edit an object, check its state, problems, and dependencies.",
                Terms = new[] {
                    new[] { "Supported edits", "Available lists the edits you can use. Each bullet under Unavailable gives a reason and the edits it applies to. Hover over a disabled control to see the same reason. These reasons explain edit limits. Look under Detected problems for problems found on the object." },
                    new[] { "Placement limits", "Mileposts, crossing masts and bells, and road bridges use fixed placement. A bell's sound has no direction. The crossing pad follows its track binding. To move it, change the binding on the Connections tab. To make a rail bridge follow, place it under its track and use Follow. To reposition a road bridge, edit its road in the Map Editor, then move the bridge onto it. Moving a construction controller has no effect in the game. Move the bridge or its parts. Starting cars use the starter placement marker's track location. Moving the marker itself has no effect. Set the track location to change where the cars start." },
                    new[] { "Activity set by the game", "The game switches these objects on or off through a track group, camera distance, progression, a map feature, or bridge construction. When available, Clear activity gives control back to the object's track group. To change a bridge's visibility, disable the bridge or its parts directly. Disabling its construction controller won't hide the bridge." },
                    new[] { "Edit elsewhere", "To change which tracks a detection span covers, use the crossing controller's Connections tab. Edit a marker on its milepost or crossing pad. Edit construction segments on their group. Edit track markers and spawn points one at a time. Edit each map icon separately. Edit station click spots in the Map Editor. A group that contains a construction controller outside a rail bridge can't be edited as a whole. If the path names a group, edit the whole group. If an object only controls whether its parts are visible, edit the parts directly. If it only contains other groups, edit those groups directly." },
                    new[] { "Not supported", "Some objects and structures have no supported edits. The patcher also refuses an edit if it can't tell the object apart from others at the same hierarchy path. A replacement marker ID is available only for a Generic track marker that shares its ID with another object or already has a replacement ID. Start derailed is available only when one car placement uses the marker. You can edit track bindings for markers, mileposts, and crossing pads. Some game builds can't enable a bell again." },
                    new[] { "Blocked for now", "An edit may be blocked if the patcher can't read the information it needs, the scene isn't loaded, or the game doesn't provide the support the edit needs. A related object can block the edit too. For example, the object's parent may be inactive, an attached object may be out of date, or its crossing controller may be disabled." },
                    new[] { "Detected problems", "Lists the problems the inspection found that you can repair with the patcher. Each entry tells you how to fix the problem. A crossing controller's detection span can end outside its track segment or have no track route between its ends. Either problem prevents the game from detecting trains on that span." },
                    new[] { "Information", "Lists findings the patcher can't repair on this object, with the reason for each. One example is a detection finding on a crossing controller you can't edit." },
                    new[] { "Inspection notes", "Lists what the inspection couldn't read or check. The patcher can't repair these, so they don't appear under Detected problems." },
                    new[] { "Enabled", "Shows whether the object is active. Click Disable to keep it inactive. Click Clear activity to return it to its underlying activity." },
                    new[] { "Track group", "A track group switches some markers on or off. Click Disable to keep the marker inactive. Click Clear activity to let the track group control it again." },
                    new[] { "Dependencies", "Shows direct links to what uses this object or changes with it, such as track locations, terrain masks, and visibility. The short view shows the relative path of each object in the hierarchy and lists its components. Click the triangle beside the heading to see the full lines." },
                    new[] { "Runtime state", "Shows whether the game switches parts of the object on or off while it runs. These changes don't make the inventory stale. As with Dependencies, click the triangle beside the heading to switch between the short view and the full lines." },
                    new[] { "Copy ID", "Copies the object's ID, placement, and the map ID needed by the scene patch file." },
                    new[] { "Duplicate", "Creates a mod object from this object. Click Place to show a ghost that follows the pointer, then left-click the ground to place the mod object. To keep it unplaced, click Release or press Esc to hide the ghost. Click Cancel to discard it. If you select another object in the outliner before placing it, the window asks whether to cancel Duplicate. After placing it, you can edit it like any other object. Click Remove modification to remove it. The original stays as it is." },
                    new[] { SceneFamilies.CrossingMast, "Duplicate creates a mod object with the mast's lights and gate. The mod object joins the nearest crossing controller within 100 m. If the nearest controllers are equally close, select one and click Place." } },
                Guides = new[] { new[] { "Inspecting objects", "inspect-scene-objects.md" }, new[] { "Following a track and group activity", "following-track.md" }, new[] { "Duplicating objects", "duplicating-scene-objects.md" } } },
            [ScenePatcherUi.PlacementTab] = new HelpText { Title = "Placement", Intro = "Move or rotate the object without changing its logical binding.",
                Terms = new[] {
                    new[] { "Numeric", "Enter the position in map coordinates and the rotation in degrees." },
                    new[] { "Gizmo", "In Gizmo mode, the Map Editor's gizmo appears on the object. Choose Move or Rotate, then drag a handle. The fields update to show the placement as you drag. Each release is one Undo step. Press Escape during a drag to restore the placement you started from." },
                    new[] { "Snap", "Moves the object onto a track or endpoint once. Click Track or Node, click in the world, then click Confirm and Apply. Click Discard to drop a prepared snap. The object keeps its rotation and binding. Save records fixed coordinates." },
                    new[] { "Follow", "Keeps the object's current placement relative to a track or endpoint. Click Track or Node, click in the world, then click Confirm and Start. The object moves with the track until you click Stop." },
                    new[] { "Bridges and location signs", "Moving a bridge moves the whole bridge. Its track scenery stays in place. Moving a location sign or an object that has a scene ground mask regenerates its terrain output." },
                    new[] { "Groups and parts", "A part with a fixed placement moves and rotates with its group. It keeps the same position and rotation relative to the group and keeps its own <b>Enabled</b> setting. For parts such as crossing pads, the track binding still determines where the part goes." },
                    new[] { "Spawn points", "The game uses a spawn point's current location whenever a player starts, is rescued, or teleports. The game offers a disabled spawn point only through a start setup that names it. A duplicated spawn point has lower priority than the map's spawn points. Enter a name in Teleport name on the Object tab and click Set so players can find the spawn point and teleport there." } },
                Guides = new[] { new[] { "Fixed placement", RecoveryGuidance.NumericPlacementGuide }, new[] { "Transform gizmos", "using-transform-gizmos.md" }, new[] { "Snapping", "snapping-to-track.md" },
                    new[] { "Following a track", "following-track.md" }, new[] { "Bridges", "placing-bridges.md" }, new[] { "Location signs", "moving-location-signs.md" }, new[] { "Groups and parts", "moving-scene-objects.md" }, new[] { "Spawn points", "moving-spawn-points.md" },
                    new[] { "Station map icons", "moving-station-map-icons.md" }, new[] { "Existing crossing equipment", "moving-crossing-equipment.md" } } },
            [ScenePatcherUi.ConnectionsTab] = new HelpText { Title = "Connections", Intro = "See what the object is connected to and which connections you can change.",
                Terms = new[] {
                    new[] { "Track binding", "The track location where the game registers a marker. Changing the binding leaves the object in place." },
                    new[] { "Replacement targets", "Select a target in the world, check its ID, then click Confirm. Confirm changes nothing. The connection changes only when you click Set or Apply." },
                    new[] { "Set, Detach, Clear binding", "Click Set to register the marker at the location you entered. Click Detach to remove it from the track. Click Clear binding to restore its underlying binding." },
                    new[] { "At this crossing", "Select a circuit to mark its detection in the world. Open Details to read its spans and endpoints. Open Map equipment to see the lights, gates, and bell." },
                    new[] { "Change this crossing", "Click Edit circuit to open both approaches and the island. Click Pick track beside an endpoint and confirm a track in the world, or enter the location in the fields. Click Close editor to return to the summary." },
                    new[] { "Preview crossing coverage", "Click Preview to check the segments, endpoint distances, and routes. Follow the blue line through each switch and check where the island crosses the road. Read the result in the message area, then click Apply when the preview covers the intended track. Preview again after changing a field." },
                    new[] { "Detection addition", "Click Add detection to give a track its own circuit. Enter an ID or click Generate, then fill the endpoints for both approaches and the island. Select an existing addition and click Edit detection addition to change it or prepare its deletion." },
                    new[] { "Bell sound", "Under Change this crossing, choose None, Default, or a Bell definition from the edited map mod or a loaded dependency. Click Save in the Map Editor to keep the choice." },
                    new[] { "Crossing pad", "A pad uses its marker's binding. Setting the binding rebuilds the pad along the track at that location and leaves the pad object in place. To hide the pad, disable it. Detach is unavailable." },
                    new[] { "Milepost", "Set a milepost's track binding to register its marker at that track location. The post stays in place and keeps its model and mile value." },
                    new[] { "Replacement marker ID", "The game uses this ID to register the marker's track location. If scene markers share an ID, changing one removes all their registrations. The patcher therefore refuses changes to Enabled, the binding, and Follow. Click Generate or enter an unused ID, then click Set replacement ID. This marker gets the new ID and the others keep their registrations. Click Clear replacement ID to restore the underlying ID." },
                    new[] { "Construction segments", "The game shows parts of a rail bridge according to the construction state of these track segments. After splitting or replacing the bridge's track in the Map Editor, select the new segments and click Set. Detach is unavailable. Click Clear segments to restore the underlying segments." } },
                Guides = new[] { new[] { "Track bindings", "repairing-track-bindings.md" }, new[] { "Marker IDs", "repairing-duplicate-marker-ids.md" }, new[] { "Mileposts", "repositioning-mileposts.md" }, new[] { "Crossing pads", "rebinding-crossing-pads.md" }, new[] { "Crossing coverage", "correcting-crossing-coverage.md" }, new[] { "Adding detection", "adding-crossing-detection.md" }, new[] { "Construction segments", "repairing-construction-segments.md" }, new[] { "Starter placement", "placing-starter-markers.md" }, new[] { "Selecting in the world", "select-world-targets.md" } } },
            [ScenePatcherUi.ChangesTab] = new HelpText { Title = "Changes", Intro = "See what this mod changes on the object and finish any work that's still pending.",
                Terms = new[] {
                    new[] { "Remove modification", "Removes this mod's modification and restores the object's underlying state. It doesn't restore an earlier patched position." },
                    new[] { "Recheck", "After a failed edit, click Recheck to compare the object with the scene patch file. Once they agree, you can edit the object again." },
                    new[] { "Terrain output", "The game regenerates terrain output after you move a board or a ground mask. Save doesn't write that output. Click Retry to ask the game to rebuild it." } },
                Guides = new[] { new[] { "Editing in the Map Editor", "editing-placement-in-the-map-editor.md" }, new[] { "Location signs", "moving-location-signs.md" }, new[] { "File recovery", "recover-scene-patch-files.md" }, new[] { "Scene patch file reference", "scene-patch-file-v1.md" } } },
        };

        internal static void Draw(UIPanelBuilder builder, string region, ScenePatcherUi ui, System.Action resetLayout) {
            if (!Regions.TryGetValue(region, out var help)) return;
            builder.AddLabel("<style=H3>" + help.Title + "</style>");
            var presentation = ui.Presentation;
            if (region == NativePresentation.WindowHelpRegion && (!presentation.TitleReset || !presentation.TitleDetails || !presentation.TitleCompact))
                ui.HRow(builder, row => {
                    if (!presentation.TitleReset) ui.Button(row, "Reset layout", resetLayout).Tooltip("Reset layout", "Restore the default window position and outliner width. The help and session details windows move back beside Scene Patcher, and the compact window returns to the full window.");
                    if (!presentation.TitleDetails) ui.Button(row, "Session details", () => presentation.ToggleDetails()).Tooltip("Session details", "Open or close the separate session details window.");
                    if (!presentation.TitleCompact) ui.Button(row, "Compact window", () => presentation.ToggleCompact()).Tooltip("Compact window", "Switch to the narrow side rail to see more of the world.");
                });
            builder.AddLabel(help.Intro);
            foreach (var term in help.Terms) { builder.Spacer(2f); ui.FieldLabel(builder, term[0]); builder.AddLabel(term[1]); }
            ui.Section(builder, "Guides");
            foreach (var guide in help.Guides) {
                var document = guide[1];
                ui.Button(builder, guide[0], () => Application.OpenURL(ScenePatcherUi.GuideRoot + document)).Tooltip(guide[0], "Open this guide in the browser.");
            }
        }
    }
}
