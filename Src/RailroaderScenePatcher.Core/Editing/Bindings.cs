// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    public sealed class TrackLocation {
        public TrackLocation(string segment, string end, double distance) { Segment = segment; End = end; Distance = distance; }
        public string Segment { get; }
        public string End { get; }
        public double Distance { get; }
        // Native locations store the distance in single precision.
        internal const double DistanceTolerance = 0.001;
        internal static bool Same(TrackLocation a, TrackLocation b) =>
            a == null ? b == null
                : b != null && a.Segment == b.Segment && a.End == b.End && Math.Abs(a.Distance - b.Distance) <= DistanceTolerance;
        public override string ToString() => Segment + "|" + End + "|" + Distance.ToString("R", CultureInfo.InvariantCulture);
        public string Display => Segment + " / " + (End ?? "").ToLowerInvariant() + " / " + ShownNumber.Text(Distance);
    }
    public sealed class MarkerBinding {
        public static readonly MarkerBinding Detached = new MarkerBinding(null);
        MarkerBinding(TrackLocation location) { Location = location; }
        public static MarkerBinding At(TrackLocation location) =>
            new MarkerBinding(location ?? throw new ArgumentNullException(nameof(location)));
        internal static MarkerBinding Of(TrackLocation location) => location == null ? Detached : At(location);
        public TrackLocation Location { get; }
        public bool IsDetached => Location == null;
        internal static bool Same(MarkerBinding a, MarkerBinding b) =>
            a == null ? b == null : b != null && TrackLocation.Same(a.Location, b.Location);
        public override string ToString() => IsDetached ? "detached" : Location.ToString();
    }
    public sealed class MarkerRegistration {
        public MarkerRegistration(string bucket, TrackLocation location, bool holdsMarker, object owner = null,
            string ownerName = null, TargetIdentity ownerIdentity = null) {
            Bucket = bucket; Location = location; HoldsMarker = holdsMarker;
            Owner = owner; OwnerName = ownerName; OwnerIdentity = ownerIdentity;
        }
        public string Bucket { get; }
        public TrackLocation Location { get; }
        public bool HoldsMarker { get; }
        public object Owner { get; }
        public string OwnerName { get; }
        public TargetIdentity OwnerIdentity { get; }
    }
    public sealed class MarkerIdHolder {
        public MarkerIdHolder(object handle, string name, bool registers, TargetIdentity identity = null) {
            Handle = handle ?? throw new ArgumentNullException(nameof(handle));
            Name = name; Registers = registers; Identity = identity;
        }
        public object Handle { get; }
        public string Name { get; }
        public bool Registers { get; }
        public TargetIdentity Identity { get; }
    }
    // Duplicate marker IDs share graph removal, so edits affecting registration are refused until repaired.
    public sealed class MarkerIdHolders {
        const string Reason = "The game registers these markers under the same ID. Changing one can unregister them all. "
            + "Set a replacement marker ID before changing whether the marker is enabled, what it binds to, or what it follows.";
        readonly MarkerRegistration[] registrations;
        public MarkerIdHolders(string id, IEnumerable<MarkerIdHolder> holders) : this(id, holders, null) { }
        MarkerIdHolders(string id, IEnumerable<MarkerIdHolder> holders, MarkerRegistration[] registrations) {
            Id = id;
            Holders = Array.AsReadOnly((holders ?? Enumerable.Empty<MarkerIdHolder>()).Where(h => h != null)
                .GroupBy(h => h.Handle).Select(g => g.First())
                .OrderBy(h => h.Name ?? "", StringComparer.Ordinal).ToArray());
            this.registrations = registrations ?? new MarkerRegistration[0];
        }
        // Include unloaded owners from graph registrations so duplicate checks cover them.
        public MarkerIdHolders With(IEnumerable<MarkerRegistration> entries) {
            var all = (entries ?? Enumerable.Empty<MarkerRegistration>()).Where(e => e != null).ToArray();
            var owners = all.Where(e => e.Owner != null && !Holders.Any(h => ReferenceEquals(h.Handle, e.Owner)))
                .Select(e => new MarkerIdHolder(e.Owner, e.OwnerName ?? "a scene marker that is not loaded", true, e.OwnerIdentity));
            return new MarkerIdHolders(Id, Holders.Concat(owners), all);
        }
        public string Id { get; }
        public IReadOnlyList<MarkerIdHolder> Holders { get; }
        public bool Duplicate => Holders.Count > 1;
        // Orders inspected marker first, then active holders (registrations at risk), then inactive.
        public IReadOnlyList<MarkerIdHolder> Ordered(object self) =>
            Holders.OrderBy(h => ReferenceEquals(h.Handle, self) ? 0 : h.Registers ? 1 : 2).ToArray();
        static string Activity(MarkerIdHolder holder) => holder.Registers ? "active" : "inactive";
        string Names(object self) => Prose.Join(Ordered(self).Select(h => h.Name + " (" + Activity(h) + ")"));
        public string Refusal(object self) => "Duplicate marker ID " + Id + " is used by " + Holders.Count
            + " scene markers, " + Names(self) + ". " + Reason;
        public string DependencySummary(bool offer = false) => ReferenceReadout.Id(ReferenceKind.Marker, Id, ReferenceStatus.Ambiguous)
            + " is used by " + Holders.Count + " scene markers. " + Reason + (offer ? " " + ReplacementMarkerIds.Offer : "");
        public string Problem(object self, bool repairable, bool? enabled = null) {
            var holder = Holders.FirstOrDefault(h => ReferenceEquals(h.Handle, self));
            if (!repairable || !Duplicate || holder == null || !(enabled ?? holder.Registers)) return null;
            var others = Holders.Count - 1;
            return ReferenceReadout.Id(ReferenceKind.Marker, Id, ReferenceStatus.Ambiguous) + " is shared with "
                + (others == 1 ? "1 other scene marker" : others + " other scene markers") + ". " + ReplacementMarkerIds.Offer;
        }
        // Reloading re-registers duplicate IDs identically, so Mismatch omits reload advice.
        public string Mismatch(object self, string difference) =>
            "The marker's state does not match its location and activity (" + difference + "). " + Refusal(self);
        public IReadOnlyList<string> Dependencies(object self, bool offer = false) {
            if (!Duplicate) return Array.Empty<string>();
            var lines = new List<string> { "Duplicate marker ID " + Id + " is used by " + Holders.Count + " scene markers. " + Reason
                + (offer ? " " + ReplacementMarkerIds.Offer : "") };
            foreach (var holder in Ordered(self)) {
                var own = registrations.Where(e => ReferenceEquals(e.Owner, holder.Handle)).Select(Place).ToArray();
                lines.Add((ReferenceEquals(holder.Handle, self) ? "This marker" : holder.Name) + " is " + Activity(holder) + " and "
                    + (own.Length == 0 ? "has no registration under " + Id + "."
                        : "has the registration under " + Id + " at " + String.Join(" and ", own) + "."));
            }
            foreach (var entry in registrations.Where(e => e.Owner == null))
                lines.Add("An object that is not a scene marker has the registration under " + Id + " at " + Place(entry) + ".");
            return lines;
        }
        static string Place(MarkerRegistration entry) => entry.Location?.Display ?? entry.Bucket;
    }
    public sealed class ReferenceField {
        readonly Func<object, object> readOwner;
        public ReferenceField(string name, bool relevant, Func<object> read, bool serialized = true) {
            Serialized = serialized; Name = name; Relevant = relevant;
            Read = read ?? throw new ArgumentNullException(nameof(read));
        }
        ReferenceField(string name, bool relevant, Func<object, object> readOwner, bool serialized) {
            Serialized = serialized; Name = name; Relevant = relevant;
            this.readOwner = readOwner ?? throw new ArgumentNullException(nameof(readOwner));
        }
        // One field shared by every owner of a type: the reader takes the owner, so no per-owner closure is needed.
        public static ReferenceField ForOwner(string name, bool relevant, Func<object, object> readOwner, bool serialized = true) =>
            new ReferenceField(name, relevant, readOwner, serialized);
        public string Name { get; }
        public bool Relevant { get; }
        public Func<object> Read { get; }
        internal object ReadValue(object owner) => readOwner != null ? readOwner(owner) : Read();
        // Unity-serialized fields hold the scene state the map ships with; non-serialized fields hold runtime state.
        public bool Serialized { get; }
    }
    // Any unreadable relevant field/list marks the scan incomplete, conservatively refusing all targets.
    public sealed class ReferenceScan {
        // Unity serializes a writable instance field that is not marked NonSerialized and is public or marked SerializeField.
        public static bool IsSerialized(bool writableInstance, bool notSerialized, bool isPublic, bool serializeField) =>
            writableInstance && !notSerialized && (isPublic || serializeField);
        readonly Dictionary<object, List<KeyValuePair<object, string>>> holders =
            new Dictionary<object, List<KeyValuePair<object, string>>>(ByIdentity.Instance);
        readonly List<string> unreadable = new List<string>();
        ReferenceScan() { }
        // Observer sees every field once in owner/field order so callers avoid a second pass.
        public static ReferenceScan Of(IEnumerable<object> owners, Func<object, IEnumerable<ReferenceField>> fields,
            Func<object, bool> isTarget, Func<object, string> label,
            Action<object, ReferenceField, object, Exception> observe = null) {
            var walk = Begin(fields, isTarget, label, observe);
            foreach (var owner in owners) walk.Add(owner);
            return walk.Finish();
        }
        public static Walk Begin(Func<object, IEnumerable<ReferenceField>> fields, Func<object, bool> isTarget, Func<object, string> label,
            Action<object, ReferenceField, object, Exception> observe = null) => new Walk(fields, isTarget, label, observe);
        public sealed class Walk {
            readonly Func<object, IEnumerable<ReferenceField>> fields;
            readonly Func<object, bool> isTarget;
            readonly Func<object, string> label;
            readonly Action<object, ReferenceField, object, Exception> observe;
            ReferenceScan scan = new ReferenceScan();
            internal Walk(Func<object, IEnumerable<ReferenceField>> fields, Func<object, bool> isTarget,
                Func<object, string> label, Action<object, ReferenceField, object, Exception> observe) {
                this.fields = fields; this.isTarget = isTarget; this.label = label; this.observe = observe;
            }
            public void Add(object owner) {
                if (scan == null) throw new InvalidOperationException("The reference walk is finished");
                IReadOnlyList<ReferenceField> ownerFields;
                try {
                    var raw = fields(owner);
                    if (raw == null) throw new InvalidOperationException("Fields enumerable was null");
                    ownerFields = raw as IReadOnlyList<ReferenceField> ?? raw.ToList();
                } catch (Exception e) {
                    scan.unreadable.Add(label(owner) + ": fields unavailable: " + PatcherLog.Reason(e, useBaseException: true));
                    return;
                }
                for (var fi = 0; fi < ownerFields.Count; fi++) {
                    var field = ownerFields[fi];
                    if (!field.Relevant && observe == null) continue;
                    object value;
                    try { value = field.ReadValue(owner); }
                    catch (Exception e) {
                        observe?.Invoke(owner, field, null, e);
                        if (field.Relevant)
                            scan.unreadable.Add(label(owner) + "." + field.Name + ": " + PatcherLog.Reason(e, useBaseException: true));
                        continue;
                    }
                    observe?.Invoke(owner, field, value, null);
                    if (!field.Relevant || value == null) continue;
                    try {
                        if (value is System.Collections.IList list) {
                            for (var i = 0; i < list.Count; i++) {
                                var item = list[i];
                                if (item != null && isTarget(item)) RecordHolder(item, owner, field.Name);
                            }
                        } else if (IsListCached(value.GetType())) {
                            foreach (var item in (System.Collections.IEnumerable)value)
                                if (item != null && isTarget(item)) RecordHolder(item, owner, field.Name);
                        } else if (isTarget(value)) {
                            RecordHolder(value, owner, field.Name);
                        }
                    } catch (Exception e) {
                        scan.unreadable.Add(label(owner) + "." + field.Name + ": " + PatcherLog.Reason(e, useBaseException: true));
                    }
                }
            }
            void RecordHolder(object item, object owner, string fieldName) {
                if (!scan.holders.TryGetValue(item, out var refs)) scan.holders.Add(item, refs = new List<KeyValuePair<object, string>>());
                refs.Add(new KeyValuePair<object, string>(owner, fieldName));
            }
            public ReferenceScan Finish() {
                var finished = scan ?? throw new InvalidOperationException("The reference walk is finished");
                scan = null;
                return finished;
            }
        }
        static readonly Dictionary<Type, bool> listTypes = new Dictionary<Type, bool>();
        static bool IsListCached(Type type) {
            if (listTypes.TryGetValue(type, out var known)) return known;
            known = IsList(type);
            listTypes[type] = known;
            return known;
        }
        static bool IsList(Type type) => typeof(System.Collections.IList).IsAssignableFrom(type) || ListElement(type) != null;
        static Type ListElement(Type type) => type.IsArray ? type.GetElementType()
            : new[] { type }.Concat(type.GetInterfaces()).Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>))
                .Select(i => i.GetGenericArguments()[0]).FirstOrDefault();
        public static bool CanHold(Type fieldType, Type targetType) {
            if (fieldType.IsValueType || fieldType == typeof(string)) return false;
            if (targetType.IsAssignableFrom(fieldType) || fieldType.IsAssignableFrom(targetType)) return true;
            if (!IsList(fieldType)) return false;
            var element = ListElement(fieldType);
            return element == null || CanHold(element, targetType);
        }
        public bool Complete => unreadable.Count == 0;
        public IReadOnlyList<string> Unreadable => unreadable;
        public IReadOnlyList<KeyValuePair<object, string>> HoldersOf(object target) =>
            holders.TryGetValue(target, out var refs)
                ? (IReadOnlyList<KeyValuePair<object, string>>)refs : Array.Empty<KeyValuePair<object, string>>();
        public Refusal RefusalDetail(object target, Func<object, string, bool> allowed, Func<object, string> label) {
            if (!Complete) {
                return new Refusal(RefusalCode.References, "The direct-reference scan could not read " + unreadable.Count
                    + " field" + (unreadable.Count == 1 ? "" : "s") + ", first " + unreadable[0]
                    + ". The patcher could not check which other objects use this marker, so its binding cannot be changed");
            }
            var holder = HoldersOf(target).FirstOrDefault(h => !allowed(h.Key, h.Value));
            return holder.Key == null ? null
                : new Refusal(RefusalCode.Structure, label(holder.Key) + "." + holder.Value
                    + " references this marker; that consumer is not supported");
        }
        public string Refusal(object target, Func<object, string, bool> allowed, Func<object, string> label) =>
            RefusalDetail(target, allowed, label)?.Detail;
    }
    // Caches one ordered walk on first query; objects found before the first error match, others rethrow it.
    public sealed class HolderIndex {
        readonly Func<IEnumerable<object>> walk;
        HashSet<object> held;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo failure;
        HolderIndex(Func<IEnumerable<object>> walk) { this.walk = walk ?? throw new ArgumentNullException(nameof(walk)); }
        public static HolderIndex Lazy(Func<IEnumerable<object>> walk) => new HolderIndex(walk);
        public bool Holds(object target) {
            if (held == null) {
                held = new HashSet<object>(ByIdentity.Instance);
                try { foreach (var value in walk()) if (value != null) held.Add(value); }
                catch (Exception e) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
            }
            if (target != null && held.Contains(target)) return true;
            failure?.Throw();
            return false;
        }
    }
    // TrackRelativePosition subscribes to track-group events; explicit disable replaces activation with a hold.
    public sealed class GroupActivity {
        public GroupActivity(bool held, bool observing, string observedGroup, int subscriptions, bool locationResolves,
            string locationGroup, bool groupEnabled) {
            Held = held; Observing = observing; ObservedGroup = observedGroup; Subscriptions = subscriptions;
            LocationResolves = locationResolves; LocationGroup = locationGroup; GroupEnabled = groupEnabled;
        }
        public bool Held { get; }
        public bool Observing { get; }
        public string ObservedGroup { get; }
        public int Subscriptions { get; }
        public bool LocationResolves { get; }
        public string LocationGroup { get; }
        public bool GroupEnabled { get; }
    }
    public interface ITrackMarkerWorld : IDisableRefusal {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        string PatternProblem(object marker);
        TrackLocation Location(object marker);
        IReadOnlyList<double> SegmentLengths(string segment);
        IReadOnlyList<MarkerRegistration> Registrations(object marker);
        MarkerIdHolders IdHolders(object marker);
        bool Registers(object marker);
        // Writes serialized location and dependent caches without changing graph registration.
        void SetLocation(object marker, TrackLocation location);
        void RefreshDependents(object marker);
        string DependentProblem(object marker);
        void Unregister(object marker);
        void Register(object marker);
        double[] Position(object marker);
        double[] Rotation(object marker);
        bool Active(object marker);
        void SetPlacement(object marker, double[] position, double[] rotation);
        void SetActive(object marker, bool active);
        GroupActivity GroupActivity(object marker);
        void ObserveGroup(object marker);
        void HoldDisabled(object marker, bool hold);
        void AfterVerifiedState(object marker);
        bool StillIdentifies(object target, TargetIdentity identity);
        string PlacementProblem(object target);
        string MarkerId(object marker);
        void SetMarkerId(object marker, string id);
        void UnregisterOwn(object marker);
        IReadOnlyList<string> IdUsers(string id, object except);
        IEnumerable<string> MapObjectIds { get; }
        bool IsModObject(object marker);
    }
    // Lua scripts and third-party mods looking up markers by ID are not checked.
    public static class ReplacementMarkerIds {
        public const string Member = "markerId", RequiredVersion = "0.5.0";
        public static readonly IReadOnlyList<string> ReservedPrefixes = Array.AsReadOnly(new[] { "passengerStop:", "flare:" });
        public const string Empty = "Enter a replacement ID that no other scene marker or map object uses.";
        public const string NotAString = "The replacement ID must be a string.";
        public const string NotSupported = "Only supported scene markers can have a replacement ID.";
        public const string Offer = "Set a replacement ID for one of these markers.";
        public const string ForeignOwner = "an object that is not a scene marker";
        public static string Problem(string id) {
            if (String.IsNullOrWhiteSpace(id)) return Empty;
            if (id.Trim() != id) return "Replacement ID \"" + id + "\" begins or ends with a space. Remove the space.";
            var prefix = ReservedPrefixes.FirstOrDefault(p => id.StartsWith(p, StringComparison.Ordinal));
            return prefix == null ? null : "Replacement ID " + id + " begins with " + prefix
                + ", which the game uses for its own track registrations. Choose an ID without that prefix.";
        }
        public static string UsedBy(string id, string user) => "Replacement ID " + id + " is already used by "
            + (user == ForeignOwner ? user : "the scene marker " + user) + ". Choose an ID that no other scene marker uses.";
        public static string UsedByMapObject(string id) =>
            "The map already contains an object with ID " + id + ". " + WindowGuidance.ChooseAnotherId;
        public static string MapObjectsUnknown(string id) =>
            "The game hasn't loaded the map objects yet. Scene Patcher couldn't check whether any of them use the replacement ID "
            + id + ". " + WindowGuidance.TryAfterMapLoaded;
        public static string DependentRefusal(IReadOnlyList<string> dependents) => "This marker's replacement ID can't be cleared because "
            + String.Join(", ", dependents) + (dependents.Count == 1 ? " names" : " name")
            + " its modification in dependsOn. Another holder's activity, binding, or following placement need this ID. "
            + (dependents.Count == 1 ? WindowGuidance.ChangeDependentFirst : WindowGuidance.ChangeDependentsFirst);
        public static string Shared(string id) =>
            "Replacement ID " + id + " is used by more than one modification. "
            + "A replacement ID must identify one marker in its scene patch file.";
        public static string ClearRefusal(string id, string user) => "Marker ID " + id + " is also used by " + user
            + ", so this marker's activity, binding, and following placement need its replacement ID. "
            + "Clear those settings first, or click Remove modification.";
        internal static string CheckUse(SceneTargetHandler scene, object target, string id) =>
            scene == null || !scene.SupportsMarkerId ? NotSupported : scene.MarkerIdRefusal(target, id);
        internal static string CheckNewUse(SceneTargetHandler scene, object source, string id) =>
            scene == null || !scene.SupportsMarkerId ? NotSupported : scene.NewMarkerIdRefusal(source, id);
        // A generated ID is GeneratedPrefix, the ID prefix and its separator, then a code in the style of the base-game map's own marker
        // IDs, which the game draws (Core.IdGenerator.TrackMarkers) as M and random lowercase letters and digits, such as M0gi.
        // The code draws six characters instead of the game's three, for 36^6 combinations, because every mod's generated IDs
        // share the default prefix.
        public static string GeneratedPrefix => IdPrefix.Current + IdPrefix.Separator;
        public const string GeneratedCodeLetter = "M", GeneratedCharacters = "abcdefghijklmnopqrstuvwxyz0123456789";
        public const int GeneratedDraws = 6, GenerationAttempts = 64;
        public static long GeneratedCombinations => (long)Math.Pow(GeneratedCharacters.Length, GeneratedDraws);
        public const string NoUnusedId = "Couldn't find an unused ID. Click Generate again, or enter an ID.";
        public const string GeneratedMapObjectsUnknown =
            "The game hasn't loaded the map objects yet, so the patcher can't check whether they use the generated ID. "
            + WindowGuidance.TryAfterMapLoaded;
        // Stops immediately on non-ID-specific refusals (unsupported target or unread map objects).
        public static string Generate(Func<int, int> next, Func<string, string> refusal, out string reason) =>
            Generate(next, refusal, GeneratedCodeLetter, out reason);
        // The code letter follows the game's own IDs for that kind of object, such as P for its track spans.
        internal static string Generate(Func<int, int> next, Func<string, string> refusal, string codeLetter, out string reason) {
            if (next == null) throw new ArgumentNullException(nameof(next));
            if (refusal == null) throw new ArgumentNullException(nameof(refusal));
            for (var attempt = 0; attempt < GenerationAttempts; attempt++) {
                var characters = new char[GeneratedDraws];
                for (var i = 0; i < characters.Length; i++) characters[i] = GeneratedCharacters[next(GeneratedCharacters.Length)];
                var id = GeneratedPrefix + codeLetter + new string(characters);
                var refused = refusal(id);
                if (refused == null) { reason = null; return id; }
                if (refused == MapObjectsUnknown(id)) { reason = GeneratedMapObjectsUnknown; return null; }
                if (!refused.Contains(id)) { reason = refused; return null; }
            }
            reason = NoUnusedId;
            return null;
        }
    }
}
