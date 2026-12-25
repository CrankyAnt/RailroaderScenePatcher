// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window;

internal static class GuideLinks
{
    const string WikiRoot = "https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/";

    internal const string Main = "main";
    internal const string Outliner = "outliner";
    internal const string Object = "object";
    internal const string Placement = "placement";
    internal const string Connections = "connections";
    internal const string CircuitEditor = "circuit-editor";
    internal const string Changes = "changes";
    internal const string EquipmentRefusal = "equipment-refusal";
    internal const string FailedAction = "failed-action";
    internal const string FormatReference = "format-reference";
    internal const string Recovery = "recovery";

    static readonly Dictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Main] = WikiRoot + "Use-the-window#open-scene-patcher",
        [Outliner] = WikiRoot + "Use-the-window#use-the-outliner",
        [Object] = WikiRoot + "Use-the-window#inspect-an-object",
        [Placement] = WikiRoot + "Placement#choose-a-placement-mode",
        [Connections] = WikiRoot + "Connections#choose-what-to-edit",
        [CircuitEditor] = WikiRoot + "Connections#detection",
        [Changes] = WikiRoot + "Save-and-test-a-map-mod#review-changes",
        [EquipmentRefusal] = WikiRoot + "Connections#parts-of-a-crossing-you-cant-edit",
        [FailedAction] = WikiRoot + "Save-and-test-a-map-mod#retry-after-a-failed-edit",
        [FormatReference] = WikiRoot + "Scene-patch-file-v1#scene-patch-file-fields",
        [Recovery] = WikiRoot + "Recover-a-scene-patch-file#choose-a-recovery-action",
    };

    internal static void Open(string topic)
    {
        if (Pages.TryGetValue(topic, out var url))
            Application.OpenURL(url);
    }
}
