// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Milepost edits must preserve prefix, origin flag, mileage, display text, model, and prefix origin cache.
    public sealed class MilepostState {
        public const string NotCached = "not cached";
        public static string CachedAs(string origin) => "cached as " + (origin ?? "no origin milepost");
        public MilepostState(string prefix, bool origin, double mileage, string text, string renderedText, string model, string originCache,
            bool activeInHierarchy) {
            Prefix = prefix;
            Origin = origin;
            Mileage = mileage;
            Text = text;
            RenderedText = renderedText;
            Model = model;
            OriginCache = originCache;
            ActiveInHierarchy = activeInHierarchy;
        }
        public string Prefix { get; }
        public bool Origin { get; }
        public double Mileage { get; }
        public string Text { get; }
        public string RenderedText { get; }
        public string Model { get; }
        public string OriginCache { get; }
        public bool ActiveInHierarchy { get; }

        public string Difference(MilepostState before) {
            if (before == null) return null;
            if (Prefix != before.Prefix) return "prefix " + before.Prefix + " -> " + Prefix;
            if (Origin != before.Origin) return "origin flag changed";
            if (Mileage != before.Mileage) return "mile value " + ShownNumber.Text(before.Mileage) + " -> " + ShownNumber.Text(Mileage);
            if (Text != before.Text) return "display text " + before.Text + " -> " + Text;
            if (before.ActiveInHierarchy && RenderedText != before.RenderedText)
                return "rendered text " + before.RenderedText + " -> " + RenderedText;
            if (Model != before.Model) return "model changed";
            if (OriginCache != before.OriginCache) return "origin cache for " + Prefix + " " + before.OriginCache + " -> " + OriginCache;
            return null;
        }
    }

    public sealed class MilepostScene : MarkerTargetHandler {
        public const string Structure = "milepost-v1", RequiredVersion = VersionRequirement.Delivery, Component = "Helpers.MilePost";
        public const string ModObjectOrigin = "A mod object made from a milepost can't be the origin for its prefix.";

        readonly Func<object, MilepostState> readMilepost;

        public MilepostScene(
            ITrackMarkerWorld world, Func<object, MilepostState> readMilepost, Capability capability, GroundMasks masks = null)
            : base(world, Structure, new Preserved(readMilepost ?? throw new ArgumentNullException(nameof(readMilepost))),
                capability, masks) {
            this.readMilepost = readMilepost;
        }

        public override FamilyId FamilyId => FamilyId.Milepost;

        public override void Preflight(object target) => Preflight(target, null);
        internal override void PreflightMarkerId(object target, string id) => Preflight(target, id);

        void Preflight(object target, string id) {
            Relationship.Preflight(target, id);
            if (World.IsModObject(target) && readMilepost(target).Origin)
                throw new InvalidOperationException(ModObjectOrigin);
        }

        public override void Apply(object target, ObjectState state) => Checked(target, () => Relationship.Apply(target, state));
        public override void ApplyFollowUpdate(object target, ObjectState state) =>
            Checked(target, () => Relationship.Apply(target, state, true));

        void Checked(object target, Action write) {
            var before = readMilepost(target);
            Masks.Write(target, write);
            var difference = readMilepost(target).Difference(before);
            if (difference != null)
                throw new InvalidOperationException("The milepost edit changed a value that must stay unchanged: " + difference);
        }

        // The preserved milepost state is captured with the marker state, and restoration verifies that it returned.
        sealed class Preserved : MarkerConsumer {
            readonly Func<object, MilepostState> readMilepost;
            internal Preserved(Func<object, MilepostState> readMilepost) { this.readMilepost = readMilepost; }
            public override object Capture(object target) => readMilepost(target);
            public override void Refresh(object target, bool resolvable, bool following, bool explicitApply) { }
            public override string Problem(object target, bool resolvable, bool following, bool explicitApply) => null;
            public override string Restored(object target, object captured) => readMilepost(target).Difference((MilepostState)captured);
        }
    }
}
