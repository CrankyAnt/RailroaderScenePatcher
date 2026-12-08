// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    internal enum OutlinerFilter { All, Problems, Changed, Disabled }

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

        internal void ForgetSelection() {
            revealed = null;
            pendingScroll = null;
        }

        internal void FinishScroll() => pendingScroll = null;
        // A selection made outside the outliner, such as a confirm in the world, scrolls its row into view once.
        bool scrollNext;
        internal void ScrollToNextSelection() => scrollNext = true;
        // A requested scroll that the next outliner build has yet to take; a refresh that skips the rows would lose it.
        internal bool ScrollRequested => scrollNext;

        internal (bool ForceExpand, IReadOnlyList<string> OpenPath, bool ScrollToSelection, bool ResetScroll) Update(
            string search, string selected, IReadOnlyList<string> ancestors,
            OutlinerFilter filter = OutlinerFilter.All, bool byPlace = false) {
            var normalized = search ?? "";
            // Each build takes the request, so a refresh never waits on a row that isn't drawn.
            var scrollAsked = scrollNext; scrollNext = false;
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

            if (cleared || viewChanged) pendingScroll = selected;
            else if (pendingScroll != selected) pendingScroll = null;
            if (scrollAsked && selected != null) pendingScroll = selected;

            var resetScroll = (cleared || viewChanged) && selected == null;
            var reveal = selected != null && (cleared || viewChanged || revealed != selected || !revealedPath.SequenceEqual(ancestors));
            // The selected row moved in the tree, for example when its group dissolves or forms again: keep it in view.
            if (selected != null && revealed == selected && !revealedPath.SequenceEqual(ancestors)) pendingScroll = selected;
            revealed = selected;
            revealedPath = ancestors;
            return (false, reveal ? ancestors : Array.Empty<string>(), pendingScroll != null, resetScroll);
        }
    }

    internal sealed class InventoryPresentationState {
        internal const string AllFilter = "All", ChangedFilter = "Changed", DisabledFilter = "Disabled", ProblemsFilter = "Problems";
        internal const string StaleProblems = "Problems may be out of date. " + WindowGuidance.ClickRefresh;
        internal static string InventoryRead(bool inspectedGone) =>
            "Refresh checked the inventory and the loaded scene patch files. The scene stayed as it was." + (inspectedGone ? " The inspected object is no longer present." : "");
        bool? stale;
        IReadOnlyList<SceneObservation> entries;
        SceneObservation selection;
        string search;
        OutlinerFilter mode;
        string changes;
        bool initialized;

        internal bool Observe(SceneInventory inventory, SceneObservation selected, string filter, OutlinerFilter filterMode = OutlinerFilter.All, string changedStamp = null) {
            // Entries is replaced by every successful scan, even when all displayed values match.
            var changed = !initialized || !ReferenceEquals(entries, inventory?.Entries) ||
                !ReferenceEquals(selection, selected) || search != filter || mode != filterMode || changes != changedStamp || stale != inventory?.IsStale;
            entries = inventory?.Entries; selection = selected; search = filter; mode = filterMode; changes = changedStamp; initialized = true;
            stale = inventory?.IsStale;
            return changed;
        }

        internal static bool IsAdded(SceneObservation entry, string modId) => entry != null && ModObjects.MadeBy(entry.Identity?.Path, modId);

        internal static Func<SceneObservation, bool> ChangedOrMade(Func<SceneObservation, bool> changed, string modId) =>
            entry => changed != null && changed(entry) || IsAdded(entry, modId);

        internal static bool Passes(SceneObservation entry, OutlinerFilter filter, Func<SceneObservation, bool> changed) =>
            filter == OutlinerFilter.All || (filter == OutlinerFilter.Problems ? entry.Problems.Count != 0 : filter == OutlinerFilter.Disabled ? !entry.Enabled : changed != null && changed(entry));
        internal static IReadOnlyList<SceneObservation> Rows(SceneInventory inventory, string search, OutlinerFilter filter, Func<SceneObservation, bool> changed) =>
            inventory == null ? Array.Empty<SceneObservation>() : inventory.Search(search).Where(entry => Passes(entry, filter, changed)).ToArray();
        internal const string NoEditableObjectsTerm = "No objects the patcher can edit";
        internal const string NoEditableObjects = "The patcher found no editable objects. The game creates all the objects it checks on this map while the map runs.";
        // Only show empty-list reason when every checked object was unlisted because it is runtime-created; filtered/searched empty lists keep their count line.
        internal static string EmptyListReason(SceneInventory inventory) {
            if (inventory == null || inventory.CheckedCount == 0 || inventory.UnlistedReasons.Count != inventory.CheckedCount) return null;
            if (inventory.Entries.Count - OutlinerGrouping.HiddenCount(inventory.Entries) > 0) return null;
            return inventory.UnlistedReasons.All(reason => reason == SceneObjectRules.RuntimeObject) ? NoEditableObjects : null;
        }
        internal const string CoverageRoot = SceneObjectRules.CrossingCoverageRoot;

        internal const string MarkerIdLine = SceneObservation.MarkerIdLine;

        // Parses "Group key=value; ..." lines; key-less segments continue the preceding value.
        internal static (string Group, IReadOnlyList<KeyValuePair<string, string>> Values)? BindingValues(string line) {
            var first = line?.IndexOf('=') ?? -1;
            if (first < 0) return null;
            var space = line.LastIndexOf(' ', first);
            var group = space < 0 ? "" : line.Substring(0, space);
            var values = new List<KeyValuePair<string, string>>();
            string key = null, value = null;
            foreach (var part in line.Substring(space + 1).Split(new[] { "; " }, StringSplitOptions.None)) {
                var equals = part.IndexOf('=');
                if (equals <= 0) { if (key != null) value += "; " + part; continue; }
                if (key != null) values.Add(new KeyValuePair<string, string>(key, value));
                key = part.Substring(0, equals); value = part.Substring(equals + 1);
            }
            if (key != null) values.Add(new KeyValuePair<string, string>(key, value));
            return (group, values);
        }
        internal static string MarkerIdOf(SceneObservation entry) => entry?.MarkerId;
        // Re-observe other holders of the old/new marker ID because their duplicate-ID problem status changes with the edit.
        internal static IReadOnlyList<SceneObservation> OtherMarkerIdHolders(IEnumerable<SceneObservation> entries, SceneObservation before, SceneObservation after) {
            var ids = new HashSet<string>(new[] { MarkerIdOf(before), MarkerIdOf(after) }.Where(id => id != null), StringComparer.Ordinal);
            var self = after?.Handle ?? before?.Handle;
            if (ids.Count == 0) return Array.Empty<SceneObservation>();
            return (entries ?? Enumerable.Empty<SceneObservation>()).Where(e => e != null && !ReferenceEquals(e.Handle, self) && MarkerIdOf(e) is string id && ids.Contains(id)).ToArray();
        }
        internal static string Name(SceneObservation entry) => entry.GroupPath != null ? SceneObjectRules.PartName(entry.GroupPath, entry.Identity.Path)
            : entry.DisplayName == Last(entry.Identity.Path) && SharedPathNames.TryGetValue(entry, out var numbered) ? numbered : entry.DisplayName;
        // Display-only sequence names for shared-path objects; does not mutate underlying observation identities.
        internal static IReadOnlyDictionary<SceneObservation, string> SharedPathNames = new Dictionary<SceneObservation, string>();
        internal static string Numbered(string name, int number) => name + " (" + ShownNumber.Text(number) + ")";
        // Object rows in one folder that would read the same, such as the lamps of a dissolved group beside lamps of the
        // same name, get a sequence number from west to east, as objects that share a path do. Other rows keep their label.
        internal static IReadOnlyDictionary<OutlineNode, string> DistinctLabels(IEnumerable<OutlineNode> siblings) {
            var labels = new Dictionary<OutlineNode, string>();
            foreach (var same in (siblings ?? Enumerable.Empty<OutlineNode>()).Where(node => node?.Row != null).GroupBy(node => node.Label, StringComparer.Ordinal).Where(g => g.Count() > 1)) {
                var number = 0;
                foreach (var node in same.OrderBy(node => At(node.Row, 0)).ThenBy(node => At(node.Row, 2)).ThenBy(node => node.Row.Identity.Path, StringComparer.Ordinal))
                    labels[node] = Numbered(node.Label, ++number);
            }
            return labels;
        }
        static double At(SceneObservation row, int axis) => row.Position != null && row.Position.Count > axis ? row.Position[axis] : 0;
        static string Last(string path) => path.Substring(path.LastIndexOf('/') + 1);

        internal static (string Label, string Value) ObjectOrigin(SceneObservation entry) {
            var path = entry.Identity.Path;
            var fromMod = ModObjects.Within(path)
                || path.StartsWith(CoverageRoot + "/", StringComparison.Ordinal);
            return ("Origin", fromMod ? "Mod" : "Map");
        }

        // Context marks a non-matching parent shown only to hold matching descendants.
        internal sealed class OutlineNode {
            internal string Key, Label;
            internal SceneObservation Row;
            internal bool Context;
            internal int Count;
            internal readonly List<OutlineNode> Children = new List<OutlineNode>();
        }
        internal static string PartLabel(SceneObservation part) {
            var path = part.Identity.Path; var group = part.GroupPath;
            return group != null && path.StartsWith(group + "/", StringComparison.Ordinal) ? path.Substring(group.Length + 1).Replace("/", " / ") : part.DisplayName;
        }
        // A group the range dissolved has no row; its modifications show on the part left in range.
        internal static IReadOnlyList<TargetIdentity> ChangeTargets(IReadOnlyList<SceneObservation> entries, SceneObservation entry) {
            if (entry == null) return Array.Empty<TargetIdentity>();
            var group = OutlinerGrouping.DissolvedGroupOf(entries, entry);
            return group == null ? new[] { entry.Identity } : new[] { entry.Identity, group.Identity };
        }
        internal static bool IsChanged(PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry) =>
            session != null && entry != null && (session.IsChanged(entry.Identity)
                || OutlinerGrouping.DissolvedGroupOf(entries, entry) is SceneObservation group && session.IsChanged(group.Identity));
        internal static NotAppliedModification NotApplied(PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry) =>
            session == null || entry == null ? null : session.NotApplied(entry.Identity)
                ?? (OutlinerGrouping.DissolvedGroupOf(entries, entry) is SceneObservation group ? session.NotApplied(group.Identity) : null);
        // groupCenter: the entry's Placement tab shows its group center, so its own position line names the pivot.
        // A group's change on its part always names the pivot.
        internal static IReadOnlyList<string> ChangeLines(PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry, bool groupCenter = false) {
            if (session == null || entry == null) return Array.Empty<string>();
            var lines = session.Changes(entry.Identity).Select(line => groupCenter ? EnteredEditValues.NamedPivot(line) : line).ToList();
            var group = OutlinerGrouping.DissolvedGroupOf(entries, entry) ?? ListedGroupOf(entries, entry);
            if (group != null) lines.AddRange(session.Changes(group.Identity).Select(line => "By the modification of the group " + Last(group.Identity.Path) + ": " + EnteredEditValues.NamedPivot(line)));
            return lines;
        }
        // The listed group a part moves with. A separate part keeps its own map position, so its group's change doesn't move it.
        static SceneObservation ListedGroupOf(IReadOnlyList<SceneObservation> entries, SceneObservation part) {
            if (entries == null || part == null || part.SeparatePart) return null;
            var path = OutlinerGrouping.GroupPathOf(entries, part);
            if (path == null) return null;
            var found = entries.Where(e => e != null && e.GroupPath == null && !e.SeparatePart && SceneObjectRules.InFamilies(e.Family)
                && e.Identity.Scene == part.Identity.Scene && e.Identity.Path == path).Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }

        internal static string RemovalResult(bool own, bool group, TargetIdentity dissolvedGroup) {
            var groupText = "the modification of the group " + Last(dissolvedGroup.Path);
            return own && group ? "Removal completed: this object's modification and " + groupText + "."
                : group ? "Removal completed: " + groupText + "." : null;
        }

        // The game's group of a part, for edit rules; a dissolved group still counts here.
        internal static SceneObservation GroupOf(SceneInventory inventory, SceneObservation part) => GroupAt(inventory, part, OutlinerGrouping.GameGroupPathOf(inventory?.Entries, part));
        // The group Select group inspects: a member's listed group, or the listed group a separate part was split from.
        internal static SceneObservation SelectableGroupOf(SceneInventory inventory, SceneObservation part) =>
            part?.SeparatePart == true ? (OutlinerGrouping.SplitFromDissolved(inventory?.Entries, part) ? null : GroupAt(inventory, part, part.SeparateFrom))
            : OutlinerGrouping.GroupPathOf(inventory?.Entries, part) == null ? null : GroupOf(inventory, part);
        static SceneObservation GroupAt(SceneInventory inventory, SceneObservation part, string path) {
            if (inventory == null || path == null) return null;
            var found = inventory.Entries.Where(entry => entry.GroupPath == null && SceneObjectRules.InFamilies(entry.Family) && entry.Identity.Scene == part.Identity.Scene && entry.Identity.Path == path).Take(2).ToArray();
            return found.Length == 1 ? found[0] : null;
        }
        internal const string InspectionOnlyMark = "inspection only";
        internal static string RowMark(SceneObservation entry) => entry?.InspectionOnly == null ? null : InspectionOnlyMark;
        internal static string PartOf(SceneObservation entry, string groupPath = null) {
            if (entry?.SeparatePart == true) return "Separate part";
            groupPath = groupPath ?? entry?.GroupPath;
            return groupPath == null ? null : "Part of: " + groupPath.Substring(groupPath.LastIndexOf('/') + 1);
        }

        // 95th percentile width (max if < 20), capped at 40% of window width while preserving inspectorMinimum.
        internal static float FitWidth(IEnumerable<float> nameWidths, float decoration, float windowWidth, float minimum, float inspectorMinimum, float divider) {
            var widths = (nameWidths ?? Array.Empty<float>()).OrderBy(width => width).ToArray();
            if (widths.Length == 0) return minimum;
            var name = widths.Length < 20 ? widths[widths.Length - 1] : widths[(int)Math.Ceiling(0.95 * widths.Length) - 1];
            var cap = Math.Min(0.4f * windowWidth, windowWidth - divider - inspectorMinimum);
            return (float)Math.Round(Math.Max(minimum, Math.Min(name + decoration, cap)));
        }

        // Edits refuse only on missing/stale inventory; changed definitions alone remain editable.
        internal static string Notice(SceneInventory inventory, bool definitionsStale) {
            if (inventory != null && !inventory.IsStale && !definitionsStale) return "The object list is up to date. You can inspect and edit objects.";
            var refuses = inventory == null || inventory.IsStale;
            return (inventory == null ? "inspection is unavailable" : inventory.IsStale ? inventory.StaleReason : "loaded scene patch files changed or couldn't be read") +
                ". Click Refresh to update the object list." + (refuses ? " Editing is unavailable until Refresh finishes." : "");
        }

        // Stale snapshot rows remain inspectable; edits are still guarded by pinning.
        internal bool CanSelect(SceneInventory inventory, SceneObservation row) =>
            inventory != null && row != null && inventory.Entries.Contains(row);

        internal SceneObservation CurrentSelection(SceneInventory inventory, SceneObservation previous) {
            if (previous == null) return null;
            var matches = inventory.Entries.Where(item => ReferenceEquals(item.Handle, previous.Handle) &&
                TargetIdentity.SameObject(item.Identity, previous.Identity) && item.Identity.Structure == previous.Identity.Structure).Take(2).ToArray();
            // Two observations can share handle and identity (e.g., two CTC components on one object).
            if (matches.Length <= 1) return matches.Length == 1 ? matches[0] : null;
            return inventory.Entries.FirstOrDefault(item => ReferenceEquals(item, previous)) ?? inventory.Entries.FirstOrDefault(item => item.Matches(previous));
        }
    }
}
