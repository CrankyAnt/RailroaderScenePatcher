// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal enum TrackPickPurpose
{
    Other,
    Snap,
    Follow,
    MarkerBinding,
    ConstructionBinding,
}

public enum SelectionKind
{
    SceneObject,
    TrackSegment,
    TrackNode,
}

public sealed class SelectionIdentity : IEquatable<SelectionIdentity>
{
    public SelectionKind Kind { get; }
    public TargetIdentity? Target { get; }
    public string? Identifier { get; }

    SelectionIdentity(SelectionKind kind, TargetIdentity? target, string? identifier)
    {
        Kind = kind;
        Target = target;
        Identifier = identifier;
    }

    public static SelectionIdentity SceneObject(TargetIdentity target)
    {
        if (target == null || new[] { target.Scene, target.Path, target.Component }.Any(String.IsNullOrWhiteSpace))
            throw new ArgumentException("A complete scene identity is required", nameof(target));
        return new SelectionIdentity(SelectionKind.SceneObject, target, null);
    }

    public static SelectionIdentity Graph(SelectionKind kind, string identifier)
    {
        if (
            (kind != SelectionKind.TrackSegment && kind != SelectionKind.TrackNode)
            || String.IsNullOrWhiteSpace(identifier)
        )
            throw new ArgumentException("A track segment or node identifier is required");
        return new SelectionIdentity(kind, null, identifier);
    }

    public bool Equals(SelectionIdentity? other)
    {
        if (other == null || Kind != other.Kind)
            return false;
        if (Target == null)
            return Identifier == other.Identifier;
        return other.Target != null
            && TargetIdentity.SameObject(Target, other.Target)
            && Target.Structure == other.Target.Structure;
    }

    public override bool Equals(object? obj) => Equals(obj as SelectionIdentity);

    public override int GetHashCode() => Kind.GetHashCode() ^ (Identifier ?? Target?.Path ?? "").GetHashCode();

    public override string ToString() =>
        Target == null
            ? (Kind == SelectionKind.TrackSegment ? "Track segment " : "Track node ") + Identifier
            : Target.Label;
}

public sealed class SelectionCandidate
{
    public object Handle { get; }
    public SelectionIdentity Identity { get; }
    public string Label { get; }
    public string? Evidence { get; }

    public string? Family { get; }
    public bool Active { get; } = true;

    public SelectionCandidate(object handle, SelectionIdentity identity, string label, string? evidence = null)
    {
        Handle = handle ?? throw new ArgumentNullException(nameof(handle));
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        Label = label;
        Evidence = evidence;
    }

    internal SelectionCandidate(
        object handle,
        SelectionIdentity identity,
        string? family,
        bool active,
        string? evidence = null
    )
        : this(handle, identity, SelectionOffers.Label(identity, family, active), evidence)
    {
        Family = family;
        Active = active;
    }

    public bool Matches(SelectionCandidate? current) =>
        current != null
        && ReferenceEquals(Handle, current.Handle)
        && Identity.Equals(current.Identity)
        && Evidence == current.Evidence;
}

public interface ISelectionScene
{
    IEnumerable<string> MapIds { get; }
    IEnumerable<SelectionCandidate> Discover(SelectionKind kind);
    IEnumerable<SelectionCandidate> Find(SelectionIdentity identity);
}

public sealed class ConfirmedSelection
{
    readonly SelectionCandidate owner;
    public SelectionIdentity Identity { get; }
    public SelectionIdentity? Source { get; }
    public IReadOnlyList<string> MapIds { get; }
    public IReadOnlyList<double>? ClickedPoint { get; }

    internal ConfirmedSelection(
        SelectionIdentity identity,
        SelectionIdentity? source,
        SelectionCandidate owner,
        string[] maps,
        IReadOnlyList<double>? clickedPoint
    )
    {
        Identity = identity;
        Source = source;
        ClickedPoint = clickedPoint;
        this.owner = owner;
        MapIds = Array.AsReadOnly((string[])maps.Clone());
    }

    public bool AppliesTo(object? inspectedHandle, SelectionIdentity? inspectedIdentity) =>
        inspectedIdentity != null
            ? inspectedIdentity.Equals(owner.Identity)
            : inspectedHandle != null && ReferenceEquals(owner.Handle, inspectedHandle);
}

public sealed class PendingSelection
{
    readonly ISelectionScene scene;
    readonly string[] maps;
    public SelectionKind Kind { get; }
    public string Purpose { get; }
    public SelectionCandidate? Source { get; }
    public bool IsPending { get; private set; } = true;
    public IReadOnlyList<SelectionCandidate> Offers { get; private set; } = Array.Empty<SelectionCandidate>();
    public SelectionCandidate? Candidate { get; private set; }
    public ConfirmedSelection? Confirmed { get; private set; }
    public string? Problem { get; private set; }
    internal StatusTone ProblemTone { get; private set; }

