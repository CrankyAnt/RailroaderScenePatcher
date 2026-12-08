// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal enum TrackPickPurpose { Other, Snap, Follow, MarkerBinding, ConstructionBinding }

    public enum SelectionKind { SceneObject, TrackSegment, TrackNode }

    public sealed class SelectionIdentity : IEquatable<SelectionIdentity> {
        public SelectionKind Kind { get; }
        public TargetIdentity Target { get; }
        public string Identifier { get; }

        SelectionIdentity(SelectionKind kind, TargetIdentity target, string identifier) {
            Kind = kind;
            Target = target;
            Identifier = identifier;
        }

        public static SelectionIdentity SceneObject(TargetIdentity target) {
            if (target == null || new[] { target.Scene, target.Path, target.Component }.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException("A complete scene identity is required", nameof(target));
            return new SelectionIdentity(SelectionKind.SceneObject, target, null);
        }

        public static SelectionIdentity Graph(SelectionKind kind, string identifier) {
            if ((kind != SelectionKind.TrackSegment && kind != SelectionKind.TrackNode) || String.IsNullOrWhiteSpace(identifier))
                throw new ArgumentException("A track segment or node identifier is required");
            return new SelectionIdentity(kind, null, identifier);
        }

        public bool Equals(SelectionIdentity other) {
            if (other == null || Kind != other.Kind) return false;
            if (Target == null) return Identifier == other.Identifier;
            return TargetIdentity.SameObject(Target, other.Target) && Target.Structure == other.Target.Structure;
        }

        public override bool Equals(object other) => Equals(other as SelectionIdentity);
        public override int GetHashCode() => Kind.GetHashCode() ^ (Identifier ?? Target.Path).GetHashCode();
        public override string ToString() => Target == null
            ? (Kind == SelectionKind.TrackSegment ? "Track segment " : "Track node ") + Identifier
            : Target.Label;
    }

    public sealed class SelectionCandidate {
        public object Handle { get; }
        public SelectionIdentity Identity { get; }
        public string Label { get; }
        public string Evidence { get; }

        public SelectionCandidate(object handle, SelectionIdentity identity, string label, string evidence = null) {
            Handle = handle ?? throw new ArgumentNullException(nameof(handle));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Label = label;
            Evidence = evidence;
        }

        public bool Matches(SelectionCandidate current) =>
            current != null && ReferenceEquals(Handle, current.Handle) && Identity.Equals(current.Identity) && Evidence == current.Evidence;
    }

    public interface ISelectionScene {
        IEnumerable<string> MapIds { get; }
        IEnumerable<SelectionCandidate> Discover(SelectionKind kind);
        IEnumerable<SelectionCandidate> Find(SelectionIdentity identity);
    }

    public sealed class ConfirmedSelection {
        readonly SelectionCandidate owner;
        public SelectionIdentity Identity { get; }
        public SelectionIdentity Source { get; }
        public IReadOnlyList<string> MapIds { get; }

        internal ConfirmedSelection(SelectionIdentity identity, SelectionIdentity source, SelectionCandidate owner, string[] maps) {
            Identity = identity;
            Source = source;
            this.owner = owner;
            MapIds = Array.AsReadOnly((string[])maps.Clone());
        }

        // Identity disambiguates multiple components sharing one object handle.
        public bool AppliesTo(object inspectedHandle, SelectionIdentity inspectedIdentity) =>
            inspectedIdentity != null ? inspectedIdentity.Equals(owner.Identity) : inspectedHandle != null && ReferenceEquals(owner.Handle, inspectedHandle);
    }

    public sealed class PendingSelection {
        readonly ISelectionScene scene;
        readonly string[] maps;
        public SelectionKind Kind { get; }
        public string Purpose { get; }
        public SelectionCandidate Source { get; }
        public bool IsPending { get; private set; } = true;
        public IReadOnlyList<SelectionCandidate> Offers { get; private set; } = Array.Empty<SelectionCandidate>();
        public SelectionCandidate Candidate { get; private set; }
        public ConfirmedSelection Confirmed { get; private set; }
        public string Problem { get; private set; }

        public PendingSelection(ISelectionScene scene, SelectionKind kind, string purpose, SelectionCandidate source = null) {
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            Kind = kind;
            Purpose = purpose;
            Source = source;
            maps = scene.MapIds.ToArray();
            if (maps.Length == 0 || maps.Any(String.IsNullOrWhiteSpace))
                throw new InvalidOperationException("The loaded map context is unavailable");
        }

        public bool InspectOnly { get; set; }
        bool crossingSetup;
        public void Offer(IEnumerable<SelectionCandidate> hits, bool isCrossingSetup = false, IEnumerable<SelectionCandidate> currentBindings = null) {
            if (!IsPending) return;
            Offers = Array.AsReadOnly(hits.Where(c => c != null && c.Identity.Kind == Kind).ToArray());
            crossingSetup = isCrossingSetup && Kind == SelectionKind.SceneObject;
            Candidate = Offers.Count == 1 ? Offers[0] : null;
            Highlight = null;
            var bound = Offers.Count == 0 ? currentBindings?.FirstOrDefault(c => c != null && c.Identity.Kind == Kind) : null;
            Problem = bound != null ? CurrentBindingOffer(bound.Identity) : Offers.Count == 0 ? NoOffer :
                Offers.Count > 1 ? SeveralOffers : null;
        }
        public void ClearOffers() {
            Offers = Array.Empty<SelectionCandidate>();
            Candidate = null;
            Highlight = null;
            crossingSetup = false;
            Problem = null;
        }
        public const string SeveralOffers = "Select a row from the list.";
        public string OfferCountText => Offers.Count + (crossingSetup && ListOpen ? " objects from the selected crossing." :
            Kind == SelectionKind.SceneObject ? " objects." : " candidates.");
        public string OfferListInstruction => crossingSetup && ListOpen ? "Select a crossing object from the list." : SeveralOffers;
        public const string NoOffer = NoOfferStart + "Try a different point.";
        const string NoOfferStart = "No candidate where you clicked. ";
        public static string CurrentBindingOffer(SelectionIdentity current) => NoOfferStart + current + " is already the current binding.";
        public static bool IsInstruction(string problem) => problem == SeveralOffers || (problem != null && problem.StartsWith(NoOfferStart, StringComparison.Ordinal));
        public int Number(SelectionCandidate candidate) {
            for (var i = 0; i < Offers.Count; i++) if (ReferenceEquals(Offers[i], candidate)) return i + 1;
            return 0;
        }
        public SelectionCandidate Highlight { get; set; }

        public bool ListOpen => IsPending && Offers.Count > 1 && Candidate == null;
        public void CloseList() {
            if (!ListOpen) return;
            Offers = Array.Empty<SelectionCandidate>();
            Candidate = null; Highlight = null; Problem = null;
        }

        public void Choose(SelectionCandidate candidate) {
            if (!IsPending || !Offers.Contains(candidate)) return;
            Candidate = candidate;
            Problem = null;
        }

        public bool Confirm() {
            if (!IsPending || Candidate == null) return false;
            if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
                return Refuse("The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain);
            // Shared identities cannot be targeted uniquely in a scene patch file.
            var sharedSource = false;
            var difference = Source == null ? null : Difference(Source, out sharedSource);
            if (difference != null)
                return Refuse(sharedSource ? "The inspected object shares its identity " + Source.Identity + " with another object, so a scene patch cannot target it. Cancel; a choice for this object can't be confirmed."
                    : "Scene Patcher couldn't confirm the inspected object. Details: " + difference + ". Cancel and inspect it again.");
            difference = Difference(Candidate, out var sharedCandidate);
            // InspectOnly skips shared-identity rejection because no patch entry will name the target.
            if (difference != null && sharedCandidate && InspectOnly && Source == null && Kind == SelectionKind.SceneObject && StillOffered(Candidate)) difference = null;
            if (difference != null)
                return Refuse(sharedCandidate ? "The candidate shares its identity " + Candidate.Identity + " with another object, so a scene patch cannot target it. Pick an object whose path is unique."
                    : "Scene Patcher couldn't confirm the selected object. Details: " + difference + ". Pick again.");
            if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
                return Refuse("The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain);
            Confirmed = new ConfirmedSelection(Candidate.Identity, Source?.Identity, Source ?? Candidate, maps);
            End();
            return true;
        }

        string Difference(SelectionCandidate candidate, out bool shared) {
            shared = false;
            var current = scene.Find(candidate.Identity).ToArray();
            var matches = current.Where(c => c.Identity.Equals(candidate.Identity)).Take(2).ToArray();
            if (matches.Length == 1 && candidate.Matches(matches[0])) return null;
            if (matches.Length > 1) { shared = true; return "several candidates share its identity"; }
            if (matches.Length == 1) return ReferenceEquals(matches[0].Handle, candidate.Handle) ? "its shape or placement changed" : "another object has its identity";
            return current.Any(c => ReferenceEquals(c.Handle, candidate.Handle)) ? "its identity or its supported edits changed" : "Scene Patcher can no longer find it";
        }

        bool StillOffered(SelectionCandidate candidate) =>
            scene.Find(candidate.Identity).Any(c => ReferenceEquals(c.Handle, candidate.Handle) && candidate.Matches(c));

        bool Refuse(string problem) {
            Offers = Array.Empty<SelectionCandidate>();
            Candidate = null;
            Problem = problem;
            return false;
        }

        public void Cancel() => End();

        void End() {
            IsPending = false;
            Offers = Array.Empty<SelectionCandidate>();
            Candidate = null;
            Highlight = null;
            Problem = null;
        }
    }

    // Non-inspect choices exclude shared identities and current bindings to prevent guaranteed refusals.
    public static class SelectionOffers {
        internal static IReadOnlyList<SelectionIdentity> TrackPickExclusions(
            TrackPickPurpose purpose, Func<IReadOnlyList<string>> constructionSegments, string? markerSegment) {
            if (purpose == TrackPickPurpose.ConstructionBinding)
                return constructionSegments().Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id)).ToArray();
            if (purpose == TrackPickPurpose.MarkerBinding && markerSegment != null && markerSegment.Length != 0)
                return new[] { SelectionIdentity.Graph(SelectionKind.TrackSegment, markerSegment) };
            return Array.Empty<SelectionIdentity>();
        }
        internal static bool ShowsCurrentRelations(bool confirmedShown) => !confirmedShown;
        internal static string ChoiceTag(string word, int number, int offers) => offers > 1 && number > 0 ? word + " " + number : word;
        internal static string ChoiceLine(string word, int number, int offers, SelectionIdentity identity) =>
            EditReasons.Sentence(ChoiceTag(word, number, offers) + ": " + ReferenceReadout.Selection(identity, ReferenceStatus.Observed));
        internal static string ChoiceLabel(string? label, IEnumerable<string>? offered, int? length = 40, SceneObservation? observation = null) {
            if (label == null) return "";
            var text = label;
            if (Split(label, out var family, out var segments, out var inactive)) {
                var observedPath = observation?.Identity.Path;
                var visibleName = observation?.DisplayName;
                if (observedPath != null && visibleName != observedPath.Substring(observedPath.LastIndexOf('/') + 1))
                    text = visibleName + (inactive ? " [inactive]" : "") + " (" + family + ")";
                else {
                    var depth = 1;
                    var others = new List<string[]>();
                    foreach (var other in offered ?? Array.Empty<string>())
                        if (other != null && other != label && Split(other, out _, out var path, out _)) others.Add(path);
                    while (depth < segments.Length && others.Exists(path => Tail(path, depth) == Tail(segments, depth))) depth++;
                    text = Tail(segments, depth) + (inactive ? " [inactive]" : "") + " (" + family + ")";
                }
            }
            return length is int limit && text.Length > limit ? text.Substring(0, Math.Max(1, limit - 3)) + "..." : text;
        }
        static bool Split(string label, out string family, out string[] segments, out bool inactive) {
            family = ""; segments = Array.Empty<string>(); inactive = false;
            var colon = label.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) return false;
            family = label.Substring(0, colon);
            var path = label.Substring(colon + 2);
            const string suffix = " [inactive]";
            if (path.EndsWith(suffix, StringComparison.Ordinal)) { inactive = true; path = path.Substring(0, path.Length - suffix.Length); }
            segments = path.Split('/');
            return segments.Length != 0 && segments[segments.Length - 1].Length != 0;
        }
        static string Tail(string[] segments, int count) => String.Join("/", segments, Math.Max(0, segments.Length - count), Math.Min(count, segments.Length));
        public static IReadOnlyList<SelectionCandidate> For(IEnumerable<SelectionCandidate> candidates, bool inspectOnly, SelectionIdentity excluded = null) =>
            For(candidates, inspectOnly, excluded == null ? null : new[] { excluded });
        public static IReadOnlyList<SelectionCandidate> For(IEnumerable<SelectionCandidate> candidates, bool inspectOnly, IEnumerable<SelectionIdentity> excluded) {
            var all = (candidates ?? Enumerable.Empty<SelectionCandidate>()).Where(c => c != null).ToArray();
            if (inspectOnly) return all;
            var shared = new HashSet<SelectionIdentity>(all.GroupBy(c => c.Identity).Where(group => group.Count() > 1).Select(group => group.Key));
            var current = new HashSet<SelectionIdentity>((excluded ?? Enumerable.Empty<SelectionIdentity>()).Where(identity => identity != null));
            return all.Where(c => !current.Contains(c.Identity) && !shared.Contains(c.Identity)).ToArray();
        }
    }

    public sealed class SelectionSession {
        readonly ISelectionScene scene;
        public PendingSelection Pending { get; private set; }
        public ConfirmedSelection Confirmed { get; private set; }
        public WorldPickShield WorldInput { get; }

        public SelectionSession(ISelectionScene scene) {
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            WorldInput = new WorldPickShield(() => Pending?.ClearOffers());
        }

        public void Begin(SelectionKind kind, string purpose, SelectionCandidate source = null, bool inspectOnly = false) {
            if (Pending != null) throw new InvalidOperationException("A selection is already pending");
            Pending = new PendingSelection(scene, kind, purpose, source) { InspectOnly = inspectOnly };
        }

        public bool Confirm() {
            if (Pending == null || !Pending.Confirm()) return false;
            var inspectOnly = Pending.InspectOnly;
            Confirmed = Pending.Confirmed;
            Pending = null;
            if (inspectOnly) WorldInput.EndChoice();
            return true;
        }

        public void Cancel(bool windowClosed = false) {
            var endsInspectionInput = windowClosed || Pending?.InspectOnly == true;
            Pending?.Cancel();
            Pending = null;
            if (endsInspectionInput) WorldInput.EndChoice();
        }
        public void Clear() {
            Cancel();
            Consume();
        }
        public bool Inspect(object inspectedHandle, SelectionIdentity inspectedIdentity) {
            if (Confirmed == null || Confirmed.AppliesTo(inspectedHandle, inspectedIdentity)) return false;
            Consume();
            return true;
        }
        public void Consume() { Confirmed = null; }
    }
}
