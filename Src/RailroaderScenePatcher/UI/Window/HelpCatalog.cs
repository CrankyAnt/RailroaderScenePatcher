// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    internal static class HelpCatalog {
        internal sealed class HelpText {
            internal string Title, Intro, GuideLabel, GuideTopic;
            internal string[][] Terms;
        }

        internal static readonly Dictionary<string, HelpText> Regions = new Dictionary<string, HelpText> {
            ["main"] = new HelpText { Title = "Scene Patcher help", Intro = "Inspect and edit scene objects. Click Save in the Map Editor to write Data/scene-patches.json.",
                Terms = new[] {
                    new[] { "Save & Undo", "Save writes the scene patch file and Info.json without reloading. Undo reverses one edit at a time." },
                    new[] { "Lamps & Refresh", "Hover over a status lamp for details. Click Refresh after Map Editor edits, Undo, or Redo." },
                    new[] { "Clear & Escape", "Click Clear to end inspection. Press Escape to close a choice list first, then to cancel the current tool." },
                    new[] { "Failed edits", "If the patcher can't verify that it reversed a failed edit, click Recheck or reload the Map Editor." } },
                GuideLabel = "Modder manual", GuideTopic = GuideLinks.Main },
            ["outliner"] = new HelpText { Title = "Outliner", Intro = "Find scene objects by category or place.",
                Terms = new[] {
                    new[] { "Markers", "* changed, + added, × refused or not applied, ! detected problem." },
                    new[] { "Filters", "Use Changed, Disabled, or Problems to filter the list. Dimmed groups contain matching parts." },
                    new[] { "Focus & Fit names", "Click Focus to move the camera to the selection. Click Fit to size the name column." } },
                GuideLabel = "Outliner guide", GuideTopic = GuideLinks.Outliner },
            [ScenePatcherUi.ObjectTab] = new HelpText { Title = "Object", Intro = "Check the selected object's state and what you can edit.",
                Terms = new[] {
                    new[] { "Supported edits", "Hover over a disabled control to see why you can't use it." },
                    new[] { "Detected problems", "Detected problems lists issues you can fix. See Information and Inspection notes for other findings." },
                    new[] { "Duplicate & Copy ID", "Duplicate creates a mod object. Copy ID copies the object ID, placement, and map ID." } },
                GuideLabel = "Object guide", GuideTopic = GuideLinks.Object },
            [ScenePatcherUi.PlacementTab] = new HelpText { Title = "Placement", Intro = "Move or rotate an object with Numeric, Gizmo, Snap, or Follow.",
                Terms = new[] {
                    new[] { "Numeric & Gizmo", "Enter map coordinates and angles, or drag the gizmo handles. Press Escape to cancel a drag." },
                    new[] { "Snap & Follow", "Snap moves the object to a track or node once. With Follow, the object moves with it." } },
                GuideLabel = "Placement guide", GuideTopic = GuideLinks.Placement },
            [ScenePatcherUi.ConnectionsTab] = new HelpText { Title = "Connections", Intro = "Edit track bindings, crossing coverage, bell sounds, marker IDs, and construction segments.",
                Terms = new[] {
                    new[] { "Track bindings", "Click Set, Detach, or Clear binding. Only crossing pads move when you change their binding." },
                    new[] { "Crossing coverage", "Select a circuit route. Click Preview to check it, then click Apply." },
                    new[] { "Approach & island spans", "Approach spans warn of an approaching train. A and B work the same way. The island span keeps the crossing active while a car is on it." },
                    new[] { "Marker IDs & segments", "Set a replacement marker ID to fix a duplicate. Update construction segments after rebuilding track." } },
                GuideLabel = "Connections guide", GuideTopic = GuideLinks.Connections },
            [ScenePatcherUi.ChangesTab] = new HelpText { Title = "Changes", Intro = "Review or remove this mod's changes.",
                Terms = new[] {
                    new[] { "Remove modification", "Restores the object's state without this mod's modification." },
                    new[] { "Recheck & Retry", "Click Recheck to bring the object back in line with the scene patch file. Click Retry to request new terrain output." } },
                GuideLabel = "Changes guide", GuideTopic = GuideLinks.Changes },
        };

        internal static void Draw(UIPanelBuilder builder, string region, ScenePatcherUi ui, System.Action resetLayout) {
            if (!Regions.TryGetValue(region, out var help)) return;
            builder.AddLabel("<style=H3>" + help.Title + "</style>");
            var presentation = ui.Presentation;
            if (region == NativePresentation.WindowHelpRegion && (!presentation.TitleReset || !presentation.TitleDetails || !presentation.TitleCompact))
                ui.HRow(builder, row => {
                    if (!presentation.TitleReset) ui.Button(row, "Reset layout", resetLayout).Tooltip("Reset layout", "Restore the default window position and outliner width.");
                    if (!presentation.TitleDetails) ui.Button(row, "Session details", () => presentation.ToggleDetails()).Tooltip("Session details", "Open or close the session details window.");
                    if (!presentation.TitleCompact) ui.Button(row, "Compact window", () => presentation.ToggleCompact()).Tooltip("Compact window", "Switch to the narrow side rail.");
                });
            builder.AddLabel(help.Intro);
            foreach (var term in help.Terms) { builder.Spacer(2f); ui.FieldLabel(builder, term[0]); builder.AddLabel(term[1]); }
            ui.Section(builder, "Guide");
            var topic = help.GuideTopic;
            ui.Button(builder, help.GuideLabel, () => GuideLinks.Open(topic)).Tooltip(help.GuideLabel, "Open this guide in the browser.");
        }
    }
}
