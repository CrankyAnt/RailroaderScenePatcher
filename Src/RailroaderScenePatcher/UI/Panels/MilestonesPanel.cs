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

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class MilestonesPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    Func<SceneInventory?> inventory,
    EditFeedback feedback,
    (
        Func<string?> OpenBlock,
        Func<string?> EditBlock,
        Func<string?> PickBlock,
        Action Open,
        Action Close,
        Action BeginPick,
        Action BeginEdit,
        QueueRun Queue,
        Action Edited,
        Action<SceneObservation> Select
    ) session
)
{
    const string Title = "Milestones",
        SetLink = "Set link",
        ClearLink = "Clear link",
        ChangeLink = "Change link",
        ClearMark = "Clear mark",
        MarkAsRemoved = "Mark as removed",
        LinkReplacement = "Link replacement",
        OtherMod = " Another mod sets this link.";
    const int ShownMatches = 20;
    static readonly FeedbackPlace Place = new(Title, general: true);
    static readonly LogOnce failures = new();

    string? milestone,
        chosen,
        replaces;
    string search = "";

    internal bool Open { get; private set; }
    internal SegmentMomentChoice Track { get; } = new(ui, session.BeginPick);

    internal string? Snapshot() => Open ? SelectedNative() + "|" + Track.Segment : null;

    internal void Show() => Open = true;

    internal void Close() => Open = false;

    internal void Reset()
    {
        Close();
        milestone = null;
        Choose(null);
    }

    internal void OpenAt(string native)
    {
        if (!Open && session.OpenBlock() is { } block)
        {
            feedback.Refuse(Place, Title, block);
            return;
        }
        session.Open();
        if (!Open)
            return;
        ChooseToChange(native);
        if (ui.LivePresentation.Compact)
            ui.LivePresentation.ToggleCompact();
    }

    internal IReadOnlyList<(string Name, InspectionProblem Problem)> Problems()
    {
        try
        {
            return attachment()?.Session.Milestones.Problems() ?? Array.Empty<(string, InspectionProblem)>();
        }
        catch (Exception e)
        {
            var reason = PatcherLog.Reason(e, useBaseException: true);
            failures.Warning(
                reason,
                "The patcher couldn't check the links of native objects: "
                    + EditReasons.FullStop(reason)
                    + " "
                    + PatcherLog.ReportToAuthor
            );
            return Array.Empty<(string, InspectionProblem)>();
        }
    }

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

    void Choose(string? native, string? replaced = null)
    {
        chosen = native;
        replaces = replaced;
        search = "";
        Track.Clear();
    }

    void ChooseToChange(string native)
    {
        if (attachment()?.Session.Milestones is not { } current)
            return;
        Choose(current.LinkableNatives().Any(option => option.Name == native) ? native : null);
        if (current.NativeLinkOf(native) is { } linked)
            milestone = current.MilestoneIdOf(linked.Link);
    }

    internal void DrawCommand(UIPanelBuilder builder)
    {
        var problems = Problems().Count;
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                var block = Open ? null : session.OpenBlock();
                ui.Button(row, Title, () => (Open ? session.Close : session.Open)())
                    .Inactive(block != null)
                    .Tooltip(
                        Title,
                        EditReasons.Tooltip(
                            "Link Props and structures of the Map Editor to milestones, and repair delivery milestones.",
                            block
                        )
                    );
                if (problems != 0)
                    ScenePatcherUi.Line(
                        row,
                        ScenePatcherUi.Tint(ScenePatcherUi.Red, problems == 1 ? "1 problem" : problems + " problems"),
                        Title,
                        "Open Milestones to repair links of native objects.",
                        ScenePatcherUi.RowHeight
                    );
            },
            spacer: true
        );
    }

    internal UiAct[] Acts() =>
        new[] { ScenePatcherUi.Slot("Close", "Close Milestones. Applied changes stay.", null, session.Close) };

    internal void Draw(UIPanelBuilder builder)
    {
        ScenePatcherUi.Heading(builder, Title, null, null).Height(30);
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            var block = session.EditBlock();
            if (attachment()?.Session.Milestones is not { } current)
            {
                ScenePatcherUi.PlainLabel(content, EditReasons.EditingLine(block));
                return;
            }
            try
            {
                DrawBody(content, current, block);
            }
            catch (Exception e)
            {
                content.AddLabel(
                    ScenePatcherUi.Tint(
                        ScenePatcherUi.Red,
                        "The patcher couldn't read the milestones: "
                            + EditReasons.FullStop(PatcherLog.Reason(e, useBaseException: true))
                    )
                );
            }
        });
    }

    void DrawBody(UIPanelBuilder builder, MilestoneEditing current, string? block)
    {
        ScenePatcherUi.PlainLabel(
            builder,
            "Choose a milestone to see its linked objects, or to link a Prop or structure of the Map Editor to it."
        );
        DrawProblems(builder, current, block);
        var constructions = current.ConstructionMilestones();
        var options = constructions
            .Select(option => (option.Id, Label: "Construction: " + option.Name))
            .Concat(current.DeliveryMilestones().Select(option => (option.Id, Label: "Delivery: " + option.Name)))
            .ToList();
        ui.Choice(
            builder,
            "Milestone",
            "The construction and delivery milestones of this map. An activation milestone has nothing to link.",
            options.Select(option => option.Label),
            options.FindIndex(option => option.Id == milestone),
            null,
            index =>
            {
                milestone = options[index].Id;
                replaces = null;
                Track.Clear();
            }
        );
        if (options.Any(option => option.Id == milestone) && milestone is { } id)
        {
            var delivers = constructions.All(option => option.Id != id);
            if (delivers)
                DrawUnlocked(builder, current, id, block);
            DrawLinked(builder, current, id, block);
            DrawLink(builder, current, id, delivers, block);
        }
        else if (chosen != null)
            ScenePatcherUi.PlainLabel(builder, "Choose the milestone to link " + chosen + " to.");
        MilestoneLinkPanel.Note(builder, MilestoneLinkPanel.OtherStates);
    }

    void DrawProblems(UIPanelBuilder builder, MilestoneEditing current, string? block)
    {
        var problems = current.Problems();
        if (problems.Count == 0)
            return;
        var natives = current.LinkableNatives();
        ScenePatcherUi.Section(builder, "Detected problems");
        foreach (var (name, problem) in problems)
        {
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, problem.Text));
            var acts = new List<UiAct>();
            if (problem.Kind == InspectionProblemKind.MilestoneLink && natives.Any(option => option.Name == name))
                acts.Add(ChangeAct(name));
            if (problem.Supplier == null)
                acts.Add(
                    problem.Kind == InspectionProblemKind.RemovedMark ? ClearMarkAct(name)
                    : problem.Kind == InspectionProblemKind.MilestoneLink ? ClearLinkAct(name)
                    : ScenePatcherUi.Slot(
                        "Remove entry",
                        "Remove this native object's entry from the scene patch file.",
                        null,
                        () => Submit("Remove entry", editing => editing.ClearNativeLink(name), "Entry removed: " + name)
                    )
                );
            ui.ActionRow(builder, acts.ToArray(), block);
        }
    }

    void DrawUnlocked(UIPanelBuilder builder, MilestoneEditing current, string id, string? block)
    {
        ScenePatcherUi.Section(builder, "Unlocked objects");
        var unlocked = current.UnlockedBy(id);
        if (unlocked.Count == 0)
            ScenePatcherUi.PlainLabel(builder, "This milestone unlocks no Props or structures by name.");
        foreach (var item in unlocked)
        {
            var name = item.Name;
            var line =
                name
                + item.State switch
                {
                    UnlockedState.InMap => ": in the map",
                    UnlockedState.Replaced when item.Replacement is { } by => ": replaced by " + NameOf(by),
                    UnlockedState.Removed => ": marked as removed" + (item.Marked ? "" : " by another mod"),
                    _ => ": missing from the map",
                };
            if (item.State == UnlockedState.Missing)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, line));
            else
                ScenePatcherUi.PlainLabel(builder, line);
            if (item.State == UnlockedState.Missing)
                ui.ActionRow(
                    builder,
                    new[]
                    {
                        ScenePatcherUi.Slot(
                            LinkReplacement,
                            "Choose the Prop or structure that the milestone unlocks instead.",
                            null,
                            () => Choose(null, name)
                        ),
                        ScenePatcherUi.Slot(
                            MarkAsRemoved,
                            "Mark the object as removed on purpose, so the game no longer warns that it's missing.",
                            null,
                            () =>
                                Submit(
                                    MarkAsRemoved,
                                    editing => editing.MarkRemoved(name),
                                    "Marked as removed: " + name
                                )
                        ),
                    },
                    block
                );
            else if (item.Marked)
                ui.ActionRow(builder, new[] { ClearMarkAct(name) }, block);
        }
    }

    void DrawLinked(UIPanelBuilder builder, MilestoneEditing current, string id, string? block)
    {
        ScenePatcherUi.Section(builder, "Linked objects");
        var links = current.LinkedTo(id);
        if (links.Count == 0)
            ScenePatcherUi.PlainLabel(builder, "No objects are linked to this milestone.");
        foreach (var linked in links)
        {
            ScenePatcherUi.PlainLabel(
                builder,
                NameOf(linked)
                    + " shows when "
                    + linked.Link.Describe(current.NameOf)
                    + "."
                    + (linked.Supplier == null ? "" : OtherMod)
            );
            if (linked.Native is { } native)
                ui.ActionRow(
                    builder,
                    linked.Supplier == null
                        ? new[] { ChangeAct(native), ClearLinkAct(native) }
                        : new[] { ChangeAct(native) },
                    block
                );
            else
            {
                var entry = EntryOf(linked);
                ui.ActionRow(
                    builder,
                    new[]
                    {
                        ScenePatcherUi.Slot(
                            "Select object",
                            "Inspect this scene object. Its milestone link is on the Connections tab.",
                            entry == null ? "This object isn't in the outliner. " + WindowGuidance.ClickRefresh : null,
                            () =>
                            {
                                if (entry != null)
                                    session.Select(entry);
                            }
                        ),
                    },
                    null
                );
            }
        }
    }

    void DrawLink(UIPanelBuilder builder, MilestoneEditing current, string id, bool delivers, string? block)
    {
        var natives = current.LinkableNatives();
        var name = natives.Any(option => option.Name == chosen) ? chosen : null;
        ScenePatcherUi.Section(
            builder,
            replaces == null ? "Link a Prop or structure" : "Link a replacement for " + replaces
        );
        MilestoneLink? link = null,
            present = null;
        if (name == null)
            DrawNatives(builder, natives);
        else
        {
            var linked = current.NativeLinkOf(name);
            present = linked?.Link;
            ScenePatcherUi.Field(builder, "Object", name);
            ScenePatcherUi.PlainLabel(
                builder,
                present == null
                    ? "This object has no milestone link, so it doesn't wait for a milestone."
                    : "This object shows when "
                        + present.Describe(current.NameOf)
                        + "."
                        + (linked?.Supplier == null ? "" : OtherMod)
            );
            link = delivers
                ? MilestoneLink.Completed(
                    id,
                    replaces
                        ?? (present?.Source == id && current.LinkProblem(present) == null ? present.Replaces : null)
                )
                : DrawSegment(builder, current, id, present, block);
            if (delivers)
                ScenePatcherUi.PlainLabel(
                    builder,
                    "With this link, the object shows when the player completes this milestone."
                );
        }
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    SetLink,
                    "Show the object from the chosen moment. The object stays in place.",
                    name == null ? "Choose an object first."
                        : link == null ? "Choose a track segment and a moment first."
                        : MilestoneLink.Same(link, present) ? "The object already has this milestone link."
                        : null,
                    () =>
                    {
                        if (name != null && link != null)
                            Submit(
                                SetLink,
                                editing => editing.SetNativeLink(name, link),
                                "Link set: " + name,
                                () => Choose(null)
                            );
                    }
                ),
                ScenePatcherUi.Slot(
                    "Cancel",
                    "Discard the chosen object and moment.",
                    name == null && replaces == null ? "Nothing is chosen." : null,
                    () => Choose(null)
                ),
            },
            block
        );
    }

    MilestoneLink? DrawSegment(
        UIPanelBuilder builder,
        MilestoneEditing current,
        string id,
        MilestoneLink? present,
        string? block
    )
    {
        var segments = current.SegmentsOf(id);
        var picked = Track.Segment;
        if (picked != null && segments.All(option => option.Id != picked))
        {
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Amber,
                    "Track segment " + picked + " isn't part of this milestone. Choose one of its segments."
                )
            );
            picked = null;
        }
        return Track.Draw(
            builder,
            segments.Select(option => (option.Id, option.Name, (LinkableSegment?)option)).ToArray(),
            picked ?? present?.Source ?? (segments.Count == 1 ? segments[0].Id : null),
            present,
            block,
            block ?? session.PickBlock()
        );
    }

    void DrawNatives(UIPanelBuilder builder, IReadOnlyList<(string Name, string Kind)> natives)
    {
        var selected = SelectedNative();
        foreach (var native in natives.Where(option => option.Name == selected))
            NativeButton(builder, native, " (selected in the Map Editor)");
        UIPanel? results = null;
        var field = builder.AddFilterField(
            search,
            value =>
            {
                search = value ?? "";
                results?.SetNeedsRebuild();
            },
            null,
            true
        );
        field.Tooltip(
            "Search Props and structures",
            "Show only the Props and structures whose name contains the text you type."
        );
        results = builder.AddRebuildableSection(section =>
        {
            section.ConfigureLayout(4f);
            var found = natives
                .Where(option =>
                    option.Name != selected && option.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                )
                .ToArray();
            if (found.Length == 0)
                ScenePatcherUi.PlainLabel(section, "No other Prop or structure has a matching name.");
            foreach (var native in found.Take(ShownMatches))
                NativeButton(section, native, "");
            if (found.Length > ShownMatches)
                ScenePatcherUi.PlainLabel(
                    section,
                    found.Length - ShownMatches + " more. Type part of a name to find an object."
                );
        });
    }

    void NativeButton(UIPanelBuilder builder, (string Name, string Kind) native, string note) =>
        ui.Button(builder, native.Name + note, () => Choose(native.Name, replaces))
            .Tooltip(native.Name, native.Kind + "\nChoose this object.");

    UiAct ChangeAct(string native) =>
        ScenePatcherUi.Slot(ChangeLink, "Choose another moment or milestone for this object.", null, () =>
            ChooseToChange(native)
        );

    UiAct ClearLinkAct(string native) =>
        ScenePatcherUi.Slot(ClearLink, "Clear this mod's milestone link of the object.", null, () =>
            Submit(ClearLink, editing => editing.ClearNativeLink(native), "Link cleared: " + native)
        );

    UiAct ClearMarkAct(string native) =>
        ScenePatcherUi.Slot(
            ClearMark,
            "Clear the mark that this object is removed on purpose. The game warns again while the object is missing.",
            null,
            () => Submit(ClearMark, editing => editing.ClearRemoved(native), "Mark cleared: " + native)
        );

    SceneObservation? EntryOf(LinkedObject linked) =>
        inventory()?.Entries.FirstOrDefault(entry => TargetIdentity.SameObject(entry.Identity, linked.Target));

    string NameOf(LinkedObject linked) =>
        linked.Native
        ?? (
            EntryOf(linked) is { } entry
                ? OutlinerGrouping.RowName(entry)
                : ModObjects.NameOf(linked.Target?.Path ?? "")
        );

    void Submit(string action, Func<MilestoneEditing, Outcome> change, string result, Action? completed = null)
    {
        session.BeginEdit();
        session.Queue(Place, action, _ =>
        {
            if (attachment() is not { } editor)
            {
                feedback.Refuse(Place, action, "Editing is unavailable.");
                return;
            }
            var outcome = change(editor.Session.Milestones);
            if (!outcome.Applied)
            {
                feedback.Refuse(Place, action, outcome.Error);
                return;
            }
            completed?.Invoke();
            session.Edited();
            feedback.Report(Place, result + ".", StatusTone.Good);
            editor.RefreshChrome();
        });
    }
}
