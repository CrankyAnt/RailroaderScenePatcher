// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class ModObjectChanges
{
    static readonly string[] DefinitionMembers =
    {
        "target",
        ModObjects.SourceMember,
        ModObjects.DestinationControllerMember,
        ModObjects.PartMarkerIdsMember,
        ModObjects.PartTrackLocationsMember,
        ModObjects.WhistleSignMarkerIdsMember,
    };

    readonly PatchEngine engine;
    readonly string scenePatchFileKey;
    readonly JObject before;
    readonly JObject after;
    readonly HashSet<object> standing;
    readonly List<ModObject> leaving = new List<ModObject>();
    readonly List<ModObject> removed = new List<ModObject>();
    readonly List<ModObject> kept = new List<ModObject>();
    readonly HashSet<string> required = new HashSet<string>(StringComparer.Ordinal);
    readonly Dictionary<string, string> refusals = new Dictionary<string, string>(StringComparer.Ordinal);
    readonly List<(object Standing, string? Name)> renamed = new List<(object, string?)>();

    sealed class ModObject(string key, TargetIdentity identity, JObject standsAs, bool wasRefused)
    {
        internal string Key { get; } = key;
        internal TargetIdentity Identity { get; } = identity;
        internal JObject StandsAs { get; } = standsAs;
        internal bool WasRefused { get; } = wasRefused;
    }

    internal ModObjectChanges(
        PatchEngine engine,
        string scenePatchFileKey,
        JObject before,
        JObject after,
        bool refusesRelationships
    )
    {
        this.engine = engine;
        this.scenePatchFileKey = scenePatchFileKey;
        this.before = before;
        this.after = after;
        standing = new HashSet<object>(engine.StandingModObjects(scenePatchFileKey), ByIdentity.Instance);
        var others = new Lazy<Dictionary<string, string>>(() =>
            engine
                .OtherMarkerIdClaims(scenePatchFileKey)
                .ToDictionary(c => c.Key, c => MarkerIdClaims.OtherFile(c.Key, c.Value), StringComparer.Ordinal)
        );
        foreach (var key in InDependencyOrder(before))
        {
            if (
                engine.StandingModObject(scenePatchFileKey, key) is not { } built
                || engine.BuiltAs(built) is not { } identity
            )
                continue;
            var refusedOver = engine.StandsAs(built);
            var standsAs = refusedOver ?? before;
            var modObject = new ModObject(key, identity, standsAs, refusedOver != null);
            if (standsAs[key] is not JObject entry)
                continue;
            if (after[key] is not JObject next || next[ModObjects.SourceMember] == null || Holds(leaving, identity))
            {
                leaving.Add(modObject);
                continue;
            }
            var same = SameDefinition(entry, next);
            var refusal = engine.RefusedBeforehand(after, key, scenePatchFileKey, others.Value);
            if (refusal == null && same && refusesRelationships)
                refusal = RelationshipRefusal(key, next, built);
            if (refusal != null)
            {
                kept.Add(modObject);
                refusals[key] = refusal;
                continue;
            }
            required.Add(key);
            if (
                refusedOver != null
                || !same
                || Dependencies(entry).Any(prerequisite => leaving.Any(item => item.Key == prerequisite))
            )
                leaving.Add(modObject);
        }
    }

    internal bool Removes => leaving.Count != 0;
    internal bool Any => leaving.Count != 0 || renamed.Count != 0 || Added().Any();

    internal bool Leaves(TargetIdentity target) => Holds(leaving, target);

    internal bool Removed(TargetIdentity target) => Holds(removed, target);

    internal bool Keeps(TargetIdentity target) => Holds(kept, target);

    static bool Holds(List<ModObject> modObjects, TargetIdentity target)
    {
        var path = ModObjects.Canonical(target.Path);
        return modObjects.Any(item =>
        {
            var root = ModObjects.Canonical(item.Identity.Path);
            return item.Identity.Scene == target.Scene
                && (path == root || path.StartsWith(root + "/", StringComparison.Ordinal));
        });
    }

    string? RelationshipRefusal(string key, JObject entry, object built)
    {
        try
        {
            engine.CheckRelationships(
                built,
                engine.Evaluate(PatchEngine.Parse(entry, scenePatchFileKey, key).State.LeavingActivity())
            );
            return null;
        }
        catch (InvalidOperationException e)
        {
            return ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "");
        }
    }

    internal IEnumerable<(string Key, object Built)> Added()
    {
        foreach (var key in InDependencyOrder(after))
            if (engine.StandingModObject(scenePatchFileKey, key) is { } built && !standing.Contains(built))
                yield return (key, built);
    }

    internal void RequireStanding(Func<string, string?> failure)
    {
        foreach (var key in required)
            if (failure(key) is { } reason)
                throw new InvalidOperationException(PatchImportCoordinator.CannotApply(key, reason));
    }

    internal void Confirm()
    {
        foreach (var item in kept)
            if (engine.StandingModObject(scenePatchFileKey, item.Key) is { } built)
                engine.SetStandsAs(built, (JObject)item.StandsAs.DeepClone());
    }

    static bool SameDefinition(JObject a, JObject? b) =>
        b != null && DefinitionMembers.All(member => PreservingJson.SameValue(a[member], b[member]));

    static IEnumerable<string> Dependencies(JObject entry) =>
        (entry["dependsOn"] as JArray)?.Where(d => d.Type == JTokenType.String).Select(d => (string?)d).OfType<string>()
        ?? Enumerable.Empty<string>();

    internal static List<string> InDependencyOrder(JObject modifications)
    {
        var entries = PatchEngine.Entries(modifications);
        var order = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string key)
        {
            if (!entries.TryGetValue(key, out var entry) || !seen.Add(key))
                return;
            foreach (var prerequisite in Dependencies(entry))
                Visit(prerequisite);
            order.Add(key);
        }
        foreach (var key in entries.Keys)
            Visit(key);
        return order;
    }

    static string? TeleportName(JObject? entry) =>
        entry?[ModObjects.TeleportNameMember] is { Type: JTokenType.String } name ? (string?)name : null;

    internal void RemoveLeaving()
    {
        foreach (var item in Enumerable.Reverse(leaving))
        {
            if (engine.StandingModObject(scenePatchFileKey, item.Key) is not { } built)
                continue;
            try
            {
                engine.RemoveModObject(scenePatchFileKey, item.Key, built);
            }
            finally
            {
                if (engine.StandingModObject(scenePatchFileKey, item.Key) == null)
                    removed.Add(item);
            }
        }
    }

    internal void Rename()
    {
        foreach (var key in InDependencyOrder(after))
        {
            var was = TeleportName(before[key] as JObject);
            var now = TeleportName(after[key] as JObject);
            if (
                was == now
                || !required.Contains(key)
                || leaving.Any(item => item.Key == key)
                || engine.StandingModObject(scenePatchFileKey, key) is not { } built
            )
                continue;
            renamed.Add((built, was));
            engine.Name(built, now);
        }
    }

    internal Dictionary<string, string> Build(ICollection<string> keys, Action<PatchEngine.Modification, object> apply)
    {
        var refused = new Dictionary<string, string>(refusals, StringComparer.Ordinal);
        foreach (var key in InDependencyOrder(after))
        {
            if (
                after[key] is not JObject entry
                || entry[ModObjects.SourceMember] == null
                || !(keys.Contains(key) || leaving.Any(item => item.Key == key))
                || engine.StandingModObject(scenePatchFileKey, key) != null
            )
                continue;
            if (engine.NotBuiltReason(after, key, scenePatchFileKey) is { } reason)
            {
                refused[key] = reason;
                continue;
            }
            PatchEngine.Modification parsed;
            object built;
            try
            {
                (parsed, built) = Build(key, entry);
            }
            catch (InvalidOperationException e) when (e is not AttemptFailure)
            {
                refused[key] = ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "");
                continue;
            }
            CheckStanding(parsed, built);
            apply(parsed, built);
        }
        RequireStanding(key => refused.TryGetValue(key, out var reason) ? reason : null);
        return refused;
    }

    void CheckStanding(PatchEngine.Modification parsed, object built)
    {
        if (!ReferenceEquals(engine.ResolveUnique(parsed.Identity), built))
            throw new InvalidOperationException(ModObjects.Taken);
    }

    void Rebuild(ModObject item)
    {
        var (parsed, built) = Build(item.Key, PatchEngine.Entries(item.StandsAs)[item.Key]);
        CheckStanding(parsed, built);
        Reapply(built, item.StandsAs);
        if (item.WasRefused)
            engine.SetStandsAs(built, item.StandsAs);
    }

    (PatchEngine.Modification Parsed, object Built) Build(string key, JObject entry)
    {
        var parsed = PatchEngine.Parse(entry, scenePatchFileKey, key);
        return (
            parsed,
            engine.Build(
                parsed,
                parsed.Source ?? throw new InvalidOperationException(ModObjects.TargetShape),
                scenePatchFileKey
            )
        );
    }

    internal void RemoveAdded(Exception failure, List<string> left)
    {
        foreach (var (key, built) in Added().Reverse().ToArray())
            if (engine.CleanupFailedModObject(scenePatchFileKey, key, built, failure) is { } incomplete)
                left.AddRange(incomplete.Remaining);
        foreach (var (built, name) in Enumerable.Reverse(renamed))
            try
            {
                engine.Name(built, name);
            }
            catch (Exception e)
            {
                left.Add("The mod object may still have its new teleport name. " + PatcherLog.Reason(e));
            }
    }

    internal void RebuildRemoved(List<string> left)
    {
        var rebuilt = leaving.Where(item => removed.Contains(item)).ToArray();
        foreach (var item in rebuilt)
            Restoring(item.Key, () => Rebuild(item), left);
        foreach (var document in rebuilt.Select(item => item.StandsAs).Distinct(ByIdentity.Instance).Cast<JObject>())
        {
            var holders = rebuilt.Where(item => ReferenceEquals(item.StandsAs, document)).ToList();
            foreach (var entry in PatchEngine.Entries(document))
                if (
                    entry.Value[ModObjects.SourceMember] == null
                    && ParsedTarget(entry.Value) is { } target
                    && Holds(holders, target)
                )
                    Restoring(entry.Key, () => Reapply(engine.ResolveUnique(target), document), left);
        }
    }

    static TargetIdentity? ParsedTarget(JObject entry)
    {
        try
        {
            return PatchEngine.ParseTarget(entry["target"] as JObject);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    static void Restoring(string key, Action restore, List<string> left)
    {
        try
        {
            restore();
        }
        catch (Exception e)
        {
            PatcherLog.Unexpected("rebuilding mod object " + key, e);
            left.Add("The patcher couldn't restore modification " + key + ". " + PatcherLog.Reason(e));
        }
    }

    void Reapply(object target, JObject document)
    {
        engine.Scene.Preflight(target);
        engine.Underlying(target);
        var desired = engine.Desired(document, target, scenePatchFileKey);
        if (!ObjectState.Same(engine.Scene.Read(target), desired))
            PatchEditingSession.ApplyAndVerify(engine, target, desired);
    }
}
