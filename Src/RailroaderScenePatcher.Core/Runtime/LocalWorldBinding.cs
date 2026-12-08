// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    public enum WorldEntry { Started, Reentered, Repeated }
    // Per-peer binding to a local world; attempt keys (e.g. track graph) separate reloads within the same world.
    public sealed class LocalWorldBinding<T> : IDisposable where T : class {
        readonly Func<T> create;
        readonly Action<T> release, reenter;
        readonly Action opening;
        object world, attempt;
        bool bound, open, attemptBound, startedHere;
        public LocalWorldBinding(Func<T> create, Action<T> release, Action<T> reenter, Action opening = null) {
            this.opening = opening;
            this.create = create ?? throw new ArgumentNullException(nameof(create));
            this.release = release ?? throw new ArgumentNullException(nameof(release));
            this.reenter = reenter ?? throw new ArgumentNullException(nameof(reenter));
        }
        public T State { get; private set; }
        public string Error { get; private set; }
        public string ReentryError { get; private set; }
        // Opens a load attempt before the world-load callback runs for early native checks.
        public T Prepare(object world) {
            if (world == null) throw new ArgumentNullException(nameof(world));
            Open(world);
            return State;
        }
        public WorldEntry Enter(object world, object attempt) {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (bound && open && attemptBound && Equals(this.world, world)) {
                if (Equals(this.attempt, attempt)) return WorldEntry.Repeated;
                open = false;
            }
            var joined = bound && open && !attemptBound && Equals(this.world, world);
            if (!joined) Open(world);
            this.attempt = attempt;
            attemptBound = true;
            return startedHere ? WorldEntry.Started : WorldEntry.Reentered;
        }
        public void EndAttempt() {
            open = false;
            attemptBound = false;
            attempt = null;
        }
        void Open(object world) {
            if (bound && Equals(this.world, world)) {
                Reopen(world);
                return;
            }
            Release();
            opening?.Invoke();
            Bind(world);
            Start();
        }
        // The same world loaded again: check the previous changes, or start over when that check fails.
        void Reopen(object world) {
            if (open) return;
            opening?.Invoke();
            open = true;
            startedHere = false;
            ReentryError = null;
            if (State == null) {
                Start();
                return;
            }
            try {
                reenter(State);
                return;
            } catch (Exception e) {
                ReentryError = "The patcher couldn't check its previous changes when the same world loaded again: "
                    + PatcherLog.Reason(e, useBaseException: true);
            }
            Discard();
            Bind(world);
            Start();
        }
        void Bind(object world) {
            this.world = world;
            bound = true;
            open = true;
        }
        void Start() {
            startedHere = true;
            try {
                State = create() ?? throw new InvalidOperationException("The patcher couldn't read the loaded world");
                Error = null;
            } catch (Exception e) {
                State = null;
                Error = "The patcher couldn't prepare to apply scene patch files: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }
        void Discard() {
            var state = State;
            State = null;
            Error = null;
            world = null;
            bound = false;
            open = false;
            attemptBound = false;
            attempt = null;
            if (state != null) release(state);
        }
        public void Release() {
            Discard();
            ReentryError = null;
        }
        public void Dispose() { Release(); }
    }

    // Guard teardown against Unity ordering: the next world takes ownership before the previous world is destroyed.
    public sealed class WorldOwnedFlag {
        object owner;
        public bool Held => owner != null;
        public void Take(object world) { owner = world ?? throw new ArgumentNullException(nameof(world)); }
        public void Release(object world) { if (world != null && ReferenceEquals(owner, world)) owner = null; }
    }
}
