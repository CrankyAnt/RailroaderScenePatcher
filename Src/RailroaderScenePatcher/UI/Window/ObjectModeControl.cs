// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window;

internal static class ObjectModeControl
{
    static string Label(ObjectMode mode) =>
        mode switch
        {
            ObjectMode.Move => "Move",
            ObjectMode.Rotate => "Rotate",
            ObjectMode.Snap => "Snap",
            ObjectMode.Follow => "Follow",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

    internal static void Draw(
        ScenePatcherUi ui,
        UIPanelBuilder builder,
        InspectorActions act,
        ObjectMode? shown,
        Func<ObjectMode, string?> description,
        Func<ObjectMode, string?> refusal,
        string? fieldBlock
    ) =>
        builder.AddSegmentedControlCompact(
            segments =>
            {
                foreach (var mode in SupportedEdits.AllObjectModes)
                {
                    var chosen = mode;
                    var refused = refusal(chosen);
                    segments
                        .AddSegment(
                            Label(chosen),
                            shown == chosen,
                            ui.LivePresentation.Action(() =>
                            {
                                if (refused == null)
                                    act.ChangeObjectMode(chosen);
                            })
                        )
                        .Inactive(refused != null)
                        .Tooltip(
                            Label(chosen),
                            SupportedEdits.ObjectModeTip(chosen, description(chosen), refused, fieldBlock) ?? ""
                        );
                }
            },
            true
        );
}
