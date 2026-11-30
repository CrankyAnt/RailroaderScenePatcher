// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // A bell definition of the content library, as the bell pattern resolves it.
    internal sealed class BellSource {
        internal string Identifier, Name;
        internal object Definition;
    }
    // The runtime state of one added bell, on its player's GameObject: the observer of its controller's bell key, the
    // pending audio load and the loaded audio reference it owns. Release gives up all three and is safe to repeat; it runs on
    // removal, on a failed construction and when Unity destroys the bell with its scene.
    internal sealed class OwnedBell : MonoBehaviour {
        internal Component Player;
        internal IDisposable Observer;
        internal CancellationTokenSource Cancel;
        internal IDisposable AudioReference;
        internal double[] Indexes = new double[0];
        internal float Volume = 1;
        internal string LoadProblem;
        internal bool Loaded, Released;
        internal int Signals;
        // The supplying mod's scope, the equipment ID and the controller path, which a load failure's warning names.
        internal string Scope, Id, ControllerPath;
        internal FieldInfo PlayField;
        internal Func<object, bool> ReadBool;
        // Configures the player with the loaded clip again. The player destroys the clips it split when it is disabled and
        // does not split them again when enabled, so a bell enabled again after its controller was disabled reconfigures.
        internal Action Reconfigure;
        // Raises the warning of a failure that leaves the bell silent.
        internal Action<OwnedBell, string> Fail;
        bool enabledOnce;
        // Whichever of this component and the player Unity enables first, one Loop coroutine runs: Configure stops a running
        // Loop before it starts another, and starts none while the player is not yet enabled, whose own OnEnable then starts
        // the one Loop with the clips Configure set.
        void OnEnable() {
            if (enabledOnce && Loaded && !Released && Reconfigure != null) { try { Reconfigure(); } catch (Exception e) { Fail?.Invoke(this, e.GetBaseException().Message); } }
            enabledOnce = true;
        }
        // The controller's bell key changed, or its current value at subscription.
        internal void Signal(object value) {
            Signals++;
            if (Released || Player == null) return;
            PlayField.SetValue(Player, ReadBool(value));
        }
        internal void Release() {
            if (Released) return;
            Released = true;
            try { if (Player != null) PlayField.SetValue(Player, false); } catch { }
            try { Observer?.Dispose(); } catch { }
            Observer = null;
            try { Cancel?.Cancel(); } catch { }
            try { Cancel?.Dispose(); } catch { }
            Cancel = null;
            try { AudioReference?.Dispose(); } catch { }
            AudioReference = null;
        }
        void OnDestroy() => Release();
    }
    // Relays a native observer callback of value type T to a bell.
    internal sealed class BellRelay<T> {
        readonly Action<object> target;
        public BellRelay(Action<object> target) { this.target = target; }
        public void Invoke(T value) => target(value);
    }
    // A selection follows its controller when Railroader replaces the controller's bell player.
    internal sealed class NativeCrossingBellSelection : MonoBehaviour {
        internal string Identifier;
        internal CancellationTokenSource Cancel;
        internal IDisposable AudioReference;
        internal UnityEngine.Object Clip;
        internal BellFacts Facts;
        internal Component ConfiguredPlayer;
        internal object ConfiguredDefaultReference;
        internal Action Refresh;
        void LateUpdate() => Refresh?.Invoke();
        internal void Release() {
            Identifier = null;
            Refresh = null;
            if (Cancel != null) {
                try { Cancel.Cancel(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell load cancellation failed: " + e); }
                Cancel.Dispose();
                Cancel = null;
            }
            try { AudioReference?.Dispose(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell audio release failed: " + e); }
            AudioReference = null;
            Clip = null;
        }
        void OnDestroy() => Release();
    }
    // The controller-bound bell pattern of the game's crossing bell. Track.Crossings.GradeCrossingController creates a child
    // Audio.IntegerLoopingPlayer, resolves its bell definition through TrainController.Shared.ContentLibrary, loads the
    // definition's audio with PrefabStoreExtensions.LoadAssetAsync<AudioClip>, configures the player with the clip, indexes
    // and volume, keeps and later disposes the loaded reference, and sets the player's play field and its key-value object's
    // bell key from the lights state. Locomotive bells (Audio.BellController) load their definition the same way. An added
    // bell is a separate player beneath the controller that follows the same route with a definition of its own, holds its own
    // loaded reference and observes the controller's bell key, so the controller drives it without knowing it. Its sources are
    // the bell definitions the game uses at grade crossings: the one the controller loads, named by its
    // DefaultCrossingBellIdentifier constant.
    internal sealed class CrossingBells {
        const string PlayerType = "Audio.IntegerLoopingPlayer", DefinitionType = "Model.Definition.Data.BellDefinition", ObjectDefinitionType = "Model.Definition.Data.ObjectDefinition",
            ProviderType = "Model.Database.IDefinitionProvider", LibraryType = "Model.Database.IContentLibrary", LocatorType = "Model.Database.AssetLocator",
            ReferenceType = "Model.Definition.Data.AssetReference", StoreExtensions = "Model.Database.PrefabStoreExtensions", TrainType = "TrainController",
            GroupType = "Audio.AudioController+Group", DistanceType = "Audio.AudioDistance", OwnerType = "KeyValue.Runtime.KeyValueObject", ValueType = "KeyValue.Runtime.Value", ClipType = "UnityEngine.AudioClip";
        readonly Type player, definition, objectDefinition, locator, reference, train, owner, value, clip;
        readonly MethodInfo allOfType, tryGet, resolve, load, observe, configure;
        readonly ConstructorInfo locatorFromReference;
        readonly FieldInfo play, mixerGroup, priority, audioDistance, controllerPlayer, controllerReference;
        readonly PropertyInfo boolValue;
        readonly object bellGroup, distant;
        internal string Key { get; }
        // The bell sources: the identifiers of the bell definitions the game's crossing controllers load.
        internal IReadOnlyList<string> Sources { get; }
        readonly Type controllerType;
        // Raises a warning with a key, a message and the originator it is about; null logs it to the Unity log.
        internal Action<string, string, string> Warn;
        internal CrossingBells(Type controller) {
            controllerType = controller;
            player = Need(PlayerType); definition = Need(DefinitionType); objectDefinition = Need(ObjectDefinitionType); locator = Need(LocatorType); reference = Need(ReferenceType);
            train = Need(TrainType); owner = Need(OwnerType); value = Need(ValueType); clip = Need(ClipType);
            var provider = Need(ProviderType); var library = Need(LibraryType);
            allOfType = provider.GetMethod("AllDefinitionInfosOfType", Native.Flags) ?? throw new MissingMethodException(ProviderType, "AllDefinitionInfosOfType");
            tryGet = provider.GetMethod("TryGetDefinitionInfo", Native.Flags) ?? throw new MissingMethodException(ProviderType, "TryGetDefinitionInfo");
            resolve = library.GetMethod("TryResolveAssetReference", Native.Flags) ?? throw new MissingMethodException(LibraryType, "TryResolveAssetReference");
            load = Need(StoreExtensions).GetMethods(Native.Flags).SingleOrDefault(m => m.Name == "LoadAssetAsync" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == locator)
                ?? throw new MissingMethodException(StoreExtensions, "LoadAssetAsync");
            locatorFromReference = locator.GetConstructor(new[] { reference, typeof(string) }) ?? throw new MissingMethodException(LocatorType, ".ctor");
            observe = owner.GetMethods(Native.Flags).SingleOrDefault(m => m.Name == "Observe" && m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[2].ParameterType == typeof(bool))
                ?? throw new MissingMethodException(OwnerType, "Observe");
            if (observe.GetParameters()[1].ParameterType != typeof(Action<>).MakeGenericType(value) || !typeof(IDisposable).IsAssignableFrom(observe.ReturnType)) throw new InvalidOperationException("KeyValueObject.Observe changed");
            boolValue = value.GetProperty("BoolValue", Native.Flags) ?? throw new MissingMemberException(ValueType, "BoolValue");
            configure = player.GetMethods(Native.Flags).SingleOrDefault(m => m.Name == "Configure" && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { clip, typeof(float[]), typeof(float) }))
                ?? throw new MissingMethodException(PlayerType, "Configure");
            play = Field(player, "play"); mixerGroup = Field(player, "mixerGroup"); priority = Field(player, "priority"); audioDistance = Field(player, "audioDistance");
            controllerPlayer = Field(controller, "_bellPlayer"); controllerReference = Field(controller, "_audioLoadReference");
            if (play.FieldType != typeof(bool) || priority.FieldType != typeof(int)) throw new InvalidOperationException("IntegerLoopingPlayer fields changed");
            bellGroup = Need(GroupType).GetField("LocomotiveBell", Native.Flags)?.GetValue(null) ?? throw new MissingFieldException(GroupType, "LocomotiveBell");
            distant = Enum.Parse(Need(DistanceType), "Distant");
            if (train.GetProperty("Shared", Native.Flags) == null || train.GetProperty("ContentLibrary", Native.Flags) == null) throw new MissingMemberException(TrainType, "Shared or ContentLibrary");
            var key = controller.GetField("KeyBell", Native.Flags);
            if (key == null || !key.IsLiteral || !(key.GetRawConstantValue() is string bell) || String.IsNullOrEmpty(bell)) throw new MissingFieldException(controller.FullName, "KeyBell");
            Key = bell;
            var crossingBell = controller.GetField("DefaultCrossingBellIdentifier", Native.Flags);
            if (crossingBell == null || !crossingBell.IsLiteral || !(crossingBell.GetRawConstantValue() is string identifier) || String.IsNullOrEmpty(identifier)) throw new MissingFieldException(controller.FullName, "DefaultCrossingBellIdentifier");
            Sources = new[] { identifier };
        }
        static Type Need(string name) => Native.Type(name) ?? throw new TypeLoadException(name + " unavailable");
        static FieldInfo Field(Type type, string name) => type.GetField(name, Native.Flags) ?? throw new MissingFieldException(type.FullName, name);
        object Library() {
            var shared = Native.Read(train, "Shared") ?? throw new InvalidOperationException("The train controller is not loaded, so the content library is unavailable");
            return Native.Read(shared, "ContentLibrary") ?? throw new InvalidOperationException("The content library is unavailable");
        }
        // Every bell definition the content library holds.
        internal IReadOnlyList<BellSource> All() => All(Library());
        IReadOnlyList<BellSource> All(object library) {
            var items = (IEnumerable)allOfType.MakeGenericMethod(definition).Invoke(library, null);
            return items.Cast<object>().Select(Source).OrderBy(b => b.Identifier, StringComparer.Ordinal).ToList();
        }
        static BellSource Source(object item) {
            var metadata = Native.Read(item, "Metadata");
            return new BellSource { Identifier = (string)Native.Read(item, "Identifier"), Definition = Native.Read(item, "Definition"), Name = metadata == null ? null : Native.Read(metadata, "Name") as string };
        }
        // The definitions under the identifier: its bell definitions, or a definition of another kind for the pattern to
        // reject. The content library keys definitions by identifier, so at most one is found. Nothing is loaded.
        internal IReadOnlyList<BellSource> Resolve(string identifier) {
            var bells = All().Where(b => b.Identifier == identifier).ToList();
            if (bells.Count > 0) return bells;
            var other = Find(Library(), identifier);
            return other == null ? Array.Empty<BellSource>() : new[] { other };
        }
        BellSource Find(object library, string identifier) {
            var args = new object[] { identifier, null };
            return (bool)tryGet.MakeGenericMethod(objectDefinition).Invoke(library, args) && args[1] != null ? Source(args[1]) : null;
        }
        static MethodInfo FindStore(object library) => library.GetType().GetMethod("TryGetStoreForDefinition", Native.Flags)
                ?? throw new MissingMethodException(library.GetType().FullName, "TryGetStoreForDefinition");
        static bool FromModPack(object library, MethodInfo findStore, string identifier) {
            var args = new object[] { identifier, null };
            return (bool)findStore.Invoke(library, args) && args[1] != null
                && Native.Read(args[1], "Identifier") is string pack && !pack.StartsWith("rr/", StringComparison.Ordinal);
        }
        internal IReadOnlyList<CrossingBellOption> Options(GameObject destination) {
            var library = Library();
            var findStore = FindStore(library);
            return All(library).Where(source => source.Identifier != Sources[0] && FromModPack(library, findStore, source.Identifier)
                    && BellPattern.Problem(Facts(source, destination, true, library)) == null)
                .Select(source => new CrossingBellOption(source.Identifier, source.Name)).ToArray();
        }
        // What the bell pattern reads from the definition and the destination controller.
        internal BellFacts Facts(BellSource source, GameObject destination) => Facts(source, destination, false, Library());
        BellFacts Facts(BellSource source, GameObject destination, bool selectedSource, object library) {
            var facts = new BellFacts { DestinationKeyValueObjects = destination.GetComponents(owner).Length, Kind = Native.Read(source.Definition, "Kind") as string, CrossingBell = selectedSource || Sources.Contains(source.Identifier) };
            if (facts.Kind != "Bell") return facts;
            var audio = Native.Read(source.Definition, "Audio");
            var asset = audio == null ? null : Native.Read(audio, "Audio");
            facts.AudioNamed = asset != null && !(bool)Native.Read(asset, "IsEmpty");
            if (!facts.AudioNamed) return facts;
            facts.Audio = asset.ToString();
            try {
                var args = new[] { locatorFromReference.Invoke(new[] { asset, source.Identifier }), null };
                facts.AudioResolves = (bool)resolve.Invoke(library, args);
            } catch (TargetInvocationException) { facts.AudioResolves = false; }
            facts.Indexes = ((Native.Read(audio, "Indexes") as float[]) ?? new float[0]).Select(i => (double)i).ToArray();
            facts.Volume = Convert.ToDouble(Native.Read(audio, "Volume"));
            return facts;
        }
        // Builds the player on its own child of the disabled wrapper, binds it to the controller's bell key and starts loading
        // the definition's audio into a reference the bell owns. The caller enables the wrapper. Throws, releasing what it
        // took, when the audio cannot be requested.
        internal GameObject Construct(GameObject wrapper, GameObject destination, BellSource source, string scope, string id) {
            var facts = Facts(source, destination);
            // The player is named after its source, as a light or gate copy keeps its device's name.
            var go = new GameObject(EquipmentSource.ForDefinition(source.Identifier).StoredName(source.Name)) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(wrapper.transform, false);
            var bell = go.AddComponent<OwnedBell>();
            try {
                var component = go.AddComponent(player);
                mixerGroup.SetValue(component, bellGroup); priority.SetValue(component, EquipmentAddition.BellPriority); audioDistance.SetValue(component, distant); play.SetValue(component, false);
                bell.Player = component; bell.PlayField = play; bell.ReadBool = v => (bool)boolValue.GetValue(v, null);
                bell.Scope = scope; bell.Id = id; bell.ControllerPath = destination.scene.name + "/" + BoardScene.PathOf(destination.transform); bell.Fail = Failed;
                bell.Indexes = facts.Indexes; bell.Volume = (float)facts.Volume;
                var keyOwner = destination.GetComponent(owner) ?? throw new InvalidOperationException("The crossing controller has no key-value object");
                var relayType = typeof(BellRelay<>).MakeGenericType(value);
                var relay = Activator.CreateInstance(relayType, (Action<object>)bell.Signal);
                var callback = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(value), relay, relayType.GetMethod("Invoke"));
                bell.Observer = (IDisposable)observe.Invoke(keyOwner, new object[] { Key, callback, true });
                if (SynchronizationContext.Current == null) throw new InvalidOperationException("Audio must be loaded on the game's main thread");
                var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
                bell.Cancel = new CancellationTokenSource();
                var task = LoadAudio(source, bell.Cancel.Token);
                task.ContinueWith(t => Loaded(bell, t), CancellationToken.None, TaskContinuationOptions.None, scheduler);
                return go;
            } catch {
                bell.Release();
                throw;
            }
        }
        Task LoadAudio(BellSource source, CancellationToken token) {
            var asset = Native.Read(Native.Read(source.Definition, "Audio"), "Audio");
            try { return (Task)load.MakeGenericMethod(clip).Invoke(null, new[] { Library(), locatorFromReference.Invoke(new[] { asset, source.Identifier }), token }); }
            catch (TargetInvocationException e) { throw new InvalidOperationException("Its audio cannot be loaded: " + PatcherLog.Reason(e), e); }
        }
        // On the main thread after the load ends: a bell that was released meanwhile disposes the late reference at once.
        void Loaded(OwnedBell bell, Task task) {
            var result = task.Status == TaskStatus.RanToCompletion ? Native.Read(task, "Result") as IDisposable : null;
            if (bell == null || bell.Released) { _ = task.Exception; try { result?.Dispose(); } catch { } return; }
            if (task.IsCanceled) { Failed(bell, "the audio load was cancelled"); return; }
            if (task.IsFaulted) { Failed(bell, task.Exception?.GetBaseException().Message ?? "the audio load failed"); return; }
            if (result == null) { Failed(bell, "no audio reference was returned after loading"); return; }
            try {
                var audio = Native.Read(result, "Asset") as UnityEngine.Object;
                if (audio == null) throw new InvalidOperationException("the loaded audio clip is missing");
                var problem = BellPattern.ClipProblem(Convert.ToInt32(Native.Read(audio, "samples")), Convert.ToInt32(Native.Read(audio, "frequency")), bell.Indexes);
                if (problem != null) throw new InvalidOperationException(problem);
                bell.AudioReference = result;
                var indexes = bell.Indexes.Select(i => (float)i).ToArray();
                // Configure restarts the player's one Loop coroutine; see OwnedBell.OnEnable.
                bell.Reconfigure = () => configure.Invoke(bell.Player, new object[] { audio, indexes, bell.Volume });
                bell.Reconfigure();
                bell.Loaded = true;
            } catch (Exception e) {
                bell.AudioReference = null;
                try { result.Dispose(); } catch { }
                Failed(bell, PatcherLog.Reason(e));
            }
        }
        // A failure after the apply leaves the bell built and silent: its state names the reason, and one warning per bell
        // names its mod, ID, controller and reason in the game's log, attributed to the supplying mod's scene patch file.
        void Failed(OwnedBell bell, string reason) {
            bell.LoadProblem = reason;
            var message = "Crossing bell " + bell.Id + " from mod " + bell.Scope + " at " + bell.ControllerPath + " stays silent because its audio failed to load. Reason: " + reason
                + ". Report this to the mod author.";
            try {
                if (Warn != null) Warn("bell-audio/" + bell.Scope + "/" + bell.Id + "/" + bell.ControllerPath, message, bell.Scope + ":Data/scene-patches.json");
                else PatcherLog.Warning(message);
            } catch (Exception e) { PatcherLog.Warning(message); PatcherLog.Debug(() => "Crossing bell warning delivery failed: " + e); }
        }
        // Configures a controller's own bell player again with the clip the controller loaded, its definition's indexes
        // and volume: what GradeCrossingController.LoadBellAudio does once. A player that was disabled destroyed the
        // clips it split and splits none when it is enabled, so an existing bell needs this before it is enabled
        // again: called on the inactive player, Configure sets the clips and starts no loop.
        // While the controller's audio still loads there is nothing to do: the controller configures the player itself.
        internal void ReconfigureNative(GameObject controllerObject) {
            if (controllerObject == null || controllerObject.GetComponent(controllerType) == null) throw new InvalidOperationException("The crossing controller of this bell no longer exists");
            var native = NativeBell(controllerObject);
            var reference = DefaultReference(controllerObject);
            var audio = AudioClip(reference);
            if (native == null || audio == null) return;
            var selection = Selection(controllerObject);
            if (!ConfigureSelection(selection, native, reference, audio)) ConfigureDefault(controllerObject, native, audio);
        }
        object DefaultReference(GameObject destination) => controllerReference.GetValue(destination.GetComponent(controllerType));
        static UnityEngine.Object AudioClip(object reference) => reference == null ? null : Native.Read(reference, "Asset") as UnityEngine.Object;
        void ConfigureDefault(GameObject destination, Component native, UnityEngine.Object audio, bool silent = false) {
            var identifier = Sources[0];
            var source = Find(Library(), identifier) ?? throw new InvalidOperationException("The crossing bell definition " + identifier + " is not in the content library");
            Configure(native, audio, Facts(source, destination), silent);
        }
        void Configure(Component native, UnityEngine.Object audio, BellFacts facts, bool silent = false) => configure.Invoke(native,
            new object[] { audio, facts.Indexes.Select(i => (float)i).ToArray(), silent ? 0f : (float)facts.Volume });
        bool ConfigureSelection(NativeCrossingBellSelection selection, Component native, object defaultReference, UnityEngine.Object defaultAudio) {
            if (selection == null) return false;
            // Configure stops any scheduled sound and keeps the player under the controller's normal play signal.
            if (selection.Identifier == CrossingBellChoice.None) ConfigureDefault(selection.gameObject, native, defaultAudio, true);
            else if (selection.Clip != null) Configure(native, selection.Clip, selection.Facts);
            else return false;
            selection.ConfiguredPlayer = native;
            selection.ConfiguredDefaultReference = defaultReference;
            return true;
        }
        static NativeCrossingBellSelection Selection(GameObject destination) => destination.GetComponents<NativeCrossingBellSelection>()
            .FirstOrDefault(selection => selection.Identifier != null);
        internal string Selected(GameObject destination) => Selection(destination)?.Identifier ?? CrossingBellChoice.Default;

        internal void CheckChoice(GameObject destination, string identifier) => ResolveChoice(destination, identifier, out _);
        BellSource ResolveChoice(GameObject destination, string identifier, out BellFacts facts) {
            facts = null;
            if (identifier == null || identifier == CrossingBellChoice.Default || identifier == CrossingBellChoice.None) return null;
            var library = Library();
            var source = Find(library, identifier) ?? throw CrossingBellChoice.Missing(identifier);
            facts = Facts(source, destination, true, library);
            var problem = BellPattern.Problem(facts);
            if (problem == null && (identifier == Sources[0] || !FromModPack(library, FindStore(library), identifier)))
                problem = "it is supplied by the game";
            if (problem != null) {
                var message = "Bell definition " + identifier + " is unavailable because " + problem + ". Choose another bell sound.";
                throw new InvalidPatchDefinitionException(message, message);
            }
            return source;
        }
        internal void Select(GameObject destination, string identifier) {
            identifier = identifier ?? CrossingBellChoice.Default;
            var previous = Selection(destination);
            if ((previous?.Identifier ?? CrossingBellChoice.Default) == identifier) return;
            var source = ResolveChoice(destination, identifier, out var facts);
            NativeCrossingBellSelection selection = null;
            if (identifier != CrossingBellChoice.Default) {
                selection = destination.AddComponent<NativeCrossingBellSelection>();
                selection.Identifier = identifier;
                selection.Facts = facts;
                selection.Refresh = () => RefreshSelection(selection, source);
            }
            try {
                // A previously inactive controller can be unloaded without Unity invoking OnDestroy. Start the load only
                // for a component that has become active, so an inactive selection holds no asset reference or pending load.
                if (selection != null && selection.isActiveAndEnabled && source != null) StartLoad(selection, source);
                var native = NativeBell(destination);
                var defaultReference = DefaultReference(destination);
                var defaultAudio = AudioClip(defaultReference);
                if (native != null && defaultAudio != null) {
                    try {
                        if (!ConfigureSelection(selection, native, defaultReference, defaultAudio) && previous?.ConfiguredPlayer == native)
                            ConfigureDefault(destination, native, defaultAudio);
                    } catch {
                        try {
                            if (!ConfigureSelection(previous, native, defaultReference, defaultAudio)) ConfigureDefault(destination, native, defaultAudio);
                        } catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore the crossing bell sound.", e); }
                        throw;
                    }
                }
            } catch {
                Retire(selection);
                throw;
            }
            Retire(previous);
        }
        static void Retire(NativeCrossingBellSelection selection) {
            if (selection == null) return;
            selection.Release();
            UnityEngine.Object.Destroy(selection);
        }
        void StartLoad(NativeCrossingBellSelection selection, BellSource source) {
            var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
            selection.Cancel = new CancellationTokenSource();
            LoadAudio(source, selection.Cancel.Token).ContinueWith(task => LoadSelection(selection, task), CancellationToken.None, TaskContinuationOptions.None, scheduler);
        }
        void LoadSelection(NativeCrossingBellSelection selection, Task task) {
            IDisposable result = null;
            try {
                result = task.Status == TaskStatus.RanToCompletion ? Native.Read(task, "Result") as IDisposable : null;
                if (selection == null || selection.Refresh == null) { _ = task.Exception; return; }
                if (task.IsFaulted) throw task.Exception.GetBaseException();
                if (result == null) throw new InvalidOperationException("no audio reference was returned");
                var audio = AudioClip(result);
                if (audio == null) throw new InvalidOperationException("the loaded audio clip is missing");
                var problem = BellPattern.ClipProblem(Convert.ToInt32(Native.Read(audio, "samples")), Convert.ToInt32(Native.Read(audio, "frequency")), selection.Facts.Indexes);
                if (problem != null) throw new InvalidOperationException(problem);
                selection.Clip = audio;
                selection.AudioReference = result;
                result = null;
            } catch (Exception e) {
                if (selection != null && selection.Refresh != null) SelectionFailed(selection, e);
            } finally {
                try { result?.Dispose(); } catch (Exception e) { PatcherLog.Debug(() => "Crossing bell audio release failed: " + e); }
            }
        }
        void RefreshSelection(NativeCrossingBellSelection selection, BellSource source) {
            try {
                if (source != null && selection.Cancel == null) StartLoad(selection, source);
                var destination = selection.gameObject;
                var native = NativeBell(destination);
                if (native == null) return;
                // The game configures its default player when this reference arrives. Wait for it before applying the choice.
                var defaultReference = DefaultReference(destination);
                if (native == selection.ConfiguredPlayer && ReferenceEquals(defaultReference, selection.ConfiguredDefaultReference)) return;
                var defaultAudio = AudioClip(defaultReference);
                if (defaultAudio == null) return;
                try { ConfigureSelection(selection, native, defaultReference, defaultAudio); }
                catch {
                    try { ConfigureDefault(destination, native, defaultAudio); }
                    catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore the game's crossing bell sound.", e); }
                    throw;
                }
            } catch (Exception e) { SelectionFailed(selection, e); }
        }
        static void SelectionFailed(NativeCrossingBellSelection selection, Exception error) {
            var message = "The patcher couldn't set crossing bell sound " + selection.Identifier + " at " + BoardScene.PathOf(selection.transform)
                + ". Report this to the mod author.";
            Retire(selection);
            PatcherLog.Warning(message, error);
        }
        // Why a present bell is not built, bound and loaded as the pattern requires, or null. A load still running is no
        // problem; the status says it.
        internal string Problem(OwnedBell bell, GameObject controller) {
            if (bell == null || bell.Player == null) return "its bell player is missing";
            if (bell.LoadProblem != null) return "its audio failed to load: " + bell.LoadProblem;
            if (bell.Released || bell.Observer == null) return "it does not observe its crossing controller's bell key";
            if (controller == null || controller.GetComponents(owner).Length != 1) return "its crossing controller is missing or does not have exactly one key-value object";
            if (!ReferenceEquals(mixerGroup.GetValue(bell.Player), bellGroup) || !Equals(audioDistance.GetValue(bell.Player), distant)) return "its player is not configured as a crossing bell";
            return null;
        }
        // The bell's state beside the crossing's own bell, so the panel compares them: ringing with the number of its audio
        // sources that play, or quiet. The private source list and native player are read for this display only.
        internal string Status(OwnedBell bell, GameObject controller) {
            if (bell == null || bell.Player == null) return "bell player is missing";
            if (bell.LoadProblem != null) return "audio failed to load";
            if (!bell.Loaded) return "loading audio";
            return "audio loaded. Added bell is " + Ringing(bell.Player) + ". The crossing's own bell is " + Ringing(NativeBell(controller));
        }
        Component NativeBell(GameObject controller) {
            var component = controller == null ? null : controller.GetComponent(controllerType);
            return component == null ? null : controllerPlayer.GetValue(component) as Component;
        }
        string Ringing(Component component) {
            if (component == null) return "unreadable";
            if (!(bool)play.GetValue(component)) return "quiet";
            try {
                var sources = (Native.Read(component, "_sources") as IEnumerable)?.Cast<object>().ToList();
                return sources == null ? "ringing" : "ringing, " + sources.Count(s => Native.Read(s, "isPlaying") is bool on && on) + " of " + sources.Count + " audio sources playing";
            } catch { return "ringing"; }
        }
    }
}
