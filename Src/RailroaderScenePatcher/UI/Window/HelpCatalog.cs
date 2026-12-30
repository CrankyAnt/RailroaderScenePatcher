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
    Placement,
    Connections,
    CircuitEditor,
    Changes,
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
                    "Save & Undo",
                    "Save writes the scene patch file and Info.json without reloading. Undo reverses one edit at a time.",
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
                    "Failed edits",
                    "If the patcher can't verify that it reversed a failed edit, click Recheck or reload the Map Editor.",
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
            Intro = "Check the selected object's state and what you can edit.",
            Terms = new[]
            {
                new[] { "Supported edits", "Hover over a disabled control to see why you can't use it." },
                new[]
                {
                    "Detected problems",
                    "Under Detected problems, you'll find issues you can fix. Any other findings appear under Information or Inspection notes.",
                },
                new[]
                {
                    "Duplicate & Copy ID",
                    "Click Duplicate to add a mod object like the selected one. You choose where this mod adds it. Copy ID copies the object ID, placement, and map ID.",
                },
            },
            GuideLabel = "Object guide",
            GuideTopic = GuideLinks.Object,
        },
        [HelpRegion.Placement] = new HelpText
        {
            Title = "Placement",
            Intro = "Change where the object stands and which way it faces.",
            Terms = new[]
            {
                new[]
                {
                    "Numeric & Gizmo",
                    "Enter map coordinates and angles, or drag the gizmo handles. Press Escape to cancel a drag.",
                },
                new[]
                {
                    "Snap & Follow",
                    "Snap moves the object to a track or node once. Follow keeps the object in the same position relative to the track or node. When the track moves, the object moves with it.",
                },
            },
            GuideLabel = "Placement guide",
            GuideTopic = GuideLinks.Placement,
        },
        [HelpRegion.Connections] = new HelpText
        {
            Title = "Connections",
            Intro = "Edit bindings, crossings, marker IDs, construction segments, and milestone links.",
            Terms = new[]
            {
                new[]
                {
                    "Track bindings",
                    "Click Set, Detach, or Clear binding. Only crossing pads move when you change their binding.",
                },
                new[]
                {
                    "Crossing coverage",
                    "Pick the start and the end of a circuit route. Click Preview to check it, then click Apply.",
                },
                new[]
                {
                    "Approach & island spans",
                    "Approach spans warn of an approaching train. A and B work the same way. The island span keeps the crossing active while a car is on it.",
                },
                new[]
                {
                    "Marker IDs & segments",
                    "Set a replacement ID to fix a duplicate. Update construction segments after rebuilding track.",
                },
                new[]
                {
                    "Milestone link",
                    "Under Appears, select the milestone and moment when the object appears. To make the object disappear, do the same under Disappears. If you select During construction, also select a track segment and a phase."
                        + LinkedTrack
                        + Started
                        + BackAndNext,
                },
            },
            GuideLabel = "Connections guide",
            GuideTopic = GuideLinks.Connections,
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
                    "Click Pick start, click the track where the circuit starts, and click Confirm. Click Pick "
                        + "end and do the same where the circuit ends. Scene Patcher finds the route between the two ends with the "
                        + "game's route search. To change one end, pick it again.",
                },
                new[]
                {
                    "Island span",
                    "The island span centers on the crossing pad or the road. If neither is on the route, click Place island. Click where the road crosses the route, then click Confirm. Near either end of the route, Scene Patcher may move or shorten the island span to leave room for both approach spans. To adjust the island span, change Center and Length.",
                },
                new[]
                {
                    "Preview & Apply",
                    "Click Preview to check the route and see the approach spans and the island span. Preview changes nothing. Click Apply to use the previewed coverage.",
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
        [HelpRegion.Changes] = new HelpText
        {
            Title = "Changes",
            Intro = "Review or remove this mod's changes.",
            Terms = new[]
            {
                new[]
                {
                    "Remove modification",
                    "Restores the state the object would have without this mod's modification.",
                },
                new[]
                {
                    "Recheck & Retry",
                    "Click Recheck to make the object match the scene patch file. Click Retry to request new terrain output.",
                },
            },
            GuideLabel = "Changes guide",
            GuideTopic = GuideLinks.Changes,
        },
    };

    internal static bool ForInspectorTab(HelpRegion region) =>
        region
            is HelpRegion.Object
                or HelpRegion.Placement
                or HelpRegion.Connections
                or HelpRegion.CircuitEditor
                or HelpRegion.Changes;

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
                            .Tooltip("Compact window", "Switch to the narrow side rail.");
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
