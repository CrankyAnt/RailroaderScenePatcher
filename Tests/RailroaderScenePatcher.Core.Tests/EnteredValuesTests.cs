// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class EnteredValuesTests
{
    const int Segment = 0,
        End = 1,
        Distance = 2;

    sealed class World
    {
        readonly FakeMarkerWorld markers = new();
        readonly FakeMarker first =
                new()
                {
                    Id = "Mfirst",
                    Segment = "S1",
                    Distance = 5,
                },
            second =
                new()
                {
                    Id = "Msecond",
                    Segment = "S2",
                    Distance = 6,
                },
            unbound = new() { Id = "Munbound", Segment = "" };
        readonly NativeMapEditor mapEditor = new();
        readonly PatchEditingSession session;
        readonly EnteredGroup group;
        readonly EnteredValues values;
        readonly string[] texts = { "", "", "" };
        SceneObservation? selected;
        string? refusedFor;
        bool rebuilding;

        internal bool EditsRebuildTerrain { get; set; }

        internal World()
        {
            foreach (var segment in new[] { "S1", "S2", "S3" })
                AddSegment(segment);
            foreach (var marker in new[] { first, second, unbound })
            {
                markers.Objects[marker.Id] = new List<object> { marker };
                markers.Load(marker);
            }
            session = new PatchEditingSession(
                new PatchEngine(new TrackMarkerScene(markers, Capability.Unchecked)),
                mapEditor,
                new Store()
            );
            mapEditor.Session = session;
            group = new EnteredGroup(
                EnteredKind.TrackLocation,
                "Track location",
                texts,
                row => Own(row.Objects.SingleOrDefault()),
                (row, entered) => Apply(row.Objects.Single(), entered)
            );
            values = new EnteredValues(
                new[] { group },
                () => ObjectSelection.Of(selected),
                () => rebuilding,
                row => ObjectSelection.Of(Row((FakeMarker)row.Objects.Single().Handle)),
                row => refusedFor = row.Objects.Single().Identity.Path
            );
            Select(first);
        }

        internal void AddSegment(string id) => markers.Segments[id] = new List<double> { 100 };

        static SceneObservation Row(FakeMarker marker) =>
            new(
                marker,
                new TargetIdentity("s", marker.Id, "Track.TrackMarker", TrackMarkerScene.Structure),
                FamilyId.TrackMarker,
                true,
                marker.Position,
                marker.Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "binding"
            );

        static string[] Own(SceneObservation? row) =>
            row?.Handle is FakeMarker { Segment: not "" } marker
                ? new[] { marker.Segment ?? "", marker.End ?? "", DisplayText.Number(marker.Distance) }
                : new[] { "", "", "" };

        bool Apply(SceneObservation row, string[] entered)
        {
            Check(!rebuilding, "No edit runs while the terrain rebuilds");
            var applied =
                EnteredEditValues.TrackLocation(entered) is { } location
                && session.Bind(row.Identity, MarkerBinding.At(location)).Applied;
            rebuilding = applied && EditsRebuildTerrain;
            return applied;
        }

        internal void RebuildTerrain() => rebuilding = true;

        internal void FinishTerrain()
        {
            do
            {
                rebuilding = false;
                values.Release();
            } while (rebuilding);
        }

        internal void Select(FakeMarker? marker)
        {
            var next = marker == null ? null : Row(marker);
            values.Select(ObjectSelection.Of(next), () => selected = next);
        }

        internal void SelectSecond() => Select(second);

        internal void SelectUnbound() => Select(unbound);

        internal void ClearSelection() => Select(null);

        internal void ReadAgain() => Select((FakeMarker?)selected?.Handle);

        internal void Type(int index, string text)
        {
            values.Begin(group, index);
            texts[index] = text;
        }

        internal void Focus(int index) => values.Begin(group, index);

        internal EnteredResult Finish(EnteredEnd end) => values.End(end);

        internal void Leave() => values.End(EnteredEnd.Leave);

        internal void Undo()
        {
            if (values.LandBefore(Undo))
            {
                mapEditor.Undo();
                values.Fill();
            }
        }

        internal void Read() => values.Fill();

        static string At(FakeMarker marker) => marker.Segment + "/" + marker.End + "/" + marker.Distance;

        internal string State =>
            "first " + At(first) + ", second " + At(second) + ", undo " + mapEditor.UndoGroups.Count;
        internal string Fields => String.Join("/", texts);
        internal string? RefusedFor => refusedFor;
    }

    internal static void Run()
    {
        EndingAFieldDecidesWhatTheTextDoes();
        EachKindOfValueHasItsOwnValidText();
    }

    static void EndingAFieldDecidesWhatTheTextDoes()
    {
        const string untouched = "first S1/a/5, second S2/a/6, undo 0";
        foreach (
            var (rule, act, state, fields, refusedFor) in new (string, Action<World>, string, string, string?)[]
            {
                (
                    "Enter applies as one Undo step",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.Finish(EnteredEnd.Enter);
                        w.Leave();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "S1/a/7",
                    null
                ),
                (
                    "Each field that is left applies all three as one Undo step",
                    w =>
                    {
                        w.Type(Segment, "S3");
                        w.Type(End, "b");
                        w.Leave();
                    },
                    "first S3/b/5, second S2/a/6, undo 2",
                    "S3/b/5",
                    null
                ),
                (
                    "Selecting another object applies to the object it was typed for",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.SelectSecond();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "S2/a/6",
                    null
                ),
                (
                    "Clearing the selection applies first",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.ClearSelection();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "//",
                    null
                ),
                (
                    "A new reading of the object keeps the typed text",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.ReadAgain();
                        w.Leave();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "S1/a/7",
                    null
                ),
                (
                    "Undo reverses the value that was still in the field",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.Undo();
                    },
                    untouched,
                    "S1/a/5",
                    null
                ),
                (
                    "An unchanged field makes no edit",
                    w =>
                    {
                        w.Type(Distance, " 5 ");
                        w.Leave();
                        w.Focus(Segment);
                        w.Finish(EnteredEnd.Enter);
                    },
                    untouched,
                    "S1/a/5",
                    null
                ),
                (
                    "Escape restores the old value",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.Finish(EnteredEnd.Escape);
                        w.Leave();
                    },
                    untouched,
                    "S1/a/5",
                    null
                ),
                (
                    "Text that is no value restores the old value",
                    w =>
                    {
                        w.Type(Distance, "7x");
                        w.Leave();
                        w.Type(End, "c");
                        w.Leave();
                        w.Type(Segment, " ");
                        w.Leave();
                    },
                    untouched,
                    "S1/a/5",
                    null
                ),
                (
                    "A refused value stays in the field and isn't tried again when a field is left unchanged",
                    w =>
                    {
                        w.Type(Segment, "Snowhere");
                        w.Leave();
                        w.AddSegment("Snowhere");
                        w.Focus(Distance);
                        w.Leave();
                    },
                    untouched,
                    "Snowhere/a/5",
                    "Mfirst"
                ),
                (
                    "A distance beyond the segment is refused",
                    w =>
                    {
                        w.Type(Distance, "700");
                        w.Leave();
                    },
                    untouched,
                    "S1/a/700",
                    "Mfirst"
                ),
                (
                    "Escape after a refusal restores the object's value",
                    w =>
                    {
                        w.Type(Distance, "700");
                        w.Leave();
                        w.Focus(Distance);
                        w.Finish(EnteredEnd.Escape);
                    },
                    untouched,
                    "S1/a/5",
                    "Mfirst"
                ),
                (
                    "A refused value applies with the next field that makes it valid",
                    w =>
                    {
                        w.Type(Segment, "Snowhere");
                        w.Type(Distance, "8");
                        w.Type(Segment, "S3");
                        w.Leave();
                    },
                    "first S3/a/8, second S2/a/6, undo 1",
                    "S3/a/8",
                    "Mfirst"
                ),
                (
                    "A refusal names the object after another one is selected",
                    w =>
                    {
                        w.Type(Distance, "700");
                        w.SelectSecond();
                    },
                    untouched,
                    "S2/a/6",
                    "Mfirst"
                ),
                (
                    "A refusal names the object after the selection is cleared",
                    w =>
                    {
                        w.Type(Distance, "700");
                        w.ClearSelection();
                    },
                    untouched,
                    "//",
                    "Mfirst"
                ),
                (
                    "A value that waits for the terrain makes no edit yet and stays in the field",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "7");
                        w.Leave();
                        w.Read();
                    },
                    untouched,
                    "S1/a/7",
                    null
                ),
                (
                    "Values typed during each rebuild apply in turn, each as its own Undo step",
                    w =>
                    {
                        w.EditsRebuildTerrain = true;
                        w.Type(Segment, "S3");
                        w.Type(End, "b");
                        w.Type(Distance, "7");
                        w.Leave();
                        w.FinishTerrain();
                        w.Undo();
                        w.FinishTerrain();
                    },
                    "first S3/b/5, second S2/a/6, undo 2",
                    "S3/b/5",
                    null
                ),
                (
                    "The next field keeps its typing while a waiting value applies",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Segment, "S3");
                        w.Type(Distance, "7");
                        w.FinishTerrain();
                    },
                    "first S3/a/5, second S2/a/6, undo 1",
                    "S3/a/7",
                    null
                ),
                (
                    "A waiting value applies to the object it was typed for",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "7");
                        w.SelectSecond();
                        w.Type(Distance, "8");
                        w.FinishTerrain();
                        w.Leave();
                    },
                    "first S1/a/7, second S2/a/8, undo 2",
                    "S2/a/8",
                    null
                ),
                (
                    "Undo reverses the value that waits, and not the value typed after it",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "7");
                        w.Undo();
                        w.Type(End, "b");
                        w.Leave();
                        w.FinishTerrain();
                    },
                    "first S1/b/5, second S2/a/6, undo 1",
                    "S1/b/5",
                    null
                ),
                (
                    "Typing the old value again reverses the value that waits",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "7");
                        w.Leave();
                        w.Type(Distance, "5");
                        w.Leave();
                        w.FinishTerrain();
                    },
                    "first S1/a/5, second S2/a/6, undo 2",
                    "S1/a/5",
                    null
                ),
                (
                    "Escape and invalid text keep the value that waits",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "7");
                        w.Leave();
                        w.Type(Distance, "8");
                        w.Finish(EnteredEnd.Escape);
                        w.Type(Distance, "x");
                        w.Leave();
                        w.FinishTerrain();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "S1/a/7",
                    null
                ),
                (
                    "Undo runs once after a waiting value that is refused",
                    w =>
                    {
                        w.Type(Distance, "7");
                        w.Type(End, "b");
                        w.Leave();
                        w.RebuildTerrain();
                        w.Type(Distance, "700");
                        w.Undo();
                        w.FinishTerrain();
                    },
                    "first S1/a/7, second S2/a/6, undo 1",
                    "S1/a/7",
                    "Mfirst"
                ),
                (
                    "A waiting value that is refused stays in the field",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "700");
                        w.Leave();
                        w.FinishTerrain();
                    },
                    untouched,
                    "S1/a/700",
                    "Mfirst"
                ),
                (
                    "A refused waiting value applies with the next one that makes it valid",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Segment, "Snowhere");
                        w.Type(Distance, "8");
                        w.Type(Segment, "S3");
                        w.Leave();
                        w.FinishTerrain();
                    },
                    "first S3/a/8, second S2/a/6, undo 1",
                    "S3/a/8",
                    "Mfirst"
                ),
                (
                    "A waiting value that is refused leaves the fields of another object alone",
                    w =>
                    {
                        w.RebuildTerrain();
                        w.Type(Distance, "700");
                        w.SelectSecond();
                        w.FinishTerrain();
                    },
                    untouched,
                    "S2/a/6",
                    "Mfirst"
                ),
                (
                    "An incomplete track location waits in the fields",
                    w =>
                    {
                        w.SelectUnbound();
                        w.Type(Segment, "S3");
                        w.Type(Distance, "x");
                        w.Leave();
                    },
                    untouched,
                    "S3//",
                    "Munbound"
                ),
            }
        )
        {
            var world = new World();
            act(world);
            Check(
                world.State == state && world.Fields == fields && world.RefusedFor == refusedFor,
                rule + ": " + world.State + "; " + world.Fields + "; " + world.RefusedFor
            );
        }
    }

    static void EachKindOfValueHasItsOwnValidText()
    {
        foreach (
            var (kind, own, typed, expected) in new[]
            {
                (EnteredKind.Placement, "5", "6", EnteredResult.Applied),
                (EnteredKind.Placement, "5", "", EnteredResult.Restored),
                (EnteredKind.Placement, "5", "Infinity", EnteredResult.Restored),
                (EnteredKind.PadLength, "5", "x", EnteredResult.Restored),
                (EnteredKind.PadLength, "5", "05", EnteredResult.Unchanged),
                (EnteredKind.Segments, "S1, S2", "S2,S1", EnteredResult.Unchanged),
                (EnteredKind.Segments, "S1, S2", "S1", EnteredResult.Applied),
                (EnteredKind.Segments, "S1", " , ", EnteredResult.Restored),
                (EnteredKind.TeleportName, "yard", " yard ", EnteredResult.Unchanged),
                (EnteredKind.TeleportName, "yard", "Yard", EnteredResult.Applied),
                (EnteredKind.TeleportName, "yard", "", EnteredResult.Applied),
            }
        )
        {
            var texts = new[] { own };
            string? applied = null;
            var group = new EnteredGroup(
                kind,
                "",
                texts,
                _ => new[] { applied ?? own },
                (_, entered) =>
                {
                    applied = entered[0];
                    return true;
                }
            );
            var row = new SceneObservation(
                new object(),
                new TargetIdentity("s", "p", "c"),
                FamilyId.TrackMarker,
                true,
                new double[3],
                new double[4],
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                null
            );
            var values = new EnteredValues(
                new[] { group },
                () => ObjectSelection.Of(row),
                () => false,
                same => same,
                _ => { }
            );
            values.Begin(group, 0);
            texts[0] = typed;
            var result = values.End(EnteredEnd.Leave);
            Check(
                result == expected
                    && applied == (expected == EnteredResult.Applied ? typed : null)
                    && texts[0] == (expected == EnteredResult.Applied ? typed : own),
                kind + " \"" + typed + "\": " + result
            );
        }
    }
}
