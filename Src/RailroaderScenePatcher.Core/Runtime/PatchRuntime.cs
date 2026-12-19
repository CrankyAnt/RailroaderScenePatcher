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
    public PatchSource(string identifier, string? name, string? version, string? author = null, string? website = null)
    {
        Identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
        Name = name;
        Version = version;
        Author = author;
        Website = website;
    }

    public string Identifier { get; }
    public string? Name { get; }
    public string? Version { get; }
    public string? Author { get; }
    public string? Website { get; }
}

public static class ScenePatchFileReport
{
    public static string Line(PatchSource mod, string? message, string patcherVersion, bool toMaintainer)
    {
        var reason = PatcherLog.WithoutReportToAuthor((message ?? "").TrimEnd());
        return (mod.Name ?? mod.Identifier)
            + " ["
            + mod.Identifier
            + " "
            + mod.Version
            + "] Data/scene-patches.json: "
            + reason
            + (reason.EndsWith(".", StringComparison.Ordinal) ? "" : ".")
            + " Patcher "
            + patcherVersion
            + "."
            + (
                toMaintainer
                    ? " " + PatcherLog.ReportToAuthor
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
        string? error,
        FailureCause cause,
        string patcherVersion,
        string gameVersion,
        string diagnosticKey,
        bool includesReportingGuidance = false,
        bool wholeFile = false
    )
    {
        DiagnosticKey = diagnosticKey;
        ModIdentifier = mod.Identifier;
        Operation = operation;
        ObjectPath = target?.Path;
        Cause = cause;
        ReportTo =
            cause == FailureCause.NotApplicable ? null
            : cause == FailureCause.InvalidDefinition ? "mod author"
            : "Scene Patcher author";
        error = PatcherLog.WithoutReportToAuthor(error);
        var endOfReason = error?.EndsWith(".", StringComparison.Ordinal) == true ? " " : ". ";
        Message =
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
            + error
            + endOfReason
            + "Patcher "
            + patcherVersion
            + "; game "
            + gameVersion
            + ".";
        var author = String.IsNullOrWhiteSpace(mod.Author) ? null : mod.Author;
        if (cause == FailureCause.InvalidDefinition && includesReportingGuidance)
            return;
        if (cause is FailureCause.Unknown or FailureCause.PatcherFault)
            Message += " " + PatcherLog.ReportToAuthor;
        else
        {
            Message +=
                ReportTo == null
                    ? (author == null ? "" : " Mod author: " + author + ".")
                    : " Report this to the mod author" + (author == null ? "." : ": " + author + ".");
            if (
                Uri.TryCreate(mod.Website, UriKind.Absolute, out var site)
                && (site.Scheme == "https" || site.Scheme == "http")
            )
                Message += " Published website: " + mod.Website + ".";
        }
    }

    public string Source { get; } = "Railroader Scene Patcher";
    public string ModIdentifier { get; }
    public string DiagnosticKey { get; }
    public string Operation { get; }
    public string? ObjectPath { get; }
    public FailureCause Cause { get; }
    public string? ReportTo { get; }
    public string Message { get; private set; }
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
}

public sealed class WarningAttribution
{
    public WarningAttribution(CurrentWarning warning, object target, string earlyRouteUnavailable)
    {
        Warning = warning;
        Target = target;
        EarlyRouteUnavailable = earlyRouteUnavailable;
    }

    public CurrentWarning Warning { get; }
    public object Target { get; }
    public string EarlyRouteUnavailable { get; }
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
        if (PatchRuntime.Exact(warnings, original) is not CurrentWarning current)
            return;
        warnings.Remove(current);
        restored.Remove(target);
    }
}

public sealed class PatchRuntime
{
    sealed class Contribution(string key, TargetIdentity target)
    {
        internal readonly string Key = key;
        internal readonly TargetIdentity Target = target;
        internal readonly List<LoadedMod> Mods = new();
    }

    readonly PatchEngine engine;
    readonly IPatchDiagnostics diagnostics;
    readonly string patcherVersion,
        gameVersion;
    readonly HashSet<string> reported = new(StringComparer.Ordinal),
        reportedMarkerConflicts = new(StringComparer.Ordinal),
        noticed = new(StringComparer.Ordinal);
    readonly Dictionary<string, Outcome> latest = new(StringComparer.Ordinal);
    readonly Dictionary<object, Contribution> contributions = new(ByIdentity.Instance);
    Dictionary<(string Scene, string Path), List<LoadedMod>>? earlyMarkerFiles;
    (LoadedMod Mod, string Scene, string Path)[]? earlyTargets;
    Dictionary<string, string>? earlyMarkerConflicts;

