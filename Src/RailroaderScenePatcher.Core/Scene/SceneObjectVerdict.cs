// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    public enum GroupDisposition { Group, InspectionOnly, ExistingFamily, NotListed, GroupHolder }

    // What the scene object rules decided for one candidate group.
    public sealed class SceneObjectVerdict {
        internal SceneObjectVerdict(
            IHierarchyNode node,
            string path,
            GroupDisposition disposition,
            string reason,
            bool sentence = false,
            RefusalCode refusalCode = RefusalCode.None) {
            Node = node;
            Path = path;
            Disposition = disposition;
            Reason = reason;
            ReasonIsSentence = sentence;
            RefusalCode = refusalCode;
        }

        public bool ReasonIsSentence { get; }
        public RefusalCode RefusalCode { get; }
        public IHierarchyNode Node { get; }
        public string Path { get; }
        public GroupDisposition Disposition { get; }
        public string Reason { get; }
        // Null for an unrecognised inspection-only group or non-group; listed unrecognised groups use Unclassified.
        public string Category { get; internal set; }
        public string Kind { get; internal set; }
        public BridgeKind Bridge { get; internal set; }
        // Unprotected-crossing crossbuck: its own group under Grade crossing whose LOD models are not parts.
        public bool Crossbuck { get; internal set; }
        public string PadMarkerId { get; internal set; }
        // Group moves as a whole, but enabling/disabling is refused to keep track marker registrations intact.
        public bool HoldsTrackMarkers { get; internal set; }
    }
}
