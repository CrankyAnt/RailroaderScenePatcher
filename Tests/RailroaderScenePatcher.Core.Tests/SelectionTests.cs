// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SelectionTests
{
    static readonly int[] CrossingGroupObjects = { 2, 1, 3 };
    static readonly string[] ConfirmedMapIds = { "map", "layer" };

    sealed class Candidates : ISelectionScene
    {
        public string[] Maps = { "map", "layer" };
        public IEnumerable<string> MapIds => Maps;
        public readonly List<SelectionCandidate> Items = new List<SelectionCandidate>();

        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
            Items.Where(c => c.Identity.Kind == kind);

        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
    }

    sealed class FindingCandidates : ISelectionScene
    {
        public IEnumerable<string> MapIds => new[] { "map" };
        public readonly List<SelectionCandidate> Items = new List<SelectionCandidate>();

        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
            Items.Where(c => c.Identity.Kind == kind);

        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity)
        {
            return Items
                .Where(c =>
                    c.Identity.Kind == identity.Kind
                    && (
                        identity.Target == null
                            ? c.Identity.Identifier == identity.Identifier
                            : SameTarget(NotNull(c.Identity.Target), identity.Target)
                    )
                )
                .ToArray();
        }

        static bool SameTarget(TargetIdentity a, TargetIdentity b) =>
            a.Scene == b.Scene && a.Path == b.Path && a.Component == b.Component;
    }

    sealed class BoardFixture
    {
        public Scene Scene = new Scene();
        public Candidates Candidates = new Candidates();
        public Box Original = new Box { X = 7 },
            Replacement = new Box { X = 9 };
        public SelectionCandidate Candidate,
            OriginalCandidate;
        public string Json;
        public ScenePatchFileResult? Result;

        public BoardFixture(bool applyMove = false)
        {
            Scene.Objects["original"] = new List<object> { Original };
            Scene.Objects["replacement"] = new List<object> { Replacement };
            Candidate = Obj(Replacement, "replacement", "Replacement board");
            OriginalCandidate = Obj(Original, "original", "Original board");
            Candidates.Items.Add(Candidate);
            Json = Doc(
                "\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"replacement\",\"component\":\"Culler\"},"
                    + FixedPlacement(new[] { 112.0, 2, 3 })
                    + ",\"dependsOn\":[]}"
            );
            if (applyMove)
            {
                Result = new PatchEngine(Scene).Apply(Json);
                Check(
                    Result.Outcomes["move"].Applied && Original.X == 7 && Replacement.X == 12,
                    "Replacement fixture applies move"
                );
            }
        }
    }

    static SelectionCandidate Obj(
        object handle,
        string path,
        string? label = null,
        string comp = "Culler",
        string scene = "scene",
        string? structure = null
    ) =>
        new SelectionCandidate(
            handle,
            SelectionIdentity.SceneObject(new TargetIdentity(scene, path, comp, structure)),
            label ?? path
        );

    static SelectionCandidate Graph(SelectionKind kind, string id, string? geom = null, object? handle = null) =>
        new SelectionCandidate(handle ?? new object(), SelectionIdentity.Graph(kind, id), id, geom);

    static void Start(SelectionSession s, SelectionKind kind, SelectionCandidate? src, params SelectionCandidate[] hits)
    {
        s.Begin(kind, "Pick", src);
        NotNull(s.Pending).Offer(hits);
    }

    internal static void Run()
    {
        AChoiceAmongSeveralOffersIsExplicit();
        ConfirmationEndsWhenInspectionChanges();
        UnresolvedSceneTargets();
        ReplacementChoices();
        ConfirmationFindsOneIdentity();
        ConfirmationKeepsTheClickedPoint();
        Console.WriteLine("PASS: selection tests");
    }

    static void ConfirmationKeepsTheClickedPoint()
    {
        var scene = new FindingCandidates();
        SelectionCandidate near = Graph(SelectionKind.TrackSegment, "S1"),
            far = Graph(SelectionKind.TrackSegment, "S2");
        scene.Items.AddRange(new[] { near, far });
        foreach (var fromList in new[] { false, true })
        {
            var camera = 10.0;
            var pending = new PendingSelection(scene, SelectionKind.TrackSegment, "Pick");
            pending.Offer(fromList ? new[] { far, near } : new[] { near }, clickedPoint: hit =>
                new[] { camera, ReferenceEquals(hit, near) ? 1 : 2, 0 }
            );
            camera = 500;
            if (fromList)
                pending.Choose(near);
            Check(
                pending.Confirm()
                    && NotNull(NotNull(pending.Confirmed).ClickedPoint).SequenceEqual(new[] { 10.0, 1, 0 }),
                "Confirm keeps the point of the click after the camera moves, from a list: " + fromList
            );
        }
    }

    static void AChoiceAmongSeveralOffersIsExplicit()
    {
        var candidates = new Candidates();
        SelectionCandidate first = Obj(new object(), "replacement", "Replacement board"),
            second = Obj(new object(), "original", "Original board");
        var members = Enumerable
            .Range(0, 3)
            .Select(i => Obj(new object(), "crossing/" + i, "Crossing " + i, "c", "s"))
            .ToArray();
        candidates.Items.AddRange(new[] { first, second }.Concat(members));
        var marker = new PickTarget(300, 300, true, false);
        var crossing = new PickGroup(marker, CrossingGroupObjects, kind: ComplexKind.GradeCrossingSetup, choiceRoot: 1);
        var picked = WorldPick.Resolve(
            301,
            299,
            new[] { new PickTarget(900, 300, true, false), marker, marker, marker },
            new[] { crossing }
        );
        var pool = new[] { first }.Concat(members).ToArray();
        var crossingOffers = picked.Objects.Select(i => pool[i]).ToArray();
        var overlapping = WorldPick.Resolve(
            301,
            299,
            new[] { new PickTarget(302, 308, true, false), marker, marker, marker },
            new[] { crossing }
        );
        var overlappingOffers = overlapping.Objects.Select(i => pool[i]).ToArray();
        foreach (
            var (rule, offers, crossingSetup, hover, chosen, expected) in new (
                string,
                SelectionCandidate[],
                bool,
                SelectionCandidate?,
                SelectionCandidate?,
                SelectionCandidate?
            )[]
            {
                ("A single hit confirms", new[] { first }, false, null, null, first),
                ("Several hits wait for a choice", new[] { first, second }, false, null, null, null),
                ("Hovering an offer chooses nothing", new[] { first, second }, false, second, null, null),
                ("A chosen offer confirms", new[] { first, second }, false, first, second, second),
                ("A crossing pick waits for a choice", crossingOffers, picked.IsCrossingSetup, null, null, null),
                (
                    "A marker that overlaps a group symbol is offered beside the group",
                    overlappingOffers,
                    overlapping.IsCrossingSetup,
                    null,
                    first,
                    first
                ),
                (
                    "A group symbol that a marker overlaps is offered beside the marker",
                    overlappingOffers,
                    overlapping.IsCrossingSetup,
                    null,
                    members[0],
                    members[0]
                ),
                (
                    "A chosen first crossing row confirms the crossing root",
                    crossingOffers,
                    picked.IsCrossingSetup,
                    null,
                    crossingOffers[0],
                    members[0]
                ),
            }
        )
        {
            var pending = new PendingSelection(candidates, SelectionKind.SceneObject, "Select scene object");
            pending.Offer(offers, crossingSetup);
            if (hover != null)
                pending.Highlight = hover;
            if (chosen != null)
                pending.Choose(chosen);
            var confirmed = pending.Confirm();
            Check(
                confirmed == (expected != null)
                    && (expected == null || pending.Confirmed?.Identity.Equals(expected.Identity) == true),
                rule
            );
        }
    }

    static void ConfirmationEndsWhenInspectionChanges()
    {
        var scene = new Candidates();
        var board = Obj(new object(), "Bryson House Track");
        var boardId = board.Identity;
        var track = Graph(SelectionKind.TrackSegment, "Szqa");
        scene.Items.Add(board);
        scene.Items.Add(track);
        var session = new SelectionSession(scene);

        session.Begin(SelectionKind.SceneObject, "Select in world", inspectOnly: true);
        NotNull(session.Pending).Offer(new[] { board });
        Check(session.Confirm(), "Confirm inspect-only");
        var inspected = session.Confirmed;
        Check(
            !session.Inspect(board.Handle, boardId)
                && ReferenceEquals(inspected, session.Confirmed)
                && session.Inspect(new object(), null)
                && session.Confirmed == null
                && !session.Inspect(board.Handle, boardId)
                && session.Confirmed == null,
            "Inspection confirmation clears on other object"
        );

        Start(session, SelectionKind.TrackSegment, board, track);
        Check(session.Confirm(), "Confirm Follow");
        var follow = session.Confirmed;
        Check(
            !session.Inspect(board.Handle, boardId)
                && ReferenceEquals(follow, session.Confirmed)
                && session.Inspect(new object(), null)
                && session.Confirmed == null,
            "Follow target clears on change"
        );

        var signalId = SelectionIdentity.SceneObject(
            new TargetIdentity("scene", "Bryson House Track", "CrossingSignal")
        );
        Start(session, SelectionKind.TrackSegment, board, track);
        Check(session.Confirm(), "Confirm segment for first component");
        var picked = NotNull(session.Confirmed);
        var refreshedId = SelectionIdentity.SceneObject(new TargetIdentity("scene", "Bryson House Track", "Culler"));
        Check(
            !session.Inspect(board.Handle, refreshedId)
                && ReferenceEquals(picked, session.Confirmed)
                && picked.AppliesTo(board.Handle, refreshedId)
                && !picked.AppliesTo(board.Handle, signalId)
                && session.Inspect(board.Handle, signalId)
                && session.Confirmed == null
                && !session.Inspect(board.Handle, boardId)
                && session.Confirmed == null,
            "Confirmation scopes to component entry across shared handle"
        );
    }

    static void ConfirmationFindsOneIdentity()
    {
        var scene = new FindingCandidates();
        object board = new object(),
            track = new object();
        var source = Obj(board, "board", "Board");
        var segment = Graph(SelectionKind.TrackSegment, "S1", "geometry A", track);
        scene.Items.Add(source);
        scene.Items.Add(segment);
        var choice = new PendingSelection(
            scene,
            SelectionKind.TrackSegment,
            "Select replacement track segment",
            source
        );
        choice.Offer(new[] { segment });
        Check(choice.Confirm(), "Confirmation finds source and candidate");

        void RefusalCase(
            string label,
            Action mutate,
            SelectionKind kind = SelectionKind.TrackSegment,
            SelectionCandidate? offer = null,
            SelectionCandidate? src = null
        )
        {
            scene.Items.Clear();
            scene.Items.Add(source);
            scene.Items.Add(segment);
            var pending = new PendingSelection(scene, kind, label, src ?? source);
            pending.Offer(new[] { offer ?? segment });
            mutate();
            Check(!pending.Confirm() && pending.Problem != null, $"{label} refused");
        }
        RefusalCase("Missing source", () => scene.Items.Remove(source));
        RefusalCase("Changed geometry", () =>
        {
            scene.Items.Remove(segment);
            scene.Items.Add(Graph(SelectionKind.TrackSegment, "S1", "geometry B", track));
        });
        RefusalCase("Duplicate source", () => scene.Items.Add(Obj(new object(), "board", "Board")));
        RefusalCase(
            "Duplicate candidate",
            () => scene.Items.Add(Obj(new object(), "board", "Board")),
            SelectionKind.SceneObject,
            source,
            segment
        );
        RefusalCase("Reclassified source", () =>
        {
            scene.Items.Remove(source);
            scene.Items.Add(Obj(board, "board", "Board", structure: "structure"));
        });

        scene.Items.Clear();
        scene.Items.Add(source);
        scene.Items.Add(Obj(new object(), "board", "Board"));
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Select scene object") { InspectOnly = true };
        choice.Offer(new[] { source });
        Check(choice.Confirm() && choice.Problem == null, "InspectOnly allows shared identity");
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Replace scene target");
        choice.Offer(new[] { source });
        Check(!choice.Confirm(), "Patch-targeted choice without source refuses shared identity");

        var twin = Obj(new object(), "board", "Board");
        Check(
            SelectionOffers.For(new[] { source, twin, segment }, false).SequenceEqual(new[] { segment })
                && SelectionOffers.For(new[] { source, twin, segment }, true).Count == 3
                && SelectionOffers.For(new[] { source, segment }, false).Count == 2
                && SelectionOffers.For(null, false).Count == 0,
            "SelectionOffers filters shared identities"
        );

        scene.Items.Clear();
        scene.Items.Add(source);
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Select scene object");
        choice.Offer(new[] { source });
        Check(choice.Confirm(), "Confirm without source finds candidate");
    }

    static void UnresolvedSceneTargets()
    {
        var f = new BoardFixture(applyMove: true);
        var saved = Readable(f.Json);
        var session = new SelectionSession(f.Candidates);
        var mutations = f.Scene.MutationCalls;
        Start(session, SelectionKind.SceneObject, null);
        Check(!session.Confirm() && NotNull(session.Pending).Candidate == null, "Miss leaves target unresolved");
        NotNull(session.Pending).Offer(new[] { f.Candidate });
        session.Cancel();
        Check(session.Pending == null && session.Confirmed == null, "Cancel confirms nothing");

        var duplicate = new Box { X = 25 };
        var dupCand = new SelectionCandidate(duplicate, f.Candidate.Identity, "Duplicate board");
        f.Candidates.Items.Add(dupCand);
        f.Scene.Objects["replacement"].Add(duplicate);
        Start(session, SelectionKind.SceneObject, null, f.Candidate);
        var rejected = new PatchEngine(f.Scene).Apply(saved.Write());
        Check(
            !session.Confirm()
                && session.Confirmed == null
                && NotNull(session.Pending).Candidate == null
                && !rejected.Outcomes["move"].Applied
                && f.Scene.MutationCalls == mutations
                && f.Original.X == 7
                && f.Replacement.X == 12
                && duplicate.X == 25,
            "Duplicate blocks confirm and PatchEngine refuses"
        );
        f.Candidates.Items.Remove(dupCand);
        f.Scene.Objects["replacement"].Remove(duplicate);
        session.Cancel();

        f.Candidates.Items.Add(f.OriginalCandidate);
        Start(session, SelectionKind.SceneObject, f.Candidate, f.Candidate, f.OriginalCandidate);
        Check(
            NotNull(session.Pending).Source == f.Candidate
                && NotNull(session.Pending).Candidate == null
                && !session.Confirm(),
            "Overlapping hits require explicit choice"
        );
        NotNull(session.Pending).Choose(f.OriginalCandidate);
        Check(
            NotNull(session.Pending).Candidate == f.OriginalCandidate
                && NotNull(session.Pending).Source == f.Candidate
                && session.Confirmed == null,
            "Choosing other awaits confirmation"
        );
        NotNull(session.Pending).Choose(f.Candidate);
        Check(
            NotNull(session.Pending).Candidate == f.Candidate
                && NotNull(session.Pending).Source == f.Candidate
                && session.Confirmed == null,
            "Choosing source awaits confirmation"
        );
        session.Cancel();
    }

    static void ReplacementChoices()
    {
        var f = new BoardFixture(applyMove: true);
        var scenePatchFile = Readable(f.Json);
        var mutations = f.Scene.MutationCalls;
        var first = Graph(SelectionKind.TrackSegment, "S-original", "endpoints A/B");
        var intended = Graph(SelectionKind.TrackSegment, "S-verified", "endpoints B/C");
        var node = Graph(SelectionKind.TrackNode, "S-verified", "position B");
        f.Candidates.Items.AddRange(new[] { first, intended, node });
        var session = new SelectionSession(f.Candidates);

        Start(session, SelectionKind.TrackSegment, f.Candidate, first, intended);
        Check(
            !session.Confirm()
                && NotNull(session.Pending).Candidate == null
                && NotNull(session.Pending).Offers.Count == 2,
            "Overlapping markings require explicit choice"
        );
        NotNull(session.Pending).Choose(intended);
        Check(
            NotNull(session.Pending).Source == f.Candidate && session.Confirmed == null,
            "Choose keeps pending until confirmed"
        );
        Check(
            session.Confirm()
                && session.Pending == null
                && NotNull(session.Confirmed).Identity.Kind == SelectionKind.TrackSegment
                && NotNull(session.Confirmed).Identity.Identifier == "S-verified"
                && NotNull(NotNull(session.Confirmed).Source).Equals(f.Candidate.Identity)
                && NotNull(session.Confirmed).MapIds.SequenceEqual(ConfirmedMapIds),
            "Confirm records segment, source, and map context"
        );
        var previous = session.Confirmed;

        Start(session, SelectionKind.TrackNode, f.Candidate, node);
        session.Cancel();
        Check(
            session.Pending == null && ReferenceEquals(session.Confirmed, previous),
            "Cancel keeps prior confirmed handoff"
        );

        Start(session, SelectionKind.TrackNode, f.Candidate, node);
        f.Candidates.Items.Remove(node);
        Check(
            !session.Confirm()
                && NotNull(session.Pending).Candidate == null
                && ReferenceEquals(session.Confirmed, previous),
            "Missing node cannot confirm"
        );
        f.Candidates.Items.Add(node);
        NotNull(session.Pending).Offer(new[] { node });
        f.Candidates.Maps = new[] { "map", "changed-layer" };
        Check(
            !session.Confirm() && ReferenceEquals(session.Confirmed, previous),
            "Changed map context invalidates confirmation"
        );
        f.Candidates.Maps = new[] { "map", "layer" };
        session.Cancel();

        Start(session, SelectionKind.TrackNode, f.Candidate, node);
        f.Candidates.Items.Remove(node);
        var moved = Graph(SelectionKind.TrackNode, "S-verified", "position C", node.Handle);
        f.Candidates.Items.Add(moved);
        Check(
            !session.Confirm() && ReferenceEquals(session.Confirmed, previous),
            "Changed geometry requires fresh pick"
        );
        NotNull(session.Pending).Offer(new[] { moved });
        Check(
            session.Confirm()
                && NotNull(session.Confirmed).Identity.Kind == SelectionKind.TrackNode
                && NotNull(session.Confirmed).Identity.Identifier == "S-verified"
                && scenePatchFile.Write() == f.Json
                && f.Scene.MutationCalls == mutations
                && f.Original.X == 7
                && f.Replacement.X == 12
                && NotNull(f.Result).Outcomes["move"].Applied
                && ReferenceEquals(NotNull(f.Result).Outcomes["move"].ResolvedTarget, f.Replacement),
            "Node confirms by kind while preserving file and world"
        );
    }
}
