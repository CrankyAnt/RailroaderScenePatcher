// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum TrackPickPurpose
{
    Snap,
    Follow,
    TrackLocation,
    ConstructionSegment,
    MilestoneLink,
    CircuitStart,
    CircuitEnd,
    CircuitIsland,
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
    internal IReadOnlyList<ModFeature>? OtherPlace { get; }

    SelectionIdentity(
        SelectionKind kind,
        TargetIdentity? target,
        string? identifier,
        IReadOnlyList<ModFeature>? otherPlace = null
    )
    {
        Kind = kind;
        Target = target;
        Identifier = identifier;
        OtherPlace = otherPlace;
    }

    internal SelectionIdentity AtOtherPlace(IReadOnlyList<ModFeature> features) =>
        new(Kind, Target, Identifier, features);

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
            && Target.Structure == other.Target.Structure
            && (
                OtherPlace == null
                    ? other.OtherPlace == null
                    : other.OtherPlace != null && OtherPlace.SequenceEqual(other.OtherPlace)
            );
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
    public bool StandsForGroup { get; }

    public SelectionCandidate(
        object handle,
        SelectionIdentity identity,
        string label,
        string? evidence = null,
        bool standsForGroup = false
    )
    {
        Handle = handle ?? throw new ArgumentNullException(nameof(handle));
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        Label = label;
        Evidence = evidence;
        StandsForGroup = standsForGroup;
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

public sealed class PickedTrack(
    SelectionCandidate candidate,
    IReadOnlyList<string> mapIds,
    IReadOnlyList<double>? clickedPoint
)
{
    public SelectionCandidate Candidate { get; } = candidate;
    public SelectionIdentity Identity => Candidate.Identity;
    public IReadOnlyList<string> MapIds { get; } = mapIds;
    public IReadOnlyList<double>? ClickedPoint { get; } = clickedPoint;
}

public sealed class PendingSelection
{
    readonly ISelectionScene scene;
    readonly string[] maps;
    readonly HashSet<SelectionIdentity> current;
    public SelectionKind Kind { get; }
    public TrackPickPurpose? Purpose { get; }
    public bool InspectOnly => Purpose == null;
    public SelectionCandidate? Source { get; }
    public bool IsPending { get; private set; } = true;
    public IReadOnlyList<SelectionCandidate> Offers { get; private set; } = Array.Empty<SelectionCandidate>();
    public SelectionCandidate? Candidate { get; private set; }
    public string? Problem { get; private set; }
    internal StatusTone ProblemTone { get; private set; }

    public PendingSelection(
        ISelectionScene scene,
        SelectionKind kind,
        TrackPickPurpose? purpose,
        SelectionCandidate? source = null,
        IEnumerable<SelectionIdentity>? current = null
    )
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        Kind = kind;
        Purpose = purpose;
        Source = source;
        this.current = new HashSet<SelectionIdentity>(current ?? Array.Empty<SelectionIdentity>());
        maps = scene.MapIds.ToArray();
        if (maps.Length == 0 || maps.Any(String.IsNullOrWhiteSpace))
            throw new InvalidOperationException("The loaded map context is unavailable");
    }

    Dictionary<SelectionCandidate, IReadOnlyList<double>?> clickedPoints = new();

    public void Offer(
        IEnumerable<SelectionCandidate> hits,
        Func<SelectionCandidate, IReadOnlyList<double>?>? clickedPoint = null
    )
    {
        if (!IsPending)
            return;
        ClearOffers();
        Offers = Array.AsReadOnly(hits.Where(c => c != null && c.Identity.Kind == Kind).ToArray());
        clickedPoints = Offers.Distinct().ToDictionary(offer => offer, offer => clickedPoint?.Invoke(offer));
        ProblemTone = StatusTone.Plain;
        if (Offers.Count == 1)
            Choose(Offers[0]);
        else
            Problem =
                Offers.Count > 1 ? SeveralOffers
                : InspectOnly ? NoObjectOffer
                : NoOffer;
    }

    public void ClearOffers()
    {
        Offers = Array.Empty<SelectionCandidate>();
        Candidate = null;
        Highlight = null;
        Problem = null;
    }

    public const string SeveralOffers = "Select a row from the list.";
    public string OfferCountText => Offers.Count + (Kind == SelectionKind.SceneObject ? " objects." : " candidates.");
    public const string NoOffer = NoOfferStart + "Try a different point.";
    public const string NoObjectOffer = NoOffer + " To change a Map Editor object, use the Map Editor.";
    const string NoOfferStart = "Nothing to select where you clicked. ";

    public static string CurrentBindingOffer(SelectionIdentity current) =>
        current + " is already one of this bridge's construction segments, so nothing changed. Select another segment.";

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
        if (ListOpen)
            ClearOffers();
    }

    public void Choose(SelectionCandidate candidate)
    {
        if (!IsPending || !Offers.Contains(candidate))
            return;
        if (current.Contains(candidate.Identity))
        {
            ClearOffers();
            Problem = CurrentBindingOffer(candidate.Identity);
            return;
        }
        Candidate = candidate;
        Problem = null;
    }

    internal PickedTrack? TakePick()
    {
        if (!IsPending || Candidate is not { } candidate)
            return null;
        if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
            return Refuse(
                "The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain
            );
        if (Source is { } source && Difference(source, out var sharedSource) is { } sourceDifference)
            return Refuse(
                sharedSource
                    ? "The inspected object shares its identity "
                        + source.Identity
                        + " with another object, so a scene patch can't target it. Nothing was applied. Click Cancel."
                    : "Nothing was applied because Scene Patcher couldn't verify the inspected object. Details: "
                        + sourceDifference
                        + ". Click Cancel and inspect it again."
            );
        if (Difference(candidate, out var sharedCandidate) is { } difference)
            return Refuse(
                sharedCandidate
                    ? "That item shares its identity "
                        + candidate.Identity
                        + " with another track or node, so a scene patch can't use it. Select one with a unique ID."
                    : NotSelected(difference)
            );
        if (!maps.SequenceEqual(scene.MapIds, StringComparer.Ordinal))
            return Refuse(
                "The map changed while you were selecting in the world. " + WindowGuidance.CancelAndStartAgain
            );
        var picked = new PickedTrack(candidate, Array.AsReadOnly(maps), clickedPoints[candidate]);
        Cancel();
        return picked;
    }

    internal SelectionCandidate? Take()
    {
        if (!IsPending || Candidate is not { } candidate)
            return null;
        if (!StillOffered(candidate))
        {
            Refuse(NotSelected(Difference(candidate, out _) ?? "Scene Patcher can no longer find it"));
            return null;
        }
        ClearOffers();
        return candidate;
    }

    static string NotSelected(string difference) =>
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

    PickedTrack? Refuse(string problem)
    {
        ClearOffers();
        Problem = problem;
        ProblemTone = StatusTone.Bad;
        return null;
    }

    public void Cancel()
    {
        IsPending = false;
        ClearOffers();
    }
}

