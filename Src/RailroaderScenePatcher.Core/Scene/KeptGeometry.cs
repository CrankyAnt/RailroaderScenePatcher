// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Bounded geometry cache; clears completely past limit so entries never grow without bound.
    public sealed class KeptGeometry<T> {
        readonly Dictionary<MarkingKey, T> kept = new Dictionary<MarkingKey, T>();
        readonly int limit;

        public KeptGeometry(int limit) {
            if (limit <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
            this.limit = limit;
        }

        public int Count => kept.Count;

        public bool TryGet(MarkingKey key, out T value) => kept.TryGetValue(key, out value);

        public void Keep(MarkingKey key, T value) {
            if (!kept.ContainsKey(key) && kept.Count >= limit) kept.Clear();
            kept[key] = value;
        }

        public void Remove(MarkingKey key) {
            kept.Remove(key);
        }

        public void Clear() {
            kept.Clear();
        }

        public void RemoveWhere(Func<object, bool> gone) {
            var dropped = new List<MarkingKey>();
            foreach (var key in kept.Keys) {
                if (gone(key.Handle)) dropped.Add(key);
            }
            foreach (var key in dropped) kept.Remove(key);
        }
    }
}
