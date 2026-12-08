// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    internal static class CameraFocus {
        // Moves the game's camera to a point in the scene.
        internal static void JumpTo(Vector3 position) {
            var selector = CameraSelector.shared ?? throw new InvalidOperationException("Native camera unavailable");
            selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
        }
    }
}
