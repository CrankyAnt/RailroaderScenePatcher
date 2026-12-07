// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Scene {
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
