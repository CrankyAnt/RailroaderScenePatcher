// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing {
    // The temporary geometry of the actual pad. Disposing restores its captured geometry and culling.
    public interface IPadBindingPreview : IDisposable {
        void Rebuild(TrackLocation location);
    }

    public sealed class PadBindingGesture {
        readonly Func<IPadBindingPreview> openPreview;
        IPadBindingPreview preview;
        TrackLocation pending, shown;
        int? rebuiltFrame;
        bool ended;

        public PadBindingGesture(TrackLocation start, Func<IPadBindingPreview> openPreview) {
            shown = start;
            this.openPreview = openPreview;
        }

        public void Move(TrackLocation location) => pending = location;

        public void PreviewFrame(int frame) {
            if (ended || pending == null || rebuiltFrame == frame || PadDistance.Same(shown, pending)) return;
            rebuiltFrame = frame;
            if (preview == null) preview = openPreview();
            preview.Rebuild(pending);
            shown = pending;
        }

        // Release can arrive before the last point has been previewed.
        public TrackLocation Complete() {
            Cancel();
            return pending;
        }

        public void Cancel() {
            if (ended) return;
            ended = true;
            preview?.Dispose();
        }
    }
}
