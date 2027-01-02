// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime;

public enum FailureCause
{
    Unknown,
    InvalidDefinition,
    PatcherFault,
    NotApplicable,
}

public sealed class PatchSource
{
    internal const string UnderlyingFailure =
        "This happened in the native map editor, where this mod's scripts and map patches don't run.";

    public PatchSource(
        string identifier,
        string? name,
        string? version,
        string? author = null,
        string? website = null,
        bool underlying = false
    )
    {
        Identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
        Name = name;
        Version = version;
        Author = author;
        Website = website;
        Underlying = underlying;
    }

    public string Identifier { get; }
    public string? Name { get; }
    public string DisplayName => String.IsNullOrWhiteSpace(Name) ? Identifier : Name ?? Identifier;
    public string? Version { get; }
    public string? Author { get; }
    public string? Website { get; }
    public bool Underlying { get; }

    internal string PublishedWebsite =>
        Uri.TryCreate(Website, UriKind.Absolute, out var site) && (site.Scheme == "https" || site.Scheme == "http")
            ? " Published website: " + Website + "."
            : "";
}

public static class ScenePatchFileReport
{
    public static ReportableText Line(
        PatchSource mod,
        ReportableText message,
        string patcherVersion,
        ReportTo reportTo = ReportTo.Nobody
    )
    {
        var reason = message.Embedded.TrimEnd();
        var line =
            (mod.Name ?? mod.Identifier)
            + " ["
            + mod.Identifier
            + " "
            + mod.Version
            + "] Data/scene-patches.json: "
            + reason
            + (reason.EndsWith(".", StringComparison.Ordinal) ? "" : ".")
            + " Patcher "
            + patcherVersion
            + ".";
        if (reportTo != ReportTo.Nobody)
            return new ReportableText(line, reportTo);
        return line
            + (
                mod.Underlying
                    ? " " + PatchSource.UnderlyingFailure
                    : " Mod author: "
                        + (mod.Author ?? "not supplied")
                        + (String.IsNullOrWhiteSpace(mod.Website) ? "" : "; website: " + mod.Website)
            );
    }
}

public sealed class PatchFailure
{
    internal PatchFailure(
        PatchSource mod,
        string operation,
        TargetIdentity? target,
        ReportableText error,
        FailureCause cause,
        string patcherVersion,
        string gameVersion,
        string diagnosticKey,
        bool wholeFile = false
    )
    {
        DiagnosticKey = diagnosticKey;
        ModIdentifier = mod.Identifier;
        Operation = operation;
        ObjectPath = target?.Path;
        Cause = cause;
        var asksModAuthor = cause == FailureCause.InvalidDefinition && error.ReportTo == ReportTo.ModAuthorOtherwise;
        var reason = asksModAuthor && mod.Underlying ? error.Text : error.Embedded;
        var endOfReason = reason.EndsWith(".", StringComparison.Ordinal) ? " " : ". ";
        var text =
            (mod.Name ?? mod.Identifier)
            + " ["
            + mod.Identifier
            + "; version "
            + (mod.Version ?? "not supplied")
            + "]. "
            + (
                wholeFile
                    ? "Scene patch file: Data/scene-patches.json. "
                    : "Data/scene-patches.json. Modification "
                        + operation
                        + ". Object: "
                        + (target == null ? "not resolved" : target.Label)
                        + ". "
            )
            + reason
            + endOfReason
            + "Patcher "
            + patcherVersion
            + "; game "
            + gameVersion
            + ".";
        if (mod.Underlying)
            text += " " + PatchSource.UnderlyingFailure;
        Report = cause switch
        {
            FailureCause.Unknown or FailureCause.PatcherFault => new ReportableText(text, ReportTo.PatcherAuthor),
            _ when mod.Underlying || asksModAuthor => text,
            FailureCause.InvalidDefinition => new ReportableText(text, ReportTo.ModAuthor, mod),
            _ => text
                + (String.IsNullOrWhiteSpace(mod.Author) ? "" : " Mod author: " + mod.Author + ".")
                + mod.PublishedWebsite,
        };
    }

    public string Source { get; } = "Railroader Scene Patcher";
    public string ModIdentifier { get; }
    public string DiagnosticKey { get; }
    public string Operation { get; }
    public string? ObjectPath { get; }
    public FailureCause Cause { get; }
    public ReportableText Report { get; }
    public string Message => Report.Shown;
}

