// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Search expands the current results without recording those branches as manually open.
    internal sealed class OutlinerExpansion {
        bool initialized;
        bool searching;
        string lastSearch = "";
        OutlinerFilter lastFilter;
        bool lastByPlace;
        string revealed;
        string pendingScroll;
        IReadOnlyList<string> revealedPath = Array.Empty<string>();
        // A selection made outside the outliner, such as a confirm in the world, scrolls its row into view once.
        bool scrollNext;

        // A requested scroll that the next outliner build has yet to take; a refresh that skips the rows would lose it.
        internal bool ScrollRequested => scrollNext;

        internal void ForgetSelection() {
            revealed = null;
            pendingScroll = null;
        }

        internal void FinishScroll() => pendingScroll = null;

        internal void ScrollToNextSelection() => scrollNext = true;

        internal (bool ForceExpand, IReadOnlyList<string> OpenPath, bool ScrollToSelection, bool ResetScroll) Update(
            string search, string selected, IReadOnlyList<string> ancestors,
            OutlinerFilter filter = OutlinerFilter.All, bool byPlace = false) {
            var normalized = search ?? "";
            // Each build takes the request, so a refresh never waits on a row that isn't drawn.
            var scrollAsked = scrollNext;
            scrollNext = false;
            var wasSearching = searching;
            var searchChanged = initialized && normalized != lastSearch;
            var viewChanged = initialized && (filter != lastFilter || byPlace != lastByPlace);
            var cleared = wasSearching && normalized.Length == 0;

            initialized = true;
            lastSearch = normalized;
            lastFilter = filter;
            lastByPlace = byPlace;
            searching = normalized.Length != 0;

            if (searching) {
                pendingScroll = null;
                return (true, Array.Empty<string>(), false, searchChanged || viewChanged);
            }

            var reset = cleared || viewChanged;
            if (reset) pendingScroll = selected;
            else if (pendingScroll != selected) pendingScroll = null;
            if (scrollAsked && selected != null) pendingScroll = selected;

            bool Moved() => !revealedPath.SequenceEqual(ancestors);
            var resetScroll = reset && selected == null;
            var reveal = selected != null && (reset || revealed != selected || Moved());
            // The selected row moved in the tree, for example when its group dissolves or forms again: keep it in view.
            if (selected != null && revealed == selected && Moved()) pendingScroll = selected;
            revealed = selected;
            revealedPath = ancestors;
            return (false, reveal ? ancestors : Array.Empty<string>(), pendingScroll != null, resetScroll);
        }
    }
}
