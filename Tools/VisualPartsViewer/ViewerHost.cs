// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Game.MapEditor;
using UI.Windows;
using UnityEngine;

namespace VisualPartsViewer;

public sealed class ViewerHost : MonoBehaviour
{
    MapEditor? editor;
    ViewerWindow? window;

    void Update()
    {
        var controller = MapEditorController.Shared;
        var current = controller != null && controller.isActiveAndEnabled ? controller.MapEditor : null;
        var open = window;
        if (open != null && (!ReferenceEquals(editor, current) || !open.IsShown))
            Close();
        if (current == null || !Input.GetKeyDown(KeyCode.F7))
            return;
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
            return;

        var shown = window;
        if (shown != null)
        {
            Close();
            return;
        }

        var manager = WindowManager.Shared;
        if (manager == null)
            return;
        var native = Instantiate(manager.windowPrefab, manager.transform, false);
        var created = native.gameObject.AddComponent<ViewerWindow>();
        window = created;
        created.BuilderAssets = manager.builderAssets;
        var config = created.Config;
        native.SetLayoutConfig(config);
        native.SetContentSize(config.DefaultSize);
        native.SetPosition(config.DefaultPosition);
        editor = current;
        created.Show();
    }

    internal void Close()
    {
        var open = window;
        if (open != null)
        {
            open.Close();
            open.gameObject.SetActive(false);
            Destroy(open.gameObject);
        }
        window = null;
        editor = null;
    }

    void OnDisable() => Close();
}
