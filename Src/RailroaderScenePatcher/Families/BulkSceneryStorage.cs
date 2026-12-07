// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Model.Ops.Definition;
using Model.Ops;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The industry storage that fills each storage pile and log pond. Read once per discovery,
    // so each pile or pond does not scan every BulkIndustryStorageSynchronizer again.
    internal static class BulkSceneryStorage {
        internal sealed class Storage {
            internal Storage(string binding, string name) {
                Binding = binding;
                Name = name;
            }

            internal string Binding { get; }
            internal string Name { get; }
        }

        static Dictionary<BulkScenery, Storage> byScenery;

        internal static void Invalidate() => byScenery = null;

        // The storage of the pile or log pond on this object, or null when nothing fills it.
        internal static Storage Of(GameObject pile) {
            if (pile == null) return null;
            var scenery = (BulkScenery)pile.GetComponent<Pile>() ?? pile.GetComponent<LogPond>();
            if (scenery == null) return null;
            if (byScenery == null) byScenery = ReadAll();
            return byScenery.TryGetValue(scenery, out var storage) ? storage : null;
        }

        static Dictionary<BulkScenery, Storage> ReadAll() {
            var found = new Dictionary<BulkScenery, Storage>();
            var synchronizers = Resources.FindObjectsOfTypeAll<BulkIndustryStorageSynchronizer>()
                .Where(c => c != null && SceneHierarchy.Loaded(c))
                .OrderBy(c => c.GetInstanceID());
            foreach (var synchronizer in synchronizers) {
                var read = SceneryAccess.TryStorageSync(synchronizer, out var filled, out var componentId, out var loadId);
                if (!read || filled == null) continue;
                Storage storage = null;
                foreach (var item in filled) {
                    if (!(item is BulkScenery bulk) || bulk == null || found.ContainsKey(bulk)) continue;
                    if (storage == null) storage = Describe(componentId, loadId);
                    found[bulk] = storage;
                }
            }
            return found;
        }

        static Storage Describe(string componentId, string loadId) {
            var industry = IndustryName(componentId);
            var load = LoadName(componentId, loadId);
            var binding = CommandBand.StorageBinding(componentId, loadId);
            var name = CommandBand.StorageName(industry, load, componentId, loadId);
            return new Storage(binding, name);
        }

        static string IndustryName(string componentId) {
            try {
                var ops = OpsController.Shared;
                var dot = componentId?.IndexOf('.') ?? -1;
                var hasIndustryId = !(ops == null || dot <= 0);
                var found = hasIndustryId ? ops.IndustryForId(componentId.Substring(0, dot)) : null;
                return found == null ? null : found.name;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The industry of storage {componentId} couldn't be read: {reason}");
                return null;
            }
        }

        static string LoadName(string componentId, string loadId) {
            try {
                var known = CarLoadLibrary.GetLoad(loadId);
                return known?.description;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The load {loadId} of storage {componentId} couldn't be read: {reason}");
                return null;
            }
        }
    }
}
