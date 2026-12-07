// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using AssetPack.Runtime;
using KeyValue.Runtime;
using Model.Database;
using Model.Definition.Data;
using Model.Definition;
using RailroaderScenePatcher.Core.Families.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // A bell definition as the game's content library lists it.
    internal sealed class BellSource {
        internal string Identifier;
        internal string Name;
        internal ObjectDefinition Definition;
    }

    // Reads bell definitions, the pack that supplies them and their audio from the game's content library.
    internal static class CrossingBellLibrary {
        internal static IContentLibrary Current() {
            var shared = TrainController.Shared
                ?? throw new InvalidOperationException("The content library is unavailable because the train controller isn't loaded");
            return shared.ContentLibrary ?? throw new InvalidOperationException("The content library is unavailable");
        }

        // Every bell definition, ordered by identifier.
        internal static IReadOnlyList<BellSource> All(IContentLibrary library) {
            return library.AllDefinitionInfosOfType<BellDefinition>()
                .Select(Source)
                .OrderBy(b => b.Identifier, StringComparer.Ordinal)
                .ToList();
        }

        internal static BellSource Find(IContentLibrary library, string identifier) {
            var found = library.TryGetDefinitionInfo<ObjectDefinition>(identifier, out var info) && info != null;
            return found ? Source(info) : null;
        }

        internal static AssetPackManager StoreManager(IContentLibrary library) {
            const string lookup = nameof(AssetPackManager.TryGetStoreForDefinition);
            return library as AssetPackManager ?? throw new MissingMethodException(library.GetType().FullName, lookup);
        }

        // True when a mod pack, not the game itself, supplies the definition.
        internal static bool FromModPack(AssetPackManager manager, string identifier) {
            var stored = manager.TryGetStoreForDefinition(identifier, out var store) && store != null;
            return stored && store.Identifier is string pack && !pack.StartsWith("rr/", StringComparison.Ordinal);
        }

        // What the bell pattern checks: the definition's kind, its audio and the destination's key-value objects.
        internal static BellFacts Facts(BellSource source, GameObject destination, bool crossingBell, IContentLibrary library) {
            var facts = new BellFacts {
                DestinationKeyValueObjects = destination.GetComponents<KeyValueObject>().Length,
                Kind = source.Definition.Kind,
                CrossingBell = crossingBell,
            };
            if (facts.Kind != "Bell" || !(source.Definition is BellDefinition bell)) return facts;
            var audio = bell.Audio;
            var asset = audio?.Audio;
            facts.AudioNamed = asset != null && !asset.IsEmpty;
            if (!facts.AudioNamed) return facts;
            facts.Audio = asset.ToString();
            facts.AudioResolves = AudioResolves(library, asset, source.Identifier);
            var indexes = audio.Indexes ?? Array.Empty<float>();
            facts.Indexes = indexes.Select(i => (double)i).ToArray();
            facts.Volume = audio.Volume;
            return facts;
        }

        internal static Task<LoadedAssetReference<AudioClip>> LoadAudio(BellSource source, CancellationToken token) {
            var asset = ((BellDefinition)source.Definition).Audio.Audio;
            return Current().LoadAssetAsync<AudioClip>(new AssetLocator(asset, source.Identifier), token);
        }

        static bool AudioResolves(IContentLibrary library, AssetReference asset, string identifier) {
            try {
                return library.TryResolveAssetReference(new AssetLocator(asset, identifier), out _);
            } catch {
                return false;
            }
        }

        static BellSource Source<T>(TypedContainerItem<T> item) where T : ObjectDefinition {
            return new BellSource { Identifier = item.Identifier, Definition = item.Definition, Name = item.Metadata?.Name };
        }
    }
}
