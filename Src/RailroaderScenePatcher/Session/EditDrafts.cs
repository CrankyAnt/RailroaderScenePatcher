// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Session {
    // The values of one group of fields that the player typed but didn't apply.
    internal sealed class FieldDraft {
        internal readonly string Label;
        // The fields of the window that the values go back into.
        internal readonly string[] Fields;
        internal readonly string[] Values;

        internal FieldDraft(string label, string[] fields) {
            Label = label;
            Fields = fields;
            Values = (string[])fields.Clone();
        }
    }

    // What the player typed for an object without applying it, set aside while an edit reads the object again.
    internal sealed class EditDrafts {
        internal readonly SceneObservation Target;
        internal readonly IReadOnlyList<FieldDraft> Groups;

        internal EditDrafts(SceneObservation target, IReadOnlyList<FieldDraft> groups) {
            Target = target;
            Groups = groups;
        }
    }
}
