// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using UI;
using UI.Builder;
using UI.Common;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class ModFeatureRow(ScenePatcherUi ui, InspectorActions act)
{
    internal const float Height = ScenePatcherUi.RowHeight;
    internal const string SettingsUnreadable =
        "Scene Patcher can't read the settings of this mod. It was tested with Railroader Mod Settings 0.5.0. You can still edit and save, and the mod features in the scene patch file are kept.";
    const string Title = "Mod feature",
        Default = "Default (base mod)",
        Add = "Add mod feature",
        Remove = "Remove mod feature";
    static readonly FeedbackPlace Place = new(Title);

    (TargetIdentity Target, ModFeature Feature)? chosen;

    sealed class MenuLifetime(PopupMenu menu) : IDisposable
    {
        public void Dispose() => menu.Detach();
    }

    internal static bool Shown(InspectorSnapshot view) => view.Save.ModFeatures != null && view.Inspected.Selection.Any;

    internal void Draw(UIPanelBuilder builder, InspectorSnapshot view, string? block)
    {
        if (view.Save.ModFeatures is not { } catalogue || view.Inspected.Selection is not { Any: true } selection)
            return;
        var target = selection.Objects[0].Identity;
        var named = view.Inspected.ModFeatures;
        var features = catalogue.Features.Where(named.Contains).Concat(named.Except(catalogue.Features)).ToArray();
        var current =
            chosen is { } last && TargetIdentity.SameObject(last.Target, target) && features.Contains(last.Feature)
                ? last.Feature
                : features.FirstOrDefault();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ScenePatcherUi.FieldLabel(row, Title).Width(ScenePatcherUi.ChoiceCaptionWidth);
                var caption =
                    selection.Several ? "Several objects"
                    : current == null ? Default
                    : catalogue.NameOf(current);
                DrawList(row, catalogue, target, features, caption, block);
                ui.ActButton(
                    row,
                    ScenePatcherUi.Slot(
                        "Remove",
                        "Remove this object from the chosen mod feature. After the last one is removed, the change always applies.",
                        block ?? (current == null ? "This object goes with no mod feature." : null),
                        () =>
                        {
                            if (current != null)
                                act.Edit(Place, Remove, SessionEdits.RemoveModFeature(target, current));
                        },
                        Remove
                    )
                );
            },
            Height
        );
    }

    void DrawList(
        UIPanelBuilder row,
        ModFeatureCatalogue catalogue,
        TargetIdentity target,
        ModFeature[] features,
        string caption,
        string? block
    )
    {
        string Name(ModFeature feature) => ScenePatcherUi.Literal(catalogue.NameOf(feature));
        void Choose(ModFeature feature) => chosen = (target, feature);

        var others = catalogue
            .Features.Except(features)
            .Select(feature =>
                MenuItem.Action(
                    Name(feature),
                    ui.LivePresentation.Action(() =>
                    {
                        Choose(feature);
                        act.Edit(Place, Add, SessionEdits.AddModFeature(target, feature));
                    })
                )
            )
            .ToArray();
        var items = new List<MenuItem>
        {
            MenuItem.Action(
                Default,
                () => { },
                features.Length == 0 ? null : "No changes, because this object goes with mod features",
                features.Length != 0,
                DropdownMenu.CheckFor(features.Length == 0)
            ),
        };
        items.AddRange(
            features.Select(feature =>
                MenuItem.Action(
                    Name(feature),
                    ui.LivePresentation.Action(() => Choose(feature)),
                    check: DropdownMenu.CheckState.Checked
                )
            )
        );
        items.Add(MenuItem.Submenu(Add, others, disabled: others.Length == 0));

        var list = row.AddOptionsDropdownValue(
                Array.Empty<DropdownMenu.RowData>(),
                _ => { },
                ScenePatcherUi.Literal(caption),
                Title
            )
            .Height(Height)
            .EqualFlexibleWidth(0);
        var opener = list.GetComponent<DropdownMenu>();
        var menu = PopupMenu.Attach(opener, items, "Scene Patcher");
        row.AddObserver(new MenuLifetime(menu));
        ui.LivePresentation.TrackMenu(menu);
        opener.interactable = block == null;
        list.Tooltip(() =>
            menu.IsOpen
                ? TooltipInfo.Empty
                : new TooltipInfo(
                    caption,
                    EditReasons.Tooltip(
                        "Choose the mod features that this object goes with. While at least one of them is on for a player, the change applies. Without mod features, it always applies.",
                        block
                    )
                )
        );
    }
}
