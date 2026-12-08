// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Object tab: what the inspected object is, what is wrong with it, how the game uses it, its state and the
    // values that identify it.
    internal sealed class ObjectTab : IInspectorTab {
        const string CategoryTip = "The category and kind of this object's outliner row.";
        const string PadMarkerIdTip = "The marker ID of this crossing's pad. Other crossbucks share this path, " +
            "so the scene patch file names this crossbuck by its path and this ID.";
        const string BridgeUse = "This controller uses its construction segments' state to show or hide the objects it lists, " +
            "such as bridge steel and abutments.";
        const string BridgeRebuild = "If you rebuild the track, set the construction segments again on the Connections tab.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly ObjectActivity activity;
        readonly GroupLink groupLink;
        readonly InspectedEdits inspectedEdits;
        readonly TeleportNameRow teleportName;
        bool dependenciesLong;
        bool runtimeLong;

        internal ObjectTab(
            PatcherBehaviour host, ScenePatcherUi ui, ObjectActivity activity, GroupLink groupLink, InspectedEdits inspectedEdits) {
            this.host = host;
            this.ui = ui;
            this.activity = activity;
            this.groupLink = groupLink;
            this.inspectedEdits = inspectedEdits;
            teleportName = new TeleportNameRow(host.Inspected, host.Editor, host.Blocks, host.Feedback, host.Edits, ui);
        }

        public string Id => ScenePatcherUi.ObjectTab;
        public string Title => "Object";

        public void Draw(UIPanelBuilder builder) {
            var selected = host.Inspected.Row;
            DrawOrigin(builder);
            DrawCategory(builder);
            DrawGroup(builder);
            if (selected.InspectionOnly != null) {
                ui.Section(builder, "Inspection only");
                ui.PlainLabel(builder, selected.InspectionOnly);
            }
            DrawProblems(builder, selected);
            DrawLineSection(builder, "Information", selected.Information);
            DrawLineSection(builder, "Inspection notes", selected.Notes);
            DrawUseInGame(builder, selected);
            DrawState(builder);
            if (selected.Family == StarterPlacements.Family) StarterReaders.DrawUsedBy(ui, builder, selected);
            DrawIdentity(builder, selected);
            DrawDependencies(builder, selected);
            DrawRuntimeState(builder, selected);
        }

        public UiAct[] Acts() {
            var block = host.Blocks.TabBlock;
            return new[] { activity.ToggleAct(block), activity.ClearAct(block), host.Duplicate.DuplicateAct() };
        }

        // Where the object comes from; with the category on the same line where the view has no line to spare.
        internal void DrawOrigin(UIPanelBuilder builder, bool withCategory = false) {
            var origin = InventoryPresentationState.ObjectOrigin(host.Inspected.Row);
            var markup = Labelled(origin.Label, origin.Value);
            var listed = withCategory ? ListedCategory() : null;
            if (listed == null) {
                ui.Line(builder, markup, origin.Label, origin.Value, ScenePatcherUi.LineHeight);
                return;
            }
            var both = $"{markup}   {Labelled("Category", listed)}";
            ui.Line(builder, both, "Category", $"{listed}\n{CategoryTip}", ScenePatcherUi.LineHeight);
        }

        static string Labelled(string label, string value) =>
            $"<style=FieldLabel>{ScenePatcherUi.Literal(label)}</style> {ScenePatcherUi.Literal(value)}";

        // The category and kind the outliner lists the object under; the state line keeps the family.
        string ListedCategory() => WholeOutline.ListedLine(host.Scan.Inventory?.Entries, host.Inspected.Row);

        void DrawCategory(UIPanelBuilder builder) {
            var listed = ListedCategory();
            if (listed == null) return;
            ui.Line(builder, Labelled("Category", listed), "Category", $"{listed}\n{CategoryTip}", ScenePatcherUi.LineHeight);
        }

        // The group name wraps above its button, so a long name stays readable at the default width.
        void DrawGroup(UIPanelBuilder builder) {
            var (partOf, groupPath) = groupLink.PartLine();
            if (partOf == null) return;
            var partLine = ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(partOf));
            if (!String.IsNullOrEmpty(groupPath)) partLine.Tooltip("Group", groupPath);
            ui.HRow(builder, row => ui.ActButton(row, groupLink.SelectAct()), spacer: true);
        }

        void DrawProblems(UIPanelBuilder builder, SceneObservation selected) {
            ui.Section(builder, "Detected problems");
            var stale = host.Definitions.ScanOutdated;
            if (stale) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, CommandBand.StaleProblems));
            var hasProblems = selected.Problems.Count != 0;
            if (!hasProblems) DrawNoProblems(builder, selected);
            var repaired = hasProblems ? host.MarkerIds.RepairedMarkerId() : null;
            foreach (var problem in selected.ProblemDetails) {
                var text = CommandBand.ProblemText(problem, repaired, selected.MarkerLocation?.Segment);
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text));
            }
            if (hasProblems) host.Guided.DrawProblemTasks(builder);
            host.MarkerIds.DrawDuplicateIdTasks(builder);
        }

        // An object that offers a duplicate ID repair explains it in a label that wraps.
        void DrawNoProblems(UIPanelBuilder builder, SceneObservation selected) {
            var offersRepair = CommandBand.OffersDuplicateRepair(selected.Identity.Structure, selected.DuplicateMarkerId);
            if (offersRepair) ui.PlainLabel(builder, CommandBand.NoDetectedProblems(true));
            else ui.Line(builder, CommandBand.NoDetectedProblems(false), null, null);
        }

        void DrawLineSection(UIPanelBuilder builder, string title, IReadOnlyList<string> lines) {
            if (lines.Count == 0) return;
            ui.Section(builder, title);
            DrawLines(builder, lines);
        }

        void DrawLines(UIPanelBuilder builder, IEnumerable<string> lines) {
            foreach (var line in lines) {
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            }
        }

        void DrawUseInGame(UIPanelBuilder builder, SceneObservation selected) {
            if (selected.InspectionOnly == null && SceneObjectRules.InFamilies(selected.Family)) {
                ui.Section(builder, "Use in the game");
                ui.PlainLabel(builder, SceneObjectUse(selected));
            }
            if (TeleportNameField.Shows(selected)) teleportName.Draw(builder);
            if (selected.Family == SpawnPoints.Family) {
                ui.Section(builder, "Use in the game");
                var rank = SpawnPoints.Rank(selected, host.Scan.Inventory?.Entries);
                foreach (var use in SpawnPoints.Uses(selected.Bindings, SpawnPointFamily.NativeSpawnCount(), rank)) {
                    ui.PlainLabel(builder, use);
                }
            }
            if (selected.FamilyId == FamilyId.BridgeConstruction) {
                ui.Section(builder, "Use in the game");
                ui.PlainLabel(builder, BridgeUse);
                ui.PlainLabel(builder, BridgeRebuild);
            }
        }

        string SceneObjectUse(SceneObservation selected) {
            var inventory = host.Scan.Inventory;
            var group = selected.GroupPath != null ? ObjectGroups.GroupOf(inventory, selected) : null;
            var stale = inventory?.IsStale == true;
            var standsAlone = ObjectGroups.StandsAlone(inventory?.Entries, selected);
            var category = inventory == null ? null : ListedClasses.Of(inventory.Entries, selected).Category;
            return CommandBand.UseInGame(selected, group, stale, standsAlone, category);
        }

        void DrawState(UIPanelBuilder builder) {
            ui.Section(builder, "State");
            if (activity.HoldWarning is string warning) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
            ui.Field(builder, "Enabled", activity.EnabledText()).Tooltip("Enabled", "Whether this object is active in the scene.");
            if (activity.FollowsGroup) ui.Field(builder, "Track group", CommandBand.TrackGroup(host.Inspected.Editable));
            ui.FieldLabel(builder, "Supported edits");
            foreach (var line in SupportedEdits.Lines(inspectedEdits.Read())) {
                ui.PlainLabel(builder, line);
            }
            if (host.Inspected.IsRefusedEquipment) ui.ActionRow(builder, new[] { RefusalGuideAct() }, null);
        }

        static UiAct RefusalGuideAct() => ScenePatcherUi.Slot(
            "Why this equipment cannot be edited",
            "Open the guide's refusal reasons in your browser.",
            null,
            () => GuideLinks.Open(GuideLinks.EquipmentRefusal));

        void DrawIdentity(UIPanelBuilder builder, SceneObservation selected) {
            var identity = selected.Identity;
            var status = host.Scan.ObservedStatus;
            ui.Section(builder, "Identity");
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(identity, status)));
            ui.Field(builder, "Structure", identity.Structure ?? "None");
            if (identity.PadMarkerId != null) {
                var padMarker = ReferenceReadout.Id(ReferenceKind.Marker, identity.PadMarkerId, status, captionNamesKind: true);
                ui.Field(builder, "Pad marker ID", padMarker).Tooltip("Pad marker ID", PadMarkerIdTip);
            }
            if (identity.MarkerId != null) {
                var marker = ReferenceReadout.Id(ReferenceKind.Marker, identity.MarkerId, status, captionNamesKind: true);
                var caption = CommandBand.KeyMarkerIdField;
                ui.Field(builder, caption, marker).Tooltip(caption, CommandBand.KeyMarkerIdTooltip);
            }
            if (identity.MapPosition != null) {
                var position = CommandBand.KeyPosition(identity.MapPosition);
                var caption = CommandBand.KeyPositionField;
                ui.Field(builder, caption, position).Tooltip(caption, CommandBand.KeyPositionTooltip);
            }
        }

        void DrawDependencies(UIPanelBuilder builder, SceneObservation selected) {
            ui.DisclosureSection(builder, "Dependencies", dependenciesLong, () => dependenciesLong = !dependenciesLong);
            var hierarchy = selected.HierarchyDependencies;
            var none = selected.Dependencies.Count == 0 && selected.DependencyReferences.Count == 0 && hierarchy.Count == 0;
            if (none) ui.Line(builder, "None observed", null, null);
            if (selected.MarkerIdNote != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable(selected.MarkerIdNote));
            foreach (var reference in selected.DependencyReferences) {
                ui.ReferenceField(builder, reference);
            }
            DrawLines(builder, selected.Dependencies);
            DrawLines(builder, HierarchyLines(hierarchy, selected, shortForm: !dependenciesLong));
        }

        void DrawRuntimeState(UIPanelBuilder builder, SceneObservation selected) {
            ui.DisclosureSection(builder, "Runtime state", runtimeLong, () => runtimeLong = !runtimeLong);
            var references = selected.RuntimeReferences;
            if (selected.RuntimeState.Count == 0 && references.Count == 0) ui.Line(builder, "None observed", null, null);
            DrawLines(builder, selected.RuntimeState);
            DrawLines(builder, HierarchyLines(references, selected, shortForm: !runtimeLong));
        }

        IEnumerable<string> HierarchyLines(IReadOnlyList<HierarchyReference> references, SceneObservation selected, bool shortForm) =>
            HierarchyReference.Describe(references, selected.Identity, shortForm, host.Scan.Inventory?.IsStale == true);
    }
}
