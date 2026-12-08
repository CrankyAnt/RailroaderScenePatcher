// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System;
using Game.Mow;
using Game.State;
using Game;
using HarmonyLib;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    // Defers GameBehaviour.OnEnableWithProperties callbacks during RestoreNotifier.NotifyDidRestore when an active patch
    // modifies their data. Re-registers skipped callbacks via RestoreNotifier.RegisterForRestore after OnWorldLoad (or
    // DeferredRestoreRelay) so they run after apply. Reads RestoreNotifier._state JIT-isolated (ADR 0004).
    internal static class DeferredRestores {
        const string Id = "crankyant.scene-patcher.deferred-restore";
        const BindingFlags DeclaredInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        sealed class Hook {
            internal Type Type;
            internal Func<Component, RestoreTargets, bool> Defer;
            internal MethodInfo Method;
        }
        static readonly Hook[] Hooks = {
            // TrackConstructionScenery.OnEnableWithProperties dereferences segmentIds immediately; stale IDs throw before patches apply.
            new Hook { Type = typeof(TrackConstructionScenery), Defer = DeferConstruction },
        };
        sealed class Skipped {
            internal GameBehaviour Instance;
            internal Hook Hook;
        }
        static readonly bool hasRestoreState = MemberCheck.Field<RestoreNotifier>("_state");
        static readonly bool hasEnablePriority = MemberCheck.Property<GameBehaviour>("EnablePriority", typeof(int));
        static HarmonyScope harmony;
        static readonly List<Skipped> skipped = new List<Skipped>();
        static RestoreTargets targets;
        static object targetsNotifier;
        static object targetsGraph;
        // Non-null when hook installation failed.
        internal static string Error { get; private set; }

        internal static void Install() {
            try {
                MemberCheck.Require(hasRestoreState, typeof(RestoreNotifier), "_state");
                MemberCheck.Require(hasEnablePriority, typeof(GameBehaviour), "EnablePriority");
                harmony = HarmonyHost.Install(Id, patcher => {
                    foreach (var hook in Hooks) PatchHook(patcher, hook);
                });
            } catch (Exception e) {
                harmony = null;
                var reason = PatcherLog.Reason(e, useBaseException: true);
                Error = $"The patcher couldn't prepare to delay the game's object restoration: {reason}";
            }
        }

        static void PatchHook(Harmony patcher, Hook hook) {
            hook.Method = hook.Type.GetMethod("OnEnableWithProperties", DeclaredInstance, null, Type.EmptyTypes, null);
            if (hook.Method == null || hook.Method.ReturnType != typeof(void) || !typeof(GameBehaviour).IsAssignableFrom(hook.Type))
                throw new MissingMethodException($"{hook.Type.FullName}.OnEnableWithProperties");
            patcher.Patch(hook.Method, prefix: new HarmonyMethod(typeof(DeferredRestores), nameof(Before)));
        }

        internal static void Remove() {
            HandBack();
            harmony?.Dispose();
            harmony = null;
        }

        static bool InProgress(RestoreNotifier notifier) => notifier != null && hasRestoreState && RestoreState(notifier) == "InProgress";
        [MethodImpl(MethodImplOptions.NoInlining)] static string RestoreState(RestoreNotifier notifier) => notifier._state.ToString();
        [MethodImpl(MethodImplOptions.NoInlining)] static int EnablePriorityOf(GameBehaviour behaviour) => behaviour.EnablePriority;

        // Prefix contract: return false to defer callback, true to run original (fail-open on errors).
        static bool Before(GameBehaviour __instance) {
            try {
                if (__instance == null) return true;
                var notifier = RestoreNotifier.Shared;
                if (!InProgress(notifier)) return true;
                // Deduplicate repeated enables of the same component while the notifier runs.
                if (skipped.Any(s => ReferenceEquals(s.Instance, __instance))) return false;
                var hook = Hooks.FirstOrDefault(h => h.Type != null && h.Type.IsInstanceOfType(__instance));
                if (hook == null || !hook.Defer(__instance, Targets(notifier))) return true;
                // Arm the relay before skipping so callbacks are never stranded.
                DeferredRestoreRelay.Arm();
                skipped.Add(new Skipped { Instance = __instance, Hook = hook });
                return false;
            } catch { return true; }
        }

        // Cached per RestoreNotifier and Track.Graph instance.
        static RestoreTargets Targets(RestoreNotifier notifier) {
            var graph = Track.Graph.Shared;
            if (targets != null && ReferenceEquals(targetsNotifier, notifier) && ReferenceEquals(targetsGraph, graph)) return targets;
            targetsNotifier = notifier;
            targetsGraph = graph;
            try {
                targets = RestoreTargets.Read(ModScenePatchFiles.Discover(), ModScenePatchFiles.MapIds(), ModScenePatchFiles.MapPatchIds());
            } catch { targets = RestoreTargets.Empty; }
            return targets;
        }

        static bool DeferConstruction(Component controller, RestoreTargets loaded) {
            var go = controller.gameObject;
            if (!go.scene.IsValid()) return false;
            var types = new[] { SceneObjects.ComponentType, ConstructionSceneryScene.ComponentType };
            var settings = loaded.ConstructionSegments(go.scene.name, SceneHierarchy.PathOf(go.transform), types);
            if (settings.Count == 0) return false;
            var graph = Track.Graph.Shared;
            if (graph == null) return false;
            return DeferredRestoreRule.DeferConstruction(
                settings, ConstructionSegmentNative.Segments(controller), id => graph.GetSegment(id) != null);
        }

        // Hand skipped callbacks back once notifier finishes; TrackConstructionScenery.OnDisable skips GameBehaviour.OnDisable,
        // so inactive checks drop stale entries.
        internal static bool Pending => skipped.Count > 0;
        internal static bool Complete {
            get {
                var notifier = RestoreNotifier.Shared;
                return notifier == null || (hasRestoreState && RestoreState(notifier) == "Complete");
            }
        }

        internal static void HandBack() {
            try {
                var notifier = RestoreNotifier.Shared;
                if (InProgress(notifier)) return;
                var calls = skipped.ToArray();
                skipped.Clear();
                targets = null;
                targetsNotifier = null;
                targetsGraph = null;
                if (notifier == null) return;
                foreach (var call in calls) HandBack(notifier, call);
            } catch (Exception e) {
                skipped.Clear();
                PatcherLog.Warning("Some scene objects may not match their saved state because the patcher couldn't let the game finish "
                    + $"restoring them. {PatcherLog.ReportToAuthor}", e);
            }
        }

        static void HandBack(RestoreNotifier notifier, Skipped call) {
            try {
                if (call.Instance == null || !call.Instance.isActiveAndEnabled) return;
                var action = (Action)Delegate.CreateDelegate(typeof(Action), call.Instance, call.Hook.Method);
                notifier.RegisterForRestore(EnablePriorityOf(call.Instance), call.Instance, action);
            } catch (Exception e) {
                PatcherLog.Warning($"{Name(call.Instance)} may not match its saved state because the patcher couldn't let the game finish "
                    + $"restoring it. {PatcherLog.ReportToAuthor}", e);
            }
        }

        static string Name(object instance) =>
            instance is Component component && component != null
                ? $"{SceneHierarchy.PathOf(component.transform)} ({component.GetType().Name})"
                : instance?.ToString() ?? "A scene object";
    }

    // Fallback relay ensuring deferred callbacks still run if OnWorldLoad does not follow the restore.
    internal sealed class DeferredRestoreRelay : MonoBehaviour {
        static DeferredRestoreRelay armed;
        int frame;
        internal static void Arm() {
            if (armed != null) return;
            var host = new GameObject("CrankyAnt Scene Patcher deferred restore");
            host.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(host);
            armed = host.AddComponent<DeferredRestoreRelay>();
            armed.frame = Time.frameCount;
        }
        void Update() {
            if (Time.frameCount <= frame) return;
            try {
                if (DeferredRestores.Pending && !DeferredRestores.Complete) return;
                DeferredRestores.HandBack();
            } catch { }
            // Clear before Destroy so any skip later this frame arms a fresh relay.
            if (armed == this) armed = null;
            Destroy(gameObject);
        }
        void OnDestroy() {
            if (armed == this) armed = null;
        }
    }
}
