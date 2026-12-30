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
            group = new EnteredGroup(EnteredKind.TrackLocation, "Track location", texts, Own, Apply);
            values = new EnteredValues(new[] { group }, row => refusedFor = row.Identity.Path);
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

        bool Apply(SceneObservation row) =>
            EnteredEditValues.TrackLocation(texts) is { } location
            && session.Bind(row.Identity, MarkerBinding.At(location)).Applied;

        internal void Select(FakeMarker? marker)
        {
            var next = marker == null ? null : Row(marker);
            values.Select(selected, next, () => selected = next);
        }

        internal void SelectSecond() => Select(second);

        internal void SelectUnbound() => Select(unbound);

        internal void ClearSelection() => Select(null);

        internal void ReadAgain() => Select((FakeMarker?)selected?.Handle);

        internal void Type(int index, string text)
        {
            values.Begin(group, index, selected);
            texts[index] = text;
        }

        internal void Focus(int index) => values.Begin(group, index, selected);

        internal EnteredResult Finish(EnteredEnd end) => values.End(end);

        internal void Leave() => values.End(EnteredEnd.Leave);

        internal void Undo()
        {
            Leave();
            mapEditor.Undo();
            values.Fill(selected);
        }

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
                _ => new[] { own },
                _ =>
                {
                    applied = texts[0];
                    return true;
                }
            );
            var values = new EnteredValues(new[] { group }, _ => { });
            values.Begin(
                group,
                0,
                new SceneObservation(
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
                )
            );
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
