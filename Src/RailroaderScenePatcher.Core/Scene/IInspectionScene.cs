// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    public interface IInspectionScene {
        IEnumerable<string> MapIds { get; }
        IEnumerable<SceneObservation> Discover();
        IEnumerable<SceneObservation> DiscoverInSteps();
        SceneObservation Observe(object handle, TargetIdentity identity);
        IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity);
        bool Present(object handle);
        // Null when listed; otherwise the exclusion reason.
        IEnumerable<string> CheckedObjects();
        object HolderOf(object handle);
    }
}