public static class SelectionOffers
{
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

    internal static string PickedLog(string? forObject, string label) =>
        EditFeedback.LogEntry("World choice", forObject, "Picked: " + label + ".");

    internal static string SelectedLog(string path) => EditFeedback.LogEntry("Select in world", path, "Selected.");

    internal static string ChoiceTag(string word, int number, int offers) =>
        offers > 1 && number > 0 ? word + " " + number : word;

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
}

public sealed class SelectionSession
{
    readonly ISelectionScene scene;
    public PendingSelection? Choice { get; private set; }
    public PendingSelection? Pending => Choice is { InspectOnly: false } ? Choice : null;
    public PendingSelection? Selecting => Choice is { InspectOnly: true } ? Choice : null;
    public WorldPickShield WorldInput { get; }

    public SelectionSession(ISelectionScene scene)
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        WorldInput = new WorldPickShield(() => Selecting?.ClearOffers());
    }

    public void Begin(
        SelectionKind kind,
        TrackPickPurpose purpose,
        SelectionCandidate? source = null,
        IEnumerable<SelectionIdentity>? current = null
    )
    {
        if (Pending != null)
            throw new InvalidOperationException("A selection is already pending");
        var pick = new PendingSelection(scene, kind, purpose, source, current);
        StopSelecting();
        Choice = pick;
    }

    public void StartSelecting()
    {
        if (Pending != null)
            throw new InvalidOperationException("A selection is already pending");
        Choice = new PendingSelection(scene, SelectionKind.SceneObject, null);
    }

    public SelectionCandidate? TakeSelected() => Selecting?.Take();

    public void StopSelecting()
    {
        if (Selecting == null)
            return;
        Choice = null;
        WorldInput.EndChoice();
    }

    public PickedTrack? TakePick()
    {
        var picked = Pending?.TakePick();
        if (picked != null)
            Choice = null;
        return picked;
    }

    public void Cancel()
    {
        if (Pending == null)
            return;
        Pending.Cancel();
        Choice = null;
    }

    public bool PicksForAnother(object? inspectedHandle, SelectionIdentity? inspectedIdentity) =>
        Pending?.Source is { } source
        && (
            inspectedIdentity != null
                ? !inspectedIdentity.Equals(source.Identity)
                : !ReferenceEquals(source.Handle, inspectedHandle)
        );
}
