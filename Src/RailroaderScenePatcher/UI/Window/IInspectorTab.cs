// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // One of the inspector's tabs: its body for the inspected object and the actions in the row under it.
    internal interface IInspectorTab {
        string Id { get; }
        string Title { get; }

        // Called only while an object is inspected.
        void Draw(UIPanelBuilder builder);

        // Also called while nothing is inspected; the actions then carry the reason they can't run.
        UiAct[] Acts();
    }
}
