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
        readonly InspectorLayout inspector;
        readonly StarterLocation starter;
        readonly ConstructionSegmentsSection segments;

        internal ConnectionsTab(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.inspector = inspector;
            starter = new StarterLocation(host, ui, inspector, this);
            segments = new ConstructionSegmentsSection(host, ui, inspector, this);
            Binding = new MarkerBindingSection(host, ui, inspector, this);
        }

        public string Id => ScenePatcherUi.ConnectionsTab;
        public string Title => "Connections";

        internal MarkerBindingSection Binding { get; }

        // Why a pick in the world can't start; null when it can.
        internal string WorldPickBlock => host.Input.Selection == null ? "World selection is unavailable." : inspector.ChoiceBlock;

        public void Draw(UIPanelBuilder builder) {
            var kind = host.Kind;
            var showsCrossing = !kind.IsStarter && !kind.HoldsConstructionSegments && CommandBand.EditsCoverage(host.Selected.Identity);
            if (showsCrossing) host.CrossingConnections.Draw(builder);
            else Connection().Draw(builder);
        }

        public UiAct[] Acts() {
            var block = inspector.EditBlock;
            if (CommandBand.EditsCoverage(host.Selected?.Identity)) {
                return host.CrossingConnections.EditorActs(inspector.ChoiceBlock ?? block);
            }
            if (!host.Kind.IsStarter && !host.Kind.HoldsConstructionSegments && !Binding.HoldsBinding) return Array.Empty<UiAct>();
            var row = LocationActs(block);
            return new[] { row.Set, row.Detach, row.Clear, row.Pick };
        }

        internal UiAct[] ReplacementActs() => Connection().ReplacementActs();

        internal TrackLocationRow LocationActs(string block) => Connection().LocationActs(block);

        // The confirmed world choice that was made for the inspected object; null when there is none.
        internal SelectionIdentity ConfirmedChoice() {
            var confirmedForInspected = host.Input.Selection?.ConfirmedFor(host.Selected) == true;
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
            if (host.Kind.IsStarter) return starter;
            if (host.Kind.HoldsConstructionSegments) return segments;
            return Binding;
        }
    }
}