    public PendingSelection(
        ISelectionScene scene,
        SelectionKind kind,
        string purpose,
        SelectionCandidate? source = null
    )
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        Kind = kind;
        Purpose = purpose;
        Source = source;
        maps = scene.MapIds.ToArray();
        if (maps.Length == 0 || maps.Any(String.IsNullOrWhiteSpace))
            throw new InvalidOperationException("The loaded map context is unavailable");
    }

    public bool InspectOnly { get; internal set; }
    bool crossingSetup;
    Dictionary<SelectionCandidate, IReadOnlyList<double>?> clickedPoints = new();

    public void Offer(
        IEnumerable<SelectionCandidate> hits,
        bool isCrossingSetup = false,
        IEnumerable<SelectionCandidate>? currentBindings = null,
        Func<SelectionCandidate, IReadOnlyList<double>?>? clickedPoint = null
    )
    {
        if (!IsPending)
            return;
        Offers = Array.AsReadOnly(hits.Where(c => c != null && c.Identity.Kind == Kind).ToArray());
        clickedPoints = Offers.Distinct().ToDictionary(offer => offer, offer => clickedPoint?.Invoke(offer));
        crossingSetup = isCrossingSetup && Kind == SelectionKind.SceneObject;
        Candidate = Offers.Count == 1 ? Offers[0] : null;
        Highlight = null;
        var bound =
            Offers.Count == 0 ? currentBindings?.FirstOrDefault(c => c != null && c.Identity.Kind == Kind) : null;
        Problem =
            bound != null ? CurrentBindingOffer(bound.Identity)
            : Offers.Count == 0
                ? InspectOnly ? NoObjectOffer
                    : NoOffer
            : Offers.Count > 1 ? SeveralOffers
            : null;
        ProblemTone = StatusTone.Plain;
    }

    public void ClearOffers()
    {
        Offers = Array.Empty<SelectionCandidate>();
        Candidate = null;
        Highlight = null;
        crossingSetup = false;
        Problem = null;
    }

    public const string SeveralOffers = "Select a row from the list.";
    public string OfferCountText =>
        Offers.Count
        + (
            crossingSetup && ListOpen ? " objects from the selected crossing."
            : Kind == SelectionKind.SceneObject ? " objects."
            : " candidates."
        );
    public string OfferListInstruction =>
        crossingSetup && ListOpen ? "Select a crossing object from the list." : SeveralOffers;
    public const string NoOffer = NoOfferStart + "Try a different point.";
    public const string NoObjectOffer = NoOffer + " To change a Map Editor object, use the Map Editor.";
    const string NoOfferStart = "Nothing to select where you clicked. ";

    public static string CurrentBindingOffer(SelectionIdentity current) =>
        NoOfferStart + current + " is already the current binding.";

    public int Number(SelectionCandidate candidate)
    {
        for (var i = 0; i < Offers.Count; i++)
            if (ReferenceEquals(Offers[i], candidate))
                return i + 1;
        return 0;
    }

    public SelectionCandidate? Highlight { get; set; }

    public bool ListOpen => IsPending && Offers.Count > 1 && Candidate == null;

    public void CloseList()
    {
        if (!ListOpen)
            return;
        Offers = Array.Empty<SelectionCandidate>();
        Candidate = null;
        Highlight = null;
        Problem = null;
    }

    public void Choose(SelectionCandidate candidate)
    {
        if (!IsPending || !Offers.Contains(candidate))
            return;
        Candidate = candidate;
        Problem = null;
    }

    public bool Confirm()
    {
        var candidate = Candidate;
        if (!IsPending || candidate == null)
            return false;
        if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
            return Refuse(
                "The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain
            );
        if (Source is { } source && Difference(source, out var sharedSource) is { } sourceDifference)
            return Refuse(
                sharedSource
                    ? "The inspected object shares its identity "
                        + source.Identity
                        + " with another object, so a scene patch cannot target it. You can't confirm a choice for this object. Click Cancel."
                    : "Scene Patcher couldn't confirm the inspected object. Details: "
                        + sourceDifference
                        + ". Click Cancel and inspect it again."
            );
        if (Difference(candidate, out var sharedCandidate) is { } difference)
            return Refuse(
                sharedCandidate
                    ? "The candidate shares its identity "
                        + candidate.Identity
                        + " with another object, so a scene patch cannot target it. Pick an object whose path is unique."
                    : NotConfirmed(difference)
            );
        if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
            return Refuse(
                "The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain
            );
        Confirmed = new ConfirmedSelection(
            candidate.Identity,
            Source?.Identity,
            Source ?? candidate,
            maps,
            clickedPoints.TryGetValue(candidate, out var point) ? point : null
        );
        End();
        return true;
    }

    internal SelectionCandidate? Take()
    {
        if (!IsPending || Candidate is not { } candidate)
            return null;
        if (!StillOffered(candidate))
        {
            Refuse(NotConfirmed(Difference(candidate, out _) ?? "Scene Patcher can no longer find it"));
            return null;
        }
        ClearOffers();
        return candidate;
    }

    static string NotConfirmed(string difference) =>
        "That item wasn't selected because " + difference + ". Try clicking again.";

    string? Difference(SelectionCandidate candidate, out bool shared)
    {
        shared = false;
        var current = scene.Find(candidate.Identity).ToArray();
        var matches = current.Where(c => c.Identity.Equals(candidate.Identity)).Take(2).ToArray();
        if (matches.Length == 1 && candidate.Matches(matches[0]))
            return null;
        if (matches.Length > 1)
        {
            shared = true;
            return "several candidates share its identity";
        }
        if (matches.Length == 1)
            return ReferenceEquals(matches[0].Handle, candidate.Handle)
                ? "its shape or placement changed"
                : "another object has its identity";
        return current.Any(c => ReferenceEquals(c.Handle, candidate.Handle))
            ? "its identity or its supported edits changed"
            : "Scene Patcher can no longer find it";
    }

    bool StillOffered(SelectionCandidate candidate) =>
        scene.Find(candidate.Identity).Any(c => ReferenceEquals(c.Handle, candidate.Handle) && candidate.Matches(c));

    bool Refuse(string problem)
    {
        Offers = Array.Empty<SelectionCandidate>();
        Candidate = null;
        Problem = problem;
        ProblemTone = StatusTone.Bad;
        return false;
    }

    public void Cancel() => End();

    void End()
    {
        IsPending = false;
        Offers = Array.Empty<SelectionCandidate>();
        Candidate = null;
        Highlight = null;
        Problem = null;
    }
}

