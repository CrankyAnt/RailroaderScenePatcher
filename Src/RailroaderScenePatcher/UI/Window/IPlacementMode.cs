// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // One way to place the inspected object on the Placement tab: its rows under the mode switch and its actions.
    // The block is why the object's placement can't be edited now; null when it can.
    internal interface IPlacementMode {
        string Name { get; }
        string Tip { get; }

        void Draw(UIPanelBuilder builder, string block);

        // Also called while nothing is inspected, with the block that says so.
        UiAct[] Acts(string block);
    }
}