    public PatchRuntime(PatchEngine engine, IPatchDiagnostics diagnostics, string patcherVersion, string gameVersion)
    {
        this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this.diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        this.patcherVersion = patcherVersion;
        this.gameVersion = gameVersion;
    }

    static string Key(PatchSource source, string operation) =>
        source.Identifier.Length + ":" + source.Identifier + operation;

    Dictionary<string, string> ConflictMap(IEnumerable<LoadedMod> mods, bool logOnce)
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
            if (!logOnce)
                continue;
            var signature =
                claim.Key
                + "\n"
                + String.Join(
                    "\n",
                    claim.Value.Select(source => source.Identifier).OrderBy(id => id, StringComparer.Ordinal)
                );
            if (reportedMarkerConflicts.Add(signature))
                PatcherLog.Warning(message + " Report this to the author of each listed mod.");
        }
        return conflicts;
    }

    public IReadOnlyList<LoadedScenePatchFile> ApplyLoaded(IEnumerable<LoadedMod> loadOrder, IOverlapNotices? notices)
    {
        if (loadOrder == null)
            throw new ArgumentNullException(nameof(loadOrder));
        var mods = loadOrder.ToArray();
        var markerConflicts = ConflictMap(mods, logOnce: true);
        var scenePatchFiles = new List<LoadedScenePatchFile>();
        foreach (var mod in mods)
        {
            if (mod == null)
                continue;
            var scenePatchFile = new LoadedScenePatchFile(mod);
            scenePatchFiles.Add(scenePatchFile);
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
            ClearSource(mod.Source);
            scenePatchFile.Result =
                mod.EditTarget && markerConflicts.Count == 0
                    ? engine.Apply(mod.Json, mod.Source.Identifier)
                    : engine.ApplyLoaded(mod.Json, mod.Source.Identifier, markerConflicts);
            try
            {
                ReportResult(scenePatchFile.Result, mod.Source);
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
                scenePatchFile.PresentationError =
                    "Couldn't show a scene patch failure report: " + PatcherLog.Reason(e);
            }
            try
            {
                ObserveOverlap(mod, scenePatchFile.Result, notices);
            }
            catch (Exception e)
            {
                scenePatchFile.PresentationError =
                    (scenePatchFile.PresentationError == null ? "" : scenePatchFile.PresentationError + "; ")
                    + "Couldn't show an overlap notice: "
                    + PatcherLog.Reason(e);
            }
        }
        return scenePatchFiles;
    }

    void ObserveOverlap(LoadedMod mod, ScenePatchFileResult result, IOverlapNotices? notices)
    {
        Exception? fault = null;
        foreach (var outcome in result.Outcomes.Values)
        {
            if (outcome.ResolvedTarget is not { } resolved || outcome.Target is not { } target)
                continue;
            if (!contributions.TryGetValue(resolved, out var contribution))
                contributions.Add(resolved, contribution = new Contribution("overlap/" + contributions.Count, target));
            if (contribution.Mods.Any(p => p.Source.Identifier == mod.Source.Identifier))
                continue;
            contribution.Mods.Add(mod);
            if (contribution.Mods.Count < 2 || notices == null)
                continue;
            var signature =
                contribution.Key + "/" + String.Join("\n", contribution.Mods.Select(p => p.Source.Identifier));
            if (noticed.Contains(signature))
                continue;
            try
            {
                notices.Notice(new OverlapNotice(contribution.Key, contribution.Target, contribution.Mods.ToArray()));
                noticed.Add(signature);
            }
            catch (Exception e)
            {
                fault ??= e;
            }
        }
        if (fault != null)
            throw fault;
    }

    public ScenePatchFileResult BeforeNewGameStart(string json, PatchSource source)
    {
        var result = engine.BeforeNewGameStart(json, source.Identifier);
        if (result.Error != null)
            ClearSource(source);
        ReportResult(result, source);
        return result;
    }

    public ScenePatchFileResult? BeforeNativeCheck(
        Func<IReadOnlyList<LoadedMod>> discover,
        TargetIdentity target,
        object? nativeTarget
    )
    {
        if (earlyMarkerFiles == null || earlyTargets == null)
        {
            var mods = discover();
            var targets = new List<(LoadedMod Mod, string Scene, string Path)>();
            foreach (var mod in mods)
            {
                if (mod == null || !mod.Applicable)
                    continue;
                if (
                    ScenePatchFile.Load(mod.Json) is not ScenePatchFile file
                    || SceneTargetMapCheck.Check(engine.Scene, file.MapId).Status != SceneTargetMapStatus.Valid
                )
                    continue;
                foreach (var entry in file.Modifications.Properties())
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
            earlyMarkerConflicts = ConflictMap(engine.AdditionalMarkerClaimSources?.Invoke() ?? mods, logOnce: false);
            earlyTargets = targets.ToArray();
            earlyMarkerFiles = targets
                .GroupBy(item => (item.Scene, item.Path))
                .ToDictionary(group => group.Key, group => group.Select(item => item.Mod).Distinct().ToList());
        }
        if (!earlyMarkerFiles.TryGetValue((target.Scene, ModObjects.Canonical(target.Path)), out var candidates))
            return null;
        foreach (var mod in candidates)
        {
            if (!mod.Applicable)
                continue;
            var result = engine.BeforeNativeCheck(
                mod.Json,
                mod.Source.Identifier,
                target,
                nativeTarget,
                earlyMarkerConflicts,
                earlyTargets.Where(item => !ReferenceEquals(item.Mod, mod)).Select(item => (item.Scene, item.Path))
            );
            ReportResult(result, mod.Source);
            if (result.Outcomes.Count > 0 || result.EarlyRouteUnavailable != null)
                return result;
        }
        return null;
    }

    void ClearSource(PatchSource source)
    {
        foreach (var key in latest.Keys.Where(k => k.StartsWith(Key(source, ""), StringComparison.Ordinal)).ToArray())
            latest.Remove(key);
    }

    void ReportResult(ScenePatchFileResult result, PatchSource source)
    {
        foreach (var item in result.Outcomes)
            latest[Key(source, item.Key)] = item.Value;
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
            Deliver(() => Report(source, "document", null, result.Error, FailureCause.Unknown, scenePatchFile: true));
        foreach (var item in result.Outcomes)
            if (!item.Value.Applied && !item.Value.MapEditorOnly && !item.Value.GroupedMarkerIdConflict)
                Deliver(() =>
                    Report(
                        source,
                        item.Key,
                        item.Value.Target,
                        WithRemaining(item.Value),
                        item.Value.Cause,
                        includesReportingGuidance: item.Value.IncludesReportingGuidance
                    )
                );
        if (fault != null)
            throw fault;
    }

    public bool Reconcile(
        PatchSource source,
        string operation,
        WarningAttribution? attribution,
        ICurrentWarnings warnings,
        Func<bool> verifyRepair
    )
    {
        if (
            attribution?.Warning == null
            || attribution.Target == null
            || String.IsNullOrWhiteSpace(attribution.EarlyRouteUnavailable)
            || !latest.TryGetValue(Key(source, operation), out var outcome)
            || !outcome.Applied
            || !ReferenceEquals(outcome.ResolvedTarget, attribution.Target)
        )
            return false;
        if (Exact(warnings, attribution.Warning) == null)
            return false;
        try
        {
            if (!verifyRepair())
                return false;
        }
        catch
        {
            return false;
        }
        if (!latest.TryGetValue(Key(source, operation), out var current) || !ReferenceEquals(outcome, current))
            return false;
        if (Exact(warnings, attribution.Warning) is not CurrentWarning row)
            return false;
        warnings.Remove(row);
        return true;
    }

    internal static CurrentWarning? Exact(ICurrentWarnings warnings, CurrentWarning original)
    {
        var matches = warnings.Current.Where(r => r.Source == original.Source && r.Key == original.Key).ToArray();
        if (matches.Length != 1)
            return null;
        var row = matches[0];
        return
            ReferenceEquals(row.Token, original.Token)
            && row.Originator == original.Originator
            && row.Description == original.Description
            ? row
            : null;
    }

    static string? WithRemaining(Outcome outcome) =>
        outcome.Remaining.Count == 0
        || outcome.Failure != FailureKind.IncompleteCleanup
        || outcome.Error is not { } error
            ? outcome.Error
            : error.TrimEnd('.') + ". Remaining state: " + String.Join("; ", outcome.Remaining);

    void Report(
        PatchSource source,
        string operation,
        TargetIdentity? target,
        string? error,
        FailureCause cause,
        bool scenePatchFile = false,
        bool includesReportingGuidance = false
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
                includesReportingGuidance,
                wholeFile: scenePatchFile
            )
        );
        reported.Add(key);
    }
}
