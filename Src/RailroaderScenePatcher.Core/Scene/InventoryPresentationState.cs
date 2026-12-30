// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

public enum PositionName
{
    Position,
    Pivot,
}

public interface IModificationReadout
{
    bool IsChanged(TargetIdentity target);
    NotAppliedModification? NotApplied(TargetIdentity target);
    IReadOnlyList<string> Changes(TargetIdentity target, PositionName position = PositionName.Position);
    IReadOnlyList<InspectionProblem> Problems(SceneObservation entry, TargetIdentity? group = null);
}

internal enum OutlinerFilter
{
    All,
    Problems,
    Changed,
    Disabled,
}

internal sealed class OutlinerExpansion
{
    bool initialized;
    bool searching;
    string lastSearch = "";
    OutlinerFilter lastFilter;
    bool lastByPlace;
    string? revealed;
    string? pendingScroll;
    IReadOnlyList<string> revealedPath = Array.Empty<string>();

    internal void ForgetSelection()
    {
        revealed = null;
        pendingScroll = null;
    }

    internal void FinishScroll() => pendingScroll = null;

    bool scrollNext;

    internal void ScrollToNextSelection() => scrollNext = true;

    internal bool ScrollRequested => scrollNext;

    internal (bool ForceExpand, IReadOnlyList<string> OpenPath, bool ScrollToSelection, bool ResetScroll) Update(
        string? search,
        string? selected,
        IReadOnlyList<string> ancestors,
        OutlinerFilter filter = OutlinerFilter.All,
        bool byPlace = false
    )
    {
        var normalized = search ?? "";
        var scrollAsked = scrollNext;
        scrollNext = false;
        var wasSearching = searching;
        var searchChanged = initialized && normalized != lastSearch;
        var viewChanged = initialized && (filter != lastFilter || byPlace != lastByPlace);
        var cleared = wasSearching && normalized.Length == 0;

        initialized = true;
        lastSearch = normalized;
        lastFilter = filter;
        lastByPlace = byPlace;
        searching = normalized.Length != 0;

        if (searching)
        {
            pendingScroll = null;
            return (true, Array.Empty<string>(), false, searchChanged || viewChanged);
        }

        if (cleared || viewChanged)
            pendingScroll = selected;
        else if (pendingScroll != selected)
            pendingScroll = null;
        if (scrollAsked && selected != null)
            pendingScroll = selected;

        var resetScroll = (cleared || viewChanged) && selected == null;
        var reveal =
            selected != null
            && (cleared || viewChanged || revealed != selected || !revealedPath.SequenceEqual(ancestors));
        if (selected != null && revealed == selected && !revealedPath.SequenceEqual(ancestors))
            pendingScroll = selected;
        revealed = selected;
        revealedPath = ancestors;
        return (false, reveal ? ancestors : Array.Empty<string>(), pendingScroll != null, resetScroll);
    }
}

internal sealed class InventoryPresentationState
{
    internal const string AllFilter = "All",
        ChangedFilter = "Changed",
        DisabledFilter = "Disabled",
        ProblemsFilter = "Problems";
    internal const string StaleProblems = "Problems may be out of date. " + WindowGuidance.ClickRefresh;

    internal static string InventoryRead(bool inspectedGone) =>
        "Refresh checked the inventory and the loaded scene patch files. The scene didn't change."
        + (inspectedGone ? " The inspected object is no longer present." : "");

    bool? stale;
    IReadOnlyList<SceneObservation>? entries;
    SceneObservation? selection;
    string? search;
    OutlinerFilter mode;
    string? changes;
    bool initialized;

    internal bool Observe(
        SceneInventory? inventory,
        SceneObservation? selected,
        string? filter,
        OutlinerFilter filterMode = OutlinerFilter.All,
        string? changedStamp = null
    )
    {
        var changed =
            !initialized
            || !ReferenceEquals(entries, inventory?.Entries)
            || !ReferenceEquals(selection, selected)
            || search != filter
            || mode != filterMode
            || changes != changedStamp
            || stale != inventory?.IsStale;
        entries = inventory?.Entries;
        selection = selected;
        search = filter;
        mode = filterMode;
        changes = changedStamp;
        initialized = true;
        stale = inventory?.IsStale;
        return changed;
    }

