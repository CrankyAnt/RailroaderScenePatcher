// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Central wiki link registry; empty entries are deliberate no-ops until the GitHub Wiki is finalized.
    internal static class GuideLinks {
        internal const string WikiRoot = "";

        internal const string Main = "main";
        internal const string Outliner = "outliner";
        internal const string Object = "object";
        internal const string Placement = "placement";
        internal const string Connections = "connections";
        internal const string Changes = "changes";
        internal const string EquipmentRefusal = "equipment-refusal";
        internal const string FailedAction = "failed-action";
        internal const string FormatReference = "format-reference";
        internal const string Recovery = "recovery";

        static readonly Dictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.Ordinal) {
            [Main] = "",
            [Outliner] = "",
            [Object] = "",
            [Placement] = "",
            [Connections] = "",
            [Changes] = "",
            [EquipmentRefusal] = "",
            [FailedAction] = "",
            [FormatReference] = "",
            [Recovery] = "",
        };

        internal static void Open(string topic) {
            if (String.IsNullOrEmpty(topic) || !Pages.TryGetValue(topic, out var page) || String.IsNullOrEmpty(page)) return;
            var url = String.IsNullOrEmpty(WikiRoot) ? page : WikiRoot + page;
            if (!String.IsNullOrEmpty(url)) Application.OpenURL(url);
        }
    }
}
