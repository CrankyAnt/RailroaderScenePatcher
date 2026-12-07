// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // What the Connections tab offers for one kind of object that the track holds: a starter placement marker,
    // a construction controller, or a marker with a track binding.
    internal interface ITrackConnection {
        void Draw(UIPanelBuilder builder);

        // The world picks that fill the tab's fields.
        UiAct[] ReplacementActs();

        // Set, Detach, Clear and Picked for the entered values. The block is why the object can't be edited now.
        TrackLocationRow LocationActs(string block);
    }
}
