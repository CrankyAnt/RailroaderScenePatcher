// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;
using System;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Tells when the window has to be built again. Every frame it reads everything the window shows into one text;
    // the window is refreshed only when that text differs from the previous frame's.
    internal sealed class WindowSnapshot {
        const float OutstandingSeconds = 1f;

        readonly PatcherBehaviour host;
        readonly StringBuilder text = new StringBuilder();
        string last;
        // The list of what is still to save is read again when the session changes, and else once a second.
        object outstandingOwner;
        string outstandingKey;
        string outstandingText;
        float outstandingUntil;

        internal WindowSnapshot(PatcherBehaviour host) {
            this.host = host;
        }

        // The next frame counts as changed.
        internal void Forget() => last = null;

        // True when the window shows something else than at the previous call.
        internal bool Changed() {
            var current = Read();
            if (current == last) return false;
            last = current;
            return true;
        }

        // The parts keep one order: the terrain part writes feedback, which an earlier part has already read.
        string Read() {
            var saveState = SaveState();
            text.Clear();
            AddGuidedTask();
            AddWindowState();
            AddStatus();
            AddChoice();
            AddPlacementTools();
            Add(saveState);
            Add(host.Editor.ReloadRequirement);
            Add(MapEditorReload.Error);
            Add(host.InspectedTerrain.Snapshot());
            AddPanels();
            AddFileState();
            Add(host.Requests.Busy);
            return text.ToString();
        }

        void Add(object part) {
            text.Append(part);
            text.Append('|');
        }

        void AddGuidedTask() {
            var guided = host.Guided;
            Add(guided.Enabled);
            Add(guided.Step);
            Add(guided.Kind);
            Add(guided.Message);
            Add(guided.Recovery);
        }

        void AddWindowState() {
            var inspector = host.Inspector;
            Add(inspector.ActiveTab);
            Add(host.Window.Presentation?.Help.Region);
            Add(inspector.Choice.ShowsDetails);
            Add(inspector.PlacementTab.Gizmo.Tool);
            Add(host.Requests.Place);
        }

        void AddStatus() {
            var inventory = host.Scan.Inventory;
            Add(host.Reports.Status);
            Add(host.World.LocationSigns?.Status);
            Add(inventory?.IsStale);
            Add(inventory?.StaleReason);
            Add(host.Definitions.Stale);
            Add(host.Editor.EditingStatus);
            Add(host.Feedback.Place);
            Add(host.Feedback.Result);
            Add(host.Definitions.SessionDetails);
            foreach (var diagnostic in host.Reports.Diagnostics) {
                text.Append(diagnostic);
                text.Append('\n');
            }
            text.Append('|');
            Add(host.Choice.Problem);
            Add(host.Input.Blocker?.WorldInputProblem);
        }

        void AddChoice() {
            var pending = host.Input.Selection?.Pending;
            Add(pending?.Purpose);
            Add(pending?.Source?.Label);
            Add(pending?.Problem);
            Add(pending?.Candidate?.Label);
            if (pending != null) {
                foreach (var offer in pending.Offers) {
                    text.Append(offer.Label);
                    text.Append('\n');
                }
            }
            text.Append('|');
            Add(host.Input.Selection?.Confirmed?.Identity);
        }

        void AddPlacementTools() {
            Add(host.Snapping.Prepared?.Identity);
            Add(host.Snapping.Choosing);
            Add(host.PlacementGizmo.Controller?.State);
            Add(host.PadBinding.Shown);
        }

        void AddPanels() {
            Add(host.CrossingConnections.ActiveCircuit);
            Add(host.CrossingConnections.PreviewSnapshot);
            Add(host.Recovery.Snapshot());
        }

        void AddFileState() {
            var session = host.Editor.Attachment?.Session;
            Add(session?.VersionRecovery.VersionState);
            Add(session?.VersionRecovery.VersionMessage);
            Add(session?.VersionRecovery.ObservedVersion);
            Add(host.FilePanel.ImportSnapshot());
            Add(session?.ModificationCount);
            Add(session?.Cleanup.HasPendingEmptyFileCleanup);
            Add(session?.Cleanup.CanOfferEmptyFileCleanup);
        }

        // What is still to save and how the last save ended; a failed read shows as its reason.
        string SaveState() {
            var attachment = host.Editor.Attachment;
            if (attachment == null) return "";
            try {
                var session = attachment.Session;
                var outstanding = Outstanding(attachment);
                var save = session.Saving.LastSave;
                var completed = save == null ? "" : String.Join(", ", save.Completed);
                var unsaved = save == null ? "" : String.Join(", ", save.Outstanding);
                var saved = $"{save?.Error}|{completed}|{unsaved}";
                return $"{outstanding}|{saved}|{session.IncompleteOperation}|{attachment.Fault.Text}";
            } catch (Exception e) {
                return PatcherLog.Reason(e, useBaseException: true);
            }
        }

        string Outstanding(MapEditorAttachment attachment) {
            var session = attachment.Session;
            var save = RuntimeHelpers.GetHashCode(session.Saving.LastSave);
            var key = $"{attachment.ChangeKey}|{save}|{session.IncompleteOperation}|{session.Blocked}";
            var current = ReferenceEquals(outstandingOwner, attachment) && key == outstandingKey;
            if (current && Time.unscaledTime < outstandingUntil) return outstandingText;
            outstandingText = String.Join(", ", session.Saving.Outstanding(attachment.NativeDirty));
            outstandingOwner = attachment;
            outstandingKey = key;
            outstandingUntil = Time.unscaledTime + OutstandingSeconds;
            return outstandingText;
        }
    }
}
