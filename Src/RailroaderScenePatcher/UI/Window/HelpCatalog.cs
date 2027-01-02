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
            " Select \"When the milestone starts\" for the moment the player starts the milestone, before construction or deliveries.",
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
                    "Unavailable tabs & controls",
                    "A tab or control that can't be used has the reason in its tooltip.",
                },
                new[]
                {
                    "Compact window",
                    "The compact window has the same tabs and controls as the full window, with its outliner hidden until you click Show outliner. Its tabs are shorter, so a long tab or message scrolls. It keeps the position and height you set, even after a restart. Search, filters, the By category and By place views, and the Milestones list are only in the full window, though any active search or filter still applies.",
                },
                new[]
                {
                    "Mod feature",
                    "In mods with settings, the Mod feature list above the tabs shows which mod features the object is tied to. Select an entry to view and edit that version on every tab. Players get Default (base mod) when none of the object's mod features are on. To tie the object to a mod feature, point to Add mod feature and select one. It starts with the values shown. If you add it from another mod feature, they share those values until you edit one separately. If you add another from Default (base mod), it gets a separate copy. Scene Patcher was tested with Railroader Mod Settings 0.5.0. If Scene Patcher can't read ModSettings.json, you can't add, combine, or repair mod features or use the feature view. You can still select, edit, or remove an existing version of an object and save without losing any other mod features.",
                },
                new[]
                {
                    "Combinations and repairs",
                    "Select Add combination. Choose at least two mod features, then select Add combination at the top. While all are on, the combination replaces their individual versions. If a mod feature disappears from the settings, the object's problem names it. In the Mod feature list, point to its Repair entry to remove or replace it.",
                },
                new[]
                {
                    "Feature view",
                    "Click the eye button beside Mod feature, then click an eye to show or hide a mod feature. The list adjusts other choices automatically to match settings players can use. Your map and files stay unchanged. The feature view shows scene objects and crossings as players would see them with those settings. It follows milestone links. Turning every eye back on keeps the view active. If a combination sets an object's position, you see it there. Select Show everything to leave the feature view and see all positions at once. Reopening the map also restores the full view.",
                },
                new[]
                {
                    "Editing in the feature view",
                    "You edit the version selected in Mod feature. If the view hides it, only its outline and the gizmo mark its position. With Select in world on, click a visible position to edit that version. The view can also hide Map Editor track, objects, and ground. If it covers only scene objects, point to the eye button to see why. Painted ground stays visible. Hiding a mod feature leaves a gap if it moved a base-game Map Editor object or the end of base-game track. The Map Editor can't show the original there. Players without that mod feature still see it.",
                },
                new[]
                {
                    "Save & Undo",
                    "Save writes the scene patch file and updates Info.json without reloading. Undo reverses one edit at a time. If you're still in a field, both apply its value first, so Save includes it and Undo reverses it.",
                },
                new[]
                {
                    "Lamps & Refresh",
                    "Hover over a status lamp for details. " + WindowGuidance.RefreshAfterEdits + ", Undo, or Redo.",
                },
                new[]
                {
                    "Select in world",
                    "Click Select in world to keep it on, or hold left Alt to turn it on until you release the key. Change that key in Preferences > Mods or the game's Bindings window. Shift+click an object to add it to the selection, or Alt+click a selected object to remove it. Double-click a group marker to show its parts. For the selected group, this also works when Select in world is off. Crowded markers thin out, and shared markers open a choice list. The button, Escape, an edit, or the Map Editor's deselect key, O by default, turns Select in world off. That key also clears the selection.",
                },
                new[]
                {
                    "Escape",
                    "In a field, the first press of Escape restores the previous text and leaves the field. Next, Escape closes an open choice list. Otherwise, it cancels an active drag or pick, or turns off Select in world. In Duplicate, Escape hides the preview at the pointer so Place is available again, or ends Duplicate if you aren't placing. When nothing is active, Escape opens the pause menu.",
                },
                new[]
                {
                    "Map Editor clicks",
                    "Clicks on or near Scene Patcher's gizmo or a marker don't reach the Map Editor, so you don't click through them by mistake. Track nodes, the Box tool, terrain tools, placement and anchor tools, and track span endpoints still work near the gizmo. The Map Editor's Alt+click and Alt+box still work outside the markers. While you're in a field, picking a track or node, placing with Duplicate, or dragging a handle, clicks don't reach the Map Editor and its gizmo is hidden.",
                },
                new[]
                {
                    "Hidden gizmo",
                    "When Scene Patcher's gizmo and the Map Editor's gizmo are close together, only the one you used last appears. Click Clear in the Map Editor to bring back Scene Patcher's gizmo, or click Clear here to show the Map Editor's gizmo.",
                },
                new[]
                {
                    "Failed edits",
                    "When a message reports a failed edit, incomplete cleanup, or pending or stopped terrain output, its Recheck, Guide, or Retry buttons appear with that message while it's shown. Reloading the Map Editor also clears incomplete cleanup.",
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
                    "Several objects",
                    "Ctrl+click a row to add it to the selection or remove it. Shift+click a row to select it and every row back to the last one you added. Move, Rotate, Disable, and Enable affect the whole selection. You can also tie all selected objects to mod features or set their milestone links. Rotate turns the objects around their shared center. One Undo reverses the whole edit. Mixed means the objects differ. In mods with settings, you edit the version shown above the tabs. To edit a version tied to a mod feature, every selected object must be tied to it. Select one object for other edits.",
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
                    "Select a milestone, and then select the Mark as completed checkbox. Players don't pay for the milestone or build it. It stays completed in their save, even without the mod. In a mod with settings, you can tie the mark to mod features. The milestone then completes only while at least one of them is on. It stays completed after players turn them off.",
                },
                new[]
                {
                    "Props & structures",
                    "Click Milestones. Select a Prop or structure in the list or in the Map Editor to edit its milestone link. Both show the same selection. Select several in the Map Editor to edit them together. In mods with settings, the list above the link shows which mod features the object is tied to. Each mod feature can have its own link. Players get the link under Default (base mod) when none are on."
                        + LinkedTrack
                        + Started
                        + BackAndNext,
                },
                new[]
                {
                    "Viewing milestones",
                    "Each milestone keeps the moment you set until you reset it. Back and Next show a phase for the whole milestone. In play, an object depends on its own track segment. Scene objects follow their milestone links as you click Back or Next, except that outside the feature view, scene objects tied to mod features stay visible at all their positions.",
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
                    "Selecting an object activates Move, or Follow if it already follows a track or endpoint. Under Snap or Follow, selecting a track or node in the world applies the edit at once. If more than one track or node is where you click, a choice list opens first. Selecting a row applies the edit.",
                },
                new[]
                {
                    "Typing values",
                    "A typed value applies as one Undo step when you press Enter or leave the field. Invalid text restores the previous value. If Scene Patcher refuses a value, nothing changes, your text stays in the field, and the message area gives the reason. Escape restores the previous value and leaves the field. To reverse an applied value, use Undo in the Map Editor.",
                },
                new[]
                {
                    "Detected problems",
                    "Hover over a problem line for full details, then click Repair to fix it. Repair opens the relevant tab with any proposal at the top, or a separate repair view for a duplicate marker ID. Repaired problems disappear, while other findings stay under Information or Inspection notes on the Details tab.",
                },
            },
            GuideLabel = "Object guide",
            GuideTopic = GuideLinks.Object,
        },
        [HelpRegion.Connections] = new HelpText
        {
            Title = "Connections",
            Intro = "Edit the selected object's track and crossing settings.",
            Terms = new[]
            {
                new[]
                {
                    "Track bindings & locations",
                    "Selecting a track in the world with Track applies the edit at once. Where tracks cross or segments meet, a choice list opens first. Selecting a row applies the edit. Entering a segment, end, and distance applies all three fields together when you press Enter or leave one. Only crossing pads move with their binding, while other markers stay in place.",
                },
                new[]
                {
                    "Replacement IDs",
                    "Set a replacement ID to fix a duplicate marker ID or to change an existing replacement ID. Enter or generate an unused ID, then click Set replacement ID.",
                },
                new[]
                {
                    "Construction segments",
                    "Update a construction controller's or rail bridge's segments after you rebuild its track. Enter segment IDs in Segments, or select a track segment in the world with Track to add it at once. If a choice list opens, selecting a row adds the segment.",
                },
                new[]
                {
                    "Starter placements",
                    "Start derailed is available only when a single new-game car placement uses the marker.",
                },
                new[]
                {
                    "Crossings",
                    "Click a circuit to open its editor. Approach spans A and B warn of an approaching train in the same way, and the island span keeps the crossing active while any car is on it. Before you remove the last mod feature, add detection. Otherwise, every player would see the crossing, but trains couldn't trigger its signals.",
                },
            },
            GuideLabel = "Connections guide",
            GuideTopic = GuideLinks.Connections,
        },
        [HelpRegion.Milestone] = new HelpText
        {
            Title = "Milestone",
            Intro = "Set when the selected object appears and disappears according to milestones.",
            Terms = new[]
            {
                new[]
                {
                    "Appears & Disappears",
                    "Select a milestone and moment under Appears, under Disappears, or under both, then click Set link."
                        + Started,
                },
                new[]
                {
                    "During construction",
                    "When you select During construction, also select a track segment and a build phase." + LinkedTrack,
                },
                new[]
                {
                    "Viewing moments",
                    "Click Back, Next, or Reset view to see the map at each moment of the selected milestone. Looking at another moment changes nothing in your mod, and the map returns to its previous state afterward.",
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
                    "Scene Patcher uses the game's route search to find the circuit route between the start and end points you pick. To move one end, click Pick start or Pick end again.",
                },
                new[]
                {
                    "Island span",
                    "By default, the island span centers on the crossing pad or road on the route. If neither is on the route, click Place island, or adjust Center and Length directly. Near either end of the route, Scene Patcher may move or shorten the island span to leave room for both approach spans.",
                },
                new[]
                {
                    "Preview & Apply",
                    "The preview updates automatically after every pick or typed value and changes nothing in your mod. Detach, Clear circuit, and Delete also preview first; Apply saves the previewed change as one Undo step. Leaving the editor with unapplied values lets you keep editing or discard them.",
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
                    "This tab is read-only. The Underlying mods section appears only when a mod that supplies a map layer adds or changes the object. The Terrain section appears only for location signs and objects with a ground mask.",
                },
                new[]
                {
                    "Information & notes",
                    "Information and Inspection notes list findings that don't have a repair action. Repairable problems appear on the Object tab.",
                },
                new[]
                {
                    "Copy ID",
                    "Click Copy ID to copy the object's ID, placement, and the map ID to the clipboard. Use these values to write a scene patch file by hand or report a problem. When the RR Editor Tools mod edited the object, a short view replaces the tabs, and the same Copy ID button appears beside Let Scene Patcher take over.",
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
                            .Tooltip(
                                "Reset layout",
                                "Restore the default window position and outliner width. Return to the full window, reset the compact window's position and height, and hide its outliner."
                            );
                    if (!presentation.TitleDetails)
                        ui.Button(row, "Session details", () => presentation.ToggleDetails())
                            .Tooltip("Session details", "Open or close the session details window.");
                    if (!presentation.TitleCompact)
                        ui.Button(row, "Compact window", () => presentation.ToggleCompact())
                            .Tooltip("Compact window", CompactWindowController.SwitchTip);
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
