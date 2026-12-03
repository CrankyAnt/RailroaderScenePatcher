// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    // Generic game-facing seam for placement-and-activity scene target families.
    // Positions are in map coordinates. Inherits IDisableRefusal so families switched
    // by progression or map features refuse unholdable disables before mutation.
    public interface ITargetWorld<TObservation> : IDisableRefusal {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        // Throws when the target does not conform to the family's supported pattern.
        void Preflight(object target);
        TObservation Observe(object target);
        void SetActive(object target, bool active);
        void SetPlacement(object target, Placement placement);
    }
}
