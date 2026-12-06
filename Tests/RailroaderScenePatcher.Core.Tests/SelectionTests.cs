// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SelectionTests {
    sealed class Candidates : ISelectionScene {
        public string[] Maps = { "map", "layer" };
        public IEnumerable<string> MapIds => Maps;
        public readonly List<SelectionCandidate> Items = new List<SelectionCandidate>();
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => Items.Where(c => c.Identity.Kind == kind);
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
    }
    sealed class FindingCandidates : ISelectionScene {
        public IEnumerable<string> MapIds => new[] { "map" };
        public readonly List<SelectionCandidate> Items = new List<SelectionCandidate>();
        public int Discoveries, Finds;
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) { Discoveries++; return Items.Where(c => c.Identity.Kind == kind); }
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) {
            Finds++;
            return Items.Where(c => c.Identity.Kind == identity.Kind && (identity.Target == null ? c.Identity.Identifier == identity.Identifier
                : c.Identity.Target.Scene == identity.Target.Scene && c.Identity.Target.Path == identity.Target.Path && c.Identity.Target.Component == identity.Target.Component)).ToArray();
        }
    }
    sealed class BoardFixture {
        public Scene Scene = new Scene(); public Candidates Candidates = new Candidates();
        public Box Original = new Box { X = 7 }, Replacement = new Box { X = 9 };
        public SelectionCandidate Candidate, OriginalCandidate;
        public string Json; public ScenePatchFileResult Result;
        public BoardFixture(bool applyMove = false) {
            Scene.Objects["original"] = new List<object> { Original }; Scene.Objects["replacement"] = new List<object> { Replacement };
            Candidate = Obj(Replacement, "replacement", "Replacement board"); OriginalCandidate = Obj(Original, "original", "Original board");
            Candidates.Items.Add(Candidate);
            Json = Doc("\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"replacement\",\"component\":\"Culler\"}," + FixedPlacement(new[] { 112.0, 2, 3 }) + ",\"dependsOn\":[]}");
            if (applyMove) { Result = new PatchEngine(Scene).Apply(Json); Check(Result.Outcomes["move"].Applied && Original.X == 7 && Replacement.X == 12, "Replacement fixture applies move"); }
        }
    }
    static SelectionCandidate Obj(object handle, string path, string label = null, string comp = "Culler", string scene = "scene", string structure = null) =>
        new SelectionCandidate(handle, SelectionIdentity.SceneObject(new TargetIdentity(scene, path, comp, structure)), label ?? path);
    static SelectionCandidate Graph(SelectionKind kind, string id, string geom = null, object handle = null) =>
        new SelectionCandidate(handle ?? new object(), SelectionIdentity.Graph(kind, id), id, geom);
    static void Start(SelectionSession s, SelectionKind kind, SelectionCandidate src, params SelectionCandidate[] hits) { s.Begin(kind, "Pick", src); s.Pending.Offer(hits); }

    internal static void Run() {
        WorldPressAndFailureShields();
        WorldChoiceExitsReleaseInput();
        OfferListHoverAndConfirmedReplacement();
        ConfirmationEndsWhenInspectionChanges();
        UnresolvedSceneTargets();
        ReplacementChoices();
        PatchEditingHistory();
        ConfirmationFindsOneIdentity();
        TrackBindingsAndExclusions();
        Console.WriteLine("PASS: selection tests");
    }

    static void WorldPressAndFailureShields() {
        var shield = new WorldPickShield();
        var resolutions = 0; var pressHit = false; var selected = "";
        (bool Hit, Action Apply) Resolve() { resolutions++; var hit = pressHit ? "Depot" : PendingSelection.NoOffer; return (pressHit, () => selected = hit); }
        Check(!shield.Press(Resolve), "Miss reaches native editor");
        pressHit = true; shield.TakeClick()?.Invoke();
        Check(selected == PendingSelection.NoOffer && resolutions == 1 && shield.Press(Resolve), "Hit shields press while late candidate cannot steal miss");
        pressHit = false; shield.TakeClick()?.Invoke();
        Check(selected == "Depot" && resolutions == 2 && shield.TakeClick() == null, "Hit on press delivers once");

        var target = Obj(new object(), "depot", "Depot");
        var candidates = new Candidates(); candidates.Items.Add(target);
        var session = new SelectionSession(candidates);
        session.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true);
        var ws = session.WorldInput;
        Check(ws.Press(() => (true, () => session.Pending.Offer(new[] { target }))), "First press hits");
        ws.TakeClick()(); ws.ReleasePointer();
        Check(session.Pending.Candidate == target, "First press offers candidate");
        var failure = new InvalidOperationException("Candidate resolution failed");
        var reported = false;
        try { ws.Press(() => throw failure); } catch (InvalidOperationException e) when (ReferenceEquals(e, failure)) { reported = true; }
        Check(reported && !ws.Captured && ws.TakeClick() == null && session.Pending.Offers.Count == 0 && session.Pending.Candidate == null && !session.Confirm() && session.Pending.Problem == null,
            "Failed press clears previous offers");
    }

    static void WorldChoiceExitsReleaseInput() {
        var target = Obj(new object(), "depot", "Depot");
        var candidates = new Candidates(); candidates.Items.Add(target);
        void CheckExit(string name, Action<SelectionSession> exit) {
            var s = new SelectionSession(candidates);
            s.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true); s.Pending.Offer(new[] { target });
            var shield = s.WorldInput;
            Check(shield.Press(() => (true, () => throw new Exception("Old press must be discarded"))), name + " starts captured");
            var released = false; shield.ChoiceEnded += () => released = true; exit(s);
            Check(s.Pending == null && !shield.Captured && shield.TakeClick() == null && released, name + " releases shield");
        }
        CheckExit("Confirm", s => Check(s.Confirm(), "Confirm accepts offer"));
        CheckExit("Cancel", s => s.Cancel());
        CheckExit("Escape", s => Check(CommandBand.HandleEscapeChoice(CommandBand.Escape(false, s.Pending.ListOpen, s.Pending != null, false, false, false), s.Pending.CloseList, () => s.Cancel()), "Escape consumes choice"));
        CheckExit("Window close", s => s.Cancel(windowClosed: true));
    }

    static void OfferListHoverAndConfirmedReplacement() {
        var f = new BoardFixture();
        var several = new PendingSelection(f.Candidates, SelectionKind.SceneObject, "Replace scene target");
        several.Offer(new[] { f.Candidate, f.OriginalCandidate });
        Check(several.Candidate == null && several.Problem != null && several.ListOpen
            && several.Number(f.Candidate) == 1 && several.Number(f.OriginalCandidate) == 2 && several.Number(Obj(f.Original, "original", "Other")) == 0, "Multiple offers open numbered list");
        several.CloseList(); Check(several.IsPending && !several.ListOpen && several.Offers.Count == 0 && several.Candidate == null && several.Problem == null, "Closing list keeps choice pending");
        several.CloseList(); Check(several.IsPending, "Closing closed list is a no-op");
        several.Offer(new[] { f.Candidate, f.OriginalCandidate }); several.Highlight = f.OriginalCandidate;
        Check(several.Candidate == null && several.Problem == PendingSelection.SeveralOffers, "Hover chooses nothing");
        several.Offer(new[] { f.Candidate, f.OriginalCandidate }); Check(several.Highlight == null, "Re-offering clears hover");
        several.Choose(f.OriginalCandidate); Check(ReferenceEquals(several.Candidate, f.OriginalCandidate) && several.Problem == null && several.Number(f.OriginalCandidate) == 2 && !several.ListOpen, "Choose selects numbered offer");
        several.CloseList(); Check(ReferenceEquals(several.Candidate, f.OriginalCandidate) && several.Offers.Count == 2, "CloseList after choice keeps choice");

        var choice = new PendingSelection(f.Candidates, SelectionKind.SceneObject, "Replace scene target");
        choice.Offer(new[] { f.Candidate }); Check(choice.Confirmed == null && choice.IsPending, "Hit stays pending until confirmed");
        choice.Highlight = f.Candidate;
        Check(choice.Confirm() && choice.Highlight == null && choice.Candidate == null && choice.Confirmed.Identity.Target.Path == "replacement" && !choice.IsPending, "Confirm records identity");

        var inspection = new SelectionSession(f.Candidates);
        inspection.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true); inspection.Pending.Offer(new[] { f.Candidate });
        Check(inspection.Confirm(), "Inspect before clear"); inspection.Clear();
        Check(inspection.Confirmed == null && inspection.Pending == null, "Clear drops confirmed inspection");
        inspection.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true);
        Check(inspection.Pending.Candidate == null && inspection.Pending.Highlight == null, "Fresh pick has no candidate or hover");

        var overlapping = new[] { new PickTarget(100, 100, true, false), new PickTarget(111, 100, true, false) };
        var overSign = WorldPick.Resolve(89, 100, overlapping, null); var offSign = WorldPick.Resolve(122, 100, overlapping, null);
        var result = new PatchEngine(f.Scene).Apply(f.Json);
        Check(overSign.Objects.Contains(0) && offSign.Objects.Contains(0) && overSign.HoveredObjects.SequenceEqual(new[] { 0 }) && offSign.HoveredObjects.SequenceEqual(new[] { 1 })
            && result.Outcomes["move"].Applied && ReferenceEquals(result.Outcomes["move"].ResolvedTarget, f.Replacement) && f.Original.X == 7 && f.Replacement.X == 12,
            "Overlapping picks share list with pointer hover and patch applies to confirmed replacement");
    }

    static void TrackBindingsAndExclusions() {
        var rows = new[] {
            (TrackPickPurpose.Follow, "cjwp8g", "", true), (TrackPickPurpose.Snap, "cjwp8g", "", true),
            (TrackPickPurpose.ConstructionBinding, "cjwp8g", "", false), (TrackPickPurpose.Follow, "", "Sjh7", true),
            (TrackPickPurpose.Snap, "", "Sjh7", true), (TrackPickPurpose.MarkerBinding, "", "Sjh7", false),
        };
        foreach (var (purpose, construction, marker, canConfirm) in rows) {
            var scene = new Candidates(); var segment = construction.Length != 0 ? construction : marker;
            scene.Items.Add(Graph(SelectionKind.TrackSegment, segment));
            var excluded = CommandBand.TrackPickExclusions(purpose, () => construction.Length == 0 ? Array.Empty<string>() : new[] { construction }, marker);
            var c = new PendingSelection(scene, SelectionKind.TrackSegment, purpose.ToString());
            c.Offer(SelectionOffers.For(scene.Items, false, excluded), currentBindings: scene.Items.Where(item => excluded.Contains(item.Identity)));
            Check(c.Confirm() == canConfirm, $"{purpose} on {segment}: {c.Problem}");
        }

        Check(CommandBand.BindingSlotSegments(new[] { "Marker segment=Sjh7; end=a; distance=53.561", "Marker binding note: x", "Lower segment=S2" }).SequenceEqual(new[] { "Sjh7" })
            && CommandBand.BindingSlotSegments(new[] { "Marker segment=; end=a; distance=" }).Count == 0, "BindingSlotSegments extracts marker segment only");
        var choice = new PendingSelection(new Candidates(), SelectionKind.TrackSegment, "Select replacement track segment");
        var current = Graph(SelectionKind.TrackSegment, "Sjh7");
        choice.Offer(Array.Empty<SelectionCandidate>(), currentBindings: new[] { current });
        Check(choice.Candidate == null && choice.Problem != null && PendingSelection.IsInstruction(choice.Problem), "Current binding yields instruction");
        choice.Offer(Array.Empty<SelectionCandidate>());
        Check(choice.Candidate == null && PendingSelection.IsInstruction(choice.Problem), "Empty click yields instruction");
        var other = Graph(SelectionKind.TrackSegment, "Sp3f");
        choice.Offer(new[] { other }, currentBindings: new[] { current });
        Check(ReferenceEquals(choice.Candidate, other) && choice.Problem == null, "Other segment offered normally");
    }

    static void ConfirmationEndsWhenInspectionChanges() {
        var scene = new Candidates();
        var board = Obj(new object(), "Bryson House Track"); var boardId = board.Identity;
        var track = Graph(SelectionKind.TrackSegment, "Szqa");
        scene.Items.Add(board); scene.Items.Add(track);
        var session = new SelectionSession(scene);

        session.Begin(SelectionKind.SceneObject, "Select in world", inspectOnly: true); session.Pending.Offer(new[] { board });
        Check(session.Confirm(), "Confirm inspect-only"); var inspected = session.Confirmed;
        Check(!session.Inspect(board.Handle, boardId) && ReferenceEquals(inspected, session.Confirmed)
            && session.Inspect(new object(), null) && session.Confirmed == null && !session.Inspect(board.Handle, boardId) && session.Confirmed == null, "Inspection confirmation clears on other object");

        Start(session, SelectionKind.TrackSegment, board, track); Check(session.Confirm(), "Confirm Follow"); var follow = session.Confirmed;
        Check(!session.Inspect(board.Handle, boardId) && ReferenceEquals(follow, session.Confirmed) && session.Inspect(new object(), null) && session.Confirmed == null, "Follow target clears on change");

        var signalId = SelectionIdentity.SceneObject(new TargetIdentity("scene", "Bryson House Track", "CrossingSignal"));
        Start(session, SelectionKind.TrackSegment, board, track); Check(session.Confirm(), "Confirm segment for first component");
        var picked = session.Confirmed;
        var refreshedId = SelectionIdentity.SceneObject(new TargetIdentity("scene", "Bryson House Track", "Culler"));
        Check(!session.Inspect(board.Handle, refreshedId) && ReferenceEquals(picked, session.Confirmed)
            && picked.AppliesTo(board.Handle, refreshedId) && !picked.AppliesTo(board.Handle, signalId)
            && session.Inspect(board.Handle, signalId) && session.Confirmed == null && !session.Inspect(board.Handle, boardId) && session.Confirmed == null,
            "Confirmation scopes to component entry across shared handle");
    }

    static void ConfirmationFindsOneIdentity() {
        var scene = new FindingCandidates(); object board = new object(), track = new object();
        var source = Obj(board, "board", "Board"); var segment = Graph(SelectionKind.TrackSegment, "S1", "geometry A", track);
        scene.Items.Add(source); scene.Items.Add(segment);
        var choice = new PendingSelection(scene, SelectionKind.TrackSegment, "Select replacement track segment", source);
        choice.Offer(new[] { segment });
        Check(choice.Confirm() && scene.Discoveries == 0 && scene.Finds == 2, "Confirmation finds source and candidate without discovery");

        void RefusalCase(string label, Action mutate, SelectionKind kind = SelectionKind.TrackSegment, SelectionCandidate offer = null, SelectionCandidate src = null) {
            scene.Items.Clear(); scene.Items.Add(source); scene.Items.Add(segment); scene.Discoveries = 0;
            var pending = new PendingSelection(scene, kind, label, src ?? source);
            pending.Offer(new[] { offer ?? segment }); mutate();
            Check(!pending.Confirm() && pending.Problem != null && scene.Discoveries == 0, $"{label} refused without discovery");
        }
        RefusalCase("Missing source", () => scene.Items.Remove(source));
        RefusalCase("Changed geometry", () => { scene.Items.Remove(segment); scene.Items.Add(Graph(SelectionKind.TrackSegment, "S1", "geometry B", track)); });
        RefusalCase("Duplicate source", () => scene.Items.Add(Obj(new object(), "board", "Board")));
        RefusalCase("Duplicate candidate", () => scene.Items.Add(Obj(new object(), "board", "Board")), SelectionKind.SceneObject, source, segment);
        RefusalCase("Reclassified source", () => { scene.Items.Remove(source); scene.Items.Add(Obj(board, "board", "Board", structure: "structure")); });

        scene.Items.Clear(); scene.Items.Add(source); scene.Items.Add(Obj(new object(), "board", "Board"));
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Select scene object") { InspectOnly = true };
        choice.Offer(new[] { source }); Check(choice.Confirm() && choice.Problem == null, "InspectOnly allows shared identity");
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Replace scene target");
        choice.Offer(new[] { source }); Check(!choice.Confirm(), "Patch-targeted choice without source refuses shared identity");

        var twin = Obj(new object(), "board", "Board");
        Check(SelectionOffers.For(new[] { source, twin, segment }, false).SequenceEqual(new[] { segment })
            && SelectionOffers.For(new[] { source, twin, segment }, true).Count == 3
            && SelectionOffers.For(new[] { source, segment }, false).Count == 2 && SelectionOffers.For(null, false).Count == 0, "SelectionOffers filters shared identities");

        scene.Items.Clear(); scene.Items.Add(source); scene.Finds = 0; scene.Discoveries = 0;
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Select scene object");
        choice.Offer(new[] { source }); Check(choice.Confirm() && scene.Finds == 1 && scene.Discoveries == 0, "Confirm without source finds candidate once");
    }

    static void PatchEditingHistory() {
        var scene = new Scene(); var board = new Box { X = 7, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 } };
        var target = new TargetIdentity("s", "board", "c"); scene.Objects[target.Path] = new List<object> { board };
        scene.Observations = () => new[] { new SceneObservation(board, target, "Board", board.Active, board.Position, board.Rotation, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Fixed placement") };
        var inventory = new SceneInventory(scene); var store = new Store(); var mapEditor = new NativeMapEditor();
        var editing = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = editing;
        var candidates = new Candidates();
        var source = Obj(board, target.Path, "Board", target.Component, target.Scene); var track = Graph(SelectionKind.TrackSegment, "S-replacement");
        candidates.Items.AddRange(new[] { source, track });

        var used = new SelectionSession(candidates);
        Start(used, SelectionKind.SceneObject, null, source); Check(used.Confirm() && used.Confirmed != null, "Confirmed waits for Consume");
        used.Consume(); Check(used.Confirmed == null && used.Pending == null, "Consume clears confirmed identity");

        var choices = new SelectionSession(candidates);
        Start(choices, SelectionKind.SceneObject, null, source); Check(choices.Confirm(), "Confirm before placement");
        var confirmed = choices.Confirmed; inventory.Refresh();
        var edit = editing.Edit(confirmed.Identity.Target, new Placement(new[] { 112.0, 2.0, 3.0 }, new[] { 0.0, 0.0, 0.0, 1.0 }), null, inventory.Pin(inventory.Entries.Single()));
        Check(edit.Applied && board.X == 12 && mapEditor.CanUndo && mapEditor.Save() == null && !mapEditor.IsDirty, "Edit applies, records history, and saves");
        mapEditor.NativeEdit(1); mapEditor.Undo();
        var undo = mapEditor.UndoGroups.ToArray(); var redo = mapEditor.RedoGroups.ToArray();
        var file = editing.ScenePatchFileText; var saved = store.Patch; var dirty = mapEditor.IsDirty; var writes = store.PatchWrites;
        Start(choices, SelectionKind.TrackSegment, source, track); choices.Cancel();
        Check(ReferenceEquals(confirmed, choices.Confirmed) && choices.Pending == null && mapEditor.UndoGroups.SequenceEqual(undo) && mapEditor.RedoGroups.SequenceEqual(redo)
            && undo.Length > 0 && redo.Length > 0 && mapEditor.IsDirty == dirty && editing.ScenePatchFileText == file && store.Patch == saved && store.PatchWrites == writes && board.X == 12,
            "Cancel preserves confirmation, files, dirty state, and history");
        mapEditor.Undo(); Check(board.X == 7, "Undo works after cancel"); mapEditor.Redo(); Check(board.X == 12, "Redo works after cancel");

        var parts = new[] { "controller", "light", "gate" }.Select(_ => new Box { X = 40 }).ToArray();
        var members = parts.Select((p, i) => Obj(p, "crossing/" + i, "Crossing " + i, "c", "s")).ToArray();
        candidates.Items.AddRange(members);
        var offered = new[] { source }.Concat(members).ToArray();
        var marker = new PickTarget(300, 300, true, false);
        var crossing = new PickGroup(marker, new[] { 2, 1, 3 }, kind: ComplexKind.GradeCrossingSetup, choiceRoot: 1);
        var picked = WorldPick.Resolve(301, 299, new[] { new PickTarget(900, 300, true, false), marker, marker, marker }, new[] { crossing });
        undo = mapEditor.UndoGroups.ToArray(); redo = mapEditor.RedoGroups.ToArray(); file = editing.ScenePatchFileText; saved = store.Patch; dirty = mapEditor.IsDirty; writes = store.PatchWrites;
        var mutations = scene.MutationCalls;
        bool Unchanged() => mapEditor.UndoGroups.SequenceEqual(undo) && mapEditor.RedoGroups.SequenceEqual(redo) && mapEditor.IsDirty == dirty
            && editing.ScenePatchFileText == file && store.Patch == saved && store.PatchWrites == writes && scene.MutationCalls == mutations && board.X == 12 && parts.All(p => p.X == 40 && p.Active);

        choices.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true);
        choices.Pending.Offer(picked.Objects.Select(i => offered[i]), picked.IsCrossingSetup);
        Check(choices.Pending.ListOpen && choices.Pending.Offers.SequenceEqual(members) && choices.Pending.Candidate == null && Unchanged(), "Crossing pick opens list with root first");
        choices.Pending.Highlight = members[2]; choices.Pending.Choose(members[1]);
        Check(ReferenceEquals(choices.Pending.Candidate, members[1]) && choices.Pending.IsPending && Unchanged(), "Choosing group entry sets candidate");
        choices.Cancel(); Check(choices.Pending == null && ReferenceEquals(confirmed, choices.Confirmed) && Unchanged(), "Cancel preserves prior confirmation");

        choices.Begin(SelectionKind.SceneObject, "Select scene object", inspectOnly: true);
        choices.Pending.Offer(picked.Objects.Select(i => offered[i])); choices.Pending.CloseList();
        Check(choices.Pending != null && choices.Pending.Offers.Count == 0 && Unchanged(), "CloseList leaves choice pending");

        var station = Obj(new object(), "station", "Group: Station", "Transform", "s");
        var platform = Obj(new object(), "station/platform", "Part: Platform", "Transform", "s");
        var stationOffers = new[] { platform, station };
        var groupCases = new[] {
            (Pick: WorldPick.Resolve(301, 299, new[] { marker, marker, marker, marker }, new[] { crossing }), Pool: offered, Expected: new[] { source, members[0], members[1], members[2] }, ListOpen: true),
            (Pick: WorldPick.Resolve(301, 299, new[] { marker, marker }, new[] { new PickGroup(marker, new[] { 0, 1 }, kind: ComplexKind.SceneObject, choiceRoot: 1) }), Pool: stationOffers, Expected: new[] { station, platform }, ListOpen: true),
            (Pick: WorldPick.Resolve(301, 299, new[] { marker, marker }, new[] { new PickGroup(marker, new[] { 0, 1 }, own: new[] { 0 }, choiceRoot: 1) }), Pool: stationOffers, Expected: new[] { station, platform }, ListOpen: true),
            (Pick: WorldPick.Resolve(301, 299, new[] { marker, marker, marker, marker }, new[] { new PickGroup(marker, new[] { 1, 2, 3 }, unlisted: new[] { 1 }, kind: ComplexKind.GradeCrossingSetup) }), Pool: offered, Expected: new[] { source, members[1], members[2] }, ListOpen: true),
            (Pick: WorldPick.Resolve(900, 300, new[] { new PickTarget(900, 300, true, false), marker, marker, marker }, new[] { crossing }), Pool: offered, Expected: new[] { source }, ListOpen: false),
        };
        foreach (var gc in groupCases) {
            choices.Pending.Offer(gc.Pick.Objects.Select(i => gc.Pool[i]), gc.Pick.IsCrossingSetup);
            Check(choices.Pending.ListOpen == gc.ListOpen && choices.Pending.Offers.SequenceEqual(gc.Expected), "Group pick offer order matches");
        }
        Check(!choices.Pending.ListOpen && ReferenceEquals(choices.Pending.Candidate, source), "Single marker sets candidate");
        choices.Pending.Offer(picked.Objects.Select(i => offered[i]), picked.IsCrossingSetup);
        Check(!choices.Confirm() && choices.Pending.ListOpen, "Open group list cannot confirm without choice");
        choices.Pending.Choose(choices.Pending.Offers[0]);
        Check(choices.Confirm() && choices.Confirmed.Identity.Equals(members[0].Identity) && Unchanged(), "Confirming first row confirms group root");
    }

    static void UnresolvedSceneTargets() {
        var f = new BoardFixture(applyMove: true); var saved = ScenePatchFile.Load(f.Json);
        var session = new SelectionSession(f.Candidates); var mutations = f.Scene.MutationCalls;
        Start(session, SelectionKind.SceneObject, null); Check(!session.Confirm() && session.Pending.Candidate == null, "Miss leaves target unresolved");
        session.Pending.Offer(new[] { f.Candidate }); session.Cancel();
        Check(session.Pending == null && session.Confirmed == null && saved.Write() == f.Json && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12, "Cancel preserves file and world");

        var duplicate = new Box { X = 25 }; var dupCand = new SelectionCandidate(duplicate, f.Candidate.Identity, "Duplicate board");
        f.Candidates.Items.Add(dupCand); f.Scene.Objects["replacement"].Add(duplicate);
        Start(session, SelectionKind.SceneObject, null, f.Candidate);
        var rejected = new PatchEngine(f.Scene).Apply(saved.Write());
        Check(!session.Confirm() && session.Confirmed == null && session.Pending.Candidate == null
            && !rejected.Outcomes["move"].Applied && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12 && duplicate.X == 25, "Duplicate blocks confirm and PatchEngine refuses");
        f.Candidates.Items.Remove(dupCand); f.Scene.Objects["replacement"].Remove(duplicate); session.Cancel();

        f.Candidates.Items.Add(f.OriginalCandidate);
        Start(session, SelectionKind.SceneObject, f.Candidate, f.Candidate, f.OriginalCandidate);
        Check(session.Pending.Source == f.Candidate && session.Pending.Candidate == null && !session.Confirm(), "Overlapping hits require explicit choice");
        session.Pending.Choose(f.OriginalCandidate); Check(session.Pending.Candidate == f.OriginalCandidate && session.Pending.Source == f.Candidate && session.Confirmed == null, "Choosing other awaits confirmation");
        session.Pending.Choose(f.Candidate); Check(session.Pending.Candidate == f.Candidate && session.Pending.Source == f.Candidate && session.Confirmed == null, "Choosing source awaits confirmation");
        session.Cancel(); f.Candidates.Items.Remove(f.OriginalCandidate);
        Check(saved.Write() == f.Json && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12, "Cancel preserves file and objects");
    }

    static void ReplacementChoices() {
        var f = new BoardFixture(applyMove: true); var scenePatchFile = ScenePatchFile.Load(f.Json); var mutations = f.Scene.MutationCalls;
        var first = Graph(SelectionKind.TrackSegment, "S-original", "endpoints A/B");
        var intended = Graph(SelectionKind.TrackSegment, "S-verified", "endpoints B/C");
        var node = Graph(SelectionKind.TrackNode, "S-verified", "position B");
        f.Candidates.Items.AddRange(new[] { first, intended, node });
        var session = new SelectionSession(f.Candidates);

        Start(session, SelectionKind.TrackSegment, f.Candidate, first, intended);
        Check(!session.Confirm() && session.Pending.Candidate == null && session.Pending.Offers.Count == 2, "Overlapping markings require explicit choice");
        session.Pending.Choose(intended); Check(session.Pending.Source == f.Candidate && session.Confirmed == null, "Choose keeps pending until confirmed");
        Check(session.Confirm() && session.Pending == null && session.Confirmed.Identity.Kind == SelectionKind.TrackSegment
            && session.Confirmed.Identity.Identifier == "S-verified" && session.Confirmed.Source.Equals(f.Candidate.Identity)
            && session.Confirmed.MapIds.SequenceEqual(new[] { "map", "layer" }), "Confirm records segment, source, and map context");
        var previous = session.Confirmed;

        Start(session, SelectionKind.TrackNode, f.Candidate, node); session.Cancel();
        Check(session.Pending == null && ReferenceEquals(session.Confirmed, previous), "Cancel keeps prior confirmed handoff");

        Start(session, SelectionKind.TrackNode, f.Candidate, node); f.Candidates.Items.Remove(node);
        Check(!session.Confirm() && session.Pending.Candidate == null && ReferenceEquals(session.Confirmed, previous), "Missing node cannot confirm");
        f.Candidates.Items.Add(node); session.Pending.Offer(new[] { node }); f.Candidates.Maps = new[] { "map", "changed-layer" };
        Check(!session.Confirm() && ReferenceEquals(session.Confirmed, previous), "Changed map context invalidates confirmation");
        f.Candidates.Maps = new[] { "map", "layer" }; session.Cancel();

        Start(session, SelectionKind.TrackNode, f.Candidate, node); f.Candidates.Items.Remove(node);
        var moved = Graph(SelectionKind.TrackNode, "S-verified", "position C", node.Handle);
        f.Candidates.Items.Add(moved);
        Check(!session.Confirm() && ReferenceEquals(session.Confirmed, previous), "Changed geometry requires fresh pick");
        session.Pending.Offer(new[] { moved });
        Check(session.Confirm() && session.Confirmed.Identity.Kind == SelectionKind.TrackNode && session.Confirmed.Identity.Identifier == "S-verified"
            && scenePatchFile.Write() == f.Json && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12
            && f.Result.Outcomes["move"].Applied && ReferenceEquals(f.Result.Outcomes["move"].ResolvedTarget, f.Replacement), "Node confirms by kind while preserving file and world");
    }
}
