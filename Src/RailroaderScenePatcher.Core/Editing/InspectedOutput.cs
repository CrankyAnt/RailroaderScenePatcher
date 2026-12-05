// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Caches target resolution per session/observation so per-frame polling avoids rescanning the scene.
    internal sealed class InspectedOutput {
        PatchEditingSession owner;
        SceneObservation observed;
        object target;

        internal DependentOutput Of(PatchEditingSession session, SceneObservation inspected, out string problem) {
            problem = null;
            try {
                if (!ReferenceEquals(owner, session) || !ReferenceEquals(observed, inspected)) {
                    owner = null; observed = null;
                    target = session.Resolve(inspected.Identity);
                    owner = session; observed = inspected;
                }
                return session.OutputOf(target);
            } catch (Exception e) { problem = PatcherLog.Reason(e, useBaseException: true); return DependentOutput.None; }
        }
    }
}
