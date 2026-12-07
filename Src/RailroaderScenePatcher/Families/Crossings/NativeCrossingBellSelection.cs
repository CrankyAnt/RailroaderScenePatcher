// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Threading;
using System;
using Audio;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Keeps the selected bell identifier attached to the controller if Railroader replaces its bell player.
    internal sealed class NativeCrossingBellSelection : MonoBehaviour {
        internal string Identifier;
        internal CancellationTokenSource Cancel;
        internal IDisposable AudioReference;
        internal AudioClip Clip;
        internal BellFacts Facts;
        internal IntegerLoopingPlayer ConfiguredPlayer;
        internal object ConfiguredDefaultReference;
        internal Action Refresh;

        void LateUpdate() => Refresh?.Invoke();

        void OnDestroy() => Release();

        internal void Release() {
            Identifier = null;
            Refresh = null;
            if (Cancel != null) {
                CancelLoad();
                Cancel.Dispose();
                Cancel = null;
            }
            try {
                AudioReference?.Dispose();
            } catch (Exception e) {
                PatcherLog.Debug(() => $"Crossing bell audio release failed: {e}");
            }
            AudioReference = null;
            Clip = null;
        }

        void CancelLoad() {
            try {
                Cancel.Cancel();
            } catch (Exception e) {
                PatcherLog.Debug(() => $"Crossing bell load cancellation failed: {e}");
            }
        }
    }
}
