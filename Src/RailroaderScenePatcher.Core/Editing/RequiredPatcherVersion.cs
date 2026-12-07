// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The lowest Scene Patcher version that applies everything a scene patch file holds. Save writes it as the
    // edited mod's dependency on Scene Patcher.
    internal static class RequiredPatcherVersion {
        const string Baseline = "0.1.0";
        const string Activity = "0.2.0";
        const string FollowingPlacement = "0.5.0";

        // The version a modification needs for having a member at all.
        static readonly (string Member, string Version)[] ModificationMembers = {
            ("active", Activity),
            (ModObjects.SourceMember, ModObjects.RequiredVersion),
            (ReplacementMarkerIds.Member, ReplacementMarkerIds.RequiredVersion),
            ("starterPlacement", StarterPlacementScene.RequiredVersion),
            (CrossingPadScene.LengthMember, CrossingPadScene.RequiredVersion)
        };

        static readonly (string Member, string Version)[] TargetMembers = {
            (TargetIdentity.PadMarkerMember, SceneObjects.RequiredVersion),
            (TargetIdentity.MarkerIdMember, TargetKeys.RequiredVersion),
            (TargetIdentity.MapPositionMember, TargetKeys.RequiredVersion)
        };

        internal static string Of(ScenePatchFile file, SceneTargetHandler scene) {
            var minimum = Baseline;
            if (file == null) return minimum;
            foreach (var item in file.Items) {
                foreach (var version in Requirements(item, scene)) {
                    var isHigher = version != null && DependencyMetadata.Number(version) > DependencyMetadata.Number(minimum);
                    if (isHigher) minimum = version;
                }
            }
            return minimum;
        }

        // Every version one modification asks for; null where a rule asks for none.
        static IEnumerable<string> Requirements(JObject item, SceneTargetHandler scene) {
            var target = item["target"] as JObject;
            foreach (var (member, version) in ModificationMembers) {
                if (item[member] != null) yield return version;
            }
            foreach (var (member, version) in TargetMembers) {
                if (target?[member] != null) yield return version;
            }
            if (ModificationJson.RecordsFollowingPlacement(item)) yield return FollowingPlacement;
            var relationships = item["relationships"] as JObject;
            if (relationships != null) yield return TrackMarkerScene.RequiredVersion;
            if (relationships?["crossingCoverage"] != null) yield return CrossingCoverageScene.RequiredVersion;
            if (relationships?["constructionSegments"] != null) yield return ConstructionSegmentRule.RequiredVersion;
            var structure = ModificationJson.Text(target?["structure"]);
            var component = ModificationJson.Text(target?["component"]);
            yield return FamilyDescriptors.MinimumVersionFor(structure, component);
            var identity = TargetIdentity.TryParse(target);
            if (identity == null) yield break;
            yield return LocationSigns.RequiredVersion(identity);
            yield return scene.MinimumPatcherVersion(identity);
        }
    }
}