public static class SelectionOffers
{
    internal static IReadOnlyList<SelectionIdentity> TrackPickExclusions(
        TrackPickPurpose purpose,
        Func<IReadOnlyList<string>> constructionSegments,
        string? markerSegment
    )
    {
        if (purpose == TrackPickPurpose.ConstructionBinding)
            return constructionSegments()
                .Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id))
                .ToArray();
        if (purpose == TrackPickPurpose.MarkerBinding && markerSegment != null && markerSegment.Length != 0)
            return new[] { SelectionIdentity.Graph(SelectionKind.TrackSegment, markerSegment) };
        return Array.Empty<SelectionIdentity>();
    }

    internal static bool ShowsCurrentRelations(bool confirmedShown) => !confirmedShown;

    const string InactiveSuffix = " [inactive]";

    internal static string Label(SelectionIdentity identity, string? family, bool active) =>
        (
            family != null && identity.Target != null
                ? family + ": " + identity.Target.Path
                : ReferenceReadout.Selection(identity, ReferenceStatus.Observed)
        ) + (active ? "" : InactiveSuffix);

    internal static string ChoiceLog(string? forObject, string problem, IReadOnlyList<SelectionCandidate>? offers) =>
        EditFeedback.LogEntry(
            "World choice",
            forObject,
            problem
                + (
                    offers == null || offers.Count < 2
                        ? ""
                        : " Candidates: "
                            + String.Join(
                                "; ",
                                offers.Select((offer, i) => (i + 1) + " " + ChoiceLabel(offer, offers, 80))
                            )
                )
        );

    internal static string ChoiceConfirmedLog(string? forObject, string label) =>
        EditFeedback.LogEntry("World choice", forObject, "Confirmed choice: " + label + ".");

    internal static string SelectedLog(string path) => EditFeedback.LogEntry("Select in world", path, "Selected.");

    internal static string ChoiceTag(string word, int number, int offers) =>
        offers > 1 && number > 0 ? word + " " + number : word;

    internal static string ChoiceLine(string word, int number, int offers, SelectionIdentity identity) =>
        EditReasons.Sentence(
            ChoiceTag(word, number, offers) + ": " + ReferenceReadout.Selection(identity, ReferenceStatus.Observed)
        );

    internal static string ChoiceLabel(
        SelectionCandidate? candidate,
        IEnumerable<SelectionCandidate>? offered,
        int? length = 40,
        SceneObservation? observation = null
    )
    {
        if (candidate == null)
            return "";
        var text = candidate.Label;
        if (Named(candidate) is { } segments)
        {
            var suffix = (candidate.Active ? "" : InactiveSuffix) + " (" + candidate.Family + ")";
            var observedPath = observation?.Identity.Path;
            var visibleName = observation?.DisplayName;
            if (observedPath != null && visibleName != observedPath.Substring(observedPath.LastIndexOf('/') + 1))
                text = visibleName + suffix;
            else
            {
                var depth = 1;
                var others = new List<string[]>();
                foreach (var other in offered ?? Array.Empty<SelectionCandidate>())
                    if (other != null && !SameName(other, candidate) && Named(other) is { } path)
                        others.Add(path);
                while (depth < segments.Length && others.Exists(path => Tail(path, depth) == Tail(segments, depth)))
                    depth++;
                text = Tail(segments, depth) + suffix;
            }
        }
        return Shortened(text, length);
    }

    internal static string Shortened(string text, int? length = 40) =>
        length is int limit && text.Length > limit ? text.Substring(0, Math.Max(1, limit - 3)) + "..." : text;

    static string[]? Named(SelectionCandidate candidate)
    {
        if (String.IsNullOrEmpty(candidate.Family) || candidate.Identity.Target?.Path is not string path)
            return null;
        var segments = path.Split('/');
        return segments[segments.Length - 1].Length != 0 ? segments : null;
    }

    static bool SameName(SelectionCandidate a, SelectionCandidate b) =>
        a.Family == b.Family && a.Active == b.Active && a.Identity.Target?.Path == b.Identity.Target?.Path;

    static string Tail(string[] segments, int count) =>
        String.Join("/", segments, Math.Max(0, segments.Length - count), Math.Min(count, segments.Length));

    public static IReadOnlyList<SelectionCandidate> For(
        IEnumerable<SelectionCandidate>? candidates,
        bool inspectOnly,
        SelectionIdentity? excluded = null
    ) => For(candidates, inspectOnly, excluded == null ? null : new[] { excluded });

    public static IReadOnlyList<SelectionCandidate> For(
        IEnumerable<SelectionCandidate>? candidates,
        bool inspectOnly,
        IEnumerable<SelectionIdentity>? excluded
    )
    {
        var all = (candidates ?? Enumerable.Empty<SelectionCandidate>()).Where(c => c != null).ToArray();
        if (inspectOnly)
            return all;
        var shared = new HashSet<SelectionIdentity>(
            all.GroupBy(c => c.Identity).Where(group => group.Count() > 1).Select(group => group.Key)
        );
        var current = new HashSet<SelectionIdentity>(
            (excluded ?? Enumerable.Empty<SelectionIdentity>()).Where(identity => identity != null)
        );
        return all.Where(c => !current.Contains(c.Identity) && !shared.Contains(c.Identity)).ToArray();
    }
}

