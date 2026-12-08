// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // An inventory entry pinned for an edit: the edit applies only while the scene still holds that object unchanged.
    public sealed class InspectedTarget {
        readonly string[] maps;
        readonly SceneObservation observed;

        internal InspectedTarget(string[] maps, SceneObservation observed) {
            this.maps = (string[])maps.Clone();
            this.observed = observed;
        }

        internal bool ComparedNow;

        public void Validate(SceneTargetHandler scene, TargetIdentity identity, object resolved) {
            // Surface capability-check failure reasons instead of reporting a generic changed context.
            (scene as SceneCapabilities)?.CheckAvailable(resolved);
            var inspection = scene as IInspectionScene;
            if (!SameContext(scene, identity, resolved) || inspection == null)
                throw new InvalidOperationException($"The map context for this object changed. {WindowGuidance.RefreshAndInspect}");
            if (ComparedNow) {
                ComparedNow = false;
                return;
            }
            // Re-observe target immediately before mutating (unless ComparedNow already did).
            var current = inspection.Observe(observed.Handle, identity);
            if (!observed.Matches(current)) throw new InvalidOperationException(Changed(observed, current));
        }

        bool SameContext(SceneTargetHandler scene, TargetIdentity identity, object resolved) {
            var sameStructure = identity.Structure == null || identity.Structure == observed.Identity.Structure;
            return maps.SequenceEqual(scene.MapIds)
                && ReferenceEquals(resolved, observed.Handle)
                && TargetIdentity.SameObject(identity, observed.Identity)
                && sameStructure;
        }

        // Unified mismatch message formatting for missing, replaced, or mutated targets.
        public static string Changed(SceneObservation observed, SceneObservation now) {
            string difference;
            if (now == null) difference = "missing";
            else if (!ReferenceEquals(now.Handle, observed.Handle)) difference = "another object";
            else difference = observed.Difference(now);
            return Changed(difference);
        }

        static string Changed(string difference) => $"Inspected target changed ({difference}). {WindowGuidance.RefreshAndInspect}";
    }

    public enum InspectionProblemKind { Other, MarkerBinding, SpanBinding, ConstructionSegments, CrossingDetection }

    public sealed class InspectionProblem {
        public InspectionProblem(string text, InspectionProblemKind kind = InspectionProblemKind.Other, bool readsWhenDisabled = false) {
            Text = text;
            Kind = kind;
            ReadsWhenDisabled = readsWhenDisabled;
        }

        public string Text { get; }
        public InspectionProblemKind Kind { get; }
        public bool ReadsWhenDisabled { get; }
        public override string ToString() => Text;
    }
}
