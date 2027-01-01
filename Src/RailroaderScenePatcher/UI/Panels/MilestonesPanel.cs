// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI;
using UI.Builder;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestonesPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    Func<SceneInventory?> inventory,
    EditFeedback feedback,
    MilestoneLinkPanel editor,
    MilestoneStepRow steps,
    (
        Func<string?> OpenBlock,
        Func<string?> EditBlock,
        Func<string?> PickBlock,
        Func<string, IReadOnlyList<string>> SegmentsAt,
        Action Open,
        Action CancelPick,
        Action BeginEdit,
        QueueRun Queue,
        Action<SceneObservation, FeedbackPlace, FeedbackText, SessionEdit, string, Action<bool>> EditEntry,
        Action Edited,
        Action<SceneObservation> OpenInOutliner,
        Action RevealRow,
        Action RevealFilteredRow,
        Action RebuildRows,
        Func<string?> ChangeStamp
    ) session
)
{
    const string Title = "Milestones",
        Outliner = "Outliner",
        MapEditorObject = "Map Editor object",
        SelectFirst =
            "Select a milestone or object in the list. In the Map Editor, select a Prop, a structure, or a milestone's track.",
        OrderUnavailable = "The order of milestones is unavailable.",
        StaysCompleted = "It stays completed in their save, even without the mod.",
        StaysCompletedWithSettings =
            "It stays completed in their save, even without the mod or after they turn off a mod feature the mark is tied to.",
        NotListed = "This object isn't in the outliner. " + WindowGuidance.ClickRefresh;
    static readonly FeedbackPlace Place = new(Title, general: true);
    static readonly ModFeatureWords MarkWords = new(
        "Choose which mod features to tie this mark to. The mark applies while the player has at least one of them on. If you choose none, it always applies.",
        "This mark is tied to mod features and doesn't apply by default",
        "The mark applies while at least one of them is on",
        "Untie this mark from the mod features shown here. To remove only one of several, select it in the list first. If you remove the last mod feature, the mark always applies.",
        "This mark isn't tied to any mod feature."
    );
    static readonly ModFeatureWords LinkWords = new(
        "Choose a mod feature or the base mod to view and edit that version of the milestone link. Players get the version tied to the active mod feature. If none of the object's mod features are on, they get the base mod version.",
        "No milestone link of its own",
        ModFeatureRow.EditsTogether,
        "Untie this object from the selected mod features and remove a milestone link tied only to them. If you remove the last mod feature, its milestone link always applies unless the base mod has its own link.",
        "This object isn't tied to any mod feature."
    );
    static readonly ModFeatureWords SeveralLinksWords = new(
        "Choose a mod feature or the base mod to view and edit that version of the milestone links. Players get the version tied to the active mod feature. Objects that aren't tied to your choice show their base mod version.",
        LinkWords.DefaultNote,
        ModFeatureRow.EditsTogether,
        "Untie all selected objects from the chosen mod features and remove milestone links tied only to them. If you remove an object's last mod feature, its milestone link always applies unless the base mod has its own link.",
        "None of these objects is tied to a mod feature."
    );
    static readonly LogOnce failures = new();

    readonly ModFeatureRow modFeatures = new(ui);
    (string? Change, MilestoneMark Mark, string Name, ModFeature Feature)? markFeature;

    string? chosenGroup;
    MilestoneObject? chosen,
        replacement;
    (string? Change, double[]? Point, string? Unavailable)? milestoneFocus;
    (string? Change, MilestoneOrder? Order)? readOrder;
    (string? Group, MilestoneObject? Item, NativeSelection Selection, string? Change)? followed;

    internal bool Open { get; private set; }

    internal string? Snapshot() =>
        Open ? "open|" + SelectedNative() + "|" + String.Join("|", SelectedTogether()) : null;

    internal void Show()
    {
        Open = true;
        if (
            ReadSelection() is { Any: true } selection
            && (selection.Together.Count != 0 || selection.Name != chosen?.Native)
        )
            Choose(null);
    }

    internal void Close() => Open = false;

    internal void Reset()
    {
        Close();
        Choose(null);
        readOrder = null;
    }

    void Choose(string? group, MilestoneObject? item = null)
    {
        session.CancelPick();
        chosenGroup = group;
        chosen = item;
        markFeature = null;
        replacement = null;
        milestoneFocus = null;
    }

    internal bool Toggle(MilestoneGroup group, MilestoneObject? item)
    {
        bool IsChosen() => chosenGroup == KeyOf(group) && (item == null ? chosen == null : chosen?.Same(item) == true);
        var clears = IsChosen();
        ui.LivePresentation.Action(() => Select(clears ? null : KeyOf(group), clears ? null : item))();
        return !clears && IsChosen();
    }

    void Select(string? group, MilestoneObject? item)
    {
        feedback.ClearPlace(Place);
        Choose(group, item);
        attachment()?.Session.Milestones.SelectObject(chosen?.Native);
    }

    internal bool HasSelection => SelectedTogether().Count != 0 || Read() is { Group: not null } or { Item: not null };

    internal void ClearSelection()
    {
        if (!HasSelection)
            return;
        Select(null, null);
        session.RebuildRows();
    }

    internal void FollowMapEditor()
    {
        if (ReadSelection() is not { } selection || attachment()?.Session.Milestones is not { } current)
            return;
        if (Followed(selection).Equals(followed))
            return;
        var (groups, _, item, unavailable) = Read();
        if (unavailable == null)
        {
            if (MilestoneOfTrack(current, groups, selection) is { } milestone)
                Follow(null, groups, KeyOf(milestone));
            else if (!KeepsRow(current, groups, item, selection))
                Follow(Selectable(current, groups, selection), groups);
        }
        followed = Followed(selection);
    }

    (string?, MilestoneObject?, NativeSelection, string?) Followed(NativeSelection selection) =>
        (chosenGroup, chosen, selection, session.ChangeStamp());

    void Follow(MilestoneObject? next, IReadOnlyList<MilestoneGroup> groups, string? milestone = null)
    {
        if (next == null && chosen == null && chosenGroup == milestone)
            return;
        Choose(next == null ? milestone : next.Link?.Link.Milestone ?? chosenGroup, next);
        if (next == null ? milestone != null : Lists(groups, next))
            session.RevealFilteredRow();
        else
            session.RebuildRows();
        ui.LivePresentation.RequestRefresh();
    }

    MilestoneGroup? MilestoneOfTrack(
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        NativeSelection selection
    )
    {
        var segments =
            selection.Segment is { } segment ? new[] { segment }
            : selection.Node is { } node ? session.SegmentsAt(node)
            : Array.Empty<string>();
        var milestones = segments.Select(current.MilestoneIdOf).Distinct().ToArray();
        return milestones.Length == 1 && milestones[0] is { } id
            ? groups.FirstOrDefault(group => group.Id == id)
            : null;
    }

    bool KeepsRow(
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        MilestoneObject? item,
        NativeSelection selection
    )
    {
        if (!selection.Any)
            return item?.Native is not { } native || Lists(groups, item) && !current.InMap(native);
        var renamedAway = item?.Native == followed?.Selection.Name;
        return item?.State == UnlockedState.Missing && !renamedAway
            || selection.Name != null && selection.Name == item?.Native;
    }

    static MilestoneObject? Selectable(
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        NativeSelection selection
    ) =>
        selection.Name is { } name
        && Find(current, groups, name) is var found
        && (found.Kind != null || Lists(groups, found))
            ? found
            : null;

    static bool Lists(IReadOnlyList<MilestoneGroup> groups, MilestoneObject item) =>
        groups.Any(group => group.Objects.Any(item.Same));

    internal SceneObservation? ChosenEntry => EntryOf(chosen?.Target);

    internal (SceneObservation? Entry, double[]? Point, string? Unavailable) FocusTarget()
    {
        if (chosen is not { } item)
        {
            if (chosenGroup == null && SelectedTogether().Count != 0)
                return (null, null, EditReasons.SeveralSelected);
            var (_, place, reason) = FocusOnMilestone();
            return (null, place, reason);
        }
        if (item.Native is not { } native)
            return ChosenEntry is { } entry ? (entry, null, null) : (null, null, NotListed);
        var point = attachment()?.Session.Milestones.PositionOf(native);
        return (null, point, point == null ? "No loaded map has this object's position." : null);
    }

    (string? Change, double[]? Point, string? Unavailable) FocusOnMilestone()
    {
        const string selectFirst = "Select a milestone or object first.";
        var change = session.ChangeStamp();
        if (String.IsNullOrEmpty(chosenGroup))
            return (change, null, selectFirst);
        if (milestoneFocus is { } kept && kept.Change == change)
            return kept;
        var (_, group, _, unavailable) = Read();
        if (group?.Id is not { } milestone)
            return (change, null, unavailable ?? selectFirst);
        var place = group.Kind == null ? null : attachment()?.Session.Milestones.CentralPlaceOf(milestone);
        var focus = (
            change,
            place,
            group.Kind == null ? "This milestone isn't on the map."
            : place == null ? "This milestone has nothing with a position."
            : null
        );
        milestoneFocus = focus;
        return focus;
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
        native != null ? native
        : EntryOf(target) is { } entry ? OutlinerGrouping.RowName(entry)
        : ModObjects.NameOf(target?.Path ?? "");

    string? SelectedNative() => ReadSelection()?.Name;

    IReadOnlyList<string> SelectedTogether() => ReadSelection()?.Together ?? Array.Empty<string>();

    NativeSelection? ReadSelection()
    {
        try
        {
            return attachment()?.Session.Milestones.Selection;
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
                "The patcher couldn't check the milestones for problems: " + EditReasons.FullStop(reason),
                ReportTo.PatcherAuthor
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

    internal MilestoneLinkPanel.ShownLink Draw(UIPanelBuilder builder)
    {
        var shown = default(MilestoneLinkPanel.ShownLink);
        var (groups, group, item, unavailable) = Read();
        var together = item == null && group == null ? SelectedTogether() : Array.Empty<string>();
        var name =
            item != null ? NameOf(item.Native, item.Target)
            : group != null ? group.Name
            : together.Count != 0 ? together.Count + " objects selected"
            : Title;
        var kind =
            item != null ? KindOf(item)
            : together.Count != 0 ? "Map Editor objects"
            : group == null ? SelectFirst
            : group.Id == null ? "Links and entries that don't belong to any milestone on the map"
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
                    shown = DrawObject(content, current, groups, group, item, subject);
                else if (together.Count != 0)
                    shown = DrawTogether(content, current, groups, together);
                else if (group != null)
                {
                    DrawSummary(content, group);
                    DrawCompletedMark(content, group);
                    if (group.Kind != null && group.Id is { } selected)
                        DrawOrder(content, groups, selected);
                    shown = new(group.Kind == null ? null : group.Id);
                }
                if (shown.Milestone is { } milestone)
                    steps.Draw(content, milestone, shown.NamesTwo ? current.NameOf(milestone) : null);
            }
            catch (Exception e)
            {
                content.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ReadFailure(e)));
            }
        });
        return shown;
    }

    internal void DrawFooter(UIPanelBuilder builder) =>
        steps.DrawView(builder, ReadOrder() == null ? OrderUnavailable : null);

    static string ReadFailure(Exception e) =>
        "The patcher couldn't read the milestones: "
        + EditReasons.FullStop(PatcherLog.Reason(e, useBaseException: true));

    internal static string KindOf(MilestoneGroup milestone) =>
        milestone.Kind is { } kind ? kind + " milestone" : "Milestone not on the map";

    internal static string KindOf(MilestoneObject item) =>
        item.Native == null ? "Scene object"
        : item.Kind == null ? MapEditorObject
        : MapEditorObject + " · " + item.Kind;

    static void DrawSummary(UIPanelBuilder builder, MilestoneGroup group)
    {
        if (group.Kind == null)
            return;
        var linked = group.Objects.Count(item => item.LinkedHere);
        var unlocked = group.Objects.Count(item => item.State != null);
        if (linked != 0 || unlocked == 0)
            ScenePatcherUi.PlainLabel(
                builder,
                linked == 0 ? "No objects are linked to this milestone."
                    : linked == 1 ? "1 object is linked to this milestone."
                    : linked + " objects are linked to this milestone."
            );
        if (group.Kind != MilestoneKind.Delivery)
            return;
        ScenePatcherUi.PlainLabel(
            builder,
            unlocked == 0 ? "This milestone doesn't unlock any objects by name."
                : unlocked == 1 ? "This milestone unlocks 1 object by name."
                : "This milestone unlocks " + unlocked + " objects by name."
        );
    }

    void DrawCompletedMark(UIPanelBuilder builder, MilestoneGroup group)
    {
        if (group.Id is not { } milestone)
            return;
        foreach (var problem in group.Problems)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, problem.Text));
        var block = session.EditBlock();
        var completed = group.Marked || group.MarkedByAnotherMod;
        var stays = attachment()?.ModSettings is not { Any: true } ? StaysCompleted : StaysCompletedWithSettings;
        if (group.Unreadable)
            DrawRemoveEntry(builder, "this milestone", group.Name, editing => editing.ClearCompleted(milestone), block);
        else
            ScenePatcherUi.Toggle(
                builder,
                "Mark as completed",
                group.Marked
                    ? "Clear the completed mark. The milestone stays completed in saves where the patcher already completed it."
                    : "Mark this milestone as completed so players don't pay for it or build it. " + stays,
                completed && !group.Marked ? "Another mod marks this milestone as completed." : block,
                () => completed,
                on =>
                    ui.LivePresentation.Action(() =>
                    {
                        if (on)
                            Submit(
                                "Mark as completed",
                                editing => editing.MarkCompleted(milestone),
                                "Marked as completed: " + group.Name
                            );
                        else
                            Submit(
                                "Clear mark",
                                editing => editing.ClearCompleted(milestone),
                                "Mark cleared: " + group.Name
                            );
                    })()
            );
        if (group.Kind != null && completed)
            ScenePatcherUi.PlainLabel(
                builder,
                (group.Marked ? "This mod" : "Another mod")
                    + " marks this milestone as completed. Players don't pay for it or build it. "
                    + stays
            );
        if (group.Marked)
            DrawModFeatures(builder, MilestoneMark.Completed, milestone, group.MarkModFeatures, block);
    }

    void DrawModFeatures(
        UIPanelBuilder builder,
        MilestoneMark mark,
        string name,
        IReadOnlyList<ModFeature> named,
        string? block
    )
    {
        if (attachment()?.ModSettings is not { } settings || !settings.Any && named.Count == 0)
            return;
        var catalogue = settings.Catalogue;
        var change = session.ChangeStamp();
        var chosen =
            markFeature is { } one && one.Equals((change, mark, name, one.Feature)) && named.Contains(one.Feature)
                ? new[] { one.Feature }
                : catalogue.InOrder(named).ToArray();
        modFeatures.Draw(
            builder,
            new ModFeatureSubject(
                catalogue,
                new SelectedModFeatures(new[] { ObjectModFeatures.OfMark(named, chosen) }),
                MarkWords,
                false,
                (
                    Add: feature =>
                        Submit(
                            ModFeatureRow.Add,
                            editing => editing.AddModFeature(mark, name, feature),
                            "This mark is now tied to " + catalogue.NameOf(feature)
                        ),
                    Remove: features =>
                        Submit(
                            ModFeatureRow.Remove,
                            editing => editing.RemoveModFeatures(mark, name, features),
                            "This mark is no longer tied to " + catalogue.NameOf(features)
                        ),
                    Choose: features => markFeature = features.Count == 1 ? (change, mark, name, features[0]) : null,
                    Repair: (missing, by) =>
                        SubmitRepair(
                            (Now: "This mark is now tied to ", NoLonger: "This mark is no longer tied to "),
                            catalogue,
                            missing,
                            by,
                            editing => editing.RepairModFeature(mark, name, missing, by)
                        )
                )
            ),
            block
        );
        builder.Spacer(6f);
    }

    void DrawModFeatures(
        UIPanelBuilder builder,
        MilestoneGroup? group,
        IReadOnlyList<string> natives,
        SelectedModFeatures held,
        string? block
    )
    {
        if (attachment()?.ModSettings is not { } settings || !settings.Any && held.All.Count == 0)
            return;
        var catalogue = settings.Catalogue;
        var several = natives.Count > 1;
        var name = several ? natives.Count + " objects" : natives[0];
        var (isNow, isNoLonger) = several
            ? (" are now tied to ", " are no longer tied to ")
            : (" is now tied to ", " is no longer tied to ");
        modFeatures.Draw(
            builder,
            new ModFeatureSubject(
                catalogue,
                held,
                several ? SeveralLinksWords : LinkWords,
                true,
                (
                    Add: feature =>
                        Submit(
                            ModFeatureRow.Add,
                            editing => editing.AddModFeature(natives, feature),
                            name + isNow + catalogue.NameOf(feature)
                        ),
                    Remove: features =>
                        Submit(
                            ModFeatureRow.Remove,
                            editing => editing.RemoveModFeatures(natives, features),
                            name + isNoLonger + catalogue.NameOf(features),
                            RevealMoved
                        ),
                    Choose: features =>
                        Submit(
                            ModFeatureRow.Choose,
                            editing => editing.ChooseModFeatures(natives, features),
                            ModFeatureRow.NowShowing(catalogue, features, several),
                            RevealMoved
                        ),
                    Repair: (missing, by) =>
                        SubmitRepair(
                            (Now: name + isNow, NoLonger: name + isNoLonger),
                            catalogue,
                            missing,
                            by,
                            editing => editing.RepairModFeature(natives, missing, by),
                            RevealMoved
                        )
                )
            ),
            block
        );

        void RevealMoved()
        {
            if (!several && Read().Group?.Id != group?.Id)
                session.RevealRow();
        }
    }

    void SubmitRepair(
        (string Now, string NoLonger) subject,
        ModFeatureCatalogue catalogue,
        ModFeature missing,
        ModFeature? by,
        Func<MilestoneEditing, Outcome> repair,
        Action? completed = null
    ) =>
        Submit(
            by == null ? ModFeatureRow.Remove : ModFeatureRow.Replace,
            repair,
            by == null ? subject.NoLonger + missing : subject.Now + catalogue.NameOf(by) + " in place of " + missing,
            completed
        );

    void DrawOrder(UIPanelBuilder builder, IReadOnlyList<MilestoneGroup> groups, string milestone)
    {
        if (ReadOrder() is not { } order)
        {
            ScenePatcherUi.PlainLabel(builder, OrderUnavailable);
            return;
        }
        DrawNames("Requires", order.DirectlyRequires(milestone));
        DrawNames("Required by", order.DirectlyRequiredBy(milestone));

        void DrawNames(string label, IReadOnlyCollection<string> named)
        {
            ScenePatcherUi.FieldLabel(builder, label);
            var links = groups.Where(group => group.Id is { } id && named.Contains(id)).ToArray();
            if (links.Length == 0)
            {
                ScenePatcherUi.PlainLabel(builder, "None");
                return;
            }
            var receiver = ScenePatcherUi
                .WrappedLine(
                    builder,
                    String.Join(
                        " · ",
                        links.Select(
                            (group, index) =>
                                $"<link=\"{index}\"><style=Link>{ScenePatcherUi.Literal(group.Name)}</style></link>"
                        )
                    )
                )
                .GetComponent<TextLinkReceiver>();
            receiver.OnLinkClicked = link =>
                ui.LivePresentation.Action(() =>
                {
                    Select(Linked(link).Id, null);
                    session.RevealFilteredRow();
                })();
            receiver.SetTooltipForLink(link => new TooltipInfo(
                ScenePatcherUi.Literal(Linked(link).Name),
                "Select this milestone."
            ));

            MilestoneGroup Linked(string link) => links[Int32.Parse(link, CultureInfo.InvariantCulture)];
        }
    }

    internal MilestoneOrder? ReadOrder()
    {
        var change = session.ChangeStamp();
        if (readOrder is { } kept && kept.Change == change)
            return kept.Order;
        try
        {
            var order = attachment()?.Session.Milestones.ReadOrder();
            readOrder = (change, order);
            return order;
        }
        catch (Exception e)
        {
            failures.Debug("order", () => "Reading the order of milestones: " + PatcherLog.Reason(e));
            return null;
        }
    }

    void DrawRemoveEntry(
        UIPanelBuilder builder,
        string subject,
        string name,
        Func<MilestoneEditing, Outcome> clear,
        string? block
    ) =>
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Remove entry",
                    "Remove the entry for " + subject + " from the scene patch file.",
                    null,
                    () => Submit("Remove entry", clear, "Entry removed: " + name)
                ),
            },
            block
        );

    MilestoneLinkPanel.ShownLink DrawObject(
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
        if (item.Native is { } native && item.Unreadable)
            DrawRemoveEntry(builder, "this Map Editor object", name, editing => editing.ClearRemoved(native), block);
        else if (item.Native is { } removed && item.Marked)
        {
            ui.ActionRow(
                builder,
                new[]
                {
                    ScenePatcherUi.Slot(
                        "Clear mark",
                        "Clear the removed mark for this object. The game warns again while the object is missing.",
                        null,
                        () => Submit("Clear mark", editing => editing.ClearRemoved(removed), "Mark cleared: " + name)
                    ),
                },
                block
            );
            DrawModFeatures(builder, MilestoneMark.Removed, removed, item.MarkModFeatures, block);
        }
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
        if (item.Unreadable || item is { Native: not null, Kind: null, Link: null } && !item.LinkModFeatures.All.Any())
            return new(group?.Kind == null ? null : group.Id);
        var editBlock = block ?? (item.Target != null && entry == null ? NotListed : null);
        if (item.Native is { } tied)
            DrawModFeatures(
                builder,
                group,
                new[] { tied },
                new SelectedModFeatures(new[] { item.LinkModFeatures }),
                editBlock
            );
        ScenePatcherUi.Section(builder, "Milestone link");
        var linked = editor.DrawEditor(
            builder,
            current,
            new MilestoneLinkPanel.LinkSubject(
                new object[] { subject },
                item.Target == null ? Array.Empty<TargetIdentity>() : new[] { item.Target },
                group?.Id,
                item.State != null && group?.Id != null
            ),
            new MilestoneLinkPanel.PresentLinks(new[] { PresentLink(current, item) }),
            (
                editBlock,
                item.Native != null && item.Kind == null ? "The map has no Prop or structure with this name." : null,
                editBlock ?? session.PickBlock()
            ),
            link => SetLink(item, link)
        );
        return item.State != null && group is { Kind: not null, Id: { } listed }
            ? new(listed, linked.NamesTwo, linked.Tracks)
            : linked;
    }

    MilestoneLinkPanel.ShownLink DrawTogether(
        UIPanelBuilder builder,
        MilestoneEditing current,
        IReadOnlyList<MilestoneGroup> groups,
        IReadOnlyList<string> natives
    )
    {
        var listed = groups
            .SelectMany(group => group.Objects)
            .Where(item => item.Native != null)
            .GroupBy(item => item.Native ?? "", StringComparer.Ordinal)
            .ToDictionary(items => items.Key, items => items.First(), StringComparer.Ordinal);
        var items = natives
            .Select(native => listed.TryGetValue(native, out var item) ? item : current.Unlisted(native, null))
            .ToArray();
        var block = session.EditBlock()
            ?? items
                .Select(item =>
                    item.Kind == null ? EditReasons.NotPossibleFor(item.Native ?? "", "It isn't a Prop or structure")
                    : item.Unreadable
                        ? EditReasons.NotPossibleFor(item.Native ?? "", "Select only this object and remove its entry")
                    : null
                )
                .FirstOrDefault(reason => reason != null);
        var held = new SelectedModFeatures(items.Select(item => item.LinkModFeatures).ToArray());
        DrawModFeatures(builder, null, natives, held, block);
        ScenePatcherUi.Section(builder, "Milestone link");
        return editor.DrawEditor(
            builder,
            current,
            new MilestoneLinkPanel.LinkSubject(natives, Array.Empty<TargetIdentity>()),
            new MilestoneLinkPanel.PresentLinks(items.Select(item => PresentLink(current, item)).ToArray()),
            (
                block
                    ?? ModFeatureRow.EditRefusal(
                        attachment()?.ModSettings.Catalogue ?? ModFeatureCatalogue.Empty,
                        held,
                        index => natives[index]
                    ),
                null,
                session.PickBlock()
            ),
            link =>
                Submit(
                    link == null ? MilestoneLinkPanel.ClearLink : MilestoneLinkPanel.SetLink,
                    editing => editing.SetNativeLinks(natives, link),
                    (link == null ? "Links cleared: " : "Links set: ") + natives.Count + " objects",
                    () =>
                    {
                        if (link != null)
                            editor.RememberMilestone(link);
                    }
                )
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
        if (SelectedNative() is { } native && Find(current, groups, native) is { Kind: not null } selected)
            options.Insert(0, selected);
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
                "The object that the milestone unlocks in place of the missing one.",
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
                            SetLink(picked, new MilestoneLink(MilestoneMoment.Completed(milestone), replaces: missing));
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

    static MilestoneObject Find(MilestoneEditing current, IReadOnlyList<MilestoneGroup> groups, string native) =>
        groups.SelectMany(group => group.Objects).FirstOrDefault(option => option.Native == native)
        ?? current.Unlisted(native, null);

    void SetLink(MilestoneObject item, MilestoneLink? link)
    {
        var action = link == null ? MilestoneLinkPanel.ClearLink : MilestoneLinkPanel.SetLink;
        var (groups, shown, _, _) = Read();
        var result = (link == null ? "Link cleared: " : "Link set: ") + NameOf(item.Native, item.Target);
        if (link != null && item.Link is { } before)
        {
            var left = before.Link.Milestones.Except(link.Milestones).ToArray();
            var names = groups.Where(group => left.Contains(group.Id)).Select(group => group.Name).ToArray();
            if (names.Length != 0)
                result += ". It was linked to " + String.Join(" and ", names);
        }
        var moves = link != null && chosen?.Same(item) == true && !link.Milestones.Contains(shown?.Id);
        void Applied()
        {
            if (link != null)
                editor.RememberMilestone(link);
            if (moves)
                session.RevealRow();
        }
        if (item.Native is { } native)
            Submit(
                action,
                editing => link == null ? editing.ClearNativeLink(native) : editing.SetNativeLink(native, link),
                result,
                Applied
            );
        else if (EntryOf(item.Target) is { } entry)
            session.EditEntry(entry, Place, action, SessionEdits.SetMilestoneLink(link), result + ".", applied =>
            {
                if (applied)
                    Applied();
            });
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
