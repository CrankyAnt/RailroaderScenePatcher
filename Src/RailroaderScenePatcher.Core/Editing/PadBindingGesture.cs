// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing;

public interface IPadBindingPreview : IDisposable {
    void Rebuild(TrackLocation location);
}

public sealed class PadBindingGesture {
    readonly Func<IPadBindingPreview> openPreview;
    IPadBindingPreview? preview;
    TrackLocation? pending;
    TrackLocation shown;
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

    /// <summary>Ends the gesture and returns the last point it moved to, even when the release arrived before that point was previewed; null when it never moved.</summary>
    public TrackLocation? Complete() {
        Cancel();
        return pending;
    }

    public void Cancel() {
        if (ended) return;
        ended = true;
        preview?.Dispose();
    }
}
