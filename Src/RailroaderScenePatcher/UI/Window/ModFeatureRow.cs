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

internal sealed class ModFeatureWords(string tip, string defaultNote, string removeTip, string goesWithNone)
{
    internal string Tip => tip;
    internal string DefaultNote => defaultNote;
    internal string RemoveTip => removeTip;
    internal string GoesWithNone => goesWithNone;
}

internal sealed class ModFeatureSubject(
    object identity,
    ModFeatureCatalogue catalogue,
    ObjectModFeatures held,
    ModFeatureWords words,
    Action<ModFeature> add,
    Action<IReadOnlyList<ModFeature>> remove
)
{
    internal object Identity => identity;
    internal ModFeatureCatalogue Catalogue => catalogue;
    internal ObjectModFeatures Held => held;
    internal ModFeatureWords Words => words;
    internal Action<ModFeature> Add => add;
    internal Action<IReadOnlyList<ModFeature>> Remove => remove;
    internal Action<IReadOnlyList<ModFeature>>? Choose { get; set; }
    internal bool Several { get; set; }
    internal ModFeature[] Features { get; } = InOrder(catalogue, held.All);

    static ModFeature[] InOrder(ModFeatureCatalogue catalogue, IEnumerable<ModFeature> named)
    {
        var features = named.ToArray();
        return catalogue.Features.Where(features.Contains).Concat(features.Except(catalogue.Features)).ToArray();
    }

    internal IEnumerable<IReadOnlyList<ModFeature>> Entries()
    {
        foreach (var feature in Features)
        {
            var variant = InOrder(Catalogue, Held.Variants.First(variant => variant.Contains(feature)));
            if (variant.Length > 1 && variant[0].Equals(feature))
                yield return variant;
            yield return new[] { feature };
        }
    }

    internal string NameOf(IReadOnlyList<ModFeature> features) =>
        features.Count == 0
            ? ModFeatureRow.Default
            : String.Join(", ", InOrder(Catalogue, features).Select(Catalogue.NameOf));
}

internal sealed class ModFeatureRow(ScenePatcherUi ui)
{
    internal const float Height = ScenePatcherUi.RowHeight;
    internal const string SettingsUnreadable =
        "Scene Patcher can't read the settings of this mod. It was tested with Railroader Mod Settings 0.5.0. You can still edit and save, and the mod features in the scene patch file are kept.";
    const string Title = "Mod feature",
        Choose = "Choose mod feature",
        NoObject = "No object selected";
    internal const string Default = "Default (base mod)",
        Add = "Add mod feature",
        Remove = "Remove mod feature";
    static readonly ModFeatureWords ObjectWords = new(
        "Choose what the window shows and edits: the object for one of its mod features, or for the base mod. For a player, the object is as the mod feature that is on has it, or as the base mod has it when none of them is on.",
        "No changes of its own",
        "Remove this object from the chosen mod feature, with the changes that only this mod feature has. After the last one is removed, its changes always apply, unless the base mod has changes of its own.",
        "This object goes with no mod feature."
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
        var subject = new ModFeatureSubject(
            target,
            catalogue,
            view.Inspected.ModFeatures,
            ObjectWords,
            feature => act.Edit(Place, Add, SessionEdits.AddModFeature(target, feature)),
            features =>
                act.Edit(
                    Place,
                    Remove,
                    SessionEdits.RemoveModFeatures(target, features),
                    effect: PlacementEffect.Replaces
                )
        )
        {
            Several = selection.Several,
        };
        subject.Choose = features =>
            act.Edit(
                Place,
                Choose,
                SessionEdits.ChooseModFeatures(target, features),
                result: "The window now shows the object for " + subject.NameOf(features) + ".",
                effect: PlacementEffect.Replaces
            );
        Draw(builder, subject, block, DrawView);
    }

    internal void Draw(
        UIPanelBuilder builder,
        ModFeatureSubject subject,
        string? block,
        Action<UIPanelBuilder>? drawAfter = null
    )
    {
        var current =
            subject.Choose != null ? subject.Held.Chosen
            : chosen is { } last && subject.Identity.Equals(last.Identity) && subject.Features.Contains(last.Feature)
                ? new[] { last.Feature }
            : subject.Features.Take(1).ToArray();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ScenePatcherUi.FieldLabel(row, Title).Width(ScenePatcherUi.ChoiceCaptionWidth);
                DrawList(row, subject, current, subject.Several ? "Several objects" : subject.NameOf(current), block);
                ui.ActButton(
                    row,
                    ScenePatcherUi.Slot(
                        "Remove",
                        subject.Words.RemoveTip,
                        block
                            ?? (
                                current.Count != 0 ? null
                                : subject.Features.Length != 0 ? "Choose a mod feature in the list first."
                                : subject.Words.GoesWithNone
                            ),
                        () => subject.Remove(current),
                        Remove
                    )
                );
                drawAfter?.Invoke(row);
            },
            Height
        );
    }

    void DrawList(
        UIPanelBuilder row,
        ModFeatureSubject subject,
        IReadOnlyList<ModFeature> current,
        string caption,
        string? block
    )
    {
        void Show(IReadOnlyList<ModFeature> features)
        {
            if (subject.Choose == null)
                chosen = (subject.Identity, features[0]);
            else if (features.Count != current.Count || features.Except(current).Any())
                subject.Choose(features);
        }

        var others = subject
            .Catalogue.Features.Except(subject.Features)
            .Select(feature =>
                MenuItem.Action(
                    ScenePatcherUi.Literal(subject.Catalogue.NameOf(feature)),
                    ui.LivePresentation.Action(() =>
                    {
                        if (subject.Choose == null)
                            chosen = (subject.Identity, feature);
                        subject.Add(feature);
                    })
                )
            )
            .ToArray();
        var alone = subject.Features.Length == 0;
        var items = new List<MenuItem>
        {
            MenuItem.Action(
                Default,
                subject.Choose == null ? () => { } : ui.LivePresentation.Action(() => Show(Array.Empty<ModFeature>())),
                alone || subject.Held.HasBaseVariant ? null : subject.Words.DefaultNote,
                !alone && subject.Choose == null,
                DropdownMenu.CheckFor(alone || subject.Held.HasBaseVariant)
            ),
        };
        items.AddRange(
            subject
                .Entries()
                .Select(features =>
                    MenuItem.Action(
                        ScenePatcherUi.Literal(subject.NameOf(features)),
                        ui.LivePresentation.Action(() => Show(features)),
                        features.Count > 1 ? "An edit here counts for all of them" : null,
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
            menu.IsOpen ? TooltipInfo.Empty : new TooltipInfo(caption, EditReasons.Tooltip(subject.Words.Tip, block))
        );
    }
}
