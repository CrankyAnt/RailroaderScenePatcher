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

internal sealed class ModFeatureWords(
    string tip,
    string defaultNote,
    string togetherNote,
    string removeTip,
    string goesWithNone
)
{
    internal string Tip => tip;
    internal string DefaultNote => defaultNote;
    internal string TogetherNote => togetherNote;
    internal string RemoveTip => removeTip;
    internal string GoesWithNone => goesWithNone;
}

internal record struct ModFeatureEdits(
    Action<ModFeature> Add,
    Action<IReadOnlyList<ModFeature>> Remove,
    Action<IReadOnlyList<ModFeature>> Choose,
    Action<ModFeature, ModFeature?> Repair
);

internal class ModFeatureSubject(
    ModFeatureCatalogue catalogue,
    SelectedModFeatures held,
    ModFeatureWords words,
    ModFeatureEdits edits
)
{
    internal const string CannotCombine = "Can't be on with the other mod features in this combination";

    internal ModFeatureCatalogue Catalogue => catalogue;
    internal SelectedModFeatures Held => held;
    internal ModFeatureWords Words => words;
    internal Action<ModFeature> Add => edits.Add;
    internal Action<IReadOnlyList<ModFeature>> Remove => edits.Remove;
    internal Action<IReadOnlyList<ModFeature>> Choose => edits.Choose;
    internal Action<ModFeature, ModFeature?> Repair => edits.Repair;
    internal ModFeature[] Features { get; } = catalogue.InOrder(held.All).ToArray();

    internal virtual bool CanChooseBaseMod => true;

    internal virtual IEnumerable<IReadOnlyList<ModFeature>> Entries()
    {
        foreach (var feature in Features)
        {
            foreach (var shared in Held.Shared.Select(variant => Catalogue.InOrder(variant).ToArray()))
                if (shared[0].Equals(feature))
                    yield return shared;
            yield return new[] { feature };
        }
    }

    internal virtual int TiedTo(IReadOnlyList<ModFeature> entry) => Held.TiedTo(entry);

    internal bool IsTiedToAll(ModFeature feature) => Held.TiedTo(new[] { feature }) == Held.Count;

    internal static string? Mixed(int count, int of) =>
        count == 0 || count == of ? null : "Mixed: " + count + " of " + of + " objects";

    internal bool IsMissingIn(IReadOnlyList<ModFeature> features) => Catalogue.MissingFrom(features).Count != 0;

    internal string? ReasonAgainst(ModFeature missing, ModFeature by) =>
        !Held.CanReplace(missing, by) ? "Already used here"
        : Held.Holding(missing)
            .Select(feature => feature.Replacing(missing, by))
            .All(feature => Catalogue.CanBeOnTogether(feature.Parts.Except(Catalogue.MissingFrom(feature.Parts))))
            ? null
        : CannotCombine;

    internal string NameOf(IReadOnlyList<ModFeature> features) => Catalogue.NameOf(features);
}

internal sealed class MarkModFeatureSubject(
    ModFeatureCatalogue catalogue,
    SelectedModFeatures held,
    ModFeatureWords words,
    ModFeatureEdits edits
) : ModFeatureSubject(catalogue, held, words, edits)
{
    internal override bool CanChooseBaseMod => Features.Length == 0;

    internal override IEnumerable<IReadOnlyList<ModFeature>> Entries() =>
        Features.Length > 1 ? base.Entries().Prepend(Features) : base.Entries();

    internal override int TiedTo(IReadOnlyList<ModFeature> entry) => Held.Count;
}

internal sealed class ModFeatureRow(ScenePatcherUi ui)
{
    internal const float Height = ScenePatcherUi.RowHeight;
    const string Title = "Mod feature",
        NoObject = "No object selected",
        ChooseFirst = "Choose a mod feature in the list first.";
    internal const string EditsTogether = "Edits here are tied to every mod feature in this row",
        AddCombination = "Add combination";
    static readonly ModFeatureWords ObjectWords = new(
        "Select a mod feature or Default (base mod) to view and edit that version. Active mod features determine which versions players get. If none are on, players get the base mod version.",
        "No changes of its own",
        EditsTogether,
        "Untie this object from the selected mod features and remove changes tied only to them. If you remove the last mod feature, its changes always apply unless the base mod has its own changes.",
        "This object isn't tied to any mod feature."
    );
    static readonly ModFeatureWords SeveralWords = new(
        "Select a mod feature or Default (base mod) to view and edit the objects. Objects not tied to your choice show their base mod version. Active mod features determine what players get.",
        ObjectWords.DefaultNote,
        EditsTogether,
        "Untie all selected objects from the mod features shown. Changes tied only to those entries are removed. If you remove an object's last mod feature, its changes always apply unless the base mod has its own changes.",
        "None of these objects is tied to a mod feature."
    );
    static readonly FeedbackPlace Place = new(Title);

    internal static string SettingsNotice(EditedModSettings settings) =>
        settings.State switch
        {
            ModSettingsState.ModSettingsMissing =>
                "Railroader Mod Settings is missing or off. You can edit and save. No mod features are lost.",
            ModSettingsState.Unreadable => (settings.FileFault ?? "Can't read ModSettings.json")
                + ". You can't add, combine, or repair mod features.",
            _ => "Can't read settings. Scene Patcher was tested with Railroader Mod Settings 0.5.0.",
        };

