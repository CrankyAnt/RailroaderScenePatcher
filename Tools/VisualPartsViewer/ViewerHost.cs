// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Game.MapEditor;
using UI.Windows;
using UnityEngine;

namespace VisualPartsViewer {
    public sealed class ViewerHost : MonoBehaviour {
        MapEditor editor;
        ViewerWindow window;

        void Update() {
            var controller = MapEditorController.Shared;
            var current = controller != null && controller.isActiveAndEnabled ? controller.MapEditor : null;
            if (window != null && (!ReferenceEquals(editor, current) || !window.IsShown)) Close();
            if (current == null || !Input.GetKeyDown(KeyCode.F7)) return;
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;

            if (window != null) {
                Close();
                return;
            }

            var manager = WindowManager.Shared;
            if (manager == null) return;
            // CreateWindowWithComponent persists the window layout. Use the same prefab without persistence.
            var native = Instantiate(manager.windowPrefab, manager.transform, false);
            window = native.gameObject.AddComponent<ViewerWindow>();
            window.BuilderAssets = manager.builderAssets;
            var config = window.Config;
            native.SetLayoutConfig(config);
            native.SetContentSize(config.DefaultSize);
            native.SetPosition(config.DefaultPosition);
            editor = current;
            window.Show();
        }

        internal void Close() {
            if (window != null) {
                window.Close();
                // CloseWindow animates at the end of the frame. Disable this instance now.
                window.gameObject.SetActive(false);
                Destroy(window.gameObject);
            }
            window = null;
            editor = null;
        }

        void OnDisable() => Close();
    }
}
