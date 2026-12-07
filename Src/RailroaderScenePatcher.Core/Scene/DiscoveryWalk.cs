// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Yields null between bounded work units; skips components unloaded mid-walk so results match a fresh scan.
    public static class DiscoveryWalk {
        public static IEnumerable<SceneObservation> Steps<T>(
            Func<IEnumerable<T>> find, Func<T, bool> loaded, Func<T, bool> read, Action afterReads,
            Func<T, string> family, Action beforeObservations, Func<T, string, SceneObservation> observe) {
            var found = find();
            yield return null;
            var all = new List<T>();
            foreach (var component in found) {
                if (loaded(component)) all.Add(component);
                yield return null;
            }
            foreach (var owner in all) {
                if (loaded(owner) && !read(owner)) break;
                yield return null;
            }
            afterReads();
            var candidates = new List<KeyValuePair<T, string>>();
            foreach (var component in all) {
                var name = loaded(component) ? family(component) : null;
                if (name != null) candidates.Add(new KeyValuePair<T, string>(component, name));
                yield return null;
            }
            beforeObservations();
            yield return null;
            foreach (var candidate in candidates) {
                if (loaded(candidate.Key)) yield return observe(candidate.Key, candidate.Value);
            }
        }
    }
}
