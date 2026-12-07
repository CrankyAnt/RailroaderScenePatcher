// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The parts of a crossing in the outliner: which rows join a crossing, the label each takes under it and their order.
    internal static class CrossingMembers {
        internal static bool CanJoin(SceneObservation row) =>
            row != null && !row.SeparatePart && (row.FamilyId.IsCrossingEquipment() || CrossbuckIdentity.IsCrossbuck(row));

        internal static string MarkerIdOf(SceneObservation row) => row.Identity.PadMarkerId ?? row.OriginalPadMarkerId ?? row.MarkerId;

        // The labels of a crossing's parts in the order the outliner lists them.
        internal static string[] PartLabels(IEnumerable<SceneObservation> parts) {
            var rows = parts
                .Select(part => new OutlineNode { Row = part, Label = LabelUnder(part, OutlinerNames.RowName(part)) })
                .ToArray();
            Array.Sort(rows, Compare);
            return rows.Select(row => row.Label).ToArray();
        }

        internal static void Join(OutlineUnit holder, OutlineUnit member) {
            member.Node.Label = LabelUnder(member.Row, member.Node.Label);
            holder.Node.Children.Add(member.Node);
            holder.Node.Count += member.Node.Count;
        }

        internal static void Sort(OutlineNode crossing) => crossing.Children.Sort(Compare);

        // Strip " at <crossing>" suffix when equipment is nested under a crossing node.
        static string LabelUnder(SceneObservation row, string label) {
            if (row == null || ModObjects.IsPath(row.Identity.Path)) return label;
            var family = row.FamilyId;
            var namedByPath = family == FamilyId.CrossingMast || family == FamilyId.CrossingBell || CrossbuckIdentity.IsCrossbuck(row);
            return namedByPath ? HierarchyPaths.Last(row.Identity.Path) : label;
        }

        static int Compare(OutlineNode a, OutlineNode b) {
            var byKind = Rank(a.Row).CompareTo(Rank(b.Row));
            if (byKind != 0) return byKind;
            var byName = StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
            if (byName != 0) return byName;
            return StringComparer.Ordinal.Compare(a.Row?.Identity.Path ?? a.Key, b.Row?.Identity.Path ?? b.Key);
        }

        static int Rank(SceneObservation row) {
            if (row == null) return 99;
            if (CrossbuckIdentity.IsCrossbuck(row)) return 0;
            return FamilyDescriptors.ById(row.FamilyId)?.CrossingRank ?? 5;
        }
    }
}
