// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Game.Settings;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI.Builder;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // Builds the patcher's scroll views on the game's own scroll view.
    internal static class ScrollViews {
        // The wheel step this platform gets when no native scroll view shows the game's own step.
        internal static float PlatformWheelStep {
            get {
                var platform = Application.platform;
                var windows = platform == RuntimePlatform.WindowsPlayer || platform == RuntimePlatform.WindowsEditor;
                var mac = platform == RuntimePlatform.OSXPlayer || platform == RuntimePlatform.OSXEditor;
                return CommandBand.WheelStep(windows, mac);
            }
        }

        internal static RectTransform Add(UIPanelBuilder builder, Action<UIPanelBuilder> body) {
            var view = builder.VScrollView(body);
            view.Ensure<ScrollRectSettingsApplicator>();
            var scrollRect = view.GetComponent<ScrollRect>();
            if (scrollRect == null) return view;
            scrollRect.scrollSensitivity = PlatformWheelStep;
            view.Ensure<WheelFallback>();
            return view;
        }

        // Makes the whole viewport take pointer events, so a click between rows does not reach the world behind the window.
        internal static void BlockBackground(RectTransform viewport) {
            var image = viewport.GetComponent<Image>();
            if (image == null) {
                image = viewport.gameObject.AddComponent<Image>();
                image.color = Color.clear;
            }
            image.raycastTarget = true;
            image.canvasRenderer.cullTransparentMesh = false;
        }
    }

    // Scrolls a view by the wheel when the game's own scroll handling left the wheel unanswered while the pointer
    // is over the view.
    internal sealed class WheelFallback : MonoBehaviour {
        static readonly List<RaycastResult> hits = new List<RaycastResult>();

        ScrollRect view;
        // The content's offset at the end of the last frame.
        float last;
        bool reported;

        void Awake() {
            view = GetComponent<ScrollRect>();
            if (view != null && view.content != null) last = view.content.anchoredPosition.y;
        }

        void LateUpdate() {
            if (view == null || view.content == null || !view.vertical) return;
            var position = view.content.anchoredPosition.y;
            var wheel = Input.mouseScrollDelta.y;
            var unanswered = wheel != 0 && Mathf.Abs(position - last) < 0.01f;
            if (unanswered && UnderPointer(out var hit)) position = Scroll(position, wheel, hit);
            last = position;
        }

        // Returns the content's offset after the step.
        float Scroll(float position, float wheel, GameObject hit) {
            var content = view.content;
            var viewport = view.viewport != null ? view.viewport : (RectTransform)view.transform;
            var contentHeight = LayoutUtility.GetPreferredHeight(content);
            var target = CommandBand.WheelOffset(position, wheel, view.scrollSensitivity, contentHeight, viewport.rect.height);
            if (Mathf.Abs(target - position) <= 0.01f) return position;
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, target);
            view.velocity = Vector2.zero;
            if (!reported) Report(hit);
            return target;
        }

        // Logs once per view what took the wheel event, to tell why the game's own handling did not scroll.
        void Report(GameObject hit) {
            reported = true;
            var handler = hit == null ? null : ExecuteEvents.GetEventHandler<IScrollHandler>(hit);
            PatcherLog.Debug(() => {
                var handlerPath = handler == null ? "no handler" : Path(handler);
                var targetPath = hit == null ? "nothing" : Path(hit);
                return $"Scroll fallback applied; event handler: {handlerPath}; pointer target: {targetPath}.";
            });
        }

        // True when the topmost UI element under the pointer belongs to this view.
        bool UnderPointer(out GameObject hit) {
            hit = null;
            var events = EventSystem.current;
            if (events == null) return false;
            hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, hits);
            if (hits.Count == 0) return false;
            hit = hits[0].gameObject;
            return hit != null && hit.transform.IsChildOf(transform);
        }

        // The names of the object and up to five of its parents.
        static string Path(GameObject item) {
            var names = new List<string>();
            for (var at = item.transform; at != null && names.Count < 6; at = at.parent) {
                names.Insert(0, at.name);
            }
            return string.Join("/", names);
        }
    }
}
