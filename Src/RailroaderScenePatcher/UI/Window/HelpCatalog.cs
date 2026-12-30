// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window;

internal enum HelpRegion
{
    Window,
    Outliner,
    Object,
    Connections,
    Milestone,
    CircuitEditor,
    Details,
}

internal static class HelpCatalog
{
    internal sealed class HelpText
    {
        internal string Title = "",
            Intro = "",
            GuideLabel = "",
            GuideTopic = "";
        internal string[][] Terms = Array.Empty<string[]>();
    }

    const string Started =
            " Started is the moment when the player starts the milestone, before construction or deliveries.",
        LinkedTrack = " The track segment is highlighted in the world. To select a segment in the world, click Track.",
        BackAndNext =
            " Click Back or Next to see the map at each moment of the milestone. This changes nothing in your mod, and the map returns to its previous state afterward.";

    internal static readonly Dictionary<HelpRegion, HelpText> Regions = new Dictionary<HelpRegion, HelpText>
    {
        [HelpRegion.Window] = new HelpText
        {
            Title = "Scene Patcher help",
            Intro = "Inspect and edit scene objects. Click Save in the Map Editor to write Data/scene-patches.json.",
            Terms = new[]
            {
                new[]
                {
                    "Window layout",
                    "Beside the outliner, the full window has three areas: the heading with its tabs, the active tab's content with its buttons in one row below it, and the message area with Duplicate and Remove modification in one row below it. The four tabs always stay in the same place and order: Object, Connections, Milestone, and Details. A tab that can't apply to the selected object is unavailable, and its tooltip explains why. Select in world, Focus, and Clear are above the heading. Select group appears beside the heading while a part of a group is selected. The tab ? button is at the right of the tab strip.",
                },
                new[]
                {
                    "Compact window",
                    "Click the compact-window button in the title bar to open or close the compact window, or click Compact window at the top of this help window if title-bar icons aren't available. It keeps the same four tabs in the same place and order as the full window: Object, Connections, Milestone, and Details. Each tab has the same controls, tab ? help button, and button row, with the message area and Duplicate and Remove modification below them. Select in world, Focus, and Clear stay above the heading, and Select group appears beside it while a part of a group is selected. Views that replace the tabs in the full window also work here: the duplicate marker ID repair view with its Close button, the managed object view, and the Duplicate placement panel. Tab content scrolls vertically when it doesn't fit the available height. The outliner sits below the tabs and message area. Click Hide outliner to hide it, or Show outliner to show it again. Outliner search, filters, the By category and By place switch, and the Milestones list stay in the full window. Any active search or filter from the full window still applies, and the outliner summary line shows it.",
                },
                new[]
                {
                    "Save & Undo",
                    "Save writes the scene patch file and Info.json without reloading. Undo reverses one edit at a time. If you're still in a field, both apply its value first, so Save includes it and Undo reverses it.",
                },
                new[]
                {
                    "Lamps & Refresh",
                    "Hover over a status lamp for details. " + WindowGuidance.RefreshAfterEdits + ", Undo, or Redo.",
                },
                new[]
                {
                    "Select in world",
                    "Click Select in world, then click an object's marker, frame, or label to select it. Click a group's marker or frame to select the whole group, or double-click the marker to show markers for its parts. When part markers crowd together, only some appear. Zoom in to see the rest. If several objects overlap or parts at the same spot share a marker, select one from the choice list. Select in world stays on after each selection until you click the button again, press Escape, or start an edit.",
                },
                new[]
                {
                    "Clear & Escape",
                    "Click Clear to end the selection without turning off Select in world. Press Escape to turn off Select in world or cancel the current tool. If a choice list is open, Escape closes the list first.",
                },
                new[]
                {
                    "Using the Map Editor",
                    "You can still use the Map Editor while an object is selected. Clicks near Scene Patcher's gizmo or a marker don't reach the Map Editor, though track nodes, the Box tool, the terrain tools, the placement and anchor tools, and track span endpoints still work there. While you're in a field, picking a track or node, or dragging a handle, clicks don't work in the Map Editor and its gizmo is hidden. When both gizmos are close together, only the one you used last appears; click Clear in the Map Editor to bring back Scene Patcher's gizmo.",
                },
                new[]
                {
                    "Failed edits",
                    "When a message reports a failed edit, incomplete cleanup, or pending or stopped terrain output, its Recheck, Guide, or Retry buttons appear directly with that message in the message area, and only while that message is shown. Reloading the Map Editor still clears incomplete cleanup.",
                },
            },
            GuideLabel = "Modder manual",
            GuideTopic = GuideLinks.Main,
        },
        [HelpRegion.Outliner] = new HelpText
        {
            Title = "Outliner",
            Intro = "Find scene objects by category or place.",
            Terms = new[]
            {
                new[]
                {
                    "Search",
                    "Type in the search field to list only the objects whose name, number, category, kind, place, path, marker ID, or \"inspection only\" label contains the text.",
                },
                new[]
                {
                    "Views",
                    "In the By category view, objects are grouped by category, then kind, then place. In the By place view, they're grouped by place, then category, then kind.",
                },
                new[]
                {
                    "Milestones",
                    "Click Milestones to list the milestones, their linked objects, and the objects they unlock. To find a track segment's milestone, select the segment in the Map Editor. Requires and Required by show the order of the game's milestones. The button is red when a milestone has a problem. Click Outliner to return to the scene objects.",
                },
                new[]
                {
                    "Completed milestones",
                    "Select a milestone, and then select the Mark as completed checkbox. Players don't pay for the milestone or build it. It stays completed in their save, even without the mod.",
                },
                new[]
                {
                    "Props & structures",
                    "Click Milestones, and then select a Prop or structure in the list or in the Map Editor to edit its milestone link. The selection is the same in both."
                        + LinkedTrack
                        + Started
                        + BackAndNext,
                },
                new[]
                {
                    "Viewing milestones",
                    "Each milestone keeps the moment you set until you reset it. Back and Next show a phase for the whole milestone. In play, an object depends on its own track segment.",
                },
                new[]
                {
                    "Game order",
                    "With Game order on, the map shows what the selected milestone requires as completed and hides what comes after it. With it off, each milestone shows at the moment you set. Turning Game order on or off keeps those moments.",
                },
                new[] { "Markers", "* changed, + added, × refused or not applied, ! detected problem." },
                new[]
                {
                    "Filters",
                    "Click Changed, Disabled, or Problems to list only those objects or milestones. A dimmed group contains matching objects even though the group itself doesn't match the search or filter.",
                },
                new[] { "Collapse all", "Click Collapse all to close every group in the list." },
                new[]
                {
                    "Focus & Fit names",
                    "Click Focus to move the camera to the selection, or to where a missing object stood. Click Fit to size the name column.",
                },
            },
            GuideLabel = "Outliner guide",
            GuideTopic = GuideLinks.Outliner,
        },
        [HelpRegion.Object] = new HelpText
        {
            Title = "Object",
            Intro = "Edit the selected object's placement and state.",
            Terms = new[]
            {
                new[]
                {
                    "Placement modes",
                    "Move, Rotate, Snap, and Follow switch how you place the object. Selecting an object activates Move, or Follow if it already follows a track or endpoint. Move and Rotate show the gizmo together with the position and rotation fields, which update as you drag.",
                },
                new[]
                {
                    "Snap & Follow",
                    "Under Snap or Follow, click Track or Node, then select a track or endpoint in the world to apply the edit at once. Click Stop to keep the current placement without following.",
                },
                new[]
                {
                    "Typing values",
                    "A typed value applies as one Undo step when you press Enter or leave the field. Press Escape or enter invalid text to restore the previous value. If Scene Patcher refuses a value, it changes nothing, leaves your text in the field, and gives the reason in the message area.",
                },
                new[]
                {
                    "State & availability",
                    "Disable or Enable appears in the button row below the tab's content. Controls that can never apply to the selected object are omitted. Temporarily unavailable controls stay visible, and their tooltip explains why you can't use them.",
                },
                new[]
                {
                    "Spawn points & crossing pads",
                    "A spawn point's teleport name applies on Enter or when you leave the field. To move a crossing pad along its track, use the Connections tab.",
                },
                new[]
                {
                    "Detected problems",
                    "Hover over a problem line for details, and click Repair to fix it. Repair opens the relevant tab with any proposal at the top, or a dedicated repair view with a Close button for a duplicate marker ID. Repaired problems disappear; other findings stay under Information or Inspection notes on the Details tab.",
                },
                new[]
                {
                    "More actions & details",
                    "Duplicate and Remove modification are below the message area; Duplicate adds a mod object like the selected one where you choose. Copy ID, origin, category, supported edits, dependencies, and runtime state are on the Details tab.",
                },
            },
            GuideLabel = "Object guide",
            GuideTopic = GuideLinks.Object,
        },
        [HelpRegion.Connections] = new HelpText
        {
            Title = "Connections",
            Intro = "Edit the selected object's track and crossing settings. Milestone links are on the Milestone tab.",
            Terms = new[]
            {
                new[]
                {
                    "Shown settings",
                    "Only the settings that apply to the selected object appear here. Controls that can never apply are omitted, and one line explains any omitted group. Temporarily unavailable controls stay visible, and their tooltip explains why.",
                },
                new[]
                {
                    "Track bindings & pad length",
                    "Click Track beside the heading, then select a track in the world to apply a binding at once. Or enter a segment, end, and distance; those three fields apply together on Enter or when you leave one. Only crossing pads move when you change their binding, and Pad length applies the same way with Clear length beside it. In the button row below, Detach appears only on track markers and mileposts, and Clear binding appears only on markers and crossing pads this mod didn't add.",
                },
                new[]
                {
                    "Replacement IDs",
                    "When a marker shares its ID with another object or already has a replacement ID, enter a new ID and click Set replacement ID. Markers this mod didn't add also show Clear replacement ID. Otherwise, one line notes that no other object uses its marker ID.",
                },
                new[]
                {
                    "Construction segments",
                    "For construction controllers and bridges with construction segments, update the list after rebuilding track. Click Track beside the heading, then select a track in the world to add it at once, or edit Segments, which applies on Enter or when you leave the field. Click Clear segments in the button row below to clear this mod's list.",
                },
                new[]
                {
                    "Starter placements",
                    "Click Track beside Track location, then select a track in the world to place the start of the car cut at once, or enter a segment, end, and distance, which apply together on Enter or when you leave one. Clear location appears in the button row below. Start derailed appears when a single new-game car placement uses the marker; otherwise, one line says why.",
                },
                new[]
                {
                    "Crossings",
                    "For a crossing controller, this tab shows crossing coverage, crossing equipment, and bell sound. Click a circuit to open its editor. The preview updates automatically, and Apply saves your changes. Approach spans A and B warn of an approaching train in the same way, and the island span keeps the crossing active while a car is on it.",
                },
            },
            GuideLabel = "Connections guide",
            GuideTopic = GuideLinks.Connections,
        },
        [HelpRegion.Milestone] = new HelpText
        {
            Title = "Milestone",
            Intro =
                "Set when the selected object appears and disappears according to milestones, for objects that support a milestone link.",
            Terms = new[]
            {
                new[]
                {
                    "Milestone link",
                    "Appears and Disappears stay at the top of the tab. Under Appears, select the milestone and moment when the object appears; do the same under Disappears to make it disappear. If you select During construction, also select a track segment and a phase."
                        + LinkedTrack
                        + Started,
                },
                new[]
                {
                    "Summary & preview",
                    "A summary below the fields states when the object shows. Set link and Clear link are in the button row below the tab's content. When you select a milestone, Back, Next, and Reset view appear below the summary so you can view the map at each moment of the milestone. This changes nothing in your mod, and the map returns to its previous state afterward.",
                },
            },
            GuideLabel = "Milestone guide",
            GuideTopic = GuideLinks.Milestone,
        },
        [HelpRegion.CircuitEditor] = new HelpText
        {
            Title = "Circuit editor",
            Intro = "Set the tracks on which this circuit detects trains.",
            Terms = new[]
            {
                new[]
                {
                    "Circuit route",
                    "Click Pick start, then click the track where the circuit starts. Click Pick "
                        + "end and do the same where the circuit ends. Scene Patcher finds the route between the two ends with the "
                        + "game's route search. To change one end, pick it again.",
                },
                new[]
                {
                    "Island span",
                    "The island span centers on the crossing pad or the road. If neither is on the route, click Place island, then click where the road crosses the route. Near either end of the route, Scene Patcher may move or shorten the island span to leave room for both approach spans. To adjust the island span, change Center and Length.",
                },
                new[]
                {
                    "Preview & Apply",
                    "The preview updates after every pick and entered value and changes nothing in your mod. Errors and warnings appear below the fields. Click Apply to update the crossing coverage as one Undo step. Apply is unavailable while there's an error or nothing would change. Detach, Clear circuit, and Delete show their result first, and Apply makes the change. Expand Details to see the circuit route and detection spans.",
                },
                new[]
                {
                    "Close editor",
                    "Click Close editor to return to the crossing. If you entered values that you didn't apply, you can keep editing or discard them.",
                },
            },
            GuideLabel = "Connections guide",
            GuideTopic = GuideLinks.CircuitEditor,
        },
        [HelpRegion.Details] = new HelpText
        {
            Title = "Details",
            Intro = "Review this mod's changes, object information, and runtime state.",
            Terms = new[]
            {
                new[]
                {
                    "Changes & terrain",
                    "See what this mod and underlying mods change, and check terrain output.",
                },
                new[]
                {
                    "Object information",
                    "Check the object's origin, category, group membership, and use in the game, plus Information and Inspection notes.",
                },
                new[]
                {
                    "Identity & Copy ID",
                    "View the object's IDs and click Copy ID to copy the object ID, placement, and map ID. Copy ID also appears in the managed object view.",
                },
                new[]
                {
                    "State & dependencies",
                    "Review the object's enabled state, supported edits, dependencies, and runtime state.",
                },
                new[]
                {
                    "Remove modification",
                    "Click Remove modification below the message area to restore the state the object would have without this mod's modification.",
                },
                new[]
                {
                    "Recheck & Retry",
                    "Recheck and Retry appear in the message area with the message they belong to. Click Recheck to make the object match the scene patch file, or click Retry when terrain output is pending or stopped.",
                },
            },
            GuideLabel = "Details guide",
            GuideTopic = GuideLinks.Details,
        },
    };

