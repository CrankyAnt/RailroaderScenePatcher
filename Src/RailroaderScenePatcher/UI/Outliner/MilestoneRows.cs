// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Outliner;

internal static class MilestoneRows
{
    internal static OutlineRows List(MilestonesPanel milestones, string search, OutlinerFilter filter)
    {
        var (groups, chosenGroup, chosen, unavailable) = milestones.Read();
        var listed = new OutlineRows { EmptyReason = unavailable, Summary = "Milestones are unavailable" };
        if (unavailable != null)
            return listed;
        var targets = new Dictionary<string, (MilestoneGroup Group, MilestoneObject? Item)>();
        UIOutlineItem constructions = new("construction", "Construction milestones"),
            deliveries = new("delivery", "Delivery milestones");
        var unlisted = new List<UIOutlineItem>();
        var shownLinks = 0;
        bool Matches(string name) => name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        foreach (var group in groups)
        {
            var folder =
                group.Id == null ? null
                : group.Constructs ? constructions
                : deliveries;
            var above = folder == null ? Array.Empty<string>() : new[] { folder.Identifier };
            var groupKey = "milestone/" + group.Id;
            var named = Matches(group.Name);
            var row = new UIOutlineItem(groupKey, group.Name);
            foreach (var item in group.Objects)
            {
                var name = milestones.NameOf(item.Native, item.Target);
                var entry = milestones.EntryOf(item.Target);
                if (!(named || Matches(name)) || !Passes(item, entry, filter))
                    continue;
                var key = groupKey + "/" + (item.Native != null ? "native/" + item.Native : item.Target?.Text);
                targets[key] = (group, item);
                row.AddChild(ObjectRow(key, name, item, entry));
                if (item.LinkedHere)
                    shownLinks++;
                if (ReferenceEquals(item, chosen))
                    listed.Select(key, above.Append(groupKey).ToArray());
            }
            if (row.Children.Count == 0 && !(named && filter == OutlinerFilter.All))
                continue;
            LabelFolder(row, group.Id == null ? null : MilestonesPanel.KindOf(group), "object");
            targets[groupKey] = (group, null);
            (folder?.Children ?? unlisted).Add(row);
            if (chosen == null && ReferenceEquals(group, chosenGroup))
                listed.Select(groupKey, above);
        }
        foreach (var folder in new[] { constructions, deliveries }.Where(folder => folder.HasChildren))
        {
            LabelFolder(folder, null, "milestone");
            listed.Rows.Add(folder);
        }
        listed.Rows.AddRange(unlisted);
        listed.Summary =
            constructions.Children.Count
            + deliveries.Children.Count
            + " of "
            + groups.Count(group => group.Id != null)
            + " milestones, "
            + shownLinks
            + " of "
            + groups.Sum(group => group.Objects.Count(item => item.LinkedHere))
            + " linked objects";
        listed.Click = key => !targets.TryGetValue(key, out var target) || milestones.Toggle(target.Group, target.Item);
        return listed;
    }

    static void LabelFolder(UIOutlineItem row, string? kind, string counted)
    {
        var (name, count) = (row.Text, row.Children.Count);
        row.Text = OutlinerPanel.FolderMarkup(count, name);
        row.Tooltip = OutlinerGrouping.WithoutMarkup(
            name + (kind == null ? "" : "\n" + kind) + "\n" + count + " " + counted + (count == 1 ? "" : "s")
        );
    }

    static bool Disabled(MilestoneObject item, SceneObservation? entry) => item.Disabled || entry is { Enabled: false };

    static bool Passes(MilestoneObject item, SceneObservation? entry, OutlinerFilter filter) =>
        filter switch
        {
            OutlinerFilter.Changed => item.SetByThisMod,
            OutlinerFilter.Disabled => item.State == UnlockedState.Removed || Disabled(item, entry),
            OutlinerFilter.Problems => item.Problems.Count != 0,
            _ => true,
        };

    static UIOutlineItem ObjectRow(string key, string name, MilestoneObject item, SceneObservation? entry)
    {
        var disabled = Disabled(item, entry);
        var state = item.State switch
        {
            UnlockedState.Removed => "marked as removed",
            _ when disabled => "disabled",
            UnlockedState.InMap => "in the map",
            UnlockedState.Replaced => "replaced",
            UnlockedState.Missing => "missing",
            _ => null,
        };
        var inactive = !disabled && entry is { Active: false };
        var lines = new List<string?>
        {
            name,
            entry?.Identity.Path ?? MilestonesPanel.KindOf(item),
            state == null ? null : "State: " + state,
            inactive ? "Inactive" : null,
            item.SetByThisMod ? "This mod sets a link or a removed mark for this object." : null,
        };
        lines.AddRange(item.Problems.Select(problem => "Problem: " + problem.Text));
        return new UIOutlineItem(
            key,
            OutlinerPanel.RowMarkup(
                InventoryPresentationState.RowMarkers(item.Problems.Count != 0, item.SetByThisMod, added: false),
                name,
                state ?? (item.Native != null ? "Map Editor" : null),
                inactive
            )
        )
        {
            Tooltip = OutlinerGrouping.WithoutMarkup(String.Join("\n", lines.Where(line => line != null))),
        };
    }
}
