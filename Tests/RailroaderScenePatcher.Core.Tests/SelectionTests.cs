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
    sealed class Candidates : ISelectionScene
    {
        public string[] Maps = { "map", "layer" };
        public IEnumerable<string> MapIds => Maps;
        public readonly List<SelectionCandidate> Items = new List<SelectionCandidate>();

        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
            Items.Where(c => c.Identity.Kind == kind);

        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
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

    static SelectionSession Pick(
        ISelectionScene scene,
        SelectionKind kind,
        SelectionCandidate? source,
        params SelectionCandidate[] hits
    )
    {
        var session = new SelectionSession(scene);
        session.Begin(kind, TrackPickPurpose.TrackLocation, source);
        NotNull(session.Pending).Offer(hits);
        return session;
    }

    internal static void Run()
    {
        AClickSelectsOneObject();
        AClickPicksOneTrackOrNode();
        APickKeepsTheClickedPoint();
        ACanceledPickTakesNothing();
        AChangedTrackOrObjectIsNotUsed();
        APickBelongsToTheInspectedObject();
        Console.WriteLine("PASS: selection tests");
    }

    static void AClickPicksOneTrackOrNode()
    {
        PickTarget over = new(300, 300, false, true),
            joint = new(302, 298, true, false),
            away = new(900, 300, true, false);
        foreach (var kind in new[] { SelectionKind.TrackSegment, SelectionKind.TrackNode })
        {
            var scene = new Candidates();
            SelectionCandidate first = Graph(kind, "first"),
                second = Graph(kind, "second");
            scene.Items.AddRange(new[] { first, second });
            foreach (
                var (rule, targets, current, chosen, expected, explained) in new (
                    string,
                    PickTarget[],
                    SelectionCandidate?,
                    SelectionCandidate?,
                    SelectionCandidate?,
                    bool
                )[]
                {
                    ("One hit is used", new[] { over, away }, null, null, first, false),
                    ("A click beside every hit uses none", new[] { away, away }, null, null, null, true),
                    ("Overlapping hits wait for a choice", new[] { over, over }, null, null, null, true),
                    ("A hit on another's marker waits for a choice", new[] { over, joint }, null, null, null, true),
                    ("The chosen row is used", new[] { over, over }, null, second, second, false),
                    ("One that the object already has isn't used", new[] { over, away }, first, null, null, true),
                    ("A row that the object already has isn't used", new[] { over, over }, first, first, null, true),
                    (
                        "A row beside one that the object has is used",
                        new[] { over, over },
                        first,
                        second,
                        second,
                        false
                    ),
                }
            )
            {
                var label = kind + ": " + rule;
                var session = new SelectionSession(scene);
                session.Begin(
                    kind,
                    TrackPickPurpose.ConstructionSegment,
                    current: current == null ? null : new[] { current.Identity }
                );
                var pending = NotNull(session.Pending);
                pending.Offer(WorldPick.ResolveTracks(301, 299, targets).Objects.Select(i => scene.Items[i]));
                if (chosen != null)
                {
                    pending.Highlight = chosen;
                    Check(session.TakePick() == null, label + ", not on hover");
                    pending.Choose(chosen);
                }
                Check(ReferenceEquals(session.TakePick()?.Candidate, expected), label);
                Check((session.Pending == null) == (expected != null), label + ", and only that ends the pick");
                Check((pending.Problem != null) == explained, label + ", with a reason when it isn't");
            }
        }
    }

    static void APickKeepsTheClickedPoint()
    {
        var scene = new Candidates();
        SelectionCandidate near = Graph(SelectionKind.TrackSegment, "S1"),
            far = Graph(SelectionKind.TrackSegment, "S2");
        scene.Items.AddRange(new[] { near, far });
        foreach (var fromList in new[] { false, true })
        {
            var camera = 10.0;
            var session = Pick(scene, SelectionKind.TrackSegment, null);
            var pending = NotNull(session.Pending);
            pending.Offer(fromList ? new[] { far, near } : new[] { near }, clickedPoint: hit =>
                new[] { camera, ReferenceEquals(hit, near) ? 1 : 2, 0 }
            );
            camera = 500;
            if (fromList)
                pending.Choose(near);
            Check(
                NotNull(NotNull(session.TakePick()).ClickedPoint).SequenceEqual(new[] { 10.0, 1, 0 }),
                "A pick keeps the point of the click after the camera moves, from a list: " + fromList
            );
        }
    }

    static void ACanceledPickTakesNothing()
    {
        var scene = new Candidates();
        var track = Graph(SelectionKind.TrackSegment, "S1");
        scene.Items.Add(track);
        var session = Pick(scene, SelectionKind.TrackSegment, null, track);
        var pending = NotNull(session.Pending);
        session.Cancel();
        pending.Offer(new[] { track });
        Check(session.Pending == null && session.TakePick() == null, "A canceled pick takes nothing");
    }

    static void AChangedTrackOrObjectIsNotUsed()
    {
        foreach (var kind in new[] { SelectionKind.TrackSegment, SelectionKind.TrackNode })
        {
            object board = new object(),
                handle = new object();
            var source = Obj(board, "board", "Board");
            var picked = Graph(kind, "S1", "geometry A", handle);
            foreach (
                var (rule, change) in new (string, Action<Candidates>)[]
                {
                    ("A track or node that disappeared", scene => scene.Items.Remove(picked)),
                    ("A track or node with another shape or place", scene =>
                        scene.Items[1] = Graph(kind, "S1", "geometry B", handle)
                    ),
                    ("A track or node replaced by another with its ID", scene =>
                        scene.Items[1] = Graph(kind, "S1", "geometry A")
                    ),
                    ("An ID that two share", scene => scene.Items.Add(Graph(kind, "S1", "geometry A"))),
                    ("A changed map", scene => scene.Maps = new[] { "map", "changed-layer" }),
                    ("An inspected object that disappeared", scene => scene.Items.Remove(source)),
                    ("An inspected object that shares its identity", scene =>
                        scene.Items.Add(Obj(new object(), "board", "Board"))
                    ),
                    ("An inspected object of another kind", scene =>
                        scene.Items[0] = Obj(board, "board", "Board", structure: "structure")
                    ),
                }
            )
            {
                var scene = new Candidates();
                scene.Items.AddRange(new[] { source, picked });
                var session = Pick(scene, kind, source, picked);
                change(scene);
                Check(
                    session.TakePick() == null && NotNull(session.Pending).Problem != null,
                    kind + ": " + rule + " isn't used, and the pick says why"
                );
            }
        }
    }

    static void APickBelongsToTheInspectedObject()
    {
        var scene = new Candidates();
        var board = Obj(new object(), "Bryson House Track");
        scene.Items.Add(board);
        SelectionIdentity Component(string component) =>
            SelectionIdentity.SceneObject(new TargetIdentity("scene", "Bryson House Track", component));
        var session = Pick(scene, SelectionKind.TrackSegment, board);
        foreach (
            var (rule, handle, identity, another) in new (string, object?, SelectionIdentity?, bool)[]
            {
                ("The same object", board.Handle, board.Identity, false),
                ("The same object, read again", board.Handle, Component("Culler"), false),
                ("Another component at its path", board.Handle, Component("CrossingSignal"), true),
                ("Another object", new object(), null, true),
                ("No object", null, null, true),
            }
        )
            Check(session.PicksForAnother(handle, identity) == another, rule + " is another object: " + another);
    }

    static void AClickSelectsOneObject()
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
        var crossing = new PickGroup(marker, 1);
        var picked = WorldPick.Resolve(
            301,
            299,
            new[] { new PickTarget(900, 300, true, false), default, default, default },
            new[] { crossing }
        );
        var pool = new[] { first }.Concat(members).ToArray();
        var crossingOffers = picked.Objects.Select(i => pool[i]).ToArray();
        var overlapping = WorldPick.Resolve(
            301,
            299,
            new[] { new PickTarget(302, 308, true, false), default, default, default },
            new[] { crossing }
        );
        var overlappingOffers = overlapping.Objects.Select(i => pool[i]).ToArray();
        foreach (
            var (rule, offers, hover, chosen, expected) in new (
                string,
                SelectionCandidate[],
                SelectionCandidate?,
                SelectionCandidate?,
                SelectionCandidate?
            )[]
            {
                ("A single hit is selected", new[] { first }, null, null, first),
                ("Several hits wait for a choice", new[] { first, second }, null, null, null),
                ("Hovering an offer chooses nothing", new[] { first, second }, second, null, null),
                ("A chosen offer is selected", new[] { first, second }, first, second, second),
                ("A crossing pick selects the crossing root", crossingOffers, null, null, members[0]),
                (
                    "A marker that overlaps a group symbol is offered beside the group",
                    overlappingOffers,
                    null,
                    first,
                    first
                ),
                (
                    "A group symbol that a marker overlaps is offered beside the marker",
                    overlappingOffers,
                    null,
                    members[0],
                    members[0]
                ),
            }
        )
        {
            var session = new SelectionSession(candidates);
            session.StartSelecting();
            var pending = NotNull(session.Selecting);
            pending.Offer(offers);
            if (hover != null)
                pending.Highlight = hover;
            if (chosen != null)
                pending.Choose(chosen);
            Check(ReferenceEquals(session.TakeSelected(), expected), rule);
        }
        var twin = new SelectionCandidate(new object(), first.Identity, "Twin");
        candidates.Items.Add(twin);
        foreach (
            var (rule, offered, expected) in new[]
            {
                ("An object that shares its identity is selected", twin, twin),
                (
                    "An object that is gone is not selected",
                    Obj(new object(), "gone", "Removed board"),
                    (SelectionCandidate?)null
                ),
                (
                    "An object replaced by another with its identity is not selected",
                    new SelectionCandidate(new object(), second.Identity, "Replaced board"),
                    null
                ),
            }
        )
        {
            var session = new SelectionSession(candidates);
            session.StartSelecting();
            NotNull(session.Selecting).Offer(new[] { offered });
            Check(ReferenceEquals(session.TakeSelected(), expected), rule);
        }
    }
}