public interface IPatchDiagnostics
{
    void Warning(PatchFailure failure);
}

public sealed class CurrentWarning
{
    public CurrentWarning(object token, string source, string key, string originator, string description)
    {
        Token = token;
        Source = source;
        Key = key;
        Originator = originator;
        Description = description;
    }

    public object Token { get; }
    public string Source { get; }
    public string Key { get; }
    public string Originator { get; }
    public string Description { get; }

    public bool RemoveUnchanged(ICurrentWarnings warnings)
    {
        var matches = warnings.Current.Where(r => r.Source == Source && r.Key == Key).ToArray();
        if (
            matches.Length != 1
            || !ReferenceEquals(matches[0].Token, Token)
            || matches[0].Originator != Originator
            || matches[0].Description != Description
        )
            return false;
        warnings.Remove(matches[0]);
        return true;
    }
}

public interface ICurrentWarnings
{
    IEnumerable<CurrentWarning> Current { get; }
    void Remove(CurrentWarning row);
}

internal sealed class NativeMarkerWarnings
{
    readonly Dictionary<object, CurrentWarning> restored = new();

    internal void Verified(
        object target,
        bool locationValid,
        bool active,
        ICurrentWarnings warnings,
        Func<CurrentWarning?> nativeCheck
    )
    {
        if (!locationValid)
        {
            if (active && nativeCheck() is CurrentWarning row)
                restored[target] = row;
            return;
        }
        if (!restored.TryGetValue(target, out var original))
            return;
        if (original.RemoveUnchanged(warnings))
            restored.Remove(target);
    }
}

public sealed class PatchRuntime
{
    sealed class Contribution(TargetIdentity target)
    {
        internal readonly TargetIdentity Target = target;
        internal readonly List<(LoadedScenePatchFile File, List<string> Keys)> Files = new();
    }

    sealed class EarlyTargetIndex(
        (LoadedMod Mod, string Scene, string Path)[] targets,
        Dictionary<string, string> markerConflicts
    )
    {
        internal readonly (LoadedMod Mod, string Scene, string Path)[] Targets = targets;
        internal readonly Dictionary<string, string> MarkerConflicts = markerConflicts;
        internal readonly Dictionary<(string Scene, string Path), List<LoadedMod>> Files = targets
            .GroupBy(item => (item.Scene, item.Path))
            .ToDictionary(group => group.Key, group => group.Select(item => item.Mod).Distinct().ToList());
    }

    readonly PatchEngine engine;
    readonly IPatchDiagnostics diagnostics;
    readonly string patcherVersion,
        gameVersion;
    readonly HashSet<string> reported = new(StringComparer.Ordinal),
        reportedMarkerConflicts = new(StringComparer.Ordinal),
        noticed = new(StringComparer.Ordinal);
    readonly Dictionary<object, string> overlapKeys = new(ByIdentity.Instance);
    EarlyTargetIndex? earlyTargets;
    LoadedScenePatchFile? editedFile;
    readonly HashSet<object> detached = new(ByIdentity.Instance);

    readonly LinkedObjects linkedObjects = new();
    MilestoneLinks loadedLinks = new();
    ((ScenePatchFile?, int, int) Links, bool EveryPlace)? followedRevision;
    Func<bool>? showsEveryPlace;
    bool milestoneEffectsSuspended;
    readonly HashSet<string> markedMilestones = new(StringComparer.Ordinal);

    public void HideUntilLinked(IObjectVisibility visibility, Func<bool>? showsEveryPlace = null)
    {
        linkedObjects.Visibility ??= visibility;
        this.showsEveryPlace = showsEveryPlace;
    }

    public void UpdateLinkedObjects()
    {
        if (milestoneEffectsSuspended)
            return;
        FollowLinks();
        if (engine.SceneTracks is { HasTrackGraph: true } tracks)
            linkedObjects.Update(tracks, engine.NativeObjects, engine.Milestones);
    }

    internal bool ShowsNow(MilestoneLink link) =>
        engine is not { SceneTracks: { HasTrackGraph: true } tracks, Milestones: { } milestones }
        || link.In(tracks, milestones).Shows;

