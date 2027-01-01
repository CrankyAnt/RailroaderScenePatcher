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
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class ModFeatureWords(string tip, string defaultNote, string removeTip, string goesWithNone)
{
    internal string Tip => tip;
    internal string DefaultNote => defaultNote;
    internal string RemoveTip => removeTip;
    internal string GoesWithNone => goesWithNone;
}

internal sealed class ModFeatureSubject(
    ModFeatureCatalogue catalogue,
    ObjectModFeatures held,
    ModFeatureWords words,
    bool choosesDefault,
    (
        Action<ModFeature> Add,
        Action<IReadOnlyList<ModFeature>> Remove,
        Action<IReadOnlyList<ModFeature>> Choose,
        Action<ModFeature, ModFeature?> Repair
    ) edits
)
{
    internal ModFeatureCatalogue Catalogue => catalogue;
    internal ObjectModFeatures Held => held;
    internal ModFeatureWords Words => words;
    internal bool ChoosesDefault => choosesDefault;
    internal Action<ModFeature> Add => edits.Add;
    internal Action<IReadOnlyList<ModFeature>> Remove => edits.Remove;
    internal Action<IReadOnlyList<ModFeature>> Choose => edits.Choose;
    internal Action<ModFeature, ModFeature?> Repair => edits.Repair;
    internal ModFeature[] Features { get; } = catalogue.InOrder(held.All).ToArray();

    internal IEnumerable<IReadOnlyList<ModFeature>> Entries()
    {
        foreach (var feature in Features)
        {
            var variant = Catalogue.InOrder(Held.Variants.First(variant => variant.Contains(feature))).ToArray();
            if (variant.Length > 1 && variant[0].Equals(feature))
                yield return variant;
            yield return new[] { feature };
        }
    }

    internal bool IsMissingIn(IReadOnlyList<ModFeature> features) => Catalogue.MissingFrom(features).Count != 0;

    internal string? ReasonAgainst(ModFeature missing, ModFeature by) =>
        !Held.CanReplace(missing, by) ? "Already used here"
        : Held.Holding(missing)
            .Select(feature => feature.Replacing(missing, by))
            .All(feature => Catalogue.CanBeOnTogether(feature.Parts.Except(Catalogue.MissingFrom(feature.Parts))))
            ? null
        : "Can't be on together with the rest of its combination";

    internal string NameOf(IReadOnlyList<ModFeature> features) => NameOf(Catalogue, features);

    internal static string NameOf(ModFeatureCatalogue catalogue, IReadOnlyList<ModFeature> features) =>
        features.Count == 0
            ? ModFeatureRow.Default
            : String.Join(", ", catalogue.InOrder(features).Select(catalogue.NameOf));
}

internal sealed class ModFeatureRow(ScenePatcherUi ui)
{
    internal const float Height = ScenePatcherUi.RowHeight;
    internal const string SettingsUnreadable =
        "Scene Patcher can't read this mod's settings. It was tested with Railroader Mod Settings 0.5.0. You can still edit and save without losing the mod features in the scene patch file.";
    const string Title = "Mod feature",
        NoObject = "No object selected",
        SeveralObjects = "Several objects";
    internal const string Default = "Default (base mod)",
        Add = "Add mod feature",
        AddCombination = "Add combination",
        Remove = "Remove mod feature",
        Replace = "Replace mod feature",
        Choose = "Choose mod feature";
    static readonly ModFeatureWords ObjectWords = new(
        "Choose a mod feature or the base mod to view and edit that version of the object. Players get the version tied to the active mod feature. If none of the object's mod features are on, they get the base mod version.",
        "No changes of its own",
        "Untie this object from the selected mod features and remove changes tied only to them. If you remove the last mod feature, its changes always apply unless the base mod has its own changes.",
        "This object isn't tied to any mod feature."
    );
    static readonly FeedbackPlace Place = new(Title);

