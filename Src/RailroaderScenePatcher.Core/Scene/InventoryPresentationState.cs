// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    internal enum OutlinerFilter { All, Problems, Changed, Disabled }

    // How the window presents the inventory: whether a redraw is due, the selection across scans, and the texts,
    // names and filters of its rows.
    internal sealed class InventoryPresentationState {
        internal const string NoEditableObjectsTerm = "No objects the patcher can edit";
        internal const string NoEditableObjects = "The patcher found no editable objects. "
            + "The game creates all the objects it checks on this map while the map runs.";
        internal const string CoverageRoot = TrackSpanListing.CrossingCoverageRoot;
        internal const string MarkerIdLine = SceneObservation.MarkerIdLine;
        internal const string InspectionOnlyMark = "inspection only";

        bool? stale;
        IReadOnlyList<SceneObservation> entries;
        SceneObservation selection;
        string search;
        OutlinerFilter mode;
        string changes;
        bool initialized;

        // True when anything the presentation shows changed since the last call.
        internal bool Observe(
            SceneInventory inventory, SceneObservation selected, string filter, OutlinerFilter filterMode = OutlinerFilter.All,
            string changedStamp = null) {
            // Entries is replaced by every successful scan, even when all displayed values match.
            var sameScan = initialized && ReferenceEquals(entries, inventory?.Entries) && stale == inventory?.IsStale;
            var sameView = ReferenceEquals(selection, selected) && search == filter && mode == filterMode && changes == changedStamp;
            entries = inventory?.Entries;
            selection = selected;
            search = filter;
            mode = filterMode;
            changes = changedStamp;
            initialized = true;
            stale = inventory?.IsStale;
            return !(sameScan && sameView);
        }

        // Stale snapshot rows remain inspectable; edits are still guarded by pinning.
        internal bool CanSelect(SceneInventory inventory, SceneObservation row) =>
            inventory != null && row != null && inventory.Entries.Contains(row);

        internal SceneObservation CurrentSelection(SceneInventory inventory, SceneObservation previous) {
            if (previous == null) return null;
            var matches = inventory.Entries
                .Where(item => ReferenceEquals(item.Handle, previous.Handle) && IsSameObject(item, previous))
                .Take(2)
                .ToArray();
            if (matches.Length == 0) return null;
            if (matches.Length == 1) return matches[0];
            // Two observations can share handle and identity (e.g., two CTC components on one object).
            var same = inventory.Entries.FirstOrDefault(item => ReferenceEquals(item, previous));
            return same ?? inventory.Entries.FirstOrDefault(item => item.Matches(previous));
        }

        internal static bool IsAdded(SceneObservation entry, string modId) =>
            entry != null && ModObjects.MadeBy(entry.Identity?.Path, modId);

        internal static Func<SceneObservation, bool> ChangedOrMade(Func<SceneObservation, bool> changed, string modId) =>
            entry => changed != null && changed(entry) || IsAdded(entry, modId);

        internal static bool Passes(SceneObservation entry, OutlinerFilter filter, Func<SceneObservation, bool> changed) =>
            filter switch {
                OutlinerFilter.All => true,
                OutlinerFilter.Problems => entry.Problems.Count != 0,
                OutlinerFilter.Disabled => !entry.Enabled,
                _ => changed != null && changed(entry),
            };

        internal static IReadOnlyList<SceneObservation> Rows(
            SceneInventory inventory, string search, OutlinerFilter filter, Func<SceneObservation, bool> changed) {
            if (inventory == null) return Array.Empty<SceneObservation>();
            return inventory.Search(search)
                .Where(entry => Passes(entry, filter, changed))
                .ToArray();
        }

        // Only show empty-list reason when every checked object was unlisted because it is runtime-created;
        // filtered/searched empty lists keep their count line.
        internal static string EmptyListReason(SceneInventory inventory) {
            if (inventory == null || inventory.CheckedCount == 0) return null;
            if (inventory.UnlistedReasons.Count != inventory.CheckedCount) return null;
            if (inventory.Entries.Count - ObjectGroups.HiddenCount(inventory.Entries) > 0) return null;
            var allRuntime = inventory.UnlistedReasons.All(reason => reason == SceneObjectRules.RuntimeObject);
            return allRuntime ? NoEditableObjects : null;
        }

        // Parses "Group key=value; ..." lines; key-less segments continue the preceding value.
        internal static (string Group, IReadOnlyList<KeyValuePair<string, string>> Values)? BindingValues(string line) {
            var first = line?.IndexOf('=') ?? -1;
            if (first < 0) return null;
            var space = line.LastIndexOf(' ', first);
            var group = space < 0 ? "" : line.Substring(0, space);
            var values = new List<KeyValuePair<string, string>>();
            string key = null;
            string value = null;
            foreach (var part in line.Substring(space + 1).Split(new[] { "; " }, StringSplitOptions.None)) {
                var equals = part.IndexOf('=');
                if (equals <= 0) {
                    if (key != null) value += "; " + part;
                    continue;
                }
                if (key != null) values.Add(new KeyValuePair<string, string>(key, value));
                key = part.Substring(0, equals);
                value = part.Substring(equals + 1);
            }
            if (key != null) values.Add(new KeyValuePair<string, string>(key, value));
            return (group, values);
        }

        internal static string MarkerIdOf(SceneObservation entry) => entry?.MarkerId;

        // Re-observe other holders of the old/new marker ID because their duplicate-ID problem status changes with the edit.
        internal static IReadOnlyList<SceneObservation> OtherMarkerIdHolders(
            IEnumerable<SceneObservation> entries, SceneObservation before, SceneObservation after) {
            var ids = new HashSet<string>(new[] { MarkerIdOf(before), MarkerIdOf(after) }.Where(id => id != null), StringComparer.Ordinal);
            var self = after?.Handle ?? before?.Handle;
            if (ids.Count == 0) return Array.Empty<SceneObservation>();
            return (entries ?? Enumerable.Empty<SceneObservation>())
                .Where(e => e != null && !ReferenceEquals(e.Handle, self))
                .Where(e => MarkerIdOf(e) is string id && ids.Contains(id))
                .ToArray();
        }

        // A part's name within its group, or the object's display name, numbered where objects share its path.
        internal static string Name(SceneObservation entry) {
            if (entry.GroupPath != null) return SceneObjectParts.PartName(entry.GroupPath, entry.Identity.Path);
            var namedByPath = entry.DisplayName == HierarchyPaths.Last(entry.Identity.Path);
            return namedByPath && OutlinerNames.SharedPathNames.TryGetValue(entry, out var numbered) ? numbered : entry.DisplayName;
        }

        internal static string Numbered(string name, int number) => $"{name} ({CommandBand.Number(number)})";

        // Object rows in one folder that would read the same, such as the lamps of a dissolved group beside lamps of the
        // same name, get a sequence number from west to east, as objects that share a path do. Other rows keep their label.
        internal static IReadOnlyDictionary<OutlineNode, string> DistinctLabels(IEnumerable<OutlineNode> siblings) {
            var labels = new Dictionary<OutlineNode, string>();
            var repeated = (siblings ?? Enumerable.Empty<OutlineNode>())
                .Where(node => node?.Row != null)
                .GroupBy(node => node.Label, StringComparer.Ordinal)
                .Where(same => same.Count() > 1);
            foreach (var same in repeated) {
                var westToEast = same
                    .OrderBy(node => At(node.Row, 0))
                    .ThenBy(node => At(node.Row, 2))
                    .ThenBy(node => node.Row.Identity.Path, StringComparer.Ordinal);
                var number = 0;
                foreach (var node in westToEast) {
                    number++;
                    labels[node] = Numbered(node.Label, number);
                }
            }
            return labels;
        }

        internal static (string Label, string Value) ObjectOrigin(SceneObservation entry) {
            var path = entry.Identity.Path;
            var fromMod = ModObjects.Within(path) || path.StartsWith(CoverageRoot + "/", StringComparison.Ordinal);
            return ("Origin", fromMod ? "Mod" : "Map");
        }

        // A part's path below its group, or its display name.
        internal static string PartLabel(SceneObservation part) {
            var path = part.Identity.Path;
            var group = part.GroupPath;
            var belowGroup = group != null && path.StartsWith(group + "/", StringComparison.Ordinal);
            return belowGroup ? path.Substring(group.Length + 1).Replace("/", " / ") : part.DisplayName;
        }

        internal static string RowMark(SceneObservation entry) => entry?.InspectionOnly == null ? null : InspectionOnlyMark;

        internal static string PartOf(SceneObservation entry, string groupPath = null) {
            if (entry?.SeparatePart == true) return "Separate part";
            groupPath = groupPath ?? entry?.GroupPath;
            return groupPath == null ? null : $"Part of: {HierarchyPaths.Last(groupPath)}";
        }

        // 95th percentile width (max if < 20), capped at 40% of window width while preserving inspectorMinimum.
        internal static float FitWidth(
            IEnumerable<float> nameWidths, float decoration, float windowWidth, float minimum, float inspectorMinimum, float divider) {
            var widths = (nameWidths ?? Array.Empty<float>()).OrderBy(width => width).ToArray();
            if (widths.Length == 0) return minimum;
            var index = widths.Length < 20 ? widths.Length - 1 : (int)Math.Ceiling(0.95 * widths.Length) - 1;
            var name = widths[index];
            var cap = Math.Min(0.4f * windowWidth, windowWidth - divider - inspectorMinimum);
            return (float)Math.Round(Math.Max(minimum, Math.Min(name + decoration, cap)));
        }

        // Edits refuse only on missing/stale inventory; changed definitions alone remain editable.
        internal static string Notice(SceneInventory inventory, bool definitionsStale) {
            if (inventory != null && !inventory.IsStale && !definitionsStale) {
                return "The object list is up to date. You can inspect and edit objects.";
            }
            var refuses = inventory == null || inventory.IsStale;
            var editing = refuses ? " Editing is unavailable until Refresh finishes." : "";
            return $"{StaleReason(inventory)}. Click Refresh to update the object list.{editing}";
        }

        static string StaleReason(SceneInventory inventory) {
            if (inventory == null) return "inspection is unavailable";
            if (inventory.IsStale) return inventory.StaleReason;
            return "loaded scene patch files changed or couldn't be read";
        }

        static bool IsSameObject(SceneObservation item, SceneObservation previous) =>
            TargetIdentity.SameObject(item.Identity, previous.Identity) && item.Identity.Structure == previous.Identity.Structure;

        static double At(SceneObservation row, int axis) => row.Position != null && row.Position.Count > axis ? row.Position[axis] : 0;
    }
}