    internal static bool ForInspectorTab(HelpRegion region) =>
        region
            is HelpRegion.Object
                or HelpRegion.Connections
                or HelpRegion.Milestone
                or HelpRegion.CircuitEditor
                or HelpRegion.Details;

    internal static void Draw(UIPanelBuilder builder, HelpRegion region, ScenePatcherUi ui, System.Action resetLayout)
    {
        if (!Regions.TryGetValue(region, out var help))
            return;
        builder.AddLabel("<style=H3>" + help.Title + "</style>");
        if (region == HelpRegion.Window)
        {
            var presentation = ui.LivePresentation;
            if (!presentation.TitleReset || !presentation.TitleDetails || !presentation.TitleCompact)
                ScenePatcherUi.HRow(builder, row =>
                {
                    if (!presentation.TitleReset)
                        ui.Button(row, "Reset layout", resetLayout)
                            .Tooltip("Reset layout", "Restore the default window position and outliner width.");
                    if (!presentation.TitleDetails)
                        ui.Button(row, "Session details", () => presentation.ToggleDetails())
                            .Tooltip("Session details", "Open or close the session details window.");
                    if (!presentation.TitleCompact)
                        ui.Button(row, "Compact window", () => presentation.ToggleCompact())
                            .Tooltip(
                                "Compact window",
                                "Switch to the narrower compact window, with the outliner below the same tabs and controls."
                            );
                });
        }
        builder.AddLabel(help.Intro);
        foreach (var term in help.Terms)
        {
            builder.Spacer(2f);
            ScenePatcherUi.FieldLabel(builder, term[0]);
            builder.AddLabel(term[1]);
        }
        ScenePatcherUi.Section(builder, "Guide");
        ui.Button(builder, help.GuideLabel, () => GuideLinks.Open(help.GuideTopic))
            .Tooltip(help.GuideLabel, "Open this guide in the browser.");
    }
}