    internal static bool IsAdded(SceneObservation? entry, string? modId) =>
        entry != null && modId != null && ModObjects.MadeBy(entry.Identity.Path, modId);

    internal static Func<SceneObservation, bool> ChangedOrMade(Func<SceneObservation, bool>? changed, string? modId) =>
        entry => changed != null && changed(entry) || IsAdded(entry, modId);

    internal static bool Passes(
        SceneObservation entry,
        OutlinerFilter filter,
        Func<SceneObservation, bool>? changed,
        Func<SceneObservation, IReadOnlyList<InspectionProblem>>? problems = null
    ) =>
        filter == OutlinerFilter.All
        || (
            filter == OutlinerFilter.Problems ? (problems?.Invoke(entry) ?? entry.ProblemDetails).Count != 0
            : filter == OutlinerFilter.Disabled ? !entry.Enabled
            : changed != null && changed(entry)
        );

    internal const string NoEditableObjectsTerm = "No objects the patcher can edit";
    internal const string NoEditableObjects =
        "The patcher found no editable objects. While this map is running, the game creates all the objects the patcher checks.";

    internal static string? EmptyListReason(SceneInventory? inventory) =>
        FoundNoEditableObjects(inventory) ? NoEditableObjects : null;

    internal static bool FoundNoEditableObjects(SceneInventory? inventory)
    {
        if (
            inventory == null
            || inventory.CheckedCount == 0
            || inventory.UnlistedReasons.Count != inventory.CheckedCount
        )
            return false;
        if (inventory.Entries.Count - OutlinerGrouping.HiddenCount(inventory.Entries) > 0)
            return false;
        return inventory.UnlistedReasons.All(reason => reason == UnlistedRule.RuntimeObject);
    }

    internal static string? MarkerIdOf(SceneObservation? entry) => entry?.MarkerId;

    internal static IReadOnlyList<SceneObservation> OtherMarkerIdHolders(
        IEnumerable<SceneObservation>? entries,
        SceneObservation? before,
        SceneObservation? after
    )
    {
        var ids = new HashSet<string>(
            new[] { MarkerIdOf(before), MarkerIdOf(after) }.OfType<string>(),
            StringComparer.Ordinal
        );
        var self = after?.Handle ?? before?.Handle;
        if (ids.Count == 0)
            return Array.Empty<SceneObservation>();
        return (entries ?? Enumerable.Empty<SceneObservation>())
            .Where(e => e != null && !ReferenceEquals(e.Handle, self) && MarkerIdOf(e) is string id && ids.Contains(id))
            .ToArray();
    }

    internal static string Name(SceneObservation entry) =>
        entry.GroupPath != null ? SceneObjectRules.PartName(entry.GroupPath, entry.Identity.Path)
        : entry.DisplayName == Last(entry.Identity.Path) && SharedPathNames.TryGetValue(entry, out var numbered)
            ? numbered
        : entry.DisplayName;

    internal static IReadOnlyDictionary<SceneObservation, string> SharedPathNames =
        new Dictionary<SceneObservation, string>();

    internal static string Numbered(string name, int number) => name + " (" + DisplayText.Number(number) + ")";

