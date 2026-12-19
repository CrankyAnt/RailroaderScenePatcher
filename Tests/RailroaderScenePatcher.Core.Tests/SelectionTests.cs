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
    static readonly int[] CrossingGroupObjects = { 2, 1, 3 };
    static readonly string[] ConfirmedMapIds = { "map", "layer" };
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
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => Items.Where(c => c.Identity.Kind == kind);
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) {
            return Items.Where(c => c.Identity.Kind == identity.Kind && (identity.Target == null ? c.Identity.Identifier == identity.Identifier
                : SameTarget(NotNull(c.Identity.Target), identity.Target))).ToArray();
        }
        static bool SameTarget(TargetIdentity a, TargetIdentity b) => a.Scene == b.Scene && a.Path == b.Path && a.Component == b.Component;
    }
    sealed class BoardFixture {
        public Scene Scene = new Scene(); public Candidates Candidates = new Candidates();
        public Box Original = new Box { X = 7 }, Replacement = new Box { X = 9 };
        public SelectionCandidate Candidate, OriginalCandidate;
        public string Json; public ScenePatchFileResult? Result;
        public BoardFixture(bool applyMove = false) {
            Scene.Objects["original"] = new List<object> { Original }; Scene.Objects["replacement"] = new List<object> { Replacement };
            Candidate = Obj(Replacement, "replacement", "Replacement board"); OriginalCandidate = Obj(Original, "original", "Original board");
            Candidates.Items.Add(Candidate);
            Json = Doc("\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"replacement\",\"component\":\"Culler\"}," + FixedPlacement(new[] { 112.0, 2, 3 }) + ",\"dependsOn\":[]}");
            if (applyMove) { Result = new PatchEngine(Scene).Apply(Json); Check(Result.Outcomes["move"].Applied && Original.X == 7 && Replacement.X == 12, "Replacement fixture applies move"); }
        }
    }
    static SelectionCandidate Obj(object handle, string path, string? label = null, string comp = "Culler", string scene = "scene", string? structure = null) =>
        new SelectionCandidate(handle, SelectionIdentity.SceneObject(new TargetIdentity(scene, path, comp, structure)), label ?? path);
    static SelectionCandidate Graph(SelectionKind kind, string id, string? geom = null, object? handle = null) =>
        new SelectionCandidate(handle ?? new object(), SelectionIdentity.Graph(kind, id), id, geom);
    static void Start(SelectionSession s, SelectionKind kind, SelectionCandidate? src, params SelectionCandidate[] hits) { s.Begin(kind, "Pick", src); NotNull(s.Pending).Offer(hits); }

    internal static void Run() {
        AChoiceAmongSeveralOffersIsExplicit();
        ConfirmationEndsWhenInspectionChanges();
        UnresolvedSceneTargets();
        ReplacementChoices();
        ConfirmationFindsOneIdentity();
        FullRowCaptionsStayInAnUncoveredArea();
        Console.WriteLine("PASS: selection tests");
    }

    static ScreenRect Rect(float left, float top, float right, float bottom) => ScreenRect.FromEdges(left, top, right, bottom);
    static bool Inside(ScreenRect inner, ScreenRect outer) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
    static bool Apart(ScreenRect a, ScreenRect b) => a.X >= b.Right || b.X >= a.Right || a.Y >= b.Bottom || b.Y >= a.Bottom;

    static double WrappedCaption(double width) =>
        width >= 960 ? 56 : width >= 480 ? 80 : width >= 380 ? 104 : width >= 280 ? 128 : width >= 36 ? 400 : 800;
    static CaptionMeasure LongCaption(double natural = 480, double word = 0, double fragment = 0) =>
        new CaptionMeasure(480, natural, WrappedCaption, 16, 10, 10, 14, word, fragment);
    static bool ShowsLine(ScreenRect place, CaptionMeasure caption) =>
        place.Width - caption.PaddingX >= caption.EllipsisWidth && place.Height - caption.PaddingY >= caption.LineHeight;
    static bool CoveredBy(ScreenRect place, IReadOnlyList<ScreenRect> pieces) {
        double[] Edges(IEnumerable<double> all, double low, double high) =>
            all.Append(low).Append(high).Where(edge => edge >= low && edge <= high).Distinct().OrderBy(edge => edge).ToArray();
        var xs = Edges(pieces.SelectMany(piece => new[] { piece.X, piece.Right }), place.X, place.Right);
        var ys = Edges(pieces.SelectMany(piece => new[] { piece.Y, piece.Bottom }), place.Y, place.Bottom);
        for (var i = 0; i + 1 < xs.Length; i++)
            for (var j = 0; j + 1 < ys.Length; j++) {
                double x = (xs[i] + xs[i + 1]) / 2, y = (ys[j] + ys[j + 1]) / 2;
                if (!pieces.Any(piece => piece.X <= x && x <= piece.Right && piece.Y <= y && y <= piece.Bottom)) return false;
            }
        return true;
    }

    static void FullRowCaptionsStayInAnUncoveredArea() {
        var rows = new double[] { 28, 28 };
        var strip = Rect(0, 0, 1280, 60);
        var below = Rect(0, 300, 1280, 1000);
        var side = Rect(0, 60, 400, 720);
        var areas = new[] {
            (Rule: "a short list near a window takes the area that also holds its full row caption",
                Areas: new[] { strip, below }, Width: 300.0, Caption: true, Expected: below),
            (Rule: "a narrow tall area holds the caption once it wraps at the area's width",
                Areas: new[] { strip, side }, Width: 300.0, Caption: true, Expected: side),
            (Rule: "an area holds the caption only with the height it wraps to at the area's width",
                Areas: new[] { strip, Rect(0, 100, 400, 250), below }, Width: 300.0, Caption: true, Expected: below),
            (Rule: "without a caption the list takes the area nearest the click",
                Areas: new[] { below, strip }, Width: 300.0, Caption: false, Expected: strip),
            (Rule: "an area too narrow for an ellipsis in its rows comes after one that shows them, whatever the caption fit",
                Areas: new[] { Rect(2, 2, 1278, 58), Rect(2, 62, 34, 1438) }, Width: 300.0, Caption: true, Expected: Rect(2, 2, 1278, 58)),
            (Rule: "a scrolling list keeps the spare width beside its scrollbar for its rows",
                Areas: new[] { Rect(2, 2, 82, 32), Rect(2, 62, 38, 1438) }, Width: 60.0, Caption: true, Expected: Rect(2, 2, 82, 32)),
        };
        foreach (var row in areas) {
            var picked = WorldPick.ChoiceListArea(100, 10, row.Width, rows, row.Areas, row.Caption ? LongCaption() : null, 4, 44, 20);
            Check(Inside(picked, row.Expected) && Inside(row.Expected, picked), row.Rule);
        }
        var left = Rect(0, 60, 400, 720);
        var right = Rect(880, 60, 1280, 720);
        var placements = new[] {
            (Rule: "under the list inside its area", List: Rect(116, 300, 416, 360), Room: Rect(0, 0, 800, 1000),
                Areas: new[] { Rect(0, 0, 800, 1000) }, Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false,
                Expected: new[] { Rect(0, 0, 800, 1000) },
                Side: (Func<ScreenRect, ScreenRect, bool>)((place, list) => place.Y >= list.Bottom)),
            (Rule: "over the list when its area ends under it", List: Rect(116, 330, 416, 390), Room: Rect(0, 0, 800, 400),
                Areas: new[] { Rect(0, 0, 800, 400) }, Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false,
                Expected: new[] { Rect(0, 0, 800, 400) },
                Side: (Func<ScreenRect, ScreenRect, bool>)((place, list) => place.Bottom <= list.Y)),
            (Rule: "in another area when the list's area is too short", List: Rect(116, 2, 416, 58), Room: strip,
                Areas: new[] { strip, below }, Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false, Expected: new[] { below },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "in a narrower other area once it wraps there", List: Rect(440, 2, 840, 58), Room: strip,
                Areas: new[] { strip, left, right }, Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false,
                Expected: new[] { left, right }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "in its own narrower area once it wraps there", List: Rect(16, 100, 380, 156), Room: Rect(0, 0, 400, 1000),
                Areas: new[] { Rect(0, 0, 400, 1000), Rect(500, 0, 1300, 1000) }, Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false,
                Expected: new[] { Rect(0, 0, 400, 1000) },
                Side: (Func<ScreenRect, ScreenRect, bool>)((place, list) => place.Y >= list.Bottom)),
            (Rule: "whole on the left of the list in its own area when only that side holds the caption",
                List: Rect(864, 2, 1164, 58), Room: Rect(0, 0, 1280, 80), Areas: new[] { Rect(0, 0, 1280, 80) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: false, Expected: new[] { Rect(0, 0, 862, 80) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "over the list before a closer other area once under it is too short",
                List: Rect(116, 200, 416, 380), Room: Rect(0, 0, 800, 400), Areas: new[] { Rect(0, 0, 800, 400), Rect(0, 410, 800, 1000) },
                Natural: 480.0, Word: 0.0, Fragment: 0.0, Clipped: false, Expected: new[] { Rect(0, 0, 800, 400) },
                Side: (Func<ScreenRect, ScreenRect, bool>)((place, list) => place.Bottom <= list.Y)),
            (Rule: "into the nearer of two equal other areas, even when the farther comes first",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 300, 800, 400), Rect(0, 100, 800, 200) }, Natural: 480.0, Word: 0.0,
                Fragment: 0.0, Clipped: false, Expected: new[] { Rect(0, 100, 800, 200) }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "whole into the wider of two places once widened, even when the narrower is nearer",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 100, 960, 160), Rect(0, 300, 1000, 360) }, Natural: 1000.0, Word: 0.0,
                Fragment: 0.0, Clipped: false, Expected: new[] { Rect(0, 300, 1000, 360) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "whole into the widest area beside the list once widened past the label limit", List: Rect(116, 2, 416, 58),
                Room: strip, Areas: new[] { strip, Rect(0, 300, 1280, 370) }, Natural: 1000.0, Word: 0.0, Fragment: 0.0, Clipped: false,
                Expected: new[] { Rect(0, 300, 1280, 370) }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "whole beside the list in its own area when neither under nor over it holds the caption",
                List: Rect(116, 2, 416, 58), Room: Rect(0, 0, 1280, 80), Areas: new[] { Rect(0, 0, 1280, 80) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: false, Expected: new[] { Rect(418, 0, 1280, 80) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped to the place with the most text when it is taller than every area, even widened",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 50),
                Areas: new[] { Rect(0, 0, 420, 50), Rect(0, 100, 300, 140), Rect(0, 200, 1280, 240) },
                Natural: 1000.0, Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 200, 1280, 240) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where it shows one line before a wider place too low for a line",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 100, 1000, 122), Rect(0, 200, 120, 240) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 200, 120, 240) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where the most text shows inside the padding, not the largest share of its height",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 100, 1000, 150), Rect(1100, 0, 1220, 380) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 100, 1000, 150) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where the text inside the padding is largest, even when the whole place is smaller",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 100, 1000, 150), Rect(1100, 0, 1220, 390) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(1100, 0, 1220, 390) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where its text box holds the ellipsis before a strip with more text but too narrow for it",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(500, 0, 518, 380), Rect(600, 0, 650, 30) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(600, 0, 650, 30) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where its text box holds the ellipsis before a wider-scoring strip four pixels wide inside",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(500, 0, 520, 380), Rect(600, 0, 666, 34) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(600, 0, 666, 34) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped where it is readable before a place that holds it whole but too narrow for the ellipsis",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(500, 0, 520, 800), Rect(600, 0, 666, 34) }, Natural: 1000.0,
                Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(600, 0, 666, 34) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "nowhere, with no box, when no place's text box can show one line",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32), Areas: new[] { Rect(0, 0, 420, 32), Rect(0, 100, 1000, 122) },
                Natural: 1000.0, Word: 0.0, Fragment: 0.0, Clipped: true, Expected: Array.Empty<ScreenRect>(),
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "whole across the join of two free areas that only the screen partition separates",
                List: Rect(2, 2, 498, 690), Room: Rect(0, 0, 500, 750), Areas: new[] { Rect(0, 0, 500, 750), Rect(0, 750, 1280, 800) },
                Natural: 1000.0, Word: 0.0, Fragment: 0.0, Clipped: false, Expected: new[] { Rect(0, 692, 500, 800) },
                Side: (Func<ScreenRect, ScreenRect, bool>)((place, list) => place.Y >= list.Bottom)),
            (Rule: "clipped, clear of a window that crosses that join",
                List: Rect(2, 2, 498, 690), Room: Rect(0, 0, 500, 740),
                Areas: new[] { Rect(0, 0, 500, 740), Rect(0, 740, 100, 800), Rect(400, 740, 500, 750), Rect(400, 750, 1280, 770),
                    Rect(100, 770, 1280, 800) },
                Natural: 1000.0, Word: 0.0, Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 0, 1280, 800) },
                Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped in a place that holds its longest word before a narrow column with more text",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(1250, 0, 1279, 380), Rect(0, 100, 300, 126) }, Natural: 1000.0, Word: 60.0,
                Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 100, 300, 126) }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped in a place that holds its longest word before a narrow column that holds it whole",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(1240, 0, 1277, 437), Rect(0, 100, 1000, 130) }, Natural: 1000.0, Word: 60.0,
                Fragment: 0.0, Clipped: true, Expected: new[] { Rect(0, 100, 1000, 130) }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "clipped in the widest readable place when no place holds its longest word",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(1223, 0, 1279, 380), Rect(0, 100, 70, 140) }, Natural: 1000.0, Word: 60.0,
                Fragment: 40.0,
                Clipped: true, Expected: new[] { Rect(0, 100, 70, 140) }, Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "nowhere, with no box, when only a column too narrow for a readable fragment shows it clipped",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(1248, 0, 1279, 622), Rect(0, 100, 300, 122) }, Natural: 1000.0, Word: 72.0,
                Fragment: 50.0, Clipped: true, Expected: Array.Empty<ScreenRect>(), Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
            (Rule: "nowhere, with no box, when only a column too narrow for a readable fragment holds it whole",
                List: Rect(2, 2, 418, 30), Room: Rect(0, 0, 420, 32),
                Areas: new[] { Rect(0, 0, 420, 32), Rect(1240, 0, 1277, 437) }, Natural: 1000.0, Word: 72.0,
                Fragment: 50.0, Clipped: false, Expected: Array.Empty<ScreenRect>(), Side: (Func<ScreenRect, ScreenRect, bool>)Apart),
        };
        foreach (var row in placements) {
            var hovered = Rect((float)row.List.X, (float)row.List.Y, (float)row.List.Right, (float)row.List.Y + 28);
            var caption = LongCaption(row.Natural, row.Word, row.Fragment);
            var placement = WorldPick.CaptionArea(row.List, hovered, caption, row.Room, row.Areas, 2);
            var place = placement.Area;
            var shown = place.Width > 0 && place.Height > 0;
            Check(row.Expected.Length == 0 ? !shown : shown && placement.Clipped == row.Clipped && ShowsLine(place, caption)
                && (row.Clipped || place.Height >= caption.HeightAt(place.Width)) && Apart(place, row.List) && CoveredBy(place, row.Areas)
                && row.Expected.Any(area => Inside(place, area)) && row.Side(place, row.List), "a full row caption goes " + row.Rule);
        }
    }

    static void AChoiceAmongSeveralOffersIsExplicit() {
        var candidates = new Candidates();
        SelectionCandidate first = Obj(new object(), "replacement", "Replacement board"), second = Obj(new object(), "original", "Original board");
        var members = Enumerable.Range(0, 3).Select(i => Obj(new object(), "crossing/" + i, "Crossing " + i, "c", "s")).ToArray();
        candidates.Items.AddRange(new[] { first, second }.Concat(members));
        var marker = new PickTarget(300, 300, true, false);
        var crossing = new PickGroup(marker, CrossingGroupObjects, kind: ComplexKind.GradeCrossingSetup, choiceRoot: 1);
        var picked = WorldPick.Resolve(301, 299, new[] { new PickTarget(900, 300, true, false), marker, marker, marker }, new[] { crossing });
        var pool = new[] { first }.Concat(members).ToArray();
        var crossingOffers = picked.Objects.Select(i => pool[i]).ToArray();
        foreach (var (rule, offers, crossingSetup, hover, chosen, expected) in new (string, SelectionCandidate[], bool, SelectionCandidate?, SelectionCandidate?, SelectionCandidate?)[] {
            ("A single hit confirms", new[] { first }, false, null, null, first),
            ("Several hits wait for a choice", new[] { first, second }, false, null, null, null),
            ("Hovering an offer chooses nothing", new[] { first, second }, false, second, null, null),
            ("A chosen offer confirms", new[] { first, second }, false, first, second, second),
            ("A crossing pick waits for a choice", crossingOffers, picked.IsCrossingSetup, null, null, null),
            ("A chosen first crossing row confirms the crossing root", crossingOffers, picked.IsCrossingSetup, null, crossingOffers[0], members[0]),
        }) {
            var pending = new PendingSelection(candidates, SelectionKind.SceneObject, "Select scene object");
            pending.Offer(offers, crossingSetup);
            if (hover != null) pending.Highlight = hover;
            if (chosen != null) pending.Choose(chosen);
            var confirmed = pending.Confirm();
            Check(confirmed == (expected != null) && (expected == null || pending.Confirmed?.Identity.Equals(expected.Identity) == true), rule);
        }
    }

    static void ConfirmationEndsWhenInspectionChanges() {
        var scene = new Candidates();
        var board = Obj(new object(), "Bryson House Track"); var boardId = board.Identity;
        var track = Graph(SelectionKind.TrackSegment, "Szqa");
        scene.Items.Add(board); scene.Items.Add(track);
        var session = new SelectionSession(scene);

        session.Begin(SelectionKind.SceneObject, "Select in world", inspectOnly: true); NotNull(session.Pending).Offer(new[] { board });
        Check(session.Confirm(), "Confirm inspect-only"); var inspected = session.Confirmed;
        Check(!session.Inspect(board.Handle, boardId) && ReferenceEquals(inspected, session.Confirmed)
            && session.Inspect(new object(), null) && session.Confirmed == null && !session.Inspect(board.Handle, boardId) && session.Confirmed == null, "Inspection confirmation clears on other object");

        Start(session, SelectionKind.TrackSegment, board, track); Check(session.Confirm(), "Confirm Follow"); var follow = session.Confirmed;
        Check(!session.Inspect(board.Handle, boardId) && ReferenceEquals(follow, session.Confirmed) && session.Inspect(new object(), null) && session.Confirmed == null, "Follow target clears on change");

        var signalId = SelectionIdentity.SceneObject(new TargetIdentity("scene", "Bryson House Track", "CrossingSignal"));
        Start(session, SelectionKind.TrackSegment, board, track); Check(session.Confirm(), "Confirm segment for first component");
        var picked = NotNull(session.Confirmed);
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
        Check(choice.Confirm(), "Confirmation finds source and candidate");

        void RefusalCase(string label, Action mutate, SelectionKind kind = SelectionKind.TrackSegment, SelectionCandidate? offer = null, SelectionCandidate? src = null) {
            scene.Items.Clear(); scene.Items.Add(source); scene.Items.Add(segment);
            var pending = new PendingSelection(scene, kind, label, src ?? source);
            pending.Offer(new[] { offer ?? segment }); mutate();
            Check(!pending.Confirm() && pending.Problem != null, $"{label} refused");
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

        scene.Items.Clear(); scene.Items.Add(source);
        choice = new PendingSelection(scene, SelectionKind.SceneObject, "Select scene object");
        choice.Offer(new[] { source }); Check(choice.Confirm(), "Confirm without source finds candidate");
    }

    static void UnresolvedSceneTargets() {
        var f = new BoardFixture(applyMove: true); var saved = Readable(f.Json);
        var session = new SelectionSession(f.Candidates); var mutations = f.Scene.MutationCalls;
        Start(session, SelectionKind.SceneObject, null); Check(!session.Confirm() && NotNull(session.Pending).Candidate == null, "Miss leaves target unresolved");
        NotNull(session.Pending).Offer(new[] { f.Candidate }); session.Cancel();
        Check(session.Pending == null && session.Confirmed == null, "Cancel confirms nothing");

        var duplicate = new Box { X = 25 }; var dupCand = new SelectionCandidate(duplicate, f.Candidate.Identity, "Duplicate board");
        f.Candidates.Items.Add(dupCand); f.Scene.Objects["replacement"].Add(duplicate);
        Start(session, SelectionKind.SceneObject, null, f.Candidate);
        var rejected = new PatchEngine(f.Scene).Apply(saved.Write());
        Check(!session.Confirm() && session.Confirmed == null && NotNull(session.Pending).Candidate == null
            && !rejected.Outcomes["move"].Applied && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12 && duplicate.X == 25, "Duplicate blocks confirm and PatchEngine refuses");
        f.Candidates.Items.Remove(dupCand); f.Scene.Objects["replacement"].Remove(duplicate); session.Cancel();

        f.Candidates.Items.Add(f.OriginalCandidate);
        Start(session, SelectionKind.SceneObject, f.Candidate, f.Candidate, f.OriginalCandidate);
        Check(NotNull(session.Pending).Source == f.Candidate && NotNull(session.Pending).Candidate == null && !session.Confirm(), "Overlapping hits require explicit choice");
        NotNull(session.Pending).Choose(f.OriginalCandidate); Check(NotNull(session.Pending).Candidate == f.OriginalCandidate && NotNull(session.Pending).Source == f.Candidate && session.Confirmed == null, "Choosing other awaits confirmation");
        NotNull(session.Pending).Choose(f.Candidate); Check(NotNull(session.Pending).Candidate == f.Candidate && NotNull(session.Pending).Source == f.Candidate && session.Confirmed == null, "Choosing source awaits confirmation");
        session.Cancel();
    }

    static void ReplacementChoices() {
        var f = new BoardFixture(applyMove: true); var scenePatchFile = Readable(f.Json); var mutations = f.Scene.MutationCalls;
        var first = Graph(SelectionKind.TrackSegment, "S-original", "endpoints A/B");
        var intended = Graph(SelectionKind.TrackSegment, "S-verified", "endpoints B/C");
        var node = Graph(SelectionKind.TrackNode, "S-verified", "position B");
        f.Candidates.Items.AddRange(new[] { first, intended, node });
        var session = new SelectionSession(f.Candidates);

        Start(session, SelectionKind.TrackSegment, f.Candidate, first, intended);
        Check(!session.Confirm() && NotNull(session.Pending).Candidate == null && NotNull(session.Pending).Offers.Count == 2, "Overlapping markings require explicit choice");
        NotNull(session.Pending).Choose(intended); Check(NotNull(session.Pending).Source == f.Candidate && session.Confirmed == null, "Choose keeps pending until confirmed");
        Check(session.Confirm() && session.Pending == null && NotNull(session.Confirmed).Identity.Kind == SelectionKind.TrackSegment
            && NotNull(session.Confirmed).Identity.Identifier == "S-verified" && NotNull(NotNull(session.Confirmed).Source).Equals(f.Candidate.Identity)
            && NotNull(session.Confirmed).MapIds.SequenceEqual(ConfirmedMapIds), "Confirm records segment, source, and map context");
        var previous = session.Confirmed;

        Start(session, SelectionKind.TrackNode, f.Candidate, node); session.Cancel();
        Check(session.Pending == null && ReferenceEquals(session.Confirmed, previous), "Cancel keeps prior confirmed handoff");

        Start(session, SelectionKind.TrackNode, f.Candidate, node); f.Candidates.Items.Remove(node);
        Check(!session.Confirm() && NotNull(session.Pending).Candidate == null && ReferenceEquals(session.Confirmed, previous), "Missing node cannot confirm");
        f.Candidates.Items.Add(node); NotNull(session.Pending).Offer(new[] { node }); f.Candidates.Maps = new[] { "map", "changed-layer" };
        Check(!session.Confirm() && ReferenceEquals(session.Confirmed, previous), "Changed map context invalidates confirmation");
        f.Candidates.Maps = new[] { "map", "layer" }; session.Cancel();

        Start(session, SelectionKind.TrackNode, f.Candidate, node); f.Candidates.Items.Remove(node);
        var moved = Graph(SelectionKind.TrackNode, "S-verified", "position C", node.Handle);
        f.Candidates.Items.Add(moved);
        Check(!session.Confirm() && ReferenceEquals(session.Confirmed, previous), "Changed geometry requires fresh pick");
        NotNull(session.Pending).Offer(new[] { moved });
        Check(session.Confirm() && NotNull(session.Confirmed).Identity.Kind == SelectionKind.TrackNode && NotNull(session.Confirmed).Identity.Identifier == "S-verified"
            && scenePatchFile.Write() == f.Json && f.Scene.MutationCalls == mutations && f.Original.X == 7 && f.Replacement.X == 12
            && NotNull(f.Result).Outcomes["move"].Applied && ReferenceEquals(NotNull(f.Result).Outcomes["move"].ResolvedTarget, f.Replacement), "Node confirms by kind while preserving file and world");
    }
}
