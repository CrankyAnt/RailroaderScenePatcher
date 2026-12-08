// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The text of the help window, per region of the main window that has a ? button.
    internal static class HelpCatalog {
        internal sealed class HelpText {
            internal string Title;
            internal string Intro;
            // Each term is a caption and its explanation.
            internal string[][] Terms;
            internal string GuideLabel;
            internal string GuideTopic;
        }

        internal static readonly Dictionary<string, HelpText> Regions = new Dictionary<string, HelpText> {
            ["main"] = new HelpText {
                Title = "Scene Patcher help",
                Intro = "Inspect and edit scene objects. Click Save in the Map Editor to write Data/scene-patches.json.",
                Terms = new[] {
                    new[] {
                        "Save & Undo",
                        "Save writes the scene patch file and Info.json without reloading. Undo reverses one edit at a time.",
                    },
                    new[] {
                        "Lamps & Refresh",
                        "Hover over a status lamp for details. Click Refresh after Map Editor edits, Undo, or Redo.",
                    },
                    new[] {
                        "Clear & Escape",
                        "Click Clear to end inspection. Press Escape to close a choice list first, then to cancel the current tool.",
                    },
                    new[] {
                        "Failed edits",
                        "If the patcher can't verify that it reversed a failed edit, click Recheck or reload the Map Editor.",
                    },
                },
                GuideLabel = "Modder manual",
                GuideTopic = GuideLinks.Main,
            },
            ["outliner"] = new HelpText {
                Title = "Outliner",
                Intro = "Find scene objects by category or place.",
                Terms = new[] {
                    new[] {
                        "Search",
                        "Type in the search field to list only the objects whose name, number, category, kind, place, path, " +
                        "or marker ID contains the text.",
                    },
                    new[] {
                        "Views",
                        "By category groups the objects by category, then kind, then place. By place groups them by place, " +
                        "then category, then kind.",
                    },
                    new[] { "Markers", "* changed, + added, × refused or not applied, ! detected problem." },
                    new[] {
                        "Filters",
                        "Click Changed, Disabled, or Problems to list only those objects. A dimmed group doesn't match the " +
                        "search or filter itself, but it holds objects that do.",
                    },
                    new[] { "Collapse all", "Click Collapse all to close every group in the list." },
                    new[] {
                        "Focus & Fit names",
                        "Click Focus to move the camera to the selection. Click Fit to size the name column.",
                    },
                },
                GuideLabel = "Outliner guide",
                GuideTopic = GuideLinks.Outliner,
            },
            [ScenePatcherUi.ObjectTab] = new HelpText {
                Title = "Object",
                Intro = "Check the selected object's state and what you can edit.",
                Terms = new[] {
                    new[] { "Supported edits", "Hover over a disabled control to see why you can't use it." },
                    new[] {
                        "Detected problems",
                        "Detected problems lists issues you can fix. Other findings, if the object has any, appear under " +
                        "Information or Inspection notes.",
                    },
                    new[] {
                        "Duplicate & Copy ID",
                        "Click Duplicate to add a mod object: a new object like this one, which this mod adds at the place " +
                        "you choose. Copy ID copies the object ID, placement, and map ID.",
                    },
                },
                GuideLabel = "Object guide",
                GuideTopic = GuideLinks.Object,
            },
            [ScenePatcherUi.PlacementTab] = new HelpText {
                Title = "Placement",
                Intro = "Change where the object stands and which way it faces.",
                Terms = new[] {
                    new[] {
                        "Numeric & Gizmo",
                        "Enter map coordinates and angles, or drag the gizmo handles. Press Escape to cancel a drag.",
                    },
                    new[] {
                        "Snap & Follow",
                        "Snap moves the object to a track or node once. Follow keeps the object at its place relative to " +
                        "the track or node, so the object moves when the track moves.",
                    },
                },
                GuideLabel = "Placement guide",
                GuideTopic = GuideLinks.Placement,
            },
            [ScenePatcherUi.ConnectionsTab] = new HelpText {
                Title = "Connections",
                Intro = "Edit track bindings, crossing coverage, bell sounds, marker IDs, and construction segments.",
                Terms = new[] {
                    new[] {
                        "Track bindings",
                        "Click Set, Detach, or Clear binding. Only crossing pads move when you change their binding.",
                    },
                    new[] {
                        "Crossing coverage",
                        "Pick the start and the end of a circuit route. Click Preview to check it, then click Apply.",
                    },
                    new[] {
                        "Approach & island spans",
                        "Approach spans warn of an approaching train. A and B work the same way. The island span keeps " +
                        "the crossing active while a car is on it.",
                    },
                    new[] {
                        "Marker IDs & segments",
                        "Set a replacement marker ID to fix a duplicate. Update construction segments after rebuilding track.",
                    },
                },
                GuideLabel = "Connections guide",
                GuideTopic = GuideLinks.Connections,
            },
            [ScenePatcherUi.CircuitEditorHelp] = new HelpText {
                Title = "Circuit editor",
                Intro = "Set the tracks on which this circuit detects trains.",
                Terms = new[] {
                    new[] {
                        "Circuit route",
                        "Click Pick start, click the track where the circuit starts, and click Confirm. Click Pick " +
                        "end and do the same where the circuit ends. Scene Patcher finds the route between the two ends with the " +
                        "game's route search. To change one end, pick it again.",
                    },
                    new[] {
                        "Island span",
                        "The island span centers on the crossing pad or the road. If neither is on the route, click Place " +
                        "island, then click where the road crosses the route and click Confirm. To adjust the island span, " +
                        "change Center and Length.",
                    },
                    new[] {
                        "Preview & Apply",
                        "Click Preview to check the route and see the approach spans and the island span. Preview changes " +
                        "nothing. Click Apply to use the previewed coverage.",
                    },
                    new[] {
                        "Close editor",
                        "Click Close editor to return to the crossing. If you entered values that you didn't apply, you can " +
                        "keep editing or discard them.",
                    },
                },
                GuideLabel = "Connections guide",
                GuideTopic = GuideLinks.Connections,
            },
            [ScenePatcherUi.ChangesTab] = new HelpText {
                Title = "Changes",
                Intro = "Review or remove this mod's changes.",
                Terms = new[] {
                    new[] { "Remove modification", "Restores the object's state without this mod's modification." },
                    new[] {
                        "Recheck & Retry",
                        "Click Recheck to bring the object back in line with the scene patch file. Click Retry to request " +
                        "new terrain output.",
                    },
                },
                GuideLabel = "Changes guide",
                GuideTopic = GuideLinks.Changes,
            },
        };

        // Draws nothing for a region without help.
        internal static void Draw(UIPanelBuilder builder, string region, ScenePatcherUi ui, Action resetLayout) {
            if (!Regions.TryGetValue(region, out var help)) return;
            builder.AddLabel($"<style=H3>{help.Title}</style>");
            if (region == HelpWindowController.WindowRegion) DrawMissingTitleBarButtons(builder, ui, resetLayout);
            builder.AddLabel(help.Intro);
            foreach (var term in help.Terms) {
                builder.Spacer(2f);
                ui.FieldLabel(builder, term[0]);
                builder.AddLabel(term[1]);
            }
            ui.Section(builder, "Guide");
            var topic = help.GuideTopic;
            ui.Button(builder, help.GuideLabel, () => GuideLinks.Open(topic)).Tooltip(help.GuideLabel, "Open this guide in the browser.");
        }

        // A title bar button that could not be added shows here as a plain button, so its action stays in reach.
        static void DrawMissingTitleBarButtons(UIPanelBuilder builder, ScenePatcherUi ui, Action resetLayout) {
            var presentation = ui.Presentation;
            var titleBar = presentation.TitleBar;
            var rail = presentation.Rail;
            if (titleBar.HasReset && titleBar.HasDetails && rail.TitleIcon != null) return;
            ui.HRow(builder, row => {
                if (!titleBar.HasReset) {
                    ui.Button(row, "Reset layout", resetLayout)
                        .Tooltip("Reset layout", "Restore the default window position and outliner width.");
                }
                if (!titleBar.HasDetails) {
                    ui.Button(row, "Session details", () => presentation.Details.Toggle())
                        .Tooltip("Session details", "Open or close the session details window.");
                }
                if (rail.TitleIcon == null) {
                    ui.Button(row, "Compact window", () => rail.Toggle())
                        .Tooltip("Compact window", "Switch to the narrow side rail.");
                }
            });
        }
    }
}
