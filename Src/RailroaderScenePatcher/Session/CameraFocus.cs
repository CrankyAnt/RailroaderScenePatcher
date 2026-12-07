// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Moves the game's camera to a scene object or a point on the map.
    internal sealed class CameraFocus {
        readonly PatcherBehaviour host;

        internal CameraFocus(PatcherBehaviour host) {
            this.host = host;
        }

        internal void Focus(SceneObservation entry) {
            try {
                if (!(entry.Handle is GameObject target) || target == null) {
                    throw new InvalidOperationException($"The inspected object no longer exists. {WindowGuidance.ClickRefreshAndInspect}");
                }
                var isStarter = entry.Family == StarterPlacements.Family;
                // Focus on the middle of what the frame shows; a pivot can lie hundreds of metres from it.
                var middle = isStarter ? null : host.Input.Selection?.FrameMiddle(entry);
                var map = middle ?? NativeInventory.MapPosition(target.transform);
                var position = new double[] { map.x, map.y, map.z };
                var point = FocusTarget.Point(entry.Family, position, host.Starter.TrackPoints(entry), out var refusal);
                if (point == null) throw new InvalidOperationException(refusal);
                JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
            } catch (Exception e) {
                host.Feedback.Report("Focus", $"Focus refused: {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }

        internal static void JumpTo(Vector3 position) {
            var selector = CameraSelector.shared ?? throw new InvalidOperationException("Native camera unavailable");
            selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
        }
    }
}
