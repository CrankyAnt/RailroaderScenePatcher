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
        var folders = new Dictionary<MilestoneKind, UIOutlineItem>
        {
            [MilestoneKind.Construction] = new("construction", MilestoneGroup.HeadingOf(MilestoneKind.Construction)),
            [MilestoneKind.Activation] = new("activation", MilestoneGroup.HeadingOf(MilestoneKind.Activation)),
            [MilestoneKind.Delivery] = new("delivery", MilestoneGroup.HeadingOf(MilestoneKind.Delivery)),
        };
        var unlisted = new List<UIOutlineItem>();
        var shownLinked = new HashSet<string?>();
        bool Matches(string name) => name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        foreach (var group in groups)
        {
            var folder = group.Kind is { } kind ? folders[kind] : null;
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
                var key = groupKey + "/" + KeyOf(item);
                targets[key] = (group, item);
                row.AddChild(ObjectRow(key, name, item, entry));
                if (item.LinkedHere || item is { Link: null, LinkedInAnyVersion: true })
                    shownLinked.Add(KeyOf(item));
                if (ReferenceEquals(item, chosen))
                    listed.Select(key, above.Append(groupKey).ToArray());
            }
            if (row.Children.Count == 0 && !(named && Passes(group, filter)))
                continue;
            LabelMilestone(row, group);
            targets[groupKey] = (group, null);
            (folder?.Children ?? unlisted).Add(row);
            if (chosen == null && ReferenceEquals(group, chosenGroup))
                listed.Select(groupKey, above);
        }
        foreach (var folder in folders.Values.Where(folder => folder.HasChildren))
        {
            folder.Tooltip = FolderTooltip(folder, "milestone");
            folder.Text = OutlinerPanel.FolderMarkup(folder.Children.Count, folder.Text);
            listed.Rows.Add(folder);
        }
        listed.Rows.AddRange(unlisted);
        listed.Summary =
            folders.Values.Sum(folder => folder.Children.Count)
            + " of "
            + groups.Count(group => group.Kind != null)
            + " milestones, "
            + shownLinked.Count
            + " of "
            + groups
                .SelectMany(group => group.Objects)
                .Where(item => item.LinkedInAnyVersion)
                .Select(KeyOf)
                .Distinct()
                .Count()
            + " linked objects";
        listed.Click = (key, _) =>
            !targets.TryGetValue(key, out var target) || milestones.Toggle(target.Group, target.Item);
        return listed;
    }

    static string? KeyOf(MilestoneObject item) => item.Native != null ? "native/" + item.Native : item.Target?.Text;

    static string FolderTooltip(UIOutlineItem row, string counted, params string?[] lines) =>
        Tooltip(
            lines.Prepend(row.Text).Append(row.Children.Count + " " + counted + (row.Children.Count == 1 ? "" : "s"))
        );

    static string Tooltip(IEnumerable<string?> lines) =>
        OutlinerGrouping.WithoutMarkup(String.Join("\n", lines.Where(line => line != null)));

    static void LabelMilestone(UIOutlineItem row, MilestoneGroup group)
    {
        var state =
            group.Marked ? "marked as completed"
            : group.MarkedByAnotherMod ? "marked as completed by another mod"
            : null;
        row.Tooltip = FolderTooltip(
            row,
            "object",
            group
                .Problems.Select(problem => "Problem: " + problem.Text)
                .Prepend(state == null ? null : "State: " + state)
                .Prepend(group.Id == null ? null : MilestonesPanel.KindOf(group))
                .ToArray()
        );
        row.Text = OutlinerPanel.FolderMarkup(
            row.Children.Count,
            row.Text,
            InventoryPresentationState.RowMarkers(group.Problems.Count != 0, group.SetByThisMod, added: false)
        );
    }

    static bool Passes(MilestoneGroup group, OutlinerFilter filter) =>
        filter switch
        {
            OutlinerFilter.All => true,
            OutlinerFilter.Changed => group.SetByThisMod,
            OutlinerFilter.Problems => group.Problems.Count != 0,
            _ => false,
        };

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
            Tooltip = Tooltip(lines),
        };
    }
}