    internal static bool Shown(InspectorSnapshot view) =>
        view.Save.ModSettings.Any || view.Inspected.ModFeatures.All.Count != 0;

    internal static string? EditRefusal(
        ModFeatureCatalogue catalogue,
        SelectedModFeatures held,
        Func<int, string> nameOf
    ) =>
        held.Chosen is not { } chosen
            ? "The selected objects show different versions. Select one entry in the Mod feature list first."
        : held.FirstNotTied is { } index
            ? EditReasons.NotPossibleFor(nameOf(index), "It isn't tied to " + catalogue.NameOf(chosen))
        : null;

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
        else
            Draw(builder, SubjectOf(view, act), block, DrawView);
    }

    static ModFeatureSubject SubjectOf(InspectorSnapshot view, InspectorActions act)
    {
        var catalogue = view.Save.ModSettings.Catalogue;
        return new ModFeatureSubject(
            catalogue,
            view.Inspected.ModFeatures,
            view.Inspected.Selection.Several ? SeveralWords : ObjectWords,
            new ModFeatureEdits(
                Add: feature =>
                    act.Edit(Place, PatchEditingSession.AddFeatureStep, SessionEdits.AddModFeature(feature)),
                Remove: features =>
                    act.Edit(
                        Place,
                        PatchEditingSession.RemoveFeatureStep,
                        SessionEdits.RemoveModFeatures(features),
                        new() { DropsDrafts = true }
                    ),
                Choose: features => ShowVariant(act.Edit, catalogue, features),
                Repair: (missing, by) =>
                    act.Edit(
                        Place,
                        PatchEditingSession.RepairStep(by),
                        SessionEdits.RepairModFeature(missing, by),
                        new() { DropsDrafts = true }
                    )
            )
        );
    }

    internal static void ShowVariant(
        EditSubmit edit,
        ModFeatureCatalogue catalogue,
        IReadOnlyList<ModFeature> features,
        bool keepsSelecting = false
    ) =>
        edit(
            Place,
            PatchEditingSession.ChooseFeatureStep,
            SessionEdits.ChooseModFeatures(features),
            new()
            {
                DropsDrafts = true,
                KeepsSelecting = keepsSelecting,
                Result = NowShowing(catalogue, features) + ".",
            }
        );

    internal static string NowShowing(ModFeatureCatalogue catalogue, IReadOnlyList<ModFeature> features) =>
        "Selected in the Mod feature list: " + catalogue.NameOf(features);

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
                    current == null ? SelectionView.Mixed : subject.NameOf(current),
                    subject.Words.Tip,
                    block
                );
                ui.ActButton(
                    row,
                    ScenePatcherUi.Slot(
                        "Remove",
                        subject.Words.RemoveTip,
                        block
                            ?? (
                                current is { Count: > 0 } ? null
                                : subject.Features.Length != 0 ? ChooseFirst
                                : subject.Words.GoesWithNone
                            ),
                        () => subject.Remove(current ?? Array.Empty<ModFeature>()),
                        PatchEditingSession.RemoveFeatureStep
                    )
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
            if (current == null || !ModFeature.SameSet(features, current))
                subject.Choose(features);
        }

        var others = subject
            .Catalogue.Choices.Where(feature => !subject.IsTiedToAll(feature))
            .Select(feature =>
                MenuItem.Action(
                    ScenePatcherUi.Literal(subject.Catalogue.NameOf(feature)),
                    ui.LivePresentation.Action(() => subject.Add(feature))
                )
            )
            .ToArray();
        var (usingBaseMod, of) = (subject.Held.UsingBaseMod, subject.Held.Count);
        var items = new List<MenuItem>
        {
            MenuItem.Action(
                ModFeatureCatalogue.BaseMod,
                ui.LivePresentation.Action(() => Show(Array.Empty<ModFeature>())),
                usingBaseMod == 0 ? subject.Words.DefaultNote : ModFeatureSubject.Mixed(usingBaseMod, of),
                !subject.CanChooseBaseMod,
                DropdownMenu.CheckFor(usingBaseMod == of)
            ),
        };
        items.AddRange(
            subject
                .Entries()
                .Select(features =>
                {
                    var tied = subject.TiedTo(features);
                    return MenuItem.Action(
                        ScenePatcherUi.Literal(subject.NameOf(features)),
                        ui.LivePresentation.Action(() => Show(features)),
                        features.Count > 1 ? subject.Words.TogetherNote
                            : subject.IsMissingIn(features) ? "No longer exists in this mod's settings"
                            : ModFeatureSubject.Mixed(tied, of),
                        check: DropdownMenu.CheckFor(tied == of)
                    );
                })
        );
        items.AddRange(subject.Catalogue.MissingFrom(subject.Features).Select(missing => RepairOf(subject, missing)));
        items.Add(MenuItem.Submenu(PatchEditingSession.AddFeatureStep, others, disabled: others.Length == 0));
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
        InactiveStyle.InactiveList(opener, block != null);
        list.Tooltip(() =>
            ui.LivePresentation.ListOpen ? TooltipInfo.Empty : new TooltipInfo(caption, EditReasons.Tooltip(tip, block))
        );
    }
}
