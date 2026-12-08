// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // An action in the window that needs the world to itself, such as a world choice for an edit or a typed
    // placement value. While it is open, clicks in the world don't reach the game. It ends by itself when the
    // player leaves the tab, the placement mode or the object it started on.
    internal sealed class WorldEditAction {
        readonly InspectorLayout inspector;
        readonly InspectedObject inspected;
        readonly EditFields fields;
        string tab;
        int placementMode;
        object target;
        // The placement field that opened the action; null once it lost focus.
        TMP_InputField numericField;
        int numericFocusFrame;

        internal WorldEditAction(InspectorLayout inspector, InspectedObject inspected, EditFields fields) {
            this.inspector = inspector;
            this.inspected = inspected;
            this.fields = fields;
        }

        internal bool Open { get; private set; }
        // True while a placement field holds the action open.
        internal bool EditingNumber => !ReferenceEquals(numericField, null);

        internal void Begin() {
            Open = true;
            tab = inspector.ActiveTab;
            placementMode = inspector.PlacementTab.Mode;
            target = inspected.Row?.Handle;
        }

        internal void BeginNumeric(TMP_InputField field) {
            Begin();
            numericField = field;
            numericFocusFrame = Time.frameCount;
        }

        internal void End() {
            Open = false;
            tab = null;
            target = null;
            numericField = null;
        }

        // Ends the action when the player left what it started on.
        internal void Sync(bool windowOpen) {
            if (Open && !SameContext(windowOpen)) End();
            ReleaseUnchangedNumber();
        }

        bool SameContext(bool windowOpen) {
            var sameView = tab == inspector.ActiveTab && placementMode == inspector.PlacementTab.Mode;
            return windowOpen && sameView && ReferenceEquals(target, inspected.Row?.Handle);
        }

        // A placement field that lost focus without a changed value no longer keeps the world to itself.
        void ReleaseUnchangedNumber() {
            if (!EditingNumber) return;
            // The frame of the click counts as focused, whatever the field reports.
            var focused = numericField != null && (numericField.isFocused || numericFocusFrame == Time.frameCount);
            var shown = focused ? null : fields.CurrentPlacement();
            if (!CommandBand.NumericEditBlocksWorld(focused, fields.Placement, shown)) End();
            if (!focused) numericField = null;
        }
    }
}