    public void CompleteMarkedMilestones()
    {
        if (milestoneEffectsSuspended || engine.Milestones is not { } milestones)
            return;
        foreach (var milestone in markedMilestones.ToArray())
            try
            {
                if (
                    milestones.StatusOf(milestone) is not { } status
                    || status is { Progress: MilestoneProgress.NotStarted, PrerequisitesCompleted: false }
                )
                    continue;
                markedMilestones.Remove(milestone);
                if (status.Progress == MilestoneProgress.NotStarted)
                    milestones.Complete(milestone);
            }
            catch (Exception e)
            {
                markedMilestones.Remove(milestone);
                PatcherLog.Warning(
                    "The patcher couldn't complete milestone " + milestone + ", which a mod marks as completed.",
                    ReportTo.PatcherAuthor,
                    e
                );
            }
    }

    public bool AccountsForMissing(string nativeObject) =>
        linkedObjects.AccountsFor(nativeObject, engine.NativeObjects, engine.Milestones);

    void FollowLinks()
    {
        var edited = engine.Edited;
        var revision = (Links: edited?.LinkRevision ?? default, EveryPlace: showsEveryPlace?.Invoke() == true);
        if (followedRevision == revision)
            return;
        followedRevision = revision;
        var links = new MilestoneLinks(loadedLinks);
        foreach (var modification in edited?.Linked() ?? Enumerable.Empty<PatchEngine.Modification>())
            if (modification.State.Link is { } link && engine.ResolveOrNull(modification.Identity) is { } target)
                links.Objects[target] = link;
        if (edited != null && revision.EveryPlace && links.Objects.Count != 0)
            foreach (var identity in edited.AtEveryPlace())
                if (engine.ResolveOrNull(identity) is { } target)
                    links.Objects.Remove(target);
        links.Add(edited?.Entries ?? Array.Empty<SectionEntry>());
        linkedObjects.Follow(links);
    }

    public void SuspendMilestoneEffects() => milestoneEffectsSuspended = true;

    public void ReleaseMilestoneEffects()
    {
        loadedLinks = new MilestoneLinks();
        markedMilestones.Clear();
        followedRevision = null;
        linkedObjects.Follow(loadedLinks);
    }

    public PatchRuntime(PatchEngine engine, IPatchDiagnostics diagnostics, string patcherVersion, string gameVersion)
    {
        this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this.diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        this.patcherVersion = patcherVersion;
        this.gameVersion = gameVersion;
    }

    static string Key(PatchSource source, string operation) =>
        source.Identifier.Length + ":" + source.Identifier + operation;

