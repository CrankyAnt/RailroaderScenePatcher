// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // A position on one track segment: the segment ID, the end the distance is measured from ("a" or "b") and the distance in metres.
    public sealed class TrackLocation {
        public TrackLocation(string segment, string end, double distance) { Segment = segment; End = end; Distance = distance; }
        public string Segment { get; }
        public string End { get; }
        public double Distance { get; }
        // Native locations store the distance in single precision.
        internal const double DistanceTolerance = 0.001;
        internal static bool Same(TrackLocation a, TrackLocation b) =>
            a == null ? b == null : b != null && a.Segment == b.Segment && a.End == b.End && Math.Abs(a.Distance - b.Distance) <= DistanceTolerance;
        public override string ToString() => Segment + "|" + End + "|" + Distance.ToString("R", CultureInfo.InvariantCulture);
        // The one form a track location is shown in: segment, end in lower case as the scene patch file writes it, and the
        // distance to three decimals.
        public string Display => Segment + " / " + (End ?? "").ToLowerInvariant() + " / " + ShownNumber.Text(Distance);
    }
    // The desired or observed relationship of a track marker: a location, or detached from the track.
    public sealed class MarkerBinding {
        public static readonly MarkerBinding Detached = new MarkerBinding(null);
        MarkerBinding(TrackLocation location) { Location = location; }
        public static MarkerBinding At(TrackLocation location) => new MarkerBinding(location ?? throw new ArgumentNullException(nameof(location)));
        internal static MarkerBinding Of(TrackLocation location) => location == null ? Detached : At(location);
        // Null when the marker is detached.
        public TrackLocation Location { get; }
        public bool IsDetached => Location == null;
        internal static bool Same(MarkerBinding a, MarkerBinding b) => a == null ? b == null : b != null && TrackLocation.Same(a.Location, b.Location);
        public override string ToString() => IsDetached ? "detached" : Location.ToString();
    }
    // One entry of the track graph's named-location registration for a marker's ID.
    public sealed class MarkerRegistration {
        public MarkerRegistration(string bucket, TrackLocation location, bool holdsMarker, object owner = null, string ownerName = null, TargetIdentity ownerIdentity = null) {
            Bucket = bucket; Location = location; HoldsMarker = holdsMarker; Owner = owner; OwnerName = ownerName; OwnerIdentity = ownerIdentity;
        }
        // The segment ID under which the graph files the entry.
        public string Bucket { get; }
        public TrackLocation Location { get; }
        // The entry refers to this marker rather than another object registered under the same ID.
        public bool HoldsMarker { get; }
        // The scene marker that holds the entry, as the world's handle of that object, wherever its scene is; null when
        // the entry belongs to an object that is not a scene marker.
        public object Owner { get; }
        // The name of that scene marker, by scene and path; null when it is unknown.
        public string OwnerName { get; }
        public TargetIdentity OwnerIdentity { get; }
    }
    // One scene marker that holds a marker ID: the world's handle of the object, its name and whether the native marker
    // lifecycle keeps it registered.
    public sealed class MarkerIdHolder {
        public MarkerIdHolder(object handle, string name, bool registers, TargetIdentity identity = null) { Handle = handle ?? throw new ArgumentNullException(nameof(handle)); Name = name; Registers = registers; Identity = identity; }
        public object Handle { get; }
        public string Name { get; }
        public bool Registers { get; }
        public TargetIdentity Identity { get; }
    }
    // The scene markers that hold one marker ID. The game removes a marker's graph registration by marker ID from every
    // holder, so while the marker ID is a duplicate marker ID, an edit of one holder's activity, binding or
    // track-following placement would remove the registration of the others. Such an edit is refused until the
    // duplicate marker ID is repaired.
    public sealed class MarkerIdHolders {
        readonly MarkerRegistration[] registrations;
        public MarkerIdHolders(string id, IEnumerable<MarkerIdHolder> holders) : this(id, holders, null) { }
        MarkerIdHolders(string id, IEnumerable<MarkerIdHolder> holders, MarkerRegistration[] registrations) {
            Id = id;
            Holders = Array.AsReadOnly((holders ?? Enumerable.Empty<MarkerIdHolder>()).Where(h => h != null).GroupBy(h => h.Handle).Select(g => g.First())
                .OrderBy(h => h.Name ?? "", StringComparer.Ordinal).ToArray());
            this.registrations = registrations ?? new MarkerRegistration[0];
        }
        // The one holder set of the guard and the inspector: these holders, completed by the owner of every registration
        // under the marker ID that is not among them, such as a scene marker in a scene that is not loaded. Such an owner
        // holds a registration, so it counts as registered.
        public MarkerIdHolders With(IEnumerable<MarkerRegistration> entries) {
            var all = (entries ?? Enumerable.Empty<MarkerRegistration>()).Where(e => e != null).ToArray();
            var owners = all.Where(e => e.Owner != null && !Holders.Any(h => ReferenceEquals(h.Handle, e.Owner)))
                .Select(e => new MarkerIdHolder(e.Owner, e.OwnerName ?? "a scene marker that is not loaded", true, e.OwnerIdentity));
            return new MarkerIdHolders(Id, Holders.Concat(owners), all);
        }
        public string Id { get; }
        // Every scene marker that holds the marker ID, by name.
        public IReadOnlyList<MarkerIdHolder> Holders { get; }
        public bool Duplicate => Holders.Count > 1;
        // The holders as a refusal or the inspector names them: the inspected marker first, then the active holders,
        // whose registration is at stake, and the inactive ones last; by name within each.
        public IReadOnlyList<MarkerIdHolder> Ordered(object self) =>
            Holders.OrderBy(h => ReferenceEquals(h.Handle, self) ? 0 : h.Registers ? 1 : 2).ToArray();
        static string Activity(MarkerIdHolder holder) => holder.Registers ? "active" : "inactive";
        string Names(object self) {
            return Prose.Join(Ordered(self).Select(h => h.Name + " (" + Activity(h) + ")"));
        }
        // The refusal of an edit that changes the activity, binding or track-following placement of a holder: plain
        // sentences that follow the label of the action they refuse.
        public string Refusal(object self) => "Duplicate marker ID " + Id + " is used by " + Holders.Count + " scene markers, " + Names(self) + ". " + Reason;
        const string Reason = "When the game removes a marker's registration by marker ID, it removes the registration of every scene marker with that ID. You can't edit their activity, binding, or track-following placement until the duplicate marker ID is repaired. Reloading or choosing another track doesn't change the duplicate marker ID.";
        public string DependencySummary(bool offer = false) => ReferenceReadout.Id(ReferenceKind.Marker, Id, ReferenceStatus.Ambiguous)
            + " is used by " + Holders.Count + " scene markers. " + Reason + (offer ? " " + ReplacementMarkerIds.Offer : "");
        internal string WindowRefusal(object self, bool offer) => ReferenceReadout.Id(ReferenceKind.Marker, Id, ReferenceStatus.Ambiguous) + " is used by "
            + Prose.Join(Ordered(self).Select(holder => (holder.Identity == null ? holder.Name : ReferenceReadout.Target(holder.Identity, ReferenceStatus.Observed))
                + " (" + Activity(holder) + ")")) + ". " + Reason + (offer ? " " + ReplacementMarkerIds.Offer : "");
        // An enabled holder can show a duplicate problem when its capability offers repair.
        public string Problem(object self, bool repairable, bool? enabled = null) {
            var holder = Holders.FirstOrDefault(h => ReferenceEquals(h.Handle, self));
            if (!repairable || !Duplicate || holder == null || !(enabled ?? holder.Registers)) return null;
            var others = Holders.Count - 1;
            return ReferenceReadout.Id(ReferenceKind.Marker, Id, ReferenceStatus.Ambiguous) + " is shared with "
                + (others == 1 ? "1 other scene marker" : others + " other scene markers") + ". " + ReplacementMarkerIds.Offer;
        }
        // The state of a holder that does not match its location and activity, such as its registration or a dependent
        // cache, which only a rewrite of its registration would correct. Loading the scene again registers the holders
        // under the same marker ID, so it gives no advice to reload.
        public string Mismatch(object self, string difference) => "The marker's state does not match its location and activity (" + difference + "). " + Refusal(self);
        // The dependency lines of the inspector for one holder, as plain sentences: the duplicate marker ID first, then
        // every holder with its activity and the registrations it owns under the marker ID, and the registrations that
        // no scene marker owns. Empty for a marker ID that one scene marker holds. offer adds the repair to the first line
        // for a holder that can receive a replacement ID.
        public IReadOnlyList<string> Dependencies(object self, bool offer = false) {
            if (!Duplicate) return Array.Empty<string>();
            var lines = new List<string> { "Duplicate marker ID " + Id + " is used by " + Holders.Count + " scene markers. " + Reason + (offer ? " " + ReplacementMarkerIds.Offer : "") };
            foreach (var holder in Ordered(self)) {
                var own = registrations.Where(e => ReferenceEquals(e.Owner, holder.Handle)).Select(e => e.Location?.Display ?? e.Bucket).ToArray();
                lines.Add((ReferenceEquals(holder.Handle, self) ? "This marker" : holder.Name) + " is " + Activity(holder) + " and "
                    + (own.Length == 0 ? "has no registration under " + Id + "." : "has the registration under " + Id + " at " + String.Join(" and ", own) + "."));
            }
            foreach (var entry in registrations.Where(e => e.Owner == null))
                lines.Add("An object that is not a scene marker has the registration under " + Id + " at " + (entry.Location?.Display ?? entry.Bucket) + ".");
            return lines;
        }
    }
    // One field of a scanned owner. Relevant fields can hold a target, directly or as a list element; Read may throw.
    public sealed class ReferenceField {
        public ReferenceField(string name, bool relevant, Func<object> read, bool authored = true) { Authored = authored; Name = name; Relevant = relevant; Read = read ?? throw new ArgumentNullException(nameof(read)); }
        public string Name { get; }
        public bool Relevant { get; }
        public Func<object> Read { get; }
        // Whether Unity serializes the field, so that a reference in it is authored scene state. A reference in any other
        // field is working state that changes while the game runs.
        public bool Authored { get; }
    }
    // The direct references from scanned owners to targets. A relevant field that cannot be read, or a list that cannot be
    // enumerated, makes the scan incomplete: an unread field may hold any target, so every target is then refused.
    public sealed class ReferenceScan {
        // Unity serializes an instance field that is public or marked SerializeField, and never a static, read-only or
        // NonSerialized one.
        public static bool IsSerialized(System.Reflection.FieldInfo field) =>
            field != null && !field.IsStatic && !field.IsInitOnly && !field.IsLiteral && !field.IsNotSerialized &&
            (field.IsPublic || field.GetCustomAttributes(true).Any(attribute => attribute.GetType().FullName == "UnityEngine.SerializeField"));
        readonly Dictionary<object, List<KeyValuePair<object, string>>> holders = new Dictionary<object, List<KeyValuePair<object, string>>>(new ByReference());
        readonly List<string> unreadable = new List<string>();
        sealed class ByReference : IEqualityComparer<object> {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        ReferenceScan() { }
        // With an observer, the scan reads every field once and reports each read, value or failure, to the observer in owner
        // and field order, so another consumer of the same fields needs no second pass. The observer's own failures are its
        // own. Without an observer, fields that cannot hold a target are not read. A failed read of such a field never makes
        // the scan incomplete.
        public static ReferenceScan Of(IEnumerable<object> owners, Func<object, IEnumerable<ReferenceField>> fields, Func<object, bool> isTarget, Func<object, string> label,
            Action<object, ReferenceField, object, Exception> observe = null) {
            var walk = Begin(fields, isTarget, label, observe);
            foreach (var owner in owners) walk.Add(owner);
            return walk.Finish();
        }
        // The same scan taken one owner at a time, so its caller can pause between owners. Each owner's fields are read
        // when the owner is added. The scan exists once the walk is finished, so an unfinished walk answers no question.
        public static Walk Begin(Func<object, IEnumerable<ReferenceField>> fields, Func<object, bool> isTarget, Func<object, string> label,
            Action<object, ReferenceField, object, Exception> observe = null) => new Walk(fields, isTarget, label, observe);
        public sealed class Walk {
            readonly Func<object, IEnumerable<ReferenceField>> fields;
            readonly Func<object, bool> isTarget;
            readonly Func<object, string> label;
            readonly Action<object, ReferenceField, object, Exception> observe;
            ReferenceScan scan = new ReferenceScan();
            internal Walk(Func<object, IEnumerable<ReferenceField>> fields, Func<object, bool> isTarget, Func<object, string> label, Action<object, ReferenceField, object, Exception> observe) {
                this.fields = fields; this.isTarget = isTarget; this.label = label; this.observe = observe;
            }
            public void Add(object owner) {
                if (scan == null) throw new InvalidOperationException("The reference walk is finished");
                IEnumerable<ReferenceField> ownerFields;
                try { ownerFields = fields(owner).ToList(); }
                catch (Exception e) { scan.unreadable.Add(label(owner) + ": fields unavailable: " + PatcherLog.Reason(e, useBaseException: true)); return; }
                foreach (var field in ownerFields) {
                    if (!field.Relevant && observe == null) continue;
                    object value;
                    try { value = field.Read(); }
                    catch (Exception e) {
                        observe?.Invoke(owner, field, null, e);
                        if (field.Relevant) scan.unreadable.Add(label(owner) + "." + field.Name + ": " + PatcherLog.Reason(e, useBaseException: true));
                        continue;
                    }
                    observe?.Invoke(owner, field, value, null);
                    if (!field.Relevant) continue;
                    try {
                        var items = value != null && IsList(value.GetType()) ? ((System.Collections.IEnumerable)value).Cast<object>().ToList() : new List<object> { value };
                        foreach (var item in items)
                            if (item != null && isTarget(item)) {
                                if (!scan.holders.TryGetValue(item, out var refs)) scan.holders.Add(item, refs = new List<KeyValuePair<object, string>>());
                                refs.Add(new KeyValuePair<object, string>(owner, field.Name));
                            }
                    } catch (Exception e) { scan.unreadable.Add(label(owner) + "." + field.Name + ": " + PatcherLog.Reason(e, useBaseException: true)); }
                }
            }
            public ReferenceScan Finish() {
                var finished = scan ?? throw new InvalidOperationException("The reference walk is finished");
                scan = null;
                return finished;
            }
        }
        // A list value or declaration: the non-generic IList, or the generic IList<T> on its own.
        static bool IsList(Type type) => typeof(System.Collections.IList).IsAssignableFrom(type) || ListElement(type) != null;
        static Type ListElement(Type type) => type.IsArray ? type.GetElementType()
            : new[] { type }.Concat(type.GetInterfaces()).Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>)).Select(i => i.GetGenericArguments()[0]).FirstOrDefault();
        // Whether a field declared with this type can hold a target of the given type, directly or as a list element.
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
            holders.TryGetValue(target, out var refs) ? (IReadOnlyList<KeyValuePair<object, string>>)refs : Array.Empty<KeyValuePair<object, string>>();
        // Why the target cannot be edited because of its holders, or null. An incomplete scan refuses every target.
        public Refusal RefusalDetail(object target, Func<object, string, bool> allowed, Func<object, string> label) {
            if (!Complete) return new Refusal(RefusalCode.References, "The direct-reference scan could not read " + unreadable.Count + " field" + (unreadable.Count == 1 ? "" : "s") + ", first " + unreadable[0] + ". The patcher could not check which other objects use this marker, so its binding cannot be changed");
            var holder = HoldersOf(target).FirstOrDefault(h => !allowed(h.Key, h.Value));
            return holder.Key == null ? null : new Refusal(RefusalCode.Structure, label(holder.Key) + "." + holder.Value + " references this marker; that consumer is not supported");
        }
        public string Refusal(object target, Func<object, string, bool> allowed, Func<object, string> label) => RefusalDetail(target, allowed, label)?.Detail;
    }
    // The objects one ordered walk of placements holds, read once at the first question. A placement found before the
    // walk's first read failure holds its object; any other object receives that failure, as a walk repeated per object
    // that stops at its first match or failure would. Reading stops at the first failure. One index serves one discovery.
    public sealed class HolderIndex {
        readonly Func<IEnumerable<object>> walk;
        HashSet<object> held;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo failure;
        sealed class ByReference : IEqualityComparer<object> {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        HolderIndex(Func<IEnumerable<object>> walk) { this.walk = walk ?? throw new ArgumentNullException(nameof(walk)); }
        public static HolderIndex Lazy(Func<IEnumerable<object>> walk) => new HolderIndex(walk);
        public bool Holds(object target) {
            if (held == null) {
                held = new HashSet<object>(new ByReference());
                try { foreach (var value in walk()) if (value != null) held.Add(value); }
                catch (Exception e) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
            }
            if (target != null && held.Contains(target)) return true;
            failure?.Throw();
            return false;
        }
    }
    // The group-driven activity of a marker object: its TrackRelativePosition subscribes to the track graph's group
    // event for the bound segment's group and activates or deactivates the object with that group. The explicit-disable
    // hold replaces the native activation step and keeps the object inactive.
    public sealed class GroupActivity {
        public GroupActivity(bool held, bool observing, string observedGroup, int subscriptions, bool locationResolves, string locationGroup, bool groupEnabled) {
            Held = held; Observing = observing; ObservedGroup = observedGroup; Subscriptions = subscriptions;
            LocationResolves = locationResolves; LocationGroup = locationGroup; GroupEnabled = groupEnabled;
        }
        public bool Held { get; }
        public bool Observing { get; }
        public string ObservedGroup { get; }
        // The relative position's handlers on the graph's group event.
        public int Subscriptions { get; }
        // Whether the marker's current location resolves to a loaded segment; the native observation needs one.
        public bool LocationResolves { get; }
        // The group of the current location's segment; null or empty when it has none.
        public string LocationGroup { get; }
        // Whether the graph currently enables that group; true for a segment without a group.
        public bool GroupEnabled { get; }
    }
    // The game-facing operations of the track-marker capability. Positions are map coordinates.
    // IDisableRefusal: why `active: false` cannot hold against a switch of the game that names the marker, or null; the
    // relationship refuses the disable with it before changing anything.
    public interface ITrackMarkerWorld : IDisableRefusal {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Resolve(TargetIdentity identity);
        // Why the object does not conform to the supported Generic-marker pattern, or null.
        string PatternProblem(object marker);
        // The serialized location, or null when it names no segment.
        TrackLocation Location(object marker);
        // The lengths of every loaded segment with this ID; one entry for a unique segment.
        IReadOnlyList<double> SegmentLengths(string segment);
        // Every graph entry registered under the marker's ID.
        IReadOnlyList<MarkerRegistration> Registrations(object marker);
        // Every scene marker the world can see that holds the marker's ID, the marker itself included. The relationship
        // completes it with the owners of the registrations under the ID.
        MarkerIdHolders IdHolders(object marker);
        // Whether the native marker lifecycle keeps the marker registered: the component is enabled and active.
        bool Registers(object marker);
        // Writes the serialized location and the native dependent caches; does not change the graph registration.
        void SetLocation(object marker, TrackLocation location);
        // Refreshes consumer state that caches the marker's location, such as the track group a map label is dimmed by.
        // A later group-subscription capability extends this step and its check.
        void RefreshDependents(object marker);
        // Why consumer state that caches the location disagrees with the current location, or null.
        string DependentProblem(object marker, out string windowReason);
        // The native disable and enable registration steps for the marker's ID.
        void Unregister(object marker);
        void Register(object marker);
        double[] Position(object marker);
        double[] Rotation(object marker);
        bool Active(object marker);
        // Sets the root placement and refreshes dependent culling.
        void SetPlacement(object marker, double[] position, double[] rotation);
        // Activates or deactivates the root; the native marker lifecycle then registers or removes the marker.
        void SetActive(object marker, bool active);
        // The object's group-driven activity, or null when its activity does not follow a track group.
        GroupActivity GroupActivity(object marker);
        // The native unsubscribe and observe steps for the current location's group. The observation sets the object's
        // activity from the group, through the hold when it is installed.
        void ObserveGroup(object marker);
        // Installs or removes the explicit-disable hold in place of the native activation step.
        void HoldDisabled(object marker, bool hold);
        // Reconciles diagnostics after complete verification without altering verified scene state.
        void AfterVerifiedState(object marker);
        // Confirms without a scene-wide search that a previously resolved object still matches its identity.
        bool StillIdentifies(object target, TargetIdentity identity);
        // Pattern check for a placement-only update without full consumer scans.
        string PlacementProblem(object target);
        // Marker ID ownership, targeted unregistration, and replacement-ID conflict lookup.
        string MarkerId(object marker);
        void SetMarkerId(object marker, string id);
        void UnregisterOwn(object marker);
        IReadOnlyList<string> IdUsers(string id, object except);
        IEnumerable<string> MapObjectIds { get; }
        // Whether the marker is a patcher-built mod object.
        bool IsModObject(object marker);
    }
    // The rules of a replacement ID, which repairs a duplicate marker ID: one holder takes an id that is not empty,
    // does not begin with a prefix the game uses for its own registrations, and that no other scene marker, graph
    // registration or map object of the map context uses. Lua scripts and third-party mods that look a marker up by id
    // are not checked.
    public static class ReplacementMarkerIds {
        public const string Member = "markerId", RequiredVersion = "0.5.0";
        public static readonly IReadOnlyList<string> ReservedPrefixes = Array.AsReadOnly(new[] { "passengerStop:", "flare:" });
        public const string Empty = "The replacement ID is empty. " + WindowGuidance.EnterUnusedId;
        public const string NotAString = "The replacement ID must be a string.";
        public const string NotSupported = "This object must be a supported scene marker to have a replacement ID.";
        public static string NotSupportedFor(string family) => NotSupported + (String.IsNullOrWhiteSpace(family) ? "" : " This object is in the " + family + " family.");
        public const string Offer = WindowGuidance.GiveReplacementId;
        public const string ForeignOwner = "an object that is not a scene marker";
        // Why the id cannot be a replacement ID whatever the world holds, or null. A space at either end would make an ID
        // that looks like another one.
        public static string Problem(string id) {
            if (String.IsNullOrWhiteSpace(id)) return Empty;
            if (id.Trim() != id) return "Replacement ID \"" + id + "\" begins or ends with a space. " + WindowGuidance.RemoveSpace;
            var prefix = ReservedPrefixes.FirstOrDefault(p => id.StartsWith(p, StringComparison.Ordinal));
            return prefix == null ? null : "Replacement ID " + id + " begins with " + prefix + ", which the game uses for its own track registrations. " + WindowGuidance.ChooseIdWithoutPrefix;
        }
        public static string UsedBy(string id, string user) => "Replacement ID " + id + " is already used by " + (user == ForeignOwner ? user : "the scene marker " + user) + ". " + WindowGuidance.ChooseIdNoMarkerUses;
        public static string UsedByMapObject(string id) => "Replacement ID " + id + " is already used by map object " + id + " in the map context. " + WindowGuidance.ChooseAnotherId;
        // The map objects of the map context could not be read, so the ID is not known to be free.
        public static string MapObjectsUnknown(string id) => "The game hasn't loaded the map objects in the map context, so replacement ID " + id + " couldn't be checked against them. " + WindowGuidance.TryAfterMapLoaded;
        // The modifications of other holders whose settings need this modification's replacement ID, by key.
        public static string DependentRefusal(IReadOnlyList<string> dependents) => "This marker's replacement ID can't be cleared because " + String.Join(", ", dependents) + (dependents.Count == 1 ? " names" : " name")
            + " its modification in dependsOn. Another holder's activity, binding, or track-following settings need this ID. " + (dependents.Count == 1 ? WindowGuidance.ChangeDependentFirst : WindowGuidance.ChangeDependentsFirst);
        public static string Shared(string id) => "Replacement ID " + id + " is used by more than one modification. A replacement ID must identify one marker in its scene patch file.";
        internal static string WindowShared(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Ambiguous)
            + " is used by more than one modification. A replacement ID must identify one marker in its scene patch file.";
        // Clearing the replacement ID would return a duplicate marker ID while the modification still changes the
        // marker's activity, binding or track-following placement.
        public static string ClearRefusal(string id, string user) => "Marker ID " + id + " is also used by " + user + ", so this marker's activity, binding, and track-following settings need its replacement ID. " + WindowGuidance.ClearSettingsFirst;
        static string UserReadout(string user) => user == ForeignOwner ? user : ReferenceReadout.TargetPath(user, "Track.TrackMarker", ReferenceStatus.Observed);
        internal static string WindowUsedBy(string id, string user) => ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed)
            + " is already used by " + UserReadout(user) + ". " + WindowGuidance.ChooseIdNoMarkerUses;
        internal static string WindowUsedByMapObject(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed)
            + " is already used by a map object in the map context. " + WindowGuidance.ChooseAnotherId;
        internal static string WindowMapObjectsUnknown(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Unverified)
            + " couldn't be checked because the game hasn't loaded the map objects in the map context. " + WindowGuidance.TryAfterMapLoaded;
        internal static string WindowClearRefusal(string id, string user) => ReferenceReadout.Id(ReferenceKind.Marker, id, ReferenceStatus.Observed)
            + " is also used by " + UserReadout(user) + ", so this marker's activity, binding, and track-following settings need its replacement ID. " + WindowGuidance.ClearSettingsFirst;

        internal static string CheckUse(SceneTargetHandler scene, object target, string id, out string windowReason) {
            if (scene == null || !scene.SupportsMarkerId) { windowReason = null; return NotSupported; }
            return scene.MarkerIdRefusal(target, id, out windowReason);
        }
        internal static string CheckNewUse(SceneTargetHandler scene, object source, string id, out string windowReason) {
            if (scene == null || !scene.SupportsMarkerId) { windowReason = null; return NotSupported; }
            return scene.NewMarkerIdRefusal(source, id, out windowReason);
        }

        // A generated replacement ID: letters and digits only, so it passes Problem, in GeneratedLength characters. With
        // 62^10 possible IDs a draw that is already used is rare, and the next draw follows; the attempts end the search.
        public const string GeneratedCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        public const int GeneratedLength = 10, GenerationAttempts = 64;
        public const string NoUnusedId = "Couldn't find an unused ID. " + WindowGuidance.GenerateAgain;
        public const string GeneratedMapObjectsUnknown = "The game hasn't loaded the map objects yet, so the patcher can't check whether they use the generated ID. " + WindowGuidance.TryAfterMapLoaded;
        // A random ID that refusal passes, drawn with next, which returns a number from 0 up to but not including its
        // argument; or null with the reason. A refusal that does not name the drawn ID, such as an object that takes no
        // replacement ID or a target that cannot be resolved, and unread map objects end the search at once: another
        // draw would meet the same refusal.
        public static string Generate(Func<int, int> next, Func<string, string> refusal, out string reason) {
            if (next == null) throw new ArgumentNullException(nameof(next));
            if (refusal == null) throw new ArgumentNullException(nameof(refusal));
            for (var attempt = 0; attempt < GenerationAttempts; attempt++) {
                var characters = new char[GeneratedLength];
                for (var i = 0; i < characters.Length; i++) characters[i] = GeneratedCharacters[next(GeneratedCharacters.Length)];
                var id = new string(characters);
                var refused = refusal(id);
                if (refused == null) { reason = null; return id; }
                if (refused == MapObjectsUnknown(id)) { reason = GeneratedMapObjectsUnknown; return null; }
                if (!refused.Contains(id)) { reason = refused; return null; }
            }
            reason = NoUnusedId;
            return null;
        }
    }
    public interface ITrackMarkerGroupWorld : IGroupWorld, IFrameWorld {
        object MarkerGroup(object target);
        Placement MarkerParentPlacement(object target);
    }
}
