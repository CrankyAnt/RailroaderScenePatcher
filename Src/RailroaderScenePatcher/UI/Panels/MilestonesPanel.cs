// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestonesPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    Func<SceneInventory?> inventory,
    EditFeedback feedback,
    MilestoneLinkPanel editor,
    (
        Func<string?> OpenBlock,
        Func<string?> EditBlock,
        Func<string?> PickBlock,
        Action Open,
        Action CancelPick,
        Action BeginEdit,
        QueueRun Queue,
        Action<SceneObservation, FeedbackPlace, string, SessionEdit, string, Action<bool>> EditEntry,
        Action Edited,
        Action<SceneObservation> OpenInOutliner,
        Action RevealRow
    ) session
)
{
    const string Title = "Milestones",
        Outliner = "Outliner",
        MapEditorObject = "Map Editor object",
        NotListed = "This object isn't in the outliner. " + WindowGuidance.ClickRefresh;
    static readonly FeedbackPlace Place = new(Title, general: true);
    static readonly LogOnce failures = new();

    string? chosenGroup;
    MilestoneObject? chosen,
        replacement;

    internal bool Open { get; private set; }

    internal string? Snapshot() => Open ? "open|" + SelectedNative() : null;

    internal void Show() => Open = true;

    internal void Close() => Open = false;

    internal void Reset()
    {
        Close();
        Choose(null);
    }

    void Choose(string? group, MilestoneObject? item = null)
    {
        session.CancelPick();
        chosenGroup = group;
        chosen = item;
        replacement = null;
    }

    internal bool Toggle(MilestoneGroup group, MilestoneObject? item)
    {
        bool IsChosen() => chosenGroup == KeyOf(group) && (item == null ? chosen == null : chosen?.Same(item) == true);
        var clears = IsChosen();
        ui.LivePresentation.Action(() =>
        {
            feedback.ClearPlace(Place);
            Choose(clears ? null : KeyOf(group), clears ? null : item);
        })();
        return !clears && IsChosen();
    }

    internal (
        IReadOnlyList<MilestoneGroup> Groups,
        MilestoneGroup? Group,
        MilestoneObject? Item,
        string? Unavailable
    ) Read()
    {
        var none = Array.Empty<MilestoneGroup>();
        try
        {
            if (attachment()?.Session.Milestones is not { } current)
                return (none, null, null, EditReasons.EditingLine(session.EditBlock()));
            var groups = current.Groups();
            var (group, item) = Chosen(current, groups);
            return (groups, group, item, null);
        }
        catch (Exception e)
        {
            return (none, null, null, ReadFailure(e));
        }
    }

    (MilestoneGroup? Group, MilestoneObject? Item) Chosen(
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups
    )
    {
        if (chosen is { } subject)
            foreach (
                var group in groups
                    .OrderByDescending(group => KeyOf(group) == chosenGroup)
                    .ThenByDescending(group => group.Objects.Any(item => item.LinkedHere && item.Same(subject)))
            )
                if (group.Objects.FirstOrDefault(subject.Same) is { } item)
                    return (group, item);
        return (
            groups.FirstOrDefault(group => KeyOf(group) == chosenGroup),
            chosen == null ? null : current.Unlisted(chosen.Native, chosen.Target)
        );
    }

    static string KeyOf(MilestoneGroup group) => group.Id ?? "";

    internal SceneObservation? EntryOf(TargetIdentity? target) =>
        target == null
            ? null
            : inventory()?.Entries.FirstOrDefault(entry => TargetIdentity.SameObject(entry.Identity, target));

    internal string NameOf(string? native, TargetIdentity? target) =>
        native != null ? (native.Length == 0 ? NativeEntry.Section : native)
        : EntryOf(target) is { } entry ? OutlinerGrouping.RowName(entry)
        : ModObjects.NameOf(target?.Path ?? "");

    string? SelectedNative()
    {
        try
        {
            return attachment()?.Session.Milestones.SelectedNative;
        }
        catch (Exception e)
        {
            failures.Debug("selection", () => "Reading the Map Editor's selection: " + PatcherLog.Reason(e));
            return null;
        }
    }

    bool HasProblems()
    {
        try
        {
            return attachment()?.Session.Milestones.Problems().Any() == true;
        }
        catch (Exception e)
        {
            var reason = PatcherLog.Reason(e, useBaseException: true);
            failures.Warning(
                reason,
                "The patcher couldn't check the milestones for problems: "
                    + EditReasons.FullStop(reason)
                    + " "
                    + PatcherLog.ReportToAuthor
            );
            return false;
        }
    }

    internal void DrawSwitch(UIPanelBuilder builder) =>
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                var block = Open ? null : session.OpenBlock();
                var problems = !Open && HasProblems();
                var button = ui.Button(row, Open ? Outliner : Title, () =>
                {
                    if (!Open)
                    {
                        session.Open();
                        return;
                    }
                    session.CancelPick();
                    Close();
                });
                ScenePatcherUi.FitButton(button, Title, Outliner);
                if (problems && ColorUtility.TryParseHtmlString(ScenePatcherUi.Red, out var red))
                    foreach (var graphic in button.RectTransform.GetComponentsInChildren<Graphic>(true))
                        graphic.color = new Color(red.r, red.g, red.b, graphic.color.a);
                button
                    .Inactive(block != null)
                    .Tooltip(
                        Open ? Outliner : Title,
                        EditReasons.Tooltip(
                            Open
                                ? "List the scene objects."
                                : "List the milestones, their linked objects, and the objects they unlock."
                                    + (problems ? " The Problems filter shows what to repair." : ""),
                            block
                        )
                    );
            },
            spacer: true
        );

    internal void Draw(UIPanelBuilder builder)
    {
        var (groups, group, item, unavailable) = Read();
        var name =
            item != null ? NameOf(item.Native, item.Target)
            : group != null ? group.Name
            : Title;
        var kind =
            item != null ? KindOf(item)
            : group == null ? "Select a milestone or an object below it."
            : group.Id == null
                ? "Links and entries that don't belong to a construction or delivery milestone on this map"
            : KindOf(group);
        ScenePatcherUi.Heading(builder, ScenePatcherUi.Literal(name), name, kind).Height(30);
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            if (unavailable != null || attachment()?.Session.Milestones is not { } current)
            {
                ScenePatcherUi.PlainLabel(content, unavailable ?? "");
                return;
            }
            ScenePatcherUi.WrappedLine(content, "<style=Footnote>" + ScenePatcherUi.Literal(kind) + "</style>");
            try
            {
                if (item != null && chosen is { } subject)
                    DrawObject(content, current, groups, group, item, subject);
                else if (group != null)
                    DrawSummary(content, group);
                if (item?.State != UnlockedState.Missing)
                    DrawMapEditorSelection(content, current, groups, item);
            }
            catch (Exception e)
            {
                content.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ReadFailure(e)));
            }
        });
    }

    static string ReadFailure(Exception e) =>
        "The patcher couldn't read the milestones: "
        + EditReasons.FullStop(PatcherLog.Reason(e, useBaseException: true));

    internal static string KindOf(MilestoneGroup milestone) =>
        milestone.Constructs ? "Construction milestone" : "Delivery milestone";

    internal static string KindOf(MilestoneObject item) =>
        item.Native == null ? "Scene object"
        : item.Kind == null ? MapEditorObject
        : MapEditorObject + " · " + item.Kind;

    static void DrawSummary(UIPanelBuilder builder, MilestoneGroup group)
    {
        if (group.Id == null)
            return;
        var linked = group.Objects.Count(item => item.LinkedHere);
        ScenePatcherUi.PlainLabel(
            builder,
            linked == 0 ? "No objects are linked to this milestone."
                : linked == 1 ? "1 object is linked to this milestone."
                : linked + " objects are linked to this milestone."
        );
        if (group.Constructs)
            return;
        var unlocked = group.Objects.Count(item => item.State != null);
        ScenePatcherUi.PlainLabel(
            builder,
            unlocked == 0 ? "This milestone doesn't unlock any objects by name."
                : unlocked == 1 ? "This milestone unlocks 1 object by name."
                : "This milestone unlocks " + unlocked + " objects by name."
        );
    }

    void DrawObject(
        UIPanelBuilder builder,
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        MilestoneGroup? group,
        MilestoneObject item,
        MilestoneObject subject
    )
    {
        var block = session.EditBlock();
        foreach (var problem in item.Problems.Where(found => found.Kind != InspectionProblemKind.MilestoneLink))
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, problem.Text));
        if (StateOf(group, item) is { } state)
            ScenePatcherUi.PlainLabel(builder, state);
        if (item.State == UnlockedState.Missing && group?.Id is { } milestone && item.Native is { } missing)
            DrawReplacement(builder, current, groups, milestone, missing, block);
        var name = NameOf(item.Native, item.Target);
        if (item.Native is { } native && (item.Marked || item.Unreadable))
            ui.ActionRow(
                builder,
                new[]
                {
                    item.Unreadable
                        ? ScenePatcherUi.Slot(
                            "Remove entry",
                            "Remove this Map Editor object's entry from the scene patch file.",
                            null,
                            () =>
                                Submit(
                                    "Remove entry",
                                    editing => editing.ClearNativeLink(native),
                                    "Entry removed: " + name
                                )
                        )
                        : ScenePatcherUi.Slot(
                            "Clear mark",
                            "Clear the removed mark for this object. The game warns again while the object is missing.",
                            null,
                            () => Submit("Clear mark", editing => editing.ClearRemoved(native), "Mark cleared: " + name)
                        ),
                },
                block
            );
        var entry = EntryOf(item.Target);
        if (item.Target != null)
            ui.ActionRow(
                builder,
                new[]
                {
                    ScenePatcherUi.Slot(
                        "Open in outliner",
                        "Switch to the outliner and inspect this scene object.",
                        entry == null ? NotListed : null,
                        () =>
                        {
                            if (entry != null)
                                session.OpenInOutliner(entry);
                        }
                    ),
                },
                null
            );
        if (item.Unreadable || item.Native != null && item.Kind == null && item.Link == null)
            return;
        ScenePatcherUi.Section(builder, "Milestone link");
        var editBlock = block ?? (item.Target != null && entry == null ? NotListed : null);
        editor.DrawEditor(
            builder,
            current,
            new MilestoneLinkPanel.LinkSubject(
                subject,
                item.Target,
                group?.Id is { } id ? (id, item.State != null) : null
            ),
            PresentLink(current, item),
            (
                editBlock,
                item.Native != null && item.Kind == null ? "The map has no Prop or structure with this name." : null,
                editBlock ?? session.PickBlock()
            ),
            link => SetLink(current, item, link)
        );
    }

    static MilestoneLinkPanel.PresentLink? PresentLink(MilestoneEditing current, MilestoneObject item) =>
        item.Link is { } linked ? new(linked.Link, current.ProblemOf(linked), linked.Supplier == null) : null;

    string? StateOf(MilestoneGroup? group, MilestoneObject item) =>
        item.State switch
        {
            UnlockedState.InMap => "Delivery milestone " + group?.Name + " unlocks this object.",
            UnlockedState.Replaced when item.Replacement is { } by => "Delivery milestone "
                + group?.Name
                + " unlocks "
                + NameOf(by.Native, by.Target)
                + " in place of this object.",
            UnlockedState.Removed when group?.Id != null => (item.Marked ? "This mod" : "Another mod")
                + " marks this object as removed.",
            _ => null,
        };

    void DrawReplacement(
        UIPanelBuilder builder,
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        string milestone,
        string missing,
        string? block
    )
    {
        var options = groups
            .First(group => group.Id == milestone)
            .Objects.Where(option => option.Target != null)
            .ToList();
        if (SelectedNative() is { } native)
            options.Insert(0, Find(current, groups, native));
        var picked = options.FirstOrDefault(option => replacement?.Same(option) == true) ?? options.FirstOrDefault();
        ScenePatcherUi.Section(builder, "Replacement");
        if (picked == null)
            ScenePatcherUi.PlainLabel(
                builder,
                "Select a Prop or structure in the Map Editor, or link a scene object to this milestone."
            );
        else
        {
            ui.Choice(
                builder,
                "Object",
                options.Select(option =>
                    NameOf(option.Native, option.Target)
                    + (option.Native != null ? " · Map Editor selection" : " · scene object")
                ),
                options.IndexOf(picked),
                block,
                index => replacement = options[index]
            );
            if (PresentLink(current, picked) is { } present)
                ScenePatcherUi.PlainLabel(
                    builder,
                    MilestoneLinkPanel.Sentence(NameOf(picked.Native, picked.Target), present, current)
                );
        }
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Set replacement",
                    "Link the selected object so this milestone unlocks it instead of the missing one. This replaces its current milestone link.",
                    picked == null ? "Select an object first."
                        : picked.Target != null && EntryOf(picked.Target) == null ? NotListed
                        : null,
                    () =>
                    {
                        if (picked != null)
                            SetLink(current, picked, MilestoneLink.Completed(milestone, missing));
                    }
                ),
                ScenePatcherUi.Slot(
                    "Mark as removed",
                    "Mark the object as removed on purpose, so the game no longer warns that it's missing.",
                    null,
                    () =>
                        Submit(
                            "Mark as removed",
                            editing => editing.MarkRemoved(missing),
                            "Marked as removed: " + missing
                        )
                ),
            },
            block
        );
    }

    void DrawMapEditorSelection(
        UIPanelBuilder builder,
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        MilestoneObject? item
    )
    {
        var native = SelectedNative();
        if (item != null && (native == null || native == item.Native))
            return;
        ScenePatcherUi.Section(builder, "Map Editor selection");
        if (native == null)
        {
            ScenePatcherUi.PlainLabel(
                builder,
                "Select a Prop or structure in the Map Editor to edit its milestone link."
            );
            return;
        }
        ScenePatcherUi.HRow(builder, row =>
        {
            ScenePatcherUi
                .Line(row, ScenePatcherUi.Literal(native), MapEditorObject, native, ScenePatcherUi.RowHeight)
                .EqualFlexibleWidth(0);
            ui.ActButton(
                row,
                ScenePatcherUi.Slot("Edit link", "Edit this Map Editor object's milestone link.", null, () =>
                {
                    Choose(chosenGroup, Find(current, groups, native));
                    session.RevealRow();
                })
            );
        });
    }

    static MilestoneObject Find(MilestoneEditing current, IReadOnlyList<MilestoneGroup> groups, string native) =>
        groups.SelectMany(group => group.Objects).FirstOrDefault(option => option.Native == native)
        ?? current.Unlisted(native, null);

    void SetLink(MilestoneEditing current, MilestoneObject item, MilestoneLink? link)
    {
        var action = link == null ? MilestoneLinkPanel.ClearLink : MilestoneLinkPanel.SetLink;
        var result = (link == null ? "Link cleared: " : "Link set: ") + NameOf(item.Native, item.Target);
        var moves =
            link != null
            && chosen?.Same(item) == true
            && !current.Groups().Any(group => group.Id == current.MilestoneIdOf(link) && group.Objects.Any(item.Same));
        void Reveal()
        {
            if (moves)
                session.RevealRow();
        }
        if (item.Native is { } native)
            Submit(
                action,
                editing => link == null ? editing.ClearNativeLink(native) : editing.SetNativeLink(native, link),
                result,
                Reveal
            );
        else if (EntryOf(item.Target) is { } entry)
            session.EditEntry(
                entry,
                Place,
                action,
                SessionEdits.SetMilestoneLink(entry.Identity, link),
                result + ".",
                applied =>
                {
                    if (applied)
                        Reveal();
                }
            );
    }

    void Submit(string action, Func<MilestoneEditing, Outcome> change, string result, Action? completed = null)
    {
        session.BeginEdit();
        session.Queue(Place, action, _ =>
        {
            if (attachment() is not { } editing)
            {
                feedback.Refuse(Place, action, "Editing is unavailable.");
                return;
            }
            var outcome = change(editing.Session.Milestones);
            if (!outcome.Applied)
            {
                feedback.Refuse(Place, action, outcome.Error);
                return;
            }
            completed?.Invoke();
            session.Edited();
            feedback.Report(Place, result + ".", StatusTone.Good);
            editing.RefreshChrome();
        });
    }
}