    internal static bool Shown(InspectorSnapshot view) =>
        view.Save.ModSettings.Any || view.Inspected.ModFeatures.Variants.Count != 0;

    internal void Draw(UIPanelBuilder builder, InspectorSnapshot view, InspectorActions act, string? block)
    {
        if (!Shown(view))
            return;
        void DrawView(UIPanelBuilder row)
        {
            if (view.Save.ShownFeatures is { } shown)
                FeatureViewList.Draw(ui, row, shown, act);
        }
        if (!view.Inspected.Selection.Any)
            DrawRow(builder, row => row.AddLabel(NoObject).EqualFlexibleWidth(0), DrawView);
        else if (view.Inspected.Selected is { } selected)
            Draw(builder, SubjectOf(selected.Identity, view, act), block, DrawView);
        else
            DrawSeveral(builder, block ?? EditReasons.SeveralSelected, DrawView);
    }

    static ModFeatureSubject SubjectOf(TargetIdentity target, InspectorSnapshot view, InspectorActions act)
    {
        var catalogue = view.Save.ModSettings.Catalogue;
        return new ModFeatureSubject(
            catalogue,
            view.Inspected.ModFeatures,
            ObjectWords,
            true,
            (
                Add: feature => act.Edit(Place, Add, SessionEdits.AddModFeature(target, feature)),
                Remove: features =>
                    act.Edit(
                        Place,
                        Remove,
                        SessionEdits.RemoveModFeatures(target, features),
                        effect: PlacementEffect.Replaces
                    ),
                Choose: features => ShowVariant(act.Edit, catalogue, target, features),
                Repair: (missing, by) =>
                    act.Edit(
                        Place,
                        by == null ? Remove : Replace,
                        SessionEdits.RepairModFeature(target, missing, by),
                        effect: PlacementEffect.Replaces
                    )
            )
        );
    }

    internal static void ShowVariant(
        EditSubmit edit,
        ModFeatureCatalogue catalogue,
        TargetIdentity target,
        IReadOnlyList<ModFeature> features,
        bool keepsSelecting = false
    ) =>
        edit(
            Place,
            Choose,
            SessionEdits.ChooseModFeatures(target, features),
            result: NowShowing(catalogue, features) + ".",
            effect: PlacementEffect.Replaces,
            keepsSelecting: keepsSelecting
        );

    internal static string NowShowing(ModFeatureCatalogue catalogue, IReadOnlyList<ModFeature> features) =>
        "Now showing this version of the object: " + ModFeatureSubject.NameOf(catalogue, features);

