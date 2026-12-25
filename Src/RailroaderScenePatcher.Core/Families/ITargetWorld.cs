// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families;

public interface ITargetWorld<TObservation> : IDisableRefusal
{
    IEnumerable<string> MapIds { get; }
    IReadOnlyList<object> Resolve(TargetIdentity identity);
    void Preflight(object target);
    TObservation Observe(object target);
    void SetActive(object target, bool active);
    void SetPlacement(object target, Placement placement);
}
