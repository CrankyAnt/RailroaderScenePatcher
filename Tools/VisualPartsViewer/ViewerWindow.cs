// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TMPro;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;

namespace VisualPartsViewer {
    public sealed class ViewerWindow : BuilderWindowBase {
        const string PathPrompt = "Enter the full hierarchy path, starting at the scene root.";
        readonly HashSet<Renderer> hidden = new HashSet<Renderer>();
        RendererGroup[] groups = Array.Empty<RendererGroup>();
        Transform target;
        string path = "";
        string status = PathPrompt;
        bool inspectRequested;

        public override string Identifier => "crankyant/visual-parts-viewer";
        public override WindowConfig Config => WindowConfig.Resizable(
            new Vector2Int(700, 500), new Vector2Int(420, 260), Window.Position.UpperLeft);
        protected override string Title { get; set; } = "Visual Parts Viewer (Ctrl+F7)";
        internal bool IsShown => Window.IsShown;

        protected override void OnWindowAwake() {
            Window.DelegateRequestClose = Close;
            Window.OnShownWillChange += shown => {
                if (!shown) ClearTarget();
            };
        }

        internal void Close() {
            ClearTarget();
            Window.CloseWindow();
        }

        protected override void OnWindowDisable() => ClearTarget();

        void Update() {
            if (!IsShown) return;
            if (inspectRequested) {
                inspectRequested = false;
                Inspect();
                RebuildPanel();
            } else if (!ReferenceEquals(target, null) && target == null) {
                ClearTarget();
                status = "The inspected object was removed. Inspect the path again.";
                RebuildPanel();
            }
        }

        void ClearTarget() {
            RestoreAll();
            target = null;
            groups = Array.Empty<RendererGroup>();
        }

        void Inspect() {
            ClearTarget();
            var matches = RendererInventory.Find(path.Trim());
            if (matches.Length != 1) {
                status = matches.Length > 1 ? $"This path matches {matches.Length} objects."
                    : RendererInventory.NamesScene(path.Trim()) ? "This is a scene name. Add the object's path after it, separated by a slash (/)."
                    : "No object matches this path.";
                return;
            }

            target = matches[0];
            groups = RendererInventory.Read(target).ToArray();
            var descendants = groups.Where(group => !group.ConstructionTarget).Sum(group => group.Renderers.Length);
            var linked = groups.Where(group => group.ConstructionTarget).Sum(group => group.Renderers.Length);
            status = $"Hierarchy renderers: {descendants}   Linked construction renderers outside hierarchy: {linked}";
        }

        void Hide(Renderer renderer) {
            if (renderer == null || renderer.forceRenderingOff) return;
            renderer.forceRenderingOff = true;
            hidden.Add(renderer);
        }

        void Restore(Renderer renderer) {
            if (hidden.Remove(renderer) && renderer != null) renderer.forceRenderingOff = false;
        }

        void RestoreAll() {
            foreach (var renderer in hidden) {
                if (renderer != null) renderer.forceRenderingOff = false;
            }
            hidden.Clear();
        }

        protected override void BuildContent(UIPanelBuilder builder) {
            builder.HStack(row => {
                var field = row.AddInputField(path, value => path = value, "Hierarchy path");
                var input = field.GetComponent<TMP_InputField>();
                // The field otherwise takes only the width of its text, a few pixels while it is empty.
                var layout = field.GetComponent<LayoutElement>();
                if (layout == null) layout = field.gameObject.AddComponent<LayoutElement>();
                layout.minWidth = 240f; layout.flexibleWidth = 1f;
                row.AddButtonCompact("Inspect", () => {
                    path = input.text;
                    inspectRequested = true;
                });
            });
            builder.AddLabel(status);
            builder.VScrollView(list => {
                foreach (var group in groups) DrawGroup(list, group);
            });
            builder.HStack(row => {
                row.AddButtonCompact("Restore all", RestoreAll);
                row.AddButtonCompact("Close", Close);
            });
        }

        void DrawGroup(UIPanelBuilder list, RendererGroup group) {
            list.AddLabel(group.ConstructionTarget ? "Linked construction target: " + group.Path : group.Path);
            list.HStack(row => {
                row.AddButtonCompact("Hide group", () => {
                    foreach (var renderer in group.Renderers) Hide(renderer);
                });
                row.AddButtonCompact("Restore group", () => {
                    foreach (var renderer in group.Renderers) Restore(renderer);
                });
            });
            for (var i = 0; i < group.Renderers.Length; i++) DrawRenderer(list, group.Renderers[i], i + 1);
        }

        void DrawRenderer(UIPanelBuilder list, Renderer renderer, int number) {
            list.HStack(row => {
                row.VStack(column => {
                    column.AddLabel(() => Describe(renderer, number), UIPanelBuilder.Frequency.Periodic);
                    column.AddLabel(() => DescribeBounds(renderer), UIPanelBuilder.Frequency.Periodic);
                });
                row.AddButtonCompact(() => hidden.Contains(renderer) ? "Restore" : "Hide", () => {
                    if (hidden.Contains(renderer)) Restore(renderer);
                    else Hide(renderer);
                }).Width(80);
            });
        }

        string Describe(Renderer renderer, int number) {
            if (renderer == null) return $"{number}. Renderer removed";
            var state = hidden.Contains(renderer) ? "Hidden by viewer" : NativeState(renderer);
            return $"{number}. {renderer.GetType().Name} | Mesh: {RendererInventory.MeshNames(renderer)} | {state}";
        }

        // Map coordinates, as the Map Editor and Scene Patcher show them: Unity world bounds move with the floating origin,
        // so the center of a renderer that moves with it is shifted back by the current origin offset.
        static string DescribeBounds(Renderer renderer) {
            if (renderer == null) return "";
            var bounds = renderer.bounds;
            var center = MovesWithOrigin(renderer.transform) ? WorldTransformer.WorldToGame(bounds.center) : bounds.center;
            return $"Map bounds (m): center {center.ToString("F1")}, size {bounds.size.ToString("F1")}";
        }

        static bool MovesWithOrigin(Transform transform) {
            var targets = WorldTransformerTargetList.Targets;
            if (targets == null || targets.Count == 0) return true;
            for (var t = transform; t != null; t = t.parent) if (targets.Contains(t)) return true;
            return false;
        }

        static string NativeState(Renderer renderer) {
            if (!renderer.gameObject.activeInHierarchy) return "Inactive object";
            if (!renderer.enabled) return "Disabled renderer";
            return renderer.forceRenderingOff ? "Rendering suppressed" : "Available to render";
        }
    }
}
