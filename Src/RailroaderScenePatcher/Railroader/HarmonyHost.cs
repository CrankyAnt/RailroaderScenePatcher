// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RailroaderScenePatcher {
    // Single owner of Harmony patch installation and unpatching across the mod.
    // Each feature registers under its own Harmony ID so capability isolation and unload semantics stay independent.
    internal static class HarmonyHost {
        internal const BindingFlags AllFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly object gate = new object();
        static readonly Dictionary<string, Harmony> active = new Dictionary<string, Harmony>(StringComparer.Ordinal);

        internal static MethodInfo FindMethod(Type type, string name, params Type[] parameters) =>
            type?.GetMethod(name, AllFlags, null, parameters, null);

        internal static MethodInfo Method(Type type, string name, params Type[] parameters) =>
            FindMethod(type, name, parameters) ?? throw new MissingMethodException(type?.FullName, name);

        internal static MethodInfo FindPropertyGetter(Type type, string name) =>
            type?.GetProperty(name, AllFlags)?.GetGetMethod(true);

        // Installs all patches for a feature ID atomically. If apply throws, any partial patches under that ID are
        // unpatched before the exception propagates.
        internal static HarmonyScope Install(string id, Action<Harmony> apply) {
            if (String.IsNullOrEmpty(id)) throw new ArgumentException("Harmony ID is required.", nameof(id));
            if (apply == null) throw new ArgumentNullException(nameof(apply));
            var patcher = new Harmony(id);
            try {
                apply(patcher);
                lock (gate) active[id] = patcher;
                return new HarmonyScope(id, patcher);
            } catch {
                try { patcher.UnpatchAll(id); } catch { }
                throw;
            }
        }

        // Unpatches a registered feature ID if present.
        internal static void Unpatch(string id) {
            if (String.IsNullOrEmpty(id)) return;
            Harmony patcher;
            lock (gate) {
                active.TryGetValue(id, out patcher);
                active.Remove(id);
            }
            patcher?.UnpatchAll(id);
        }

        // Unpatches all active Harmony IDs managed by the host.
        internal static void UnpatchAll() {
            KeyValuePair<string, Harmony>[] snapshot;
            lock (gate) {
                snapshot = new KeyValuePair<string, Harmony>[active.Count];
                ((ICollection<KeyValuePair<string, Harmony>>)active).CopyTo(snapshot, 0);
                active.Clear();
            }
            foreach (var entry in snapshot) {
                try { entry.Value.UnpatchAll(entry.Key); } catch { }
            }
        }
    }

    // Per-feature Harmony registration handle returned by HarmonyHost.Install.
    internal sealed class HarmonyScope : IDisposable {
        Harmony patcher;

        internal HarmonyScope(string id, Harmony patcher) {
            Id = id;
            this.patcher = patcher;
        }

        internal string Id { get; }
        internal bool Installed => patcher != null;

        internal void Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null) {
            if (patcher == null) throw new ObjectDisposedException(nameof(HarmonyScope));
            patcher.Patch(original, prefix: prefix, postfix: postfix, transpiler: transpiler, finalizer: finalizer);
        }

        public void Dispose() {
            var current = patcher;
            patcher = null;
            if (current == null) return;
            HarmonyHost.Unpatch(Id);
        }
    }
}
