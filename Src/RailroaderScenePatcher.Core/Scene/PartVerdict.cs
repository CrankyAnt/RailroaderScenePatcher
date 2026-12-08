// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
    public enum PartDisposition { Part, ExistingFamily, NotListed }

    // What the part walk decided for one child object of a listed group.
    public sealed class PartVerdict {
        internal PartVerdict(IHierarchyNode node, string path, string groupPath, PartDisposition disposition, string reason) {
            Node = node;
            Path = path;
            GroupPath = groupPath;
            Disposition = disposition;
            Reason = reason;
        }

        public IHierarchyNode Node { get; }
        public string Path { get; }
        public string GroupPath { get; }
        public PartDisposition Disposition { get; }
        public string Reason { get; }
        public bool Separate => Disposition != PartDisposition.NotListed && GroupPath == null;
        public bool FormerBridgeGroup { get; internal set; }

        // The same verdict for a part outside its group's group range: a separate part.
        internal PartVerdict WithoutGroup() =>
            new PartVerdict(Node, Path, null, Disposition, Reason) { FormerBridgeGroup = FormerBridgeGroup };
    }
}
