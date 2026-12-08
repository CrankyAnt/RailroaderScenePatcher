// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher.UI.Window {
    // The terrain output that follows an edit of the inspected object: whether the game has rebuilt it, and the
    // action that asks again. A part without output of its own shows the output of the group it moves with.
    internal sealed class TerrainReadout {
        readonly InspectedObject inspected;
        readonly EditorLink editor;
        readonly InspectedOutput inspectedOutput;
        readonly InventoryScan scan;
        readonly TerrainOutputs terrain;
        readonly EditFeedback feedback;
        readonly InspectedOutput groupOutput = new InspectedOutput();

        internal TerrainReadout(
            InspectedObject inspected, EditorLink editor, InspectedOutput inspectedOutput, InventoryScan scan, TerrainOutputs terrain,
            EditFeedback feedback) {
            this.inspected = inspected;
            this.editor = editor;
            this.inspectedOutput = inspectedOutput;
            this.scan = scan;
            this.terrain = terrain;
            this.feedback = feedback;
        }

        // True for an object whose edits change the terrain: a location sign, or an object that holds a ground mask.
        internal bool Applies {
            get {
                var selected = inspected.Row;
                if (selected == null) return false;
                return selected.Identity.Structure == LocationSigns.Structure || CommandBand.HoldsGroundMask(selected.Dependencies);
            }
        }

        // The state of the terrain output; Failed when the patcher couldn't read it.
        internal (string Text, bool Failed) Line() {
            string problem = null;
            var readable = editor.Attachment != null && inspected.Editable;
            var output = DependentOutput.None;
            if (readable) output = inspectedOutput.Of(editor.Attachment.Session, inspected.Row, out problem);
            var own = Describe(problem, output);
            var failed = problem != null;
            if (failed || !Idle(output) || inspected.Row.GroupPath == null) return (own, failed);
            var group = ObjectGroups.GroupOf(scan.Inventory, inspected.Row);
            if (group == null || editor.Attachment == null) return (own, failed);
            var held = groupOutput.Of(editor.Attachment.Session, group, out var groupProblem);
            if (groupProblem != null || Idle(held)) return (own, failed);
            var groupName = ReferenceReadout.Target(group.Identity, scan.ObservedStatus);
            var dissolved = ObjectGroups.DissolvedGroupOf(scan.Inventory?.Entries, inspected.Row) != null;
            return (CommandBand.GroupTerrain(groupName, Describe(null, held), held.Error != null, dissolved), failed);
        }

        internal UiAct RetryAct(string block) {
            var retried = inspected.Row?.Identity;
            var idle = block;
            if (idle == null) {
                var session = editor.Attachment.Session;
                var output = inspectedOutput.Of(session, inspected.Row, out _);
                var nothingPending = output.Outstanding.Count == 0;
                // The part left in a dissolved group retries the group's terrain, which no other row can reach.
                var dissolved = nothingPending ? ObjectGroups.DissolvedGroupOf(scan.Inventory?.Entries, inspected.Row) : null;
                var groupPending = dissolved != null && groupOutput.Of(session, dissolved, out _).Outstanding.Count != 0;
                if (groupPending) retried = dissolved.Identity;
                else if (nothingPending) idle = "No terrain output is pending.";
            }
            return ScenePatcherUi.Slot(
                "Retry", "Ask the game to rebuild the pending terrain output.", idle, () => Retry(retried), "Retry terrain output");
        }

        static bool Idle(DependentOutput output) => output.Error == null && output.Completed.Count == 0 && output.Outstanding.Count == 0;

        static string Describe(string problem, DependentOutput output) {
            var completed = TerrainOutputs.JoinItems(output.Completed);
            var outstanding = TerrainOutputs.JoinItems(output.Outstanding);
            return CommandBand.Terrain(problem, output.Error, output.Settled, completed, outstanding, output.Completed.Count != 0);
        }

        void Retry(TargetIdentity target) {
            var outcome = terrain.TrackEdit(() => editor.Attachment.Session.RetryOutput(target));
            var report = outcome.Applied ? "Terrain requested again." : $"Terrain retry refused: {outcome.Error}";
            feedback.Report(FeedbackPlace.Terrain, report);
        }
    }
}