    Dictionary<string, string> ConflictMap(IEnumerable<LoadedMod> mods, bool logOnce, bool layered = false)
    {
        var conflicts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var claim in MarkerIdClaims
                .Loaded(engine.Scene, mods)
                .Where(claim => claim.Value.Count > 1)
                .OrderBy(claim => claim.Key, StringComparer.Ordinal)
        )
        {
            var message = MarkerIdClaims.Conflict(claim.Key, claim.Value);
            conflicts.Add(claim.Key, message);
            var underlying = claim.Value.Any(source => source.Underlying);
            if (!logOnce || layered && !underlying)
                continue;
            var signature =
                claim.Key
                + "\n"
                + String.Join(
                    "\n",
                    claim.Value.Select(source => source.Identifier).OrderBy(id => id, StringComparer.Ordinal)
                );
            if (reportedMarkerConflicts.Add(signature))
                PatcherLog.Warning(message, underlying ? ReportTo.Nobody : ReportTo.ListedModAuthors);
        }
        return conflicts;
    }

    public IReadOnlyList<LoadedScenePatchFile> ApplyLoaded(
        IEnumerable<LoadedMod> loadOrder,
        IOverlapNotices? notices,
        Func<string, IEnumerable<string>>? requirements = null
    )
    {
        if (loadOrder == null)
            throw new ArgumentNullException(nameof(loadOrder));
        var mods = loadOrder.ToArray();
        var layered = mods.Any(mod => mod?.Source.Underlying == true);
        var markerConflicts = ConflictMap(
            layered ? engine.AdditionalMarkerClaimSources?.Invoke() ?? mods : mods,
            logOnce: true,
            layered
        );
        ReleaseMilestoneEffects();
        engine.ResetUnderlying(mods);
        editedFile = null;
        var scenePatchFiles = new List<LoadedScenePatchFile>();
        foreach (var mod in mods)
        {
            if (mod == null)
                continue;
            var scenePatchFile = new LoadedScenePatchFile(mod);
            scenePatchFiles.Add(scenePatchFile);
            if (mod.EditTarget)
                editedFile = scenePatchFile;
            if (mod.Error != null)
            {
                scenePatchFile.Skipped = mod.Error;
                continue;
            }
            if (!mod.Applicable)
            {
                scenePatchFile.Skipped = "The mod does not declare a dependency on " + LoadedMod.PatcherId;
                continue;
            }
            scenePatchFile.Result =
                mod.EditTarget && (layered || markerConflicts.Count == 0)
                    ? engine.Apply(mod.Json, mod.Source.Identifier)
                    : engine.ApplyLoaded(mod, markerConflicts);
            if (mod.Source.Underlying || engine.EditorTools != null && !mod.EditTarget)
                engine.AddUnderlying(mod.Source, scenePatchFile.Result);
            if (mod.EditTarget)
                engine.UseEdited(
                    new EditedModifications(
                        mod.Source.Identifier,
                        () => scenePatchFile.Result.File,
                        id => scenePatchFile.Result.Outcomes.TryGetValue(id, out var outcome) && outcome.Applied
                    )
                );
            ObserveOffTrack(scenePatchFile.Result);
            if (!mod.EditTarget)
                ObserveLinks(scenePatchFile.Result, mod.Source);
            try
            {
                ReportResult(scenePatchFile.Result, mod.Source);
                foreach (var decided in scenePatchFile.Result.DecidedByLast)
                    ReportLastDecides(scenePatchFile.Result, decided, mod.Source);
                foreach (var entry in scenePatchFile.Result.Entries)
                    if (entry.Decided is { } decided)
                        ReportLastDecides(
                            mod.Source,
                            entry.Key,
                            decided,
                            $"{entry.Section.Subject} {entry.Name} has different milestone links tied to these active mod features: {String.Join(", ", decided.Features)}. Scene Patcher uses the link tied to {decided.Last}, the last active entry in the mod feature list."
                        );
                if (scenePatchFile.Result.NotApplicable != null && !mod.EditTarget)
                    Report(
                        mod.Source,
                        "document",
                        null,
                        scenePatchFile.Result.NotApplicable,
                        FailureCause.NotApplicable,
                        scenePatchFile: true
                    );
            }
            catch (Exception e)
            {
                scenePatchFile.PresentationError = PatcherLog
                    .Cause(e)
                    .After("Couldn't show a scene patch failure report: ");
            }
        }
        milestoneEffectsSuspended = false;
        UpdateLinkedObjects();
        if (notices != null)
            ObserveOverlap(scenePatchFiles, notices, requirements ?? DeclaredBy(mods));
        return scenePatchFiles;
    }

    public void EditorToolsActed(EditorToolsKind kind)
    {
        if (editedFile is not { Result: { Modifications: { } modifications } result } file)
        {
            engine.SettleEditorTools(kind, _ => Array.Empty<PatchEngine.Modification>());
            return;
        }
        var effective = new PatchEngine.EffectiveModifications(
            engine,
            modifications,
            file.Mod.Source.Identifier
        ).ByTarget();
        engine.SettleEditorTools(kind, target =>
            effective[target].Where(own => result.Outcomes.TryGetValue(own.Id, out var o) && o.Applied).ToArray()
        );
    }

    void ObserveOffTrack(ScenePatchFileResult result)
    {
        foreach (var item in result.Outcomes)
        {
            if (!item.Value.Applied || item.Value.ResolvedTarget is not { } target)
                continue;
            if (
                result.Modifications?[item.Key]?["relationships"]?["trackMarker"] is JObject binding
                && binding["detach"] is { Type: JTokenType.Boolean } detach
                && (bool)detach
            )
                detached.Add(target);
        }
    }

    void ObserveLinks(ScenePatchFileResult result, PatchSource source)
    {
        foreach (var item in result.Outcomes)
            if (
                item.Value is { Applied: true, ResolvedTarget: { } target }
                && result.Modifications?[item.Key] is JObject entry
                && MilestoneLink.IsIn(entry)
                && PatchEngine.Parse(entry, source.Identifier, item.Key).State.Link is { } link
            )
                loadedLinks.Objects[target] = link;
        loadedLinks.Add(result.Entries);
        markedMilestones.UnionWith(
            result
                .Entries.Where(entry => entry.Marked && entry.Section == EntrySection.Milestones)
                .Select(entry => entry.Name)
        );
    }

    public bool SettlesOffTrack(object marker) => detached.Contains(marker);

    static IEnumerable<(string Scene, string Path)> PlacesAbove(TargetIdentity marker)
    {
        var path = ModObjects.Canonical(marker.Path);
        yield return (marker.Scene, path);
        for (var end = path.LastIndexOf('/'); end > 0; end = path.LastIndexOf('/', end - 1))
            yield return (marker.Scene, path.Substring(0, end));
    }

    public bool Modifies(Func<IReadOnlyList<LoadedMod>> discover, TargetIdentity marker)
    {
        var files = EarlyTargets(discover).Files;
        return PlacesAbove(marker).Any(files.ContainsKey);
    }

    static Func<string, IEnumerable<string>> DeclaredBy(IEnumerable<LoadedMod> mods)
    {
        var declared = mods.OfType<LoadedMod>().ToLookup(mod => mod.Source.Identifier, StringComparer.Ordinal);
        return id => declared[id].SelectMany(mod => mod.Dependencies);
    }

    static bool Requires(string dependent, string prerequisite, Func<string, IEnumerable<string>> requirements)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { dependent };
        var open = new Queue<string>(seen);
        while (open.Count != 0)
            foreach (var id in requirements(open.Dequeue()))
            {
                if (id == prerequisite)
                    return true;
                if (seen.Add(id))
                    open.Enqueue(id);
            }
        return false;
    }

    void ObserveOverlap(
        IEnumerable<LoadedScenePatchFile> files,
        IOverlapNotices notices,
        Func<string, IEnumerable<string>> requirements
    )
    {
        var contributions = new Dictionary<object, Contribution>(ByIdentity.Instance);
        var order = new List<object>();
        foreach (var file in files)
        foreach (var outcome in file.Result?.Outcomes ?? new Dictionary<string, Outcome>())
        {
            if (
                outcome.Value is not { Applied: true, ResolvedTarget: { } resolved, Target: { } target }
                || ModObjects.Within(target.Path)
            )
                continue;
            if (!contributions.TryGetValue(resolved, out var contribution))
            {
                contributions.Add(resolved, contribution = new Contribution(target));
                order.Add(resolved);
            }
            if (contribution.Files.Count == 0 || contribution.Files.Last().File != file)
                contribution.Files.Add((file, new List<string>()));
            contribution.Files.Last().Keys.Add(outcome.Key);
        }
        foreach (var resolved in order)
        {
            var contribution = contributions[resolved];
            if (contribution.Files.Count < 2)
                continue;
            try
            {
                var overlaps = ModValues.Overlaps(
                    contribution
                        .Files.Select(item =>
                            (item.File.Mod.Source, engine.ModValuesOf(resolved, item.File, item.Keys))
                        )
                        .ToArray(),
                    (dependent, prerequisite) => Requires(dependent, prerequisite, requirements)
                );
                if (overlaps.Count == 0)
                    continue;
                if (!overlapKeys.TryGetValue(resolved, out var key))
                    overlapKeys.Add(resolved, key = "overlap/" + overlapKeys.Count);
                var notice = new OverlapNotice(key, contribution.Target, overlaps);
                if (noticed.Contains(key + "/" + notice.Message))
                    continue;
                notices.Notice(notice);
                noticed.Add(key + "/" + notice.Message);
            }
            catch (Exception e)
            {
                var file = contribution.Files.Last().File;
                file.PresentationError = PatcherLog
                    .Cause(e)
                    .After(
                        (file.PresentationError is { } earlier ? earlier.Shown + "; " : "")
                            + "Couldn't show an overlap notice: "
                    );
            }
        }
    }

    public ScenePatchFileResult BeforeNewGameStart(LoadedMod mod)
    {
        var result = engine.BeforeNewGameStart(mod);
        ReportResult(result, mod.Source);
        return result;
    }

    EarlyTargetIndex EarlyTargets(Func<IReadOnlyList<LoadedMod>> discover)
    {
        if (earlyTargets != null)
            return earlyTargets;
        var mods = discover();
        var targets = new List<(LoadedMod Mod, string Scene, string Path)>();
        foreach (var mod in mods)
        {
            if (mod == null || !mod.Applicable)
                continue;
            if (
                !mod.Reads(out var patches, out _)
                || SceneTargetMapCheck.Check(engine.Scene, patches.File.MapId).Status != SceneTargetMapStatus.Valid
            )
                continue;
            foreach (var entry in patches.Modifications.Properties())
            {
                var identity = (entry.Value as JObject)?["target"] as JObject;
                if (
                    identity?["scene"]?.Type != JTokenType.String
                    || (string?)identity["scene"] is not string scene
                    || identity["path"]?.Type != JTokenType.String
                    || (string?)identity["path"] is not string path
                )
                    continue;
                targets.Add((mod, scene, ModObjects.Canonical(path)));
            }
        }
        return earlyTargets = new EarlyTargetIndex(
            targets.ToArray(),
            ConflictMap(engine.AdditionalMarkerClaimSources?.Invoke() ?? mods, logOnce: false)
        );
    }

    public ScenePatchFileResult? BeforeNativeCheck(
        Func<IReadOnlyList<LoadedMod>> discover,
        TargetIdentity target,
        object? nativeTarget
    )
    {
        var early = EarlyTargets(discover);
        if (!early.Files.TryGetValue((target.Scene, ModObjects.Canonical(target.Path)), out var candidates))
            return null;
        foreach (var mod in candidates)
        {
            if (!mod.Applicable)
                continue;
            var result = engine.BeforeNativeCheck(
                mod,
                target,
                nativeTarget,
                early.MarkerConflicts,
                early.Targets.Where(item => !ReferenceEquals(item.Mod, mod)).Select(item => (item.Scene, item.Path))
            );
            ReportResult(result, mod.Source);
            if (result.Outcomes.Count > 0 || result.EarlyRouteUnavailable != null)
                return result;
        }
        return null;
    }

    void ReportResult(ScenePatchFileResult result, PatchSource source)
    {
        Exception? fault = null;
        void Deliver(Action report)
        {
            try
            {
                report();
            }
            catch (Exception e)
            {
                fault ??= e;
            }
        }
        if (result.Error != null && !result.MapEditorOnly)
            Deliver(() =>
                Report(source, "document", null, result.Problem ?? default, FailureCause.Unknown, scenePatchFile: true)
            );
        foreach (var item in result.Outcomes)
            if (
                !item.Value.Applied
                && !item.Value.MapEditorOnly
                && (!item.Value.GroupedMarkerIdConflict || source.Underlying)
            )
                Deliver(() => Report(source, item.Key, item.Value.Target, WithRemaining(item.Value), item.Value.Cause));
        foreach (var entry in result.Entries)
            if (entry.Error is { } error)
                Deliver(() =>
                    Report(source, entry.Key, null, error, FailureCause.InvalidDefinition, scenePatchFile: true)
                );
        if (fault != null)
            throw fault;
    }

    void ReportLastDecides(ScenePatchFileResult result, LastDecides decided, PatchSource source)
    {
        if (
            !result.Outcomes.TryGetValue(decided.Key, out var outcome)
            || outcome is not { Applied: true, Target: { } target }
        )
            return;
        ReportLastDecides(
            source,
            decided.Key,
            decided,
            $"{decided.Key} ({target.Path}) can have only one position. These active mod features specify different changes: {String.Join(", ", decided.Features)}. Scene Patcher uses the changes tied to {decided.Last}, the last active entry in the mod feature list."
        );
    }

    void ReportLastDecides(PatchSource source, string subject, LastDecides decided, string message)
    {
        if (reported.Add("last/" + Key(source, subject) + "\n" + String.Join("\n", decided.Features)))
            PatcherLog.Warning(
                source.DisplayName + " [" + source.Identifier + "]: " + message,
                source.Underlying ? ReportTo.Nobody : ReportTo.ModAuthor
            );
    }

    static ReportableText WithRemaining(Outcome outcome) =>
        outcome.Remaining.Count == 0
        || outcome.Failure != FailureKind.IncompleteCleanup
        || outcome.Error is not { } error
            ? outcome.Problem ?? default
            : error.TrimEnd('.') + ". Remaining state: " + String.Join("; ", outcome.Remaining);

    void Report(
        PatchSource source,
        string operation,
        TargetIdentity? target,
        ReportableText error,
        FailureCause cause,
        bool scenePatchFile = false
    )
    {
        var key = (scenePatchFile ? "document/" : "operation/") + Key(source, operation);
        if (reported.Contains(key))
            return;
        diagnostics.Warning(
            new PatchFailure(
                source,
                operation,
                target,
                error,
                cause,
                patcherVersion,
                gameVersion,
                key,
                wholeFile: scenePatchFile
            )
        );
        reported.Add(key);
    }
}
