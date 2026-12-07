// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Reads one modification of a scene patch file: the object it targets, the mod object it builds and the state it asks for.
    internal static class ModificationParser {
        // Sorted ordinally by key so execution order is independent of JSON property order.
        internal static SortedDictionary<string, JObject> Entries(JObject modifications) {
            var entries = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var property in modifications.Properties()) {
                if (property.Value is JObject item) entries[property.Name] = item;
            }
            return entries;
        }

        // The IDs of the modifications this one depends on, each once, in ordinal order.
        internal static string[] Dependencies(JObject item) {
            var dependencies = item["dependsOn"] as JArray;
            if (dependencies == null || !dependencies.All(PatchJson.NonBlankString)) {
                throw new InvalidOperationException("dependsOn must list modification IDs");
            }
            return dependencies
                .Select(dependency => (string)dependency)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(dependency => dependency, StringComparer.Ordinal)
                .ToArray();
        }

        // Key names the modification; an inner id member belongs to an older format.
        internal static string UnsupportedContent(string id, JObject item) {
            if (item["id"] != null) {
                return $"Unsupported modification content: modification {id} carries an id member. "
                    + "Remove the id member: the key of a modification is its ID.";
            }
            return ScenePatchSchema.Only(item, ScenePatchSchema.Modification) ? null : "Unsupported modification content";
        }

        // owner scopes mod-object marks and addition IDs to the supplying file; null skips mark checks for diagnostics.
        internal static Modification Parse(JObject item, string owner = null, string id = null) {
            id = id ?? ScenePatchFile.Key(item);
            var unsupported = UnsupportedContent(id, item);
            if (unsupported != null) throw new InvalidOperationException(unsupported);
            if ((item["relationships"] as JObject)?.Property("crossingEquipment") != null) {
                throw new InvalidPatchDefinitionException(
                    "This modification uses relationships.crossingEquipment, which is no longer supported.");
            }
            var dependencies = Dependencies(item);
            var identity = TargetIdentity.Parse(item["target"] as JObject);
            var destinationController = ParseDestinationController(item, identity);
            var source = ParseSource(item, identity, destinationController, owner, id);
            var isModObject = source.Identity != null;
            var teleportName = ParseTeleportName(item, identity, isModObject);
            var padCopy = isModObject && identity.Structure == CrossingPadScene.Structure;
            var placement = PlacementParser.Parse(item["placement"], padCopy);
            var active = item["active"];
            if (active != null && active.Type != JTokenType.Boolean) throw new InvalidOperationException("active must be true or false");
            var relationships = RelationshipParser.Parse(item["relationships"], owner);
            var padLength = ParsePadLength(item[CrossingPadScene.LengthMember]);
            var starter = item["starterPlacement"] == null ? null : StarterPlacementParser.Parse(item["starterPlacement"]);
            var markerId = item[ReplacementMarkerIds.Member] == null ? null : ParseMarkerId(item[ReplacementMarkerIds.Member]);
            var partMarkerIds = ParsePartMarkerIds(item, isModObject, markerId);
            var partTrackLocations = ParsePartTrackLocations(item, isModObject, identity, partMarkerIds);
            var setsNoOwnValue = placement == null && active == null && starter == null && markerId == null && padLength == null;
            if (setsNoOwnValue && relationships.Empty) throw new InvalidOperationException("Unsupported placement");
            var bell = relationships.CrossingBell;
            var state = new ObjectState(placement, (bool?)active, relationships.Marker, relationships.Coverage, starter, bell)
                .WithSegments(relationships.Segments)
                .WithMarkerId(markerId)
                .WithPadLength(padLength);
            return new Modification {
                Id = id,
                Identity = identity,
                State = state,
                Dependencies = dependencies,
                Source = source.Identity,
                DestinationController = destinationController,
                SourceBuild = source.Build,
                TeleportName = teleportName,
                PartMarkerIds = partMarkerIds,
                PartTrackLocations = partTrackLocations
            };
        }

        // The crossing controller a mast copy joins; only a copy of a crossing mast names one, and it stands under it.
        static TargetIdentity ParseDestinationController(JObject item, TargetIdentity identity) {
            var destination = item[ModObjects.DestinationControllerMember];
            if (destination == null) return null;
            var controller = TargetIdentity.Parse(destination as JObject);
            var copiesMast = item[ModObjects.SourceMember] != null && identity.Structure == ExistingEquipmentScene.MastStructure;
            var namesController = controller.Structure == CrossingCoverageScene.Structure
                && controller.Component == CrossingCoverageScene.ComponentType;
            var standsUnderIt = identity.Scene == controller.Scene
                && ModObjects.SamePath(ModObjects.ParentOf(identity.Path), controller.Path);
            var joinsController = copiesMast && namesController && standsUnderIt;
            if (!joinsController) throw new InvalidPatchDefinitionException(ModObjects.MastDestinationShape);
            return controller;
        }

        // The object a mod object copies and the build it was copied from; both null for a modification of an existing object.
        static (TargetIdentity Identity, string Build) ParseSource(
            JObject item, TargetIdentity identity, TargetIdentity destinationController, string owner, string id) {
            if (item[ModObjects.SourceMember] == null) return (null, null);
            var written = item[ModObjects.SourceMember] as JObject;
            string build = null;
            if (written?[ModObjects.BuildMember] != null) {
                var namesBuild = PatchJson.NonBlankString(written, ModObjects.BuildMember);
                if (!namesBuild) throw new InvalidPatchDefinitionException(ModObjects.InvalidBuild);
                build = (string)written[ModObjects.BuildMember];
                written = (JObject)written.DeepClone();
                written.Remove(ModObjects.BuildMember);
            }
            var source = TargetIdentity.Parse(written);
            var keyed = identity.Keyed || identity.PadMarkerId != null;
            var sameScene = destinationController != null || identity.Scene == source.Scene;
            var sameKind = identity.Component == source.Component && identity.Structure == ModObjects.StructureOf(source.Structure);
            if (keyed || !sameScene || !sameKind || !ModObjects.IsPath(identity.Path)) {
                throw new InvalidPatchDefinitionException(ModObjects.TargetShape);
            }
            if (identity.Structure == ExistingEquipmentScene.MastStructure && destinationController == null) {
                throw new InvalidPatchDefinitionException(ModObjects.MastDestinationRequired);
            }
            if (owner != null && ModObjects.MarkOf(identity.Path) != ModObjects.Mark(owner, id)) {
                throw new InvalidPatchDefinitionException(ModObjects.TargetShape);
            }
            if (item["placement"] == null) throw new InvalidPatchDefinitionException(ModObjects.NeedsPlacement);
            return (source, build);
        }

        static string ParseTeleportName(JObject item, TargetIdentity identity, bool isModObject) {
            if (item[ModObjects.TeleportNameMember] == null) return null;
            if (!isModObject || !ModObjects.TakesTeleportName(identity.Structure)) {
                throw new InvalidPatchDefinitionException(ModObjects.TeleportNameOnlySpawnPoints);
            }
            if (!PatchJson.NonBlankString(item, ModObjects.TeleportNameMember)) {
                throw new InvalidPatchDefinitionException(ModObjects.TeleportNameNotAString);
            }
            var teleportName = (string)item[ModObjects.TeleportNameMember];
            var problem = ModObjects.TeleportNameProblem(teleportName);
            if (problem != null) throw new InvalidPatchDefinitionException(problem);
            return teleportName;
        }

        static double? ParsePadLength(JToken token) {
            if (token == null) return null;
            if (!PatchJson.IsNumber(token)) throw new InvalidPatchDefinitionException(CrossingPadScene.InvalidLength);
            return CrossingPadScene.CheckedLength((double)token);
        }

        static string ParseMarkerId(JToken token) {
            if (token.Type != JTokenType.String) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.NotAString);
            var id = (string)token;
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) throw new InvalidPatchDefinitionException(problem);
            return id;
        }

        // The marker IDs for the parts of a mod object; they differ from each other and from the mod object's own marker ID.
        static string[] ParsePartMarkerIds(JObject item, bool isModObject, string markerId) {
            if (item[ModObjects.PartMarkerIdsMember] == null) return new string[0];
            if (!isModObject) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsOnlyModObject);
            var listed = item[ModObjects.PartMarkerIdsMember] as JArray;
            if (listed == null || listed.Any(token => token.Type != JTokenType.String)) {
                throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsShape);
            }
            var partMarkerIds = listed.Select(ParseMarkerId).ToArray();
            var declared = markerId == null ? partMarkerIds : partMarkerIds.Concat(new[] { markerId }).ToArray();
            var distinct = declared.Distinct(StringComparer.Ordinal).Count();
            if (distinct != declared.Length) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsShape);
            return partMarkerIds;
        }

        // One track location per part marker ID, for a mod object that has crossing pads.
        static TrackLocation[] ParsePartTrackLocations(JObject item, bool isModObject, TargetIdentity identity, string[] partMarkerIds) {
            var token = item[ModObjects.PartTrackLocationsMember];
            if (token == null) return null;
            var takesLocations = isModObject && ModObjects.HasCrossingPads(identity.Structure) && partMarkerIds.Length != 0;
            var locations = token as JArray;
            if (!takesLocations || locations == null || locations.Count != partMarkerIds.Length) {
                throw new InvalidPatchDefinitionException(ModObjects.PartTrackLocationsShape);
            }
            if (locations.Any(location => !(location is JObject))) {
                throw new InvalidPatchDefinitionException(ModObjects.PartTrackLocationsShape);
            }
            return locations
                .Cast<JObject>()
                .Select(location => TrackLocationParser.Parse(location, "crossing pad track location"))
                .ToArray();
        }
    }
}
