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

internal sealed class ModFeatureSubject(
    object identity,
    ModFeatureCatalogue catalogue,
    IReadOnlyList<ModFeature> named,
    (string Subject, string Applying, string Default) words,
    Action<ModFeature> add,
    Action<ModFeature> remove
)
{
    internal object Identity { get; } = identity;
    internal ModFeatureCatalogue Catalogue { get; } = catalogue;
    internal ModFeature[] Features { get; } =
        catalogue.Features.Where(named.Contains).Concat(named.Except(catalogue.Features)).ToArray();
    internal (string Subject, string Applying, string Default) Words { get; } = words;
    internal Action<ModFeature> Add { get; } = add;
    internal Action<ModFeature> Remove { get; } = remove;
    internal bool Several { get; set; }

    internal bool Is(object other) =>
        Identity is TargetIdentity target
            ? other is TargetIdentity known && TargetIdentity.SameObject(target, known)
            : Identity.Equals(other);
}

internal sealed class ModFeatureRow(ScenePatcherUi ui)
{
    internal const float Height = ScenePatcherUi.RowHeight;
    internal const string SettingsUnreadable =
        "Scene Patcher can't read the settings of this mod. It was tested with Railroader Mod Settings 0.5.0. You can still edit and save, and the mod features in the scene patch file are kept.";
    const string Title = "Mod feature",
        NoObject = "No object selected",
        Default = "Default (base mod)";
    internal const string Add = "Add mod feature",
        Remove = "Remove mod feature";
    static readonly (string, string, string) ObjectWords = (
        "object",
        "change",
        "No changes, because this object goes with mod features"
    );
    static readonly FeedbackPlace Place = new(Title);

    (object Identity, ModFeature Feature)? chosen;

    internal static bool Shown(InspectorSnapshot view) => view.Save.ModFeatures != null;

    internal void Draw(UIPanelBuilder builder, InspectorSnapshot view, InspectorActions act, string? block)
    {
        if (view.Save.ModFeatures is not { } catalogue)
            return;
        void DrawView(UIPanelBuilder row)
        {
            if (view.Save.FeatureView is { } shown)
                FeatureViewList.Draw(ui, row, shown);
        }
        if (view.Inspected.Selection is not { Any: true } selection)
        {
            ScenePatcherUi.HRow(
                builder,
                row =>
                {
                    ScenePatcherUi.FieldLabel(row, Title).Width(ScenePatcherUi.ChoiceCaptionWidth);
                    row.AddLabel(NoObject).EqualFlexibleWidth(0);
                    DrawView(row);
                },
                Height
            );
            return;
        }
        var target = selection.Objects[0].Identity;
        Draw(
            builder,
            new ModFeatureSubject(
                target,
                catalogue,
                view.Inspected.ModFeatures,
                ObjectWords,
                feature => act.Edit(Place, Add, SessionEdits.AddModFeature(target, feature)),
                feature => act.Edit(Place, Remove, SessionEdits.RemoveModFeature(target, feature))
            )
            {
                Several = selection.Several,
            },
            block,
            DrawView
        );
    }

    internal void Draw(
        UIPanelBuilder builder,
        ModFeatureSubject subject,
        string? block,
        Action<UIPanelBuilder>? drawAfter = null
    )
    {
        var features = subject.Features;
        var current =
            chosen is { } last && subject.Is(last.Identity) && features.Contains(last.Feature)
                ? last.Feature
                : features.FirstOrDefault();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ScenePatcherUi.FieldLabel(row, Title).Width(ScenePatcherUi.ChoiceCaptionWidth);
                var caption =
                    subject.Several ? "Several objects"
                    : current == null ? Default
                    : subject.Catalogue.NameOf(current);
                DrawList(row, subject, caption, block);
                ui.ActButton(
                    row,
                    ScenePatcherUi.Slot(
                        "Remove",
                        "Remove this "
                            + subject.Words.Subject
                            + " from the chosen mod feature. After the last one is removed, the "
                            + subject.Words.Applying
                            + " always applies.",
                        block
                            ?? (
                                current == null ? "This " + subject.Words.Subject + " goes with no mod feature." : null
                            ),
                        () =>
                        {
                            if (current != null)
                                subject.Remove(current);
                        },
                        Remove
                    )
                );
                drawAfter?.Invoke(row);
            },
            Height
        );
    }

    void DrawList(UIPanelBuilder row, ModFeatureSubject subject, string caption, string? block)
    {
        var (catalogue, features) = (subject.Catalogue, subject.Features);
        string Name(ModFeature feature) => ScenePatcherUi.Literal(catalogue.NameOf(feature));
        void Choose(ModFeature feature) => chosen = (subject.Identity, feature);

        var others = catalogue
            .Features.Except(features)
            .Select(feature =>
                MenuItem.Action(
                    Name(feature),
                    ui.LivePresentation.Action(() =>
                    {
                        Choose(feature);
                        subject.Add(feature);
                    })
                )
            )
            .ToArray();
        var items = new List<MenuItem>
        {
            MenuItem.Action(
                Default,
                () => { },
                features.Length == 0 ? null : subject.Words.Default,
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
        row.AddObserver(ui.LivePresentation.TrackMenu(() => menu.IsOpen, menu.Detach));
        opener.interactable = block == null;
        list.Tooltip(() =>
            menu.IsOpen
                ? TooltipInfo.Empty
                : new TooltipInfo(
                    caption,
                    EditReasons.Tooltip(
                        "Choose the mod features that this "
                            + subject.Words.Subject
                            + " goes with. While at least one of them is on for a player, the "
                            + subject.Words.Applying
                            + " applies. Without mod features, it always applies.",
                        block
                    )
                )
        );
    }
}