public sealed class SelectionSession
{
    readonly ISelectionScene scene;
    public PendingSelection? Choice { get; private set; }
    public PendingSelection? Pending => Choice is { InspectOnly: false } ? Choice : null;
    public PendingSelection? Selecting => Choice is { InspectOnly: true } ? Choice : null;
    public ConfirmedSelection? Confirmed { get; private set; }
    public WorldPickShield WorldInput { get; }

    public SelectionSession(ISelectionScene scene)
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        WorldInput = new WorldPickShield(() => Selecting?.ClearOffers());
    }

    public void Begin(SelectionKind kind, string purpose, SelectionCandidate? source = null)
    {
        if (Pending != null)
            throw new InvalidOperationException("A selection is already pending");
        var pick = new PendingSelection(scene, kind, purpose, source);
        StopSelecting();
        Choice = pick;
    }

    public void StartSelecting(string purpose)
    {
        if (Pending != null)
            throw new InvalidOperationException("A selection is already pending");
        Choice = new PendingSelection(scene, SelectionKind.SceneObject, purpose) { InspectOnly = true };
    }

    public SelectionCandidate? TakeSelected() => Selecting?.Take();

    public void StopSelecting()
    {
        if (Selecting == null)
            return;
        Choice = null;
        WorldInput.EndChoice();
    }

    public bool Confirm()
    {
        if (Pending == null || !Pending.Confirm())
            return false;
        Confirmed = Pending.Confirmed;
        Choice = null;
        return true;
    }

    public void Cancel()
    {
        if (Pending == null)
            return;
        Pending.Cancel();
        Choice = null;
    }

    public bool Inspect(object? inspectedHandle, SelectionIdentity? inspectedIdentity)
    {
        if (Confirmed == null || Confirmed.AppliesTo(inspectedHandle, inspectedIdentity))
            return false;
        Consume();
        return true;
    }

    public void Consume()
    {
        Confirmed = null;
    }
}
