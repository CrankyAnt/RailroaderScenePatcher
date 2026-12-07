// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The edits to a marker's replacement ID, with the checks and the ID generation the window offers before an edit.
    internal sealed class MarkerIdEdits {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;
        // The last ID Generate filled in for each marker, so an applied edit can tell a replaced ID prefix from a typed ID.
        readonly ConditionalWeakTable<object, string> generatedIds = new ConditionalWeakTable<object, string>();

        internal MarkerIdEdits(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        // A null ID clears the replacement ID. An applied ID teaches the ID prefix, which the outcome's notice reports.
        internal Outcome Set(TargetIdentity target, string id, InspectedTarget inspected) {
            if (id == null) return Change(target, null, inspected);
            var marker = TryResolve(target);
            var generated = marker != null && generatedIds.TryGetValue(marker, out var drawn) ? drawn : Current(target);
            var outcome = Change(target, id, inspected);
            if (!outcome.Applied) return outcome;
            if (marker != null) generatedIds.Remove(marker);
            outcome.Notice = IdPrefix.Learn(generated, id);
            return outcome;
        }

        Outcome Change(TargetIdentity target, string id, InspectedTarget inspected) {
            var name = id == null ? "Clear marker ID" : "Set marker ID";
            JObject Next(JObject existing) => WithId(target, existing, id);
            return session.Steps.Change(name, target, inspected, Next, null, "marker-id-", replacementId: id);
        }

        JObject WithId(TargetIdentity target, JObject existing, string id) {
            if (existing != null) ModificationParser.Parse(existing);
            // A marker of a mod object must keep a replacement ID.
            var modObject = existing?[ModObjects.SourceMember] != null;
            if (modObject && id == null) throw new InvalidOperationException(ModObjects.KeepsMarkerId);
            // Setting the ID the marker has without this mod clears the replacement, with the same refusals.
            var clearing = !modObject && (id == null || SetsUnderlyingId(target, existing, id));
            if (clearing) return WithoutId(target, existing);
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) throw new InvalidPatchDefinitionException(problem);
            var value = ModificationJson.Copy(target, existing);
            value[ReplacementMarkerIds.Member] = id;
            ModificationJson.EnsureDependsOn(value);
            return value;
        }

        bool SetsUnderlyingId(TargetIdentity target, JObject existing, string id) {
            if (existing?[ReplacementMarkerIds.Member] == null) return false;
            return id == engine.Underlying(engine.ResolveUnique(target))?.MarkerId;
        }

        JObject WithoutId(TargetIdentity target, JObject existing) {
            if (existing?[ReplacementMarkerIds.Member] == null) {
                throw new InvalidOperationException("This mod doesn't set a replacement ID for this marker.");
            }
            var rest = (JObject)existing.DeepClone();
            rest.Remove(ReplacementMarkerIds.Member);
            // A modification that goes altogether gets its dependents checked when it is removed.
            if (ModificationJson.IsEmpty(rest)) return null;
            var dependents = session.Dependencies.Dependents(ScenePatchFile.Key(existing));
            if (dependents.Count != 0) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.DependentRefusal(dependents));
            RequireFreeUnderlyingId(target, rest);
            return rest;
        }

        // A marker whose registration the remaining settings still change can't go back to an ID that another marker uses.
        void RequireFreeUnderlyingId(TargetIdentity target, JObject rest) {
            var state = ModificationParser.Parse(rest).State;
            var changesRegistration = state.Active.HasValue
                || state.Marker != null
                || state.Starter?.Track != null
                || state.Placement?.Following != null;
            if (!changesRegistration) return;
            var resolved = engine.ResolveUnique(target);
            var underlying = engine.Underlying(resolved)?.MarkerId;
            if (underlying == null || !scene.SupportsMarkerId) return;
            var user = scene.MarkerIdUsers(resolved, underlying).FirstOrDefault();
            if (user != null) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.ClearRefusal(underlying, user));
        }

        // The ID the marker has now; null when it can't be read.
        internal string Current(TargetIdentity target) {
            try {
                return scene.Read(engine.ResolveUnique(target))?.MarkerId;
            } catch (Exception) {
                return null;
            }
        }

        // The ID the marker has without this mod; null when it can't be read.
        internal string Underlying(TargetIdentity target) {
            try {
                return engine.Underlying(engine.ResolveUnique(target))?.MarkerId;
            } catch (Exception) {
                return null;
            }
        }

        // The underlying ID when the marker now has another ID and the underlying one still has a user that isn't a
        // foreign owner; null otherwise.
        internal string Repaired(TargetIdentity target) {
            var underlying = Underlying(target);
            var current = Current(target);
            if (underlying == null || current == null || underlying == current) return null;
            var stillUsed = Users(target, underlying).Any(name => name != ReplacementMarkerIds.ForeignOwner);
            return stillUsed ? underlying : null;
        }

        internal IReadOnlyList<string> Users(TargetIdentity target, string id) {
            try {
                if (!scene.SupportsMarkerId || id == null) return Array.Empty<string>();
                return scene.MarkerIdUsers(engine.ResolveUnique(target), id);
            } catch (Exception) {
                return Array.Empty<string>();
            }
        }

        // Why the marker can't take the ID, without changing anything; null when it can. The ID the marker has
        // without this mod always passes, because setting it clears the replacement.
        internal string Refusal(TargetIdentity target, string id) {
            if (!scene.SupportsMarkerId) return ReplacementMarkerIds.Problem(id) ?? ReplacementMarkerIds.NotSupported;
            try {
                var resolved = engine.ResolveUnique(target);
                if (id == engine.Underlying(resolved)?.MarkerId) return null;
                var existing = session.Document == null ? null : session.Entries.Own(resolved).FirstOrDefault();
                var file = session.Entries.MarkerIds(existing);
                var otherMods = engine.OtherMarkerIdClaims(session.ScenePatchFileKey);
                return MarkerIdClaims.Refusal(id, file, otherMods)
                    ?? ReplacementMarkerIds.CheckUse(scene, resolved, id);
            } catch (Exception e) {
                return PatcherLog.Reason(e, useBaseException: true);
            }
        }

        // A generated ID that the marker can take; null with a reason when none turns up.
        internal string Generate(TargetIdentity target, Func<int, int> next, out string reason) {
            if (!scene.SupportsMarkerId) {
                reason = ReplacementMarkerIds.NotSupported;
                return null;
            }
            object resolved;
            string underlying;
            Dictionary<string, List<PatchSource>> otherMods;
            try {
                resolved = engine.ResolveUnique(target);
                underlying = engine.Underlying(resolved)?.MarkerId;
                otherMods = engine.OtherMarkerIdClaims(session.ScenePatchFileKey);
            } catch (Exception e) {
                reason = PatcherLog.Reason(e);
                return null;
            }
            var file = session.Entries.MarkerIds();
            string RefusalOf(string id) {
                if (id == underlying) return ReplacementMarkerIds.UsedBy(id, id);
                return MarkerIdClaims.Refusal(id, file, otherMods) ?? ReplacementMarkerIds.CheckUse(scene, resolved, id);
            }
            var generated = ReplacementMarkerIds.Generate(next, RefusalOf, out reason);
            if (generated == null) return null;
            generatedIds.Remove(resolved);
            generatedIds.Add(resolved, generated);
            return generated;
        }

        object TryResolve(TargetIdentity target) {
            try {
                return engine.ResolveUnique(target);
            } catch (Exception) {
                return null;
            }
        }
    }
}
