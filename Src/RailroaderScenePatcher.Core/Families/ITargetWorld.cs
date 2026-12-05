// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    /// <summary>
    /// Game-facing seam for placement-and-activity scene target families.
    /// Coordinates use map space; inherits <see cref="IDisableRefusal"/> so targets switched by
    /// progression or map features refuse unholdable disables before mutation.
    /// </summary>
    public interface ITargetWorld<TObservation> : IDisableRefusal {
        /// <summary>Identifiers of the currently loaded maps.</summary>
        IEnumerable<string> MapIds { get; }
        /// <summary>Returns all live scene handles matching <paramref name="identity"/>.</summary>
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        /// <summary>Throws when <paramref name="target"/> no longer conforms to the family's editable pattern.</summary>
        void Preflight(object target);
        /// <summary>Captures the target's current placement, activity, and family-specific state.</summary>
        TObservation Observe(object target);
        /// <summary>Sets the target's active flag in the live scene.</summary>
        void SetActive(object target, bool active);
        /// <summary>Writes map-coordinate placement to the live scene target.</summary>
        void SetPlacement(object target, Placement placement);
    }
}
