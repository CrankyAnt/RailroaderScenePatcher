// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Connections tab: what ties the inspected object to the track. A crossing shows the crossing connections
    // panel; every other object shows the connection of its kind.
    internal sealed class ConnectionsTab : IInspectorTab {
        internal const string InvalidLocation =
            $"one or more track location values are missing or invalid. {WindowGuidance.EnterTrackLocation}";
        internal static readonly string[] LocationLabels = { "Segment", "End", "Distance" };

        readonly PatcherBehaviour host;
        readonly StarterLocation starter;
        readonly ConstructionSegmentsSection segments;
        readonly MarkerBindingSection binding;

        internal ConnectionsTab(PatcherBehaviour host, ScenePatcherUi ui, InspectedEdits inspectedEdits, ModChangeState modChanges) {
            this.host = host;
            starter = new StarterLocation(host, ui, inspectedEdits, modChanges, this);
            segments = new ConstructionSegmentsSection(host, ui, modChanges, this);
            binding = new MarkerBindingSection(host, ui, inspectedEdits, modChanges, this);
        }

        public string Id => ScenePatcherUi.ConnectionsTab;
        public string Title => "Connections";

        // Why a pick in the world can't start; null when it can.
        internal string WorldPickBlock => host.Input.Selection == null ? "World selection is unavailable." : host.Blocks.ChoiceBlock;

        public void Draw(UIPanelBuilder builder) {
            var inspected = host.Inspected;
            var holdsOther = inspected.IsStarter || inspected.HoldsConstructionSegments;
            var showsCrossing = !holdsOther && CommandBand.EditsCoverage(inspected.Row.Identity);
            if (showsCrossing) host.CrossingConnections.Draw(builder);
            else Connection().Draw(builder);
        }

        public UiAct[] Acts() {
            var block = host.Blocks.TabBlock;
            if (CommandBand.EditsCoverage(host.Inspected.Row?.Identity)) {
                return host.CrossingConnections.EditorActs(host.Blocks.ChoiceBlock ?? block);
            }
            var inspected = host.Inspected;
            if (!inspected.IsStarter && !inspected.HoldsConstructionSegments && !inspected.HoldsBinding) return Array.Empty<UiAct>();
            var row = LocationActs(block);
            return new[] { row.Set, row.Detach, row.Clear, row.Pick };
        }

        // Applies the track binding that the fields hold.
        internal void ApplyBinding() => binding.Apply();

        internal UiAct[] ReplacementActs() => Connection().ReplacementActs();

        internal TrackLocationRow LocationActs(string block) => Connection().LocationActs(block);

        // The confirmed world choice that was made for the inspected object; null when there is none.
        internal SelectionIdentity ConfirmedChoice() {
            var confirmedForInspected = host.Input.Selection?.ConfirmedFor(host.Inspected.Row) == true;
            return confirmedForInspected ? host.Input.Selection.Confirmed.Identity : null;
        }

        // Picked takes the confirmed segment into the segment field. Once it has, Cancel puts the current values back.
        internal UiAct PickedSegmentAct(string block, string cancelTip, string notPicked) {
            if (host.Picked.Shown) return ScenePatcherUi.Slot("Cancel", cancelTip, null, host.Picked.Cancel);
            var confirmed = ConfirmedChoice();
            var isSegment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
            var reason = block ?? (isSegment ? null : notPicked);
            return ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", reason, () => {
                host.Fields.Binding[0] = confirmed.Identifier;
                host.PadBinding.UseFields();
            }, "Picked segment");
        }

        ITrackConnection Connection() {
            if (host.Inspected.IsStarter) return starter;
            if (host.Inspected.HoldsConstructionSegments) return segments;
            return binding;
        }
    }
}
