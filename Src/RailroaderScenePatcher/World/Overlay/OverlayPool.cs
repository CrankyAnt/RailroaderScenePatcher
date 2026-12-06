// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay {
    internal interface IOverlayView { GameObject Root { get; } }

    // Reuses the views of one layer. Each frame: Begin, one Next per visible item in paint order, End.
    internal sealed class OverlayPool<T> where T : class, IOverlayView {
        // Spare views kept beyond the visible ones.
        const int Spare = 16;
        readonly Func<RectTransform, T> create;
        readonly RectTransform parent;
        readonly List<T> views = new List<T>();
        int used;

        internal OverlayPool(Func<RectTransform, T> create, RectTransform parent) { this.create = create; this.parent = parent; }

        internal void Begin() { used = 0; }
        internal T Next() {
            if (used == views.Count) views.Add(create(parent));
            var view = views[used++];
            if (!view.Root.activeSelf) view.Root.SetActive(true);
            return view;
        }
        internal void End() {
            for (var i = views.Count - 1; i >= used + Spare; i--) { UnityEngine.Object.Destroy(views[i].Root); views.RemoveAt(i); }
            for (var i = used; i < views.Count; i++) if (views[i].Root.activeSelf) views[i].Root.SetActive(false);
        }
    }
}