    internal static IReadOnlyDictionary<OutlineNode, string> DistinctLabels(IEnumerable<OutlineNode>? siblings)
    {
        var labels = new Dictionary<OutlineNode, string>();
        foreach (
            var same in (siblings ?? Enumerable.Empty<OutlineNode>())
                .Where(node => node?.Row != null)
                .GroupBy(node => node.Label, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
        )
        {
            var number = 0;
            foreach (
                var node in same.OrderBy(node => At(node.Row, 0))
                    .ThenBy(node => At(node.Row, 2))
                    .ThenBy(node => node.Row?.Identity.Path, StringComparer.Ordinal)
            )
                labels[node] = Numbered(node.Label, ++number);
        }
        return labels;
    }

    static double At(SceneObservation? row, int axis) =>
        row?.Position is { } position && position.Count > axis ? position[axis] : 0;

    static string Last(string path) => path.Substring(path.LastIndexOf('/') + 1);

    internal static (string Label, string Value) ObjectOrigin(SceneObservation entry)
    {
        var fromMod = ModObjects.Within(entry.Identity.Path) || entry.PatcherOwnedSpan;
        return ("Origin", fromMod ? "Mod" : "Map");
    }

    internal static string PartLabel(SceneObservation part)
    {
        var path = part.Identity.Path;
        var group = part.GroupPath;
        return group != null && path.StartsWith(group + "/", StringComparison.Ordinal)
            ? path.Substring(group.Length + 1).Replace("/", " / ")
            : part.DisplayName;
    }

    internal static bool IsChanged(
        IModificationReadout? changes,
        IReadOnlyList<SceneObservation>? entries,
        SceneObservation? entry
    ) =>
        changes != null
        && entry != null
        && (
            changes.IsChanged(entry.Identity)
            || OutlinerGrouping.DissolvedGroupOf(entries, entry) is SceneObservation group
                && changes.IsChanged(group.Identity)
        );

    internal static NotAppliedModification? NotApplied(
        IModificationReadout? changes,
        IReadOnlyList<SceneObservation>? entries,
        SceneObservation? entry
    ) =>
        changes == null || entry == null
            ? null
            : changes.NotApplied(entry.Identity)
                ?? (
                    OutlinerGrouping.DissolvedGroupOf(entries, entry) is SceneObservation group
                        ? changes.NotApplied(group.Identity)
                        : null
                );

    internal static IReadOnlyList<InspectionProblem> Problems(
        IModificationReadout? changes,
        IReadOnlyList<SceneObservation>? entries,
        SceneObservation entry
    ) => changes?.Problems(entry, OutlinerGrouping.DissolvedGroupOf(entries, entry)?.Identity) ?? entry.ProblemDetails;

    internal static IReadOnlyList<string> ChangeLines(
        IModificationReadout? changes,
        IReadOnlyList<SceneObservation>? entries,
        SceneObservation? entry,
        bool groupCenter = false
    )
    {
        if (changes == null || entry == null)
            return Array.Empty<string>();
        var lines = changes.Changes(entry.Identity, groupCenter ? PositionName.Pivot : PositionName.Position).ToList();
        var group = OutlinerGrouping.DissolvedGroupOf(entries, entry) ?? ListedGroupOf(entries, entry);
        if (group != null)
            lines.AddRange(
                changes
                    .Changes(group.Identity, PositionName.Pivot)
                    .Select(line => "From the modification to group " + Last(group.Identity.Path) + ": " + line)
            );
        return lines;
    }

    static SceneObservation? ListedGroupOf(IReadOnlyList<SceneObservation>? entries, SceneObservation part) =>
        part.SeparatePart ? null : GroupAt(entries, part, OutlinerGrouping.GroupPathOf(entries, part));

    internal static string? RemovalResult(bool own, bool group, TargetIdentity dissolvedGroup)
    {
        var groupText = "the modification to group " + Last(dissolvedGroup.Path);
        return own && group ? "Removed this object's modification and " + groupText + "."
            : group ? "Removed " + groupText + "."
            : null;
    }

    internal static SceneObservation? GroupOf(SceneInventory? inventory, SceneObservation part) =>
        GroupAt(inventory?.Entries, part, OutlinerGrouping.GameGroupPathOf(inventory?.Entries, part));

    internal static SceneObservation? SelectableGroupOf(SceneInventory? inventory, SceneObservation? part) =>
        part == null ? null
        : part.SeparatePart
            ? (
                OutlinerGrouping.SplitFromDissolved(inventory?.Entries, part)
                    ? null
                    : GroupAt(inventory?.Entries, part, part.SeparateFrom)
            )
        : OutlinerGrouping.GroupPathOf(inventory?.Entries, part) == null ? null
        : GroupOf(inventory, part);

    static SceneObservation? GroupAt(IReadOnlyList<SceneObservation>? entries, SceneObservation part, string? path)
    {
        if (entries == null || path == null)
            return null;
        var found = entries
            .Where(entry =>
                entry.GroupPath == null
                && !entry.SeparatePart
                && SceneObjectRules.InFamilies(entry.FamilyId)
                && entry.Identity.Scene == part.Identity.Scene
                && entry.Identity.Path == path
            )
            .Take(2)
            .ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    internal const string InspectionOnlyMark = "inspection only";

    internal static string? RowMark(SceneObservation? entry) =>
        entry?.InspectionOnly == null ? null : InspectionOnlyMark;

    internal static string? PartOf(SceneObservation? entry, string? groupPath = null)
    {
        if (entry?.SeparatePart == true)
            return "Separate part";
        groupPath = groupPath ?? entry?.GroupPath;
        return groupPath == null ? null : "Part of: " + Last(groupPath);
    }

    internal static float FitWidth(
        IEnumerable<float>? nameWidths,
        float decoration,
        float windowWidth,
        float minimum,
        float inspectorMinimum,
        float divider
    )
    {
        var widths = (nameWidths ?? Array.Empty<float>()).OrderBy(width => width).ToArray();
        if (widths.Length == 0)
            return minimum;
        var name = widths.Length < 20 ? widths[widths.Length - 1] : widths[(int)Math.Ceiling(0.95 * widths.Length) - 1];
        var cap = Math.Min(0.4f * windowWidth, windowWidth - divider - inspectorMinimum);
        return (float)Math.Round(Math.Max(minimum, Math.Min(name + decoration, cap)));
    }

    internal const string StaleWord = "Stale";
    internal const string StaleNotice =
        "The window may be out of date, including values marked (not checked). " + WindowGuidance.ClickRefresh;

    internal static string Notice(SceneInventory? inventory, bool definitionsStale, string? editBlock)
    {
        if (inventory != null && !inventory.IsStale && !definitionsStale)
            return "The outliner is up to date. "
                + (
                    editBlock == null
                        ? "You can inspect and edit objects."
                        : "You can inspect objects but not edit them. " + editBlock
                );
        var refuses = inventory == null || inventory.IsStale;
        return (
                inventory == null ? "inspection is unavailable"
                : inventory.IsStale ? inventory.StaleReason
                : "loaded scene patch files changed or couldn't be read"
            )
            + ". "
            + WindowGuidance.RefreshAction
            + " to update the outliner."
            + (refuses ? " Editing is unavailable until Refresh finishes." : "");
    }

    internal static bool CanSelect(SceneInventory? inventory, SceneObservation? row) =>
        inventory != null && row != null && inventory.Entries.Contains(row);

    internal static SceneObservation? CurrentSelection(SceneInventory? inventory, SceneObservation? previous)
    {
        if (inventory == null || previous == null)
            return null;
        var matches = inventory
            .Entries.Where(item =>
                ReferenceEquals(item.Handle, previous.Handle)
                && TargetIdentity.SameObject(item.Identity, previous.Identity)
                && item.Identity.Structure == previous.Identity.Structure
            )
            .Take(2)
            .ToArray();
        if (matches.Length <= 1)
            return matches.Length == 1 ? matches[0] : null;
        return inventory.Entries.FirstOrDefault(item => ReferenceEquals(item, previous))
            ?? inventory.Entries.FirstOrDefault(item => item.Matches(previous));
    }

    internal const string Decorative = "Decorative. Moving or disabling this group has no effect on gameplay.";
    internal const string CrossbuckUse = "Decorative. Moving or disabling this crossbuck has no effect on gameplay.";
    internal const string PartDecorative = "Decorative. Moving or disabling this part has no effect on gameplay.";
    internal const string ObjectDecorative = "Decorative. Moving or disabling this object has no effect on gameplay.";
    internal const string RoadBridgeDecorative = "This bridge is decorative. Edit its road in the Map Editor.";
    internal const string GroundMaskHolderUse =
        "This object's ground mask shapes terrain and vegetation. Moving or disabling the object changes the terrain.";
    internal const string ConstructionDependency =
        "Construction: the game shows or hides parts of this bridge based on the construction state of its track segments.";
    const string MarkerGroupUse =
        "Moving the group keeps its track marker bindings. You can't enable or disable a group that contains track markers.";

    internal enum DecorativeUse
    {
        None,
        Group,
        Part,
        Object,
    }

    internal readonly struct InGameUse
    {
        internal InGameUse(string text, DecorativeUse decorative = DecorativeUse.None)
        {
            Text = text;
            Decorative = decorative;
        }

        internal string Text { get; }
        internal DecorativeUse Decorative { get; }

        internal static InGameUse Of(DecorativeUse decorative) =>
            new(
                decorative switch
                {
                    DecorativeUse.Part => PartDecorative,
                    DecorativeUse.Object => ObjectDecorative,
                    _ => InventoryPresentationState.Decorative,
                },
                decorative
            );
    }

    internal static string UseInGame(
        SceneObservation selected,
        SceneObservation? group,
        bool stale = false,
        bool standsAlone = false,
        SceneCategory? listedCategory = null
    )
    {
        var isPart = selected.GroupPath != null && !standsAlone;
        var namedPart = !standsAlone && (isPart || selected.SeparatePart);
        var segments = selected
            .ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment)
            .ToArray();
        var use =
            segments.Length != 0 ? new InGameUse(ConstructionUse(segments, stale))
            : selected.Interactive.Use is { } interactive ? new InGameUse(interactive)
            : UseOf(
                namedPart,
                isPart ? group?.Category : listedCategory ?? selected.Category,
                selected.Storage,
                selected.IndustryStorage,
                standsAlone
            );
        if (selected.HoldsTrackMarkers)
            use = new InGameUse(
                use.Decorative == DecorativeUse.Group ? MarkerGroupUse : use.Text + " " + MarkerGroupUse
            );
        return GroundMaskUse(
            use,
            isPart,
            selected.GroundMask != null,
            (isPart ? group?.Bridge : selected.Bridge) == BridgeKind.Road
        ).Text;
    }

    internal static string UseInGame(
        bool part,
        SceneCategory? category,
        string? storage,
        IndustryStorage facts,
        bool standsAlone = false
    ) => UseOf(part, category, storage, facts, standsAlone).Text;

    internal static string UseInGame(
        bool part,
        SceneCategory? category,
        string? storage,
        bool holdsPiles,
        bool standsAlone = false
    ) => UseOf(part, category, storage, holdsPiles, standsAlone).Text;

    static InGameUse UseOf(
        bool part,
        SceneCategory? category,
        string? storage,
        IndustryStorage facts,
        bool standsAlone
    ) =>
        facts.ShowsLogPond
            ? new InGameUse(
                "The log pond displays "
                    + (storage ?? "industry storage")
                    + ". Moving or disabling this object does not change industry storage."
            )
            : UseOf(part, category, facts.Link != null ? storage : null, facts.Piles > 0, standsAlone);

    static InGameUse UseOf(bool part, SceneCategory? category, string? storage, bool holdsPiles, bool standsAlone)
    {
        if (storage != null)
            return new InGameUse("Displays " + storage + ". Moving or disabling it does not change industry storage.");
        if (!part && !standsAlone && category == SceneCategory.GradeCrossing)
            return new InGameUse(CrossbuckUse);
        if (
            category != SceneCategory.IndustryProps
            && category != SceneCategory.LoadingDocks
            && category != SceneCategory.StorageDisplay
        )
            return InGameUse.Of(
                standsAlone ? DecorativeUse.Object
                : part ? DecorativeUse.Part
                : DecorativeUse.Group
            );
        return new InGameUse(
            "Decorative industry object. Moving or disabling it does not affect loading or unloading."
                + (holdsPiles ? " The storage piles move with it and disappear when you disable it." : "")
        );
    }

    internal static string ConstructionUse(IEnumerable<ObservedReference> segments, bool stale) =>
        "The game shows or hides parts of this bridge, such as its steel and abutments, based on the construction state of "
        + DisplayText.List(
            segments.Select(s =>
                ReferenceReadout.Id(ReferenceKind.Segment, s.Id, ReferenceReadout.Current(s.Status, stale))
            )
        )
        + ".";

    internal static InGameUse GroundMaskUse(InGameUse use, bool part, bool hasMask, bool roadBridge = false)
    {
        if (roadBridge && !part && use.Decorative == DecorativeUse.Group)
            return new InGameUse(hasMask ? RoadBridgeDecorative + " " + GroundMaskHolderUse : RoadBridgeDecorative);
        if (!hasMask)
            return use;
        return new InGameUse(
            use.Decorative != DecorativeUse.None ? GroundMaskHolderUse : use.Text + " " + GroundMaskHolderUse
        );
    }

    internal static string LakeSurfaceDependency(bool batched) =>
        batched
            ? "This lake surface is fixed in the scene. Edit its lake masks in the Map Editor."
            : "Lake surface moves with this object. Edit native lake masks in the Map Editor.";

    internal static string StorageName(string? industry, string? load, string? industryComponentId, string? loadId) =>
        industry != null && load != null && !String.IsNullOrWhiteSpace(industry) && !String.IsNullOrWhiteSpace(load)
            ? "the " + LowerFirst(load) + " in storage at " + industry
            : "load " + loadId + " in storage at industry component " + industryComponentId;

    static string LowerFirst(string word) =>
        word.Length > 1 && Char.IsUpper(word[1]) ? word : Char.ToLowerInvariant(word[0]) + word.Substring(1);

    internal const string PartFamily = "Part";
    internal const string GroupFamily = "Group";
    internal const string CrossbuckFamily = "Crossbuck";
    internal const string StandaloneFamily = "Scene object";
    internal const string SelectGroupTip = "Inspect this part's group of scene objects.";

    internal sealed class Badge
    {
        internal Badge(string text, StatusTone tone)
        {
            Text = text;
            Tone = tone;
        }

        internal string Text { get; }
        internal StatusTone Tone { get; }

        internal static readonly Badge Changed = new("* CHANGED", StatusTone.Warning),
            Added = new("+ ADDED", StatusTone.Good),
            Refused = new("× REFUSED", StatusTone.Bad),
            NotApplied = new("× NOT APPLIED", StatusTone.Bad);
    }

    internal static string? ShownFamily(SceneObservation? entry, bool standsAlone = false) =>
        entry?.FamilyId switch
        {
            null => null,
            FamilyId.ChildObject => standsAlone ? StandaloneFamily : PartFamily,
            FamilyId.SceneObject => entry.Crossbuck ? CrossbuckFamily : GroupFamily,
            _ => entry.Family,
        };

    internal static bool TrackSide(ComplexKind kind, SceneCategory? category, BridgeKind bridge) =>
        kind == ComplexKind.GradeCrossingSetup
        || kind == ComplexKind.RailBridgeConstruction
        || (
            kind == ComplexKind.SceneObject
            && (
                category == SceneCategory.GradeCrossing
                || category == SceneCategory.Stations
                || (category == SceneCategory.Bridge && bridge == BridgeKind.Rail)
            )
        );

    internal static string GroupLine(bool trackSide) =>
        "Group of scene objects" + (trackSide ? ", not a track group" : "");

    internal static string GroupMarkerText(string? name, bool trackSide, bool unfolded) =>
        (String.IsNullOrEmpty(name) ? "" : name + "\n")
        + GroupLine(trackSide)
        + (unfolded ? "" : "\nDouble-click to show its parts, then select one.");

    internal static string InspectionOnlyLine(string? reason) => "Inspection only: " + EditReasons.Sentence(reason);

    internal static string RowMarkers(bool problem, bool changed, bool added, FailureKind? failure = null) =>
        (problem ? "!" : "")
        + (
            failure != null ? "×"
            : ShowsChanged(changed, added) ? "*"
            : ""
        )
        + (added ? "+" : "");

    static bool ShowsChanged(bool changed, bool added) => changed && !added;

    internal static FailureKind? ShownFailure(bool changed, FailureKind? failure) => changed ? failure : null;

    internal static string FailureTooltipLine(FailureKind failure) =>
        "This mod's modification to the object was "
        + (failure == FailureKind.Refused ? "refused" : "not applied")
        + ". The Changes tab gives the reason.";

    internal static IReadOnlyList<Badge> Badges(bool changed, bool added, FailureKind? failure = null)
    {
        var badges = new List<Badge>();
        if (failure != null)
            badges.Add(failure == FailureKind.Refused ? Badge.Refused : Badge.NotApplied);
        else if (ShowsChanged(changed, added))
            badges.Add(Badge.Changed);
        if (added)
            badges.Add(Badge.Added);
        return badges;
    }

    internal static List<T> StateParts<T>(
        T? family,
        T? inactive,
        IEnumerable<T>? badges,
        T? inspectionOnly,
        T? problems
    )
        where T : class
    {
        var parts = new List<T>(badges ?? Enumerable.Empty<T>());
        foreach (var part in new[] { problems, family, inactive, inspectionOnly })
            if (part != null)
                parts.Add(part);
        return parts;
    }
}
