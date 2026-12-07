// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Keeps the choice list beside the object it opened at: the offered object nearest the pick. The list keeps the
    // offset the pick had from that object while the camera turns or pans.
    internal sealed class ChoiceListPlacement {
        // What the list is held by.
        sealed class Hold {
            internal SelectionCandidate Choice;
            // An object is held by its marker, a track by one of its points.
            internal bool ByMarker;
            internal int Point;
            internal Vector2 Offset;
        }

        // The rows the list shows, each with the part of the screen that takes its clicks in Label.
        readonly List<MarkingShape> rows = new List<MarkingShape>();
        OverlayChoiceList list;
        OverlayCanvas listOn;
        Vector2 pick;
        Hold hold;

        internal Rect Bounds => rows.Count == 0 || list == null ? default : list.Bounds;

        // The list opens at the pick; the next Show finds the object that holds it.
        internal void PlaceAt(Vector2 pointer) {
            pick = pointer;
            hold = null;
            Reset();
        }

        internal MarkingShape RowAt(Vector2 pointer) => rows.FirstOrDefault(row => row.Label.Contains(pointer));
        // The border and scroll bar of the list, which take the pointer without choosing a row.
        internal bool IsChromeAt(Vector2 pointer) => Bounds.Contains(pointer) && RowAt(pointer) == null;
        internal void PressChrome(Vector2 pointer) => list?.Press(pointer);
        internal void Scroll(float wheel) => list?.Scroll(wheel);

        internal void Reset() {
            rows.Clear();
            list?.Reset();
        }

        // Paints the list for the offered rows inside the zones that native UI leaves free. While the object that holds
        // the list is out of view, the list stays open but unseen.
        internal void Show(MarkingShape[] offered, List<Rect> zones, OverlayCanvas canvas, PassView view, Vector2 pointer, bool hovering) {
            if (offered.Length == 0 || zones.Count == 0) {
                Reset();
            } else if (TryAnchor(offered, view, out var anchor)) {
                Paint(offered, zones, canvas, anchor, pointer, hovering);
            } else {
                rows.Clear();
                list?.Hide();
            }
        }

        // Where the list belongs in this frame. False while its object is out of view.
        bool TryAnchor(MarkingShape[] offered, PassView view, out Vector2 anchor) {
            anchor = pick;
            if (hold == null) hold = NearestToPick(offered, view);
            // Nothing offered was in view at the pick, so the list waits at the pick.
            if (hold == null) return true;
            var held = Array.Find(offered, row => ReferenceEquals(row.Candidate.Choice, hold.Choice));
            if (held == null) return false;
            if (hold.ByMarker && held.HasMarker) {
                anchor = held.Marker.center + hold.Offset;
                return true;
            }
            // A group that closed over the object hides its marker; the object's position stands in.
            var point = hold.ByMarker ? held.Candidate.Points.Length / 2 : hold.Point;
            if (!TryScreenPoint(held.Candidate, point, view, out var now)) return false;
            if (now.x < 0 || now.x > Screen.width || now.y < 0 || now.y > Screen.height) return false;
            anchor = now + hold.Offset;
            return true;
        }

        Hold NearestToPick(MarkingShape[] offered, PassView view) {
            Hold nearest = null;
            var nearestDistance = Single.PositiveInfinity;
            void Consider(MarkingShape row, bool byMarker, int point, Vector2 at) {
                var distance = (at - pick).sqrMagnitude;
                if (!(distance < nearestDistance)) return;
                nearestDistance = distance;
                nearest = new Hold { Choice = row.Candidate.Choice, ByMarker = byMarker, Point = point, Offset = pick - at };
            }
            foreach (var row in offered) {
                var candidate = row.Candidate;
                if (candidate.Observation != null && row.HasMarker) {
                    Consider(row, true, candidate.Points.Length - 1, row.Marker.center);
                    continue;
                }
                for (var i = 0; i < candidate.Points.Length; i++) {
                    if (TryScreenPoint(candidate, i, view, out var at)) Consider(row, false, i, at);
                }
            }
            return nearest;
        }

        static bool TryScreenPoint(SpatialCandidate candidate, int index, PassView view, out Vector2 at) {
            var projected = view.ScreenAtMap(candidate.Points[index]);
            at = projected;
            return view.InFront(projected);
        }

        void Paint(MarkingShape[] offered, List<Rect> zones, OverlayCanvas canvas, Vector2 anchor, Vector2 pointer, bool hovering) {
            if (!ReferenceEquals(listOn, canvas)) {
                listOn = canvas;
                list = new OverlayChoiceList(canvas, canvas.Layer(OverlayLayerId.ChoiceList));
            }
            rows.Clear();
            var texts = Array.ConvertAll(offered, row => row.Text);
            var stripes = Array.ConvertAll(offered, row => row.Color);
            if (!list.Draw(anchor, texts, stripes, zones, LabelPlacement.MaximumWidth, pointer, hovering)) return;
            for (var i = 0; i < offered.Length; i++) {
                var clickable = list.RowRect(i);
                if (clickable.height <= 0) continue;
                offered[i].Label = clickable;
                rows.Add(offered[i]);
            }
        }
    }
}