    static void DrawRow(UIPanelBuilder builder, Action<UIPanelBuilder> draw, Action<UIPanelBuilder>? drawAfter) =>
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ScenePatcherUi.FieldLabel(row, Title).Width(ScenePatcherUi.ChoiceCaptionWidth);
                draw(row);
                drawAfter?.Invoke(row);
            },
            Height
        );

    void DrawSeveral(UIPanelBuilder builder, string block, Action<UIPanelBuilder> drawAfter) =>
        DrawRow(
            builder,
            row =>
            {
                DrawMenu(row, _ => Array.Empty<MenuItem>(), SeveralObjects, ObjectWords.Tip, block);
                DrawRemove(row, ObjectWords.RemoveTip, block, () => { });
            },
            drawAfter
        );

    void DrawRemove(UIPanelBuilder row, string tip, string? block, Action remove) =>
        ui.ActButton(row, ScenePatcherUi.Slot("Remove", tip, block, remove, Remove));

    internal void Draw(
        UIPanelBuilder builder,
        ModFeatureSubject subject,
        string? block,
        Action<UIPanelBuilder>? drawAfter = null
    )
    {
        var current = subject.Held.Chosen;
        DrawRow(
            builder,
            row =>
            {
                DrawMenu(
                    row,
                    list => ItemsOf(subject, CombinationList.Attach(ui, row, list, subject)),
                    subject.NameOf(current),
                    subject.Words.Tip,
                    block
                );
                DrawRemove(
                    row,
                    subject.Words.RemoveTip,
                    block
                        ?? (
                            current.Count != 0 ? null
                            : subject.Features.Length != 0 ? "Choose a mod feature in the list first."
                            : subject.Words.GoesWithNone
                        ),
                    () => subject.Remove(current)
                );
            },
            drawAfter
        );
    }

    List<MenuItem> ItemsOf(ModFeatureSubject subject, Action addCombination)
    {
        var current = subject.Held.Chosen;
        void Show(IReadOnlyList<ModFeature> features)
        {
            if (features.Count != current.Count || features.Except(current).Any())
                subject.Choose(features);
        }

        var others = subject
            .Catalogue.Choices.Except(subject.Features)
            .Select(feature =>
                MenuItem.Action(
                    ScenePatcherUi.Literal(subject.Catalogue.NameOf(feature)),
                    ui.LivePresentation.Action(() => subject.Add(feature))
                )
            )
            .ToArray();
        var alone = subject.Features.Length == 0;
        var items = new List<MenuItem>
        {
            MenuItem.Action(
                Default,
                ui.LivePresentation.Action(() => Show(Array.Empty<ModFeature>())),
                alone || subject.Held.HasBaseVariant ? null : subject.Words.DefaultNote,
                !alone && !subject.ChoosesDefault,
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
                        features.Count > 1 ? "Edits here are tied to every mod feature in this row"
                            : subject.IsMissingIn(features) ? "No longer exists in this mod's settings"
                            : null,
                        check: DropdownMenu.CheckState.Checked
                    )
                )
        );
        items.AddRange(subject.Catalogue.MissingFrom(subject.Features).Select(missing => RepairOf(subject, missing)));
        items.Add(MenuItem.Submenu(Add, others, disabled: others.Length == 0));
        items.Add(
            MenuItem.Action(
                AddCombination,
                addCombination,
                "Applies while all of its mod features are on",
                subject.Catalogue.Choices.Count(feature => !feature.IsCombination) < 2
            )
        );
        return items;
    }

    MenuItem RepairOf(ModFeatureSubject subject, ModFeature missing) =>
        MenuItem.Submenu(
            ScenePatcherUi.Literal("Repair " + missing),
            subject
                .Catalogue.Choices.Select(feature =>
                {
                    var reason = subject.ReasonAgainst(missing, feature);
                    return MenuItem.Action(
                        ScenePatcherUi.Literal("Replace with " + subject.Catalogue.NameOf(feature)),
                        ui.LivePresentation.Action(() => subject.Repair(missing, feature)),
                        reason,
                        reason != null
                    );
                })
                .Prepend(
                    MenuItem.Action(
                        ScenePatcherUi.Literal("Remove " + missing),
                        ui.LivePresentation.Action(() => subject.Repair(missing, null))
                    )
                )
                .ToArray()
        );

    void DrawMenu(
        UIPanelBuilder row,
        Func<RectTransform, IReadOnlyList<MenuItem>> itemsOf,
        string caption,
        string tip,
        string? block
    )
    {
        var list = row.AddOptionsDropdownValue(
                Array.Empty<DropdownMenu.RowData>(),
                _ => { },
                ScenePatcherUi.Literal(caption),
                Title
            )
            .Height(Height)
            .EqualFlexibleWidth(0);
        var opener = list.GetComponent<DropdownMenu>();
        var menu = PopupMenu.Attach(opener, itemsOf(list), "Scene Patcher");
        row.AddObserver(ui.LivePresentation.TrackMenu(() => menu.IsOpen, menu.Detach));
        opener.interactable = block == null;
        list.Tooltip(() =>
            ui.LivePresentation.ListOpen ? TooltipInfo.Empty : new TooltipInfo(caption, EditReasons.Tooltip(tip, block))
        );
    }
}
