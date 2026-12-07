// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    public sealed class WorldPickShield {
        readonly Action resolutionFailed;
        Action click;
        public bool Captured { get; private set; }
        public event Action ChoiceEnded;

        public WorldPickShield() { }
        internal WorldPickShield(Action resolutionFailed) { this.resolutionFailed = resolutionFailed; }

        public bool Press(Func<(bool Hit, Action Apply)> resolve) {
            if (Captured) return true;
            try {
                var result = resolve();
                click = result.Apply;
                return Captured = result.Hit;
            } catch {
                click = null;
                resolutionFailed?.Invoke();
                throw;
            }
        }

        public Action TakeClick() {
            var result = click;
            click = null;
            return result;
        }

        public void ReleasePointer() { Captured = false; }

        internal void EndChoice() {
            Captured = false;
            click = null;
            ChoiceEnded?.Invoke();
        }
    }
}
