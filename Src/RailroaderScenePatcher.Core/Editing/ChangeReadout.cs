// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // The lines that tell what the edited mod changes about one object.
    internal sealed class ChangeReadout {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal ChangeReadout(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        // Empty unless the file has exactly one modification for the object. A modification that is not applied
        // gives one line that says why.
        internal IReadOnlyList<string> Lines(TargetIdentity target) {
            if (session.Document == null || target == null) return Array.Empty<string>();
            try {
                var resolved = engine.ResolveUnique(target);
                var own = session.Entries.Own(resolved);
                if (own.Count != 1) return Array.Empty<string>();
                var failure = session.NotAppliedEntries.Of(ScenePatchFile.Key(own[0]));
                if (failure != null) {
                    return new[] { $"{FailureLabels.Of(failure.Kind)}. {ScenePatchFile.Sentence(failure.Reason)}." };
                }
                return AppliedLines(target, resolved, own[0]);
            } catch (InvalidOperationException) {
                return Array.Empty<string>();
            }
        }

        IReadOnlyList<string> AppliedLines(TargetIdentity target, object resolved, JObject item) {
            var state = engine.RecordedState(resolved, ModificationParser.Parse(item).State);
            var createsObject = item[ModObjects.SourceMember] != null;
            var added = createsObject || ModObjects.MadeBy(target.Path, session.ScenePatchFileKey);
            var placement = createsObject ? null : state.Placement;
            // The file holds a part's placement in its group's frame; the readout compares map positions, as the
            // Placement tab shows them.
            var isFixed = placement != null && placement.Following == null;
            if (isFixed) placement = scene.InMap(resolved, placement);
            var lines = ObjectStateFormatter.ChangeLines(state, engine.Underlying(resolved), placement, added).ToList();
            if (state.CrossingBell != null) lines.Add($"Bell sound: {BellName(resolved, state.CrossingBell)}");
            return lines;
        }

        string BellName(object resolved, string identifier) {
            var choice = scene.BellOptions(resolved).FirstOrDefault(option => option.Identifier == identifier);
            return choice?.Name ?? CrossingBellChoice.Label(identifier);
        }
    }
}
