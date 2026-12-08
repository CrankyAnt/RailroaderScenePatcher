// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    internal sealed class InstanceSubscription : IDisposable {
        readonly Action<object> add, remove;
        internal InstanceSubscription(Action<object> add, Action<object> remove) {
            this.add = add ?? throw new ArgumentNullException(nameof(add));
            this.remove = remove ?? throw new ArgumentNullException(nameof(remove));
        }
        internal object Instance { get; private set; }
        // Leaves Instance unbound if add throws so a later Bind call retries.
        internal bool Bind(object current) {
            if (current == null || ReferenceEquals(current, Instance)) return false;
            if (Instance != null) {
                var previous = Instance;
                Instance = null;
                remove(previous);
            }
            add(current);
            Instance = current;
            return true;
        }
        public void Dispose() {
            var previous = Instance;
            Instance = null;
            if (previous != null) remove(previous);
        }
    }
}
