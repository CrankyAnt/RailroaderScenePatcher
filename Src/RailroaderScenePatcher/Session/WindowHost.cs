// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.UI.Window;

namespace RailroaderScenePatcher.Session {
    // The Scene Patcher window of one Map Editor: builds it once world selection works, connects what the window
    // draws and asks for, and disposes it when the Map Editor goes away.
    internal sealed class WindowHost {
        const int DetailsHeight = 120;
        const int HelpHeight = 80;
        const float ContentSpacing = 4f;

        readonly PatcherBehaviour host;
        // A window that couldn't be built is not tried again for the same Map Editor.
        bool buildFailed;

        internal WindowHost(PatcherBehaviour host) {
            this.host = host;
        }

        // Null until the window is built.
        internal NativePresentation Presentation { get; private set; }
        internal bool Open => Presentation != null && Presentation.IsOpen;

        // Why the window's controls are locked as a whole; null when they aren't.
        internal string LockReason => host.FilePanel.LockReason ?? (host.Duplicate.Open ? DuplicateState.LockReason : null);

        internal void RequestRefresh() => Presentation?.RequestRefresh();

        internal void ResetLayout() {
            host.Outliner.ResetWidth();
            Presentation?.ResetLayout();
        }

        internal void Dispose() {
            Presentation?.Dispose();
            Presentation = null;
        }

        internal void AllowBuild() => buildFailed = false;

        // Builds the window when it doesn't exist yet and world selection is available.
        internal void Present() {
            var blocker = host.Input.Blocker;
            if (blocker == null || Presentation != null || buildFailed) return;
            blocker.Renew();
            if (blocker.RenewProblem != null) {
                var problem = "The patcher couldn't set up world selection after the Map Editor reloaded";
                host.Reports.Report("inspection-input-renew", $"{problem}: {blocker.RenewProblem}. {PatcherLog.ReportToAuthor}");
            }
            if (!CommandBand.BuildsPresentation(Presentation != null, blocker.Available, buildFailed)) return;
            try {
                Build();
            } catch (Exception e) {
                Presentation = null;
                buildFailed = true;
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                var problem = $"The Scene Patcher window couldn't open: {reason}.";
                var report = $"{problem} {WindowGuidance.ReloadMapEditor} {PatcherLog.ReportToAuthor}";
                host.Reports.Report("inspection-presentation", report);
                PatcherLog.Debug(() => PatcherLog.ExceptionDetail + e);
            }
        }

        void Build() {
            var inspector = host.Inspector;
            Presentation = new NativePresentation(inspector.DrawWindow, Closed);
            Presentation.PartialRefresh = inspector.TryPartialRefresh;
            Presentation.TitleBar.ResetRequested = ResetLayout;
            Presentation.Busy.CancelRequested = () => host.Edits.CancelRequest("you cancelled before the edit ran");
            Presentation.Rail.Switched = host.CompactRail.LogSwitch;
            Presentation.AutoOpenReady = SessionReady;
            Presentation.Logged = line => PatcherLog.Debug(line);
            Presentation.Details.Draw = builder => Presentation.Scroll(builder, DetailsHeight, content => {
                content.ConfigureLayout(ContentSpacing);
                inspector.SessionDetails.Draw(content);
            }, false);
            Presentation.Help.Draw = (builder, region) => Presentation.Scroll(builder, HelpHeight, content => {
                content.ConfigureLayout(ContentSpacing);
                HelpCatalog.Draw(content, region, host.Ui, ResetLayout);
            }, false);
            if (Presentation.TitleBar.IconProblem != null) {
                var what = "Scene Patcher title bar icon setup failed for Reset layout or Session details";
                PatcherLog.Debug($"{what}: {Presentation.TitleBar.IconProblem}");
            }
            if (Presentation.TitleBar.HelpProblem != null) {
                PatcherLog.Debug($"Scene Patcher title bar help button setup failed: {Presentation.TitleBar.HelpProblem}");
            }
            if (host.Editor.Attachment != null) Presentation.SetFileLock(host.FilePanel.LockReason);
        }

        // The player closed the window: everything that waits for a choice or an action in it ends.
        void Closed() {
            host.InventoryRefresh.CancelStepped();
            host.Guided.Cancel();
            host.PlacementGizmo.Cancel();
            host.Choice.Cancel(windowClosed: true);
            host.Edits.CancelRequest("the panel was closed before the request ran");
        }

        // An unreadable game state doesn't keep the window from opening by itself.
        static bool SessionReady() {
            try {
                var state = Game.State.StateManager.Shared;
                return state == null || state.IsSessionReady;
            } catch {
                return true;
            }
        }

        internal void ShowEntryStatus(bool open) {
            var status = CommandBand.EntryStatus(open, host.Editor.ReloadRequirement);
            Presentation?.Entry.SetStatus(status.Caption, status.Reason);
        }
    }
}
