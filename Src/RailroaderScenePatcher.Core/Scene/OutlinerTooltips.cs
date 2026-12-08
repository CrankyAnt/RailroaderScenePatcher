// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Scene {
    // The tooltips of outliner rows and folders.
    internal static class OutlinerTooltips {
        const string ChangedLine = "This mod changes the object. See the Changes tab for details.";

        internal static string Row(OutlinerGrouping.Result result, SceneObservation item, bool changed, FailureKind? failure) {
            string[] shown = null;
            result?.Shown.TryGetValue(item, out shown);
            var lines = new List<string> { OutlinerNames.OwnName(item), item.Identity.Path };
            var signs = result?.Signs;
            var groupPath = signs == null ? item.GroupPath : signs.GroupPathOf(item);
            if (groupPath != null) lines.Add(InventoryPresentationState.PartOf(item, groupPath));
            else if (item.FamilyId == FamilyId.SceneObject) lines.Add(GroupLine(item, shown));
            // A crossbuck is a group of its own and a part of its crossing, so it gets both lines.
            var crossing = groupPath == null ? WholeOutline.LatestCrossingOf(item) : null;
            if (crossing != null) lines.Add(InventoryPresentationState.PartOf(item, crossing.Label));
            if (shown != null) {
                var kind = shown[1] == null ? "" : $" / {shown[1]}";
                lines.Add(shown[0] + kind);
                if (shown[2] != null) lines.Add($"Place: {shown[2]}");
            }
            if (!item.Active) lines.Add("Inactive");
            if (item.InspectionOnly != null) lines.Add(CommandBand.InspectionOnlyLine(item.InspectionOnly));
            if (failure != null) lines.Add(CommandBand.FailureTooltipLine(failure.Value));
            else if (changed) lines.Add(ChangedLine);
            lines.AddRange(item.Problems.Select(problem => $"Problem: {problem}"));
            return Escaped(String.Join("\n", lines));
        }

        internal static string Folder(OutlineNode node) {
            var count = node.Count.ToString(CultureInfo.InvariantCulture);
            var noun = node.Count == 1 ? "object" : "objects";
            return Escaped($"{node.Label}\n{count} {noun}");
        }

        // The edit rules of a group row. Groups under Rail bridges follow rail bridge edit rules.
        static string GroupLine(SceneObservation item, string[] shown) {
            var category = shown?[0] ?? item.Category;
            var kind = shown?[1] ?? item.Kind;
            var railBridge = item.Bridge == BridgeKind.Rail || kind == SceneObjectCategories.RailBridges;
            var bridge = railBridge ? BridgeKind.Rail : item.Bridge;
            return CommandBand.GroupLine(CommandBand.TrackSide(ComplexKind.SceneObject, category, bridge));
        }

        static string Escaped(string text) => text.Replace("<", "\\u003c").Replace(">", "\\u003e");
    }
}
