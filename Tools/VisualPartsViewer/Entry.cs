// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using UnityEngine;

namespace VisualPartsViewer {
    public sealed class Entry : IModEntryPoint, IWorldLifecycle {
        ViewerHost viewer;

        public void OnModLoad(IModContext context) {
            var host = new GameObject("Visual Parts Viewer");
            Object.DontDestroyOnLoad(host);
            viewer = host.AddComponent<ViewerHost>();
        }

        public void OnWorldLoad() => viewer?.Close();
        public void OnWorldUnload() => viewer?.Close();

        public void OnModUnload() {
            if (viewer == null) return;
            viewer.Close();
            Object.Destroy(viewer.gameObject);
            viewer = null;
        }
    }
}
