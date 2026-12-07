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
            ["main"] = new HelpText { Title = "Scene Patcher help", Intro = "Inspect scene objects, apply edits, and click Save in the Map Editor to write Data/scene-patches.json.",
                Terms = new[] {
                    new[] { "Save & Undo", "Save writes Data/scene-patches.json and Info.json without reloading. Each edit is one Map Editor Undo step." },
                    new[] { "Lamps & Refresh", "Hover over status lamps for details. Click Refresh after Map Editor edits or Undo/Redo." },
                    new[] { "Clear & Escape", "Clear ends inspection. Escape closes a choice list first, then cancels drag, world choice, gizmo, or snap." },
                    new[] { "Failed edits", "Refused edits change nothing; unverified cleanups unlock after Recheck or a Map Editor reload." } },
                GuideLabel = "Modder manual", GuideTopic = GuideLinks.Main },
            ["outliner"] = new HelpText { Title = "Outliner", Intro = "Search, filter, and select scene objects by category or place.",
                Terms = new[] {
                    new[] { "Markers", "* changed, + added, × refused or not applied, ! detected problem." },
                    new[] { "Filters", "Changed, Disabled, and Problems narrow the list; dimmed group rows have matching children." },
                    new[] { "Focus & Fit names", "Focus moves the camera to the inspected object or crossing; Fit names sizes the column." } },
                GuideLabel = "Outliner guide", GuideTopic = GuideLinks.Outliner },
            [ScenePatcherUi.ObjectTab] = new HelpText { Title = "Object", Intro = "Review state, supported edits, detected problems, dependencies, and duplication options.",
                Terms = new[] {
                    new[] { "Supported edits", "Available lists allowed edits; hover over a disabled control for why it is unavailable." },
                    new[] { "Detected problems", "Lists repairable issues; Information and Inspection notes show non-repairable or unread items." },
                    new[] { "Duplicate & Copy ID", "Duplicate creates a mod object copy; Copy ID copies the object's identity and map ID." } },
                GuideLabel = "Object guide", GuideTopic = GuideLinks.Object },
            [ScenePatcherUi.PlacementTab] = new HelpText { Title = "Placement", Intro = "Move or rotate an object using numeric fields, gizmo, snap, or track following.",
                Terms = new[] {
                    new[] { "Numeric & Gizmo", "Enter map coordinates and degrees, or drag the Map Editor gizmo handles (Escape cancels a drag)." },
                    new[] { "Snap & Follow", "Snap moves onto a track or node once; Follow keeps a relative offset as the track moves." } },
                GuideLabel = "Placement guide", GuideTopic = GuideLinks.Placement },
            [ScenePatcherUi.ConnectionsTab] = new HelpText { Title = "Connections", Intro = "Edit track bindings, crossing coverage, bell sounds, replacement marker IDs, and construction segments.",
                Terms = new[] {
                    new[] { "Track bindings", "Set, Detach, or Clear binding without moving the object (crossing pads rebuild along the track)." },
                    new[] { "Crossing coverage", "Pick a circuit route for a circuit or for added detection, click Preview to check it, then click Apply." },
                    new[] { "Approach & island spans", "Approach spans start the lights, bell, and gates before a train arrives; approach A and B are interchangeable. The island span holds the gates down while a car is on it." },
                    new[] { "Marker IDs & segments", "Set a replacement ID to resolve duplicate marker IDs, or update rail bridge construction segments." } },
                GuideLabel = "Connections guide", GuideTopic = GuideLinks.Connections },
            [ScenePatcherUi.ChangesTab] = new HelpText { Title = "Changes", Intro = "Review active modifications, remove them, recheck failed edits, or retry terrain output.",
                Terms = new[] {
                    new[] { "Remove modification", "Removes this mod's changes and restores the underlying state." },
                    new[] { "Recheck & Retry", "Recheck verifies state after a failed edit; Retry requests terrain regeneration." } },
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
