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
        Action<SceneObservation, FeedbackPlace, string, SessionEdit, string, Action<bool>> EditEntry,
        Action Edited,
        Action<SceneObservation> Select
    ) session
)
{
    const string Title = "Milestones",
        ClearLink = "Clear link",
        ChangeLink = "Change link",
        ClearMark = "Clear mark",
        MarkAsRemoved = "Mark as removed",
        LinkReplacement = "Link replacement",
        NotListed = "This object isn't in the outliner. " + WindowGuidance.ClickRefresh;
    const int ShownMatches = 8;
    static readonly FeedbackPlace Place = new(Title, general: true);
    static readonly LogOnce failures = new();

    sealed class Selection(
        string? replaces,
        string? native = null,
        TargetIdentity? sceneObject = null,
        MilestoneLink? link = null,
        bool marked = false
    )
    {
        internal readonly string? Replaces = replaces,
            Native = native;
        internal readonly TargetIdentity? SceneObject = sceneObject;
        internal readonly MilestoneLink? Link = link;
        internal readonly bool Marked = marked;
        internal bool HasObject => Native != null || SceneObject != null;
    }

    string? milestone;
    Selection? selection;
    string search = "";

    internal bool Open { get; private set; }
    internal LinkDraft Draft { get; } = new(ui, session.BeginPick);

    internal string? Snapshot() => Open ? SelectedNative() + "|" + Draft.Segment : null;

    internal void Show() => Open = true;

    internal void Close() => Open = false;

    internal void Reset()
    {
        Close();
        milestone = null;
        Choose();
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
                "The patcher couldn't check links for Map Editor objects: "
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

    void Choose(Selection? chosen = null)
    {
        selection = chosen;
        search = "";
        Draft.Clear();
    }

    static Selection Of(MilestoneEditing current, string native, string? replaces = null) =>
        new(replaces, native, link: current.NativeLinkOf(native)?.Link, marked: current.Marks(native));

    LinkedObject? PresentLinkOf(MilestoneEditing current) =>
        selection?.Native is { } native ? current.NativeLinkOf(native)
        : selection?.SceneObject is { } target && milestone != null
            ? current
                .LinkedTo(milestone)
                .Where(linked => TargetIdentity.SameObject(linked.Target, target))
                .Select(linked => (LinkedObject?)linked)
                .FirstOrDefault()
        : null;

    void DropChangedSelection(MilestoneEditing current)
    {
        if (
            selection?.Replaces is { } replaces
            && (
                milestone == null
                || current
                    .UnlockedBy(milestone)
                    .All(item => item.Name != replaces || item.State != UnlockedState.Missing)
            )
        )
            Choose();
        else if (
            selection is { HasObject: true } chosen
            && (
                !MilestoneLink.Same(PresentLinkOf(current)?.Link, chosen.Link)
                || chosen.Native is { } native
                    && (
                        current.Marks(native) != chosen.Marked
                        || current.LinkableNatives().All(option => option.Name != native)
                    )
            )
        )
            Choose(chosen.Replaces is { } missing ? new Selection(missing) : null);
    }

    void ChooseToChange(string native)
    {
        if (attachment()?.Session.Milestones is not { } current)
            return;
        Choose(current.LinkableNatives().Any(option => option.Name == native) ? Of(current, native) : null);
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
                            "Link Map Editor Props and structures to milestones, and repair delivery milestones.",
                            block
                        )
                    );
                if (problems != 0)
                    ScenePatcherUi.Line(
                        row,
                        ScenePatcherUi.Tint(ScenePatcherUi.Red, problems == 1 ? "1 problem" : problems + " problems"),
                        Title,
                        "Open Milestones to repair links for Map Editor objects.",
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
            "Select a milestone to see its linked objects, or link a Map Editor Prop or structure to it."
        );
        DropChangedSelection(current);
        DrawProblems(builder, current, block);
        var constructions = current.ConstructionMilestones();
        var options = constructions
            .Select(option => (option.Id, Label: "Construction: " + option.Name))
            .Concat(current.DeliveryMilestones().Select(option => (option.Id, Label: "Delivery: " + option.Name)))
            .ToList();
        ui.Choice(
            builder,
            "Milestone",
            "Construction and delivery milestones on this map. Activation milestones have nothing to link.",
            options.Select(option => option.Label),
            options.FindIndex(option => option.Id == milestone),
            null,
            index =>
            {
                milestone = options[index].Id;
                selection = selection?.Native is { } native ? Of(current, native) : null;
                Draft.Clear();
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
        else if (selection?.Native is { } native)
            ScenePatcherUi.PlainLabel(builder, "Select the milestone to link " + native + " to.");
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
                        "Remove this Map Editor object's entry from the scene patch file.",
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
            ScenePatcherUi.PlainLabel(builder, "This milestone doesn't unlock any Props or structures by name.");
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
                            "Select the Prop, structure, or linked scene object that the milestone unlocks instead.",
                            null,
                            () => Choose(new Selection(name))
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
                MilestoneLinkPanel.PresentLink(
                    NameOf(linked),
                    linked.Link,
                    current,
                    current.ProblemOf(linked) != null,
                    linked.Supplier != null
                )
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
                            entry == null ? NotListed : null,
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
        var replaces = selection?.Replaces;
        ScenePatcherUi.Section(
            builder,
            replaces == null ? "Link a Prop or structure" : "Link a replacement for " + replaces
        );
        MilestoneLink? link = null,
            present = null;
        SceneObservation? entry = null;
        string? missing = null;
        var name = "";
        if (selection is not { HasObject: true } chosen)
        {
            missing = "Select an object first.";
            DrawObjects(builder, current, id, replaces);
        }
        else
        {
            var linked = PresentLinkOf(current);
            var faulty = linked is { } known && current.ProblemOf(known) != null;
            present = linked?.Link;
            if (chosen.Native is { } native)
                name = native;
            else if (linked is { } sceneObject)
            {
                name = NameOf(sceneObject);
                entry = EntryOf(sceneObject);
                missing = entry == null ? NotListed : null;
            }
            ScenePatcherUi.Field(builder, "Object", name);
            ScenePatcherUi.PlainLabel(
                builder,
                present == null
                    ? MilestoneLinkPanel.NoLink
                    : MilestoneLinkPanel.PresentLink("This object", present, current, faulty, linked?.Supplier != null)
            );
            var segments = replaces == null ? current.SegmentsOf(id) : Array.Empty<LinkableSegment>();
            var completes =
                delivers
                && (
                    segments.Count == 0
                    || Draft.DrawSource(
                        builder,
                        present is null or { Moment: LinkMoment.Completed } || current.MilestoneIdOf(present) != id
                    )
                );
            link = completes
                ? MilestoneLink.Completed(id, replaces ?? (present?.Source == id && !faulty ? present.Replaces : null))
                : DrawSegment(builder, segments, present, block);
            if (completes)
                ScenePatcherUi.PlainLabel(
                    builder,
                    "With this link, the object shows when the player completes this milestone."
                );
        }
        ui.ActionRow(
            builder,
            new[]
            {
                MilestoneLinkPanel.SetAct(missing, link, present, Set),
                ScenePatcherUi.Slot(
                    "Cancel",
                    "Discard the selected object and moment.",
                    selection == null ? "Nothing is selected." : null,
                    () => Choose()
                ),
            },
            block
        );
        void Set()
        {
            if (link == null)
                return;
            var result = "Link set: " + name;
            if (selection?.Native is { } native)
                Submit(
                    MilestoneLinkPanel.SetLink,
                    editing => editing.SetNativeLink(native, link),
                    result,
                    () => Choose()
                );
            else if (entry != null)
                session.EditEntry(
                    entry,
                    Place,
                    MilestoneLinkPanel.SetLink,
                    SessionEdits.SetMilestoneLink(entry.Identity, link),
                    result + ".",
                    applied =>
                    {
                        if (applied)
                            Choose();
                    }
                );
        }
    }

    MilestoneLink? DrawSegment(
        UIPanelBuilder builder,
        IReadOnlyList<LinkableSegment> segments,
        MilestoneLink? present,
        string? block
    )
    {
        var picked = Draft.Segment;
        if (picked != null && segments.All(option => option.Id != picked))
        {
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Amber,
                    "Track segment " + picked + " isn't part of this milestone. Select one of its segments."
                )
            );
            picked = null;
        }
        return Draft.DrawSegment(
            builder,
            segments.Select(option => (option.Id, option.Name, (LinkableSegment?)option)).ToArray(),
            picked ?? segments.FirstOrDefault(option => segments.Count == 1 || option.Id == present?.Source)?.Id,
            present,
            block,
            block ?? session.PickBlock()
        );
    }

    void DrawObjects(UIPanelBuilder builder, MilestoneEditing current, string id, string? replaces)
    {
        void NativeButton(UIPanelBuilder section, (string Name, string Kind) native, string note) =>
            ObjectButton(section, native.Name, native.Kind, note, () => Choose(Of(current, native.Name, replaces)));
        var natives = current.LinkableNatives();
        var selected = SelectedNative();
        foreach (var native in natives.Where(option => option.Name == selected))
            NativeButton(builder, native, " (selected in the Map Editor)");
        if (replaces != null)
            foreach (var linked in current.LinkedTo(id))
                if (linked.Target is { } target)
                    ObjectButton(builder, NameOf(linked), "Scene object", " (linked to this milestone)", () =>
                        Choose(new Selection(replaces, sceneObject: target, link: linked.Link))
                    );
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
            "Show only Props and structures whose names contain the text you type."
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
                ScenePatcherUi.PlainLabel(section, "No other Prop or structure matches that name.");
            foreach (var native in found.Take(ShownMatches))
                NativeButton(section, native, "");
            if (found.Length > ShownMatches)
                ScenePatcherUi.PlainLabel(
                    section,
                    found.Length - ShownMatches + " more. Type part of a name to find an object."
                );
        });
    }

    void ObjectButton(UIPanelBuilder builder, string name, string kind, string note, Action choose) =>
        ui.Button(builder, name + note, choose).Tooltip(name, kind + "\nSelect this object.");

    UiAct ChangeAct(string native) =>
        ScenePatcherUi.Slot(ChangeLink, "Select another moment or milestone for this object.", null, () =>
            ChooseToChange(native)
        );

    UiAct ClearLinkAct(string native) =>
        ScenePatcherUi.Slot(ClearLink, "Clear this mod's milestone link for this object.", null, () =>
            Submit(ClearLink, editing => editing.ClearNativeLink(native), "Link cleared: " + native)
        );

    UiAct ClearMarkAct(string native) =>
        ScenePatcherUi.Slot(
            ClearMark,
            "Clear the removed mark for this object. The game warns again while the object is missing.",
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
