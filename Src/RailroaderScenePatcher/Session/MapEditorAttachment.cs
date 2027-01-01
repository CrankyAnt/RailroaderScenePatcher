// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Core;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session;

internal delegate Outcome? SessionEdit(PatchEditingSession session, InspectedTarget inspection);

internal delegate Outcome SelectionEdit(
    PatchEditingSession session,
    IReadOnlyList<(SceneObservation Entry, InspectedTarget Inspected)> objects
);

internal sealed class NativeHistory : INativeHistory, INativeHistoryActions
{
    readonly UndoManager manager;

    internal NativeHistory(UndoManager manager)
    {
        this.manager = manager ?? throw new MissingMemberException("Native undo history members unavailable");
        MapEditorAccess.RequireUndoStacks(manager);
        foreach (var group in UndoGroups.Concat(RedoGroups))
            GroupActions(group);
    }

    public IReadOnlyList<object> UndoGroups => MapEditorAccess.OldestUndoGroups(manager);
    public IReadOnlyList<object> RedoGroups => MapEditorAccess.OldestRedoGroups(manager);

    public IReadOnlyList<Action> GroupActions(object group) => MapEditorAccess.UndoGroupActions(group);

    public void Register(Action inverse, string name)
    {
        manager.RegisterUndo(inverse, name);
    }

    public void Group(string name, Action edit) => MapEditorAccess.UndoGroup(manager, name, edit);
}

internal sealed class MapEditorAttachment : IDisposable, IMapEditorEvents
{
    internal readonly MapEditor MapEditor;
    internal readonly UndoManager Manager;
    internal readonly PatchEditingSession Session;
    internal readonly string PatchPath;
    internal readonly ModFeatureCatalogue? ModFeatures;
    internal readonly string? SettingsProblem;
    internal readonly FeatureView? FeatureView;
    internal readonly EditingFault Fault = new EditingFault();
    readonly PendingExit pendingExit = new PendingExit();
    Action? dismissExit;
    internal Action LandEntered = () => { };
    internal Func<Action, bool> LandEnteredBefore = _ => true;
    internal Action VersionChanged = () => { };
    internal Action<SaveCheck> SaveRefused = _ => { };
    internal Action SaveAllowed = () => { };
    internal string FileLabel => "[" + Session.ScenePatchFileKey + "] scene patch file";

    internal string Outstanding()
    {
        var list = Session.Outstanding(NativeDirty);
        return list.Count == 0 ? "none" : SaveItem.Names(list);
    }

    readonly Action handler;
    readonly NativeDirtyTracker nativeDirty;
    readonly NativeHistory history;
    int ChangeCount => Manager.ChangeCount;

    internal MapEditorAttachment(PatchEngine engine, MapEditor mapEditor)
    {
        MapEditor = mapEditor ?? throw new ArgumentNullException(nameof(mapEditor));
        Manager = mapEditor.UndoManager ?? throw new MissingMemberException("Native undo manager unavailable");
        MapEditorAccess.RequireMapEditorDirtyFields();
        var cleanCount = MapEditorAccess.CleanChangeCount(MapEditor);
        var upgraded = MapEditorAccess.UpgradedOnLoad(MapEditor);
        var storage = ModScenePatchFiles.ActiveStorage();
        PatchPath = storage.PatchPath;
        history = new NativeHistory(Manager);
        Session = new PatchEditingSession(
            engine,
            history,
            storage,
            ModScenePatchFiles.PatcherId,
            ModScenePatchFiles.EditedModId()
        );
        var pack = ModScenePatchFiles.EditedPack();
        (ModFeatures, SettingsProblem) = PackSettings.Of(pack);
        if (SettingsProblem != null)
            PatcherLog.Warning("Couldn't read the settings of the edited mod: " + SettingsProblem);
        if (ModFeatures != null)
            FeatureView = new FeatureView(
                ModFeatures,
                DividedMap.Read(ModFeatures, file => PackSettings.TextOf(pack, file))
            );
        nativeDirty = new NativeDirtyTracker(history, ChangeCount, ChangeCount != cleanCount, cleanCount);
        Session.OutstandingMayHaveChanged = RefreshChrome;
        handler = () =>
        {
            try
            {
                Session.HistoryChanged();
                var ignored = NativeDirty;
            }
            catch (Exception e)
            {
                Fault.Fail(EditingFailure.HistoryTracking, PatcherLog.Cause(e, useBaseException: true));
            }
        };
        Manager.DidChange += handler;
    }

    internal string ChangeKey =>
        MapEditorAccess.UpgradedOnLoad(MapEditor)
        + "|"
        + Manager.ChangeCount
        + "|"
        + MapEditorAccess.CleanChangeCount(MapEditor);
    internal bool NativeDirty
    {
        get
        {
            var initialPending = nativeDirty.InitialDirtyPending;
            var dirty = nativeDirty.Observe(ChangeCount, MapEditorAccess.UpgradedOnLoad(MapEditor));
            if (initialPending && !nativeDirty.InitialDirtyPending)
                Session.AlignNativeCleanHistory();
            return dirty;
        }
    }

    internal void RefreshChrome()
    {
        try
        {
            var controller = MapEditorController.Shared;
            var window = controller == null ? null : MapEditorAccess.WindowOf(controller);
            if (window != null)
                window.RefreshChrome();
        }
        catch (Exception e)
        {
            Fault.Fail(EditingFailure.ChromeRefresh, PatcherLog.Cause(e, useBaseException: true));
        }
    }

    bool IMapEditorEvents.AllowSaveClick(Action click)
    {
        if (!LandEnteredBefore(click))
            return false;
        SaveCheck check;
        var unexpected = false;
        try
        {
            check = Session.CheckBeforeSave();
        }
        catch (Exception e)
        {
            unexpected = true;
            check = SaveCheck.Refuse(
                "The patcher couldn't check the scene patch file before saving: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            PatcherLog.Error(
                "Save refused for " + FileLabel + ": " + check.Reason.TrimEnd('.') + ".",
                ReportTo.PatcherAuthor,
                e
            );
        }
        if (check.Allowed)
        {
            SaveAllowed();
            return true;
        }
        try
        {
            if (!unexpected)
                PatcherLog.Warning("Save refused for " + FileLabel + ": " + check.Reason);
            SaveRefused(check);
        }
        finally
        {
            VersionChanged();
            RefreshChrome();
        }
        return false;
    }

    void IMapEditorEvents.BeforeSave()
    {
        LandEntered();
        try
        {
            var ignored = NativeDirty;
            Session.BeginSave();
        }
        finally
        {
            VersionChanged();
        }
    }

    void IMapEditorEvents.AfterSave()
    {
        Session.CompleteNativeSave();
        nativeDirty.Saved(ChangeCount);
        PatcherLog.Debug(() =>
            "Save completed for "
            + FileLabel
            + ": "
            + SaveItem.Names(Session.LastSave?.Completed ?? Array.Empty<SaveItem>())
            + "; still to save: "
            + Outstanding()
        );
    }

    Exception IMapEditorEvents.SaveFailed(Exception error)
    {
        try
        {
            var failure = WithoutPaths(Session.FailSave(error));
            var line =
                "The Map Editor couldn't complete the save for ["
                + Session.ScenePatchFileKey
                + "]. "
                + Session.LastSave?.WriteStatus;
            if (Session.LastSave?.Correctable == true)
                PatcherLog.Warning(line, error);
            else
                PatcherLog.Error(line, ReportTo.PatcherAuthor, error);
            return failure;
        }
        catch
        {
            return WithoutPaths(PatcherLog.Reason(error, useBaseException: true));
        }
    }

    static IOException WithoutPaths(string message) => new(PatcherLog.WithoutAbsolutePaths(message));

    bool IMapEditorEvents.IsDirty()
    {
        try
        {
            return Session.IsDirty(NativeDirty);
        }
        catch (Exception e)
        {
            Fault.Fail(EditingFailure.OutstandingUnknown, PatcherLog.Cause(e, useBaseException: true), FileLabel);
            return true;
        }
    }

    bool IMapEditorEvents.BeforeHistory(bool undo)
    {
        if (!LandEnteredBefore(undo ? Manager.Undo : Manager.Redo) || RefusesHistoryStep(undo))
            return false;
        nativeDirty.BeginHistoryExecution();
        Session.BeginHistoryExecution();
        return true;
    }

    bool RefusesHistoryStep(bool undo)
    {
        try
        {
            var groups = undo ? history.UndoGroups : history.RedoGroups;
            return groups.Count != 0
                && Session.RefuseHistoryStep(history.GroupActions(groups[groups.Count - 1])) != null;
        }
        catch (Exception e)
        {
            Fault.Fail(EditingFailure.HistoryCheck, PatcherLog.Cause(e, useBaseException: true), FileLabel);
            return false;
        }
    }

    void IMapEditorEvents.AfterHistory(Exception? error)
    {
        try
        {
            Session.EndHistoryExecution(error);
        }
        finally
        {
            nativeDirty.EndHistoryExecution();
        }
        RefreshChrome();
        if (error != null)
            Fault.Fail(EditingFailure.HistoryError, PatcherLog.Cause(error, useBaseException: true), FileLabel);
        try
        {
            PatcherLog.Debug(() =>
                "Map Editor Undo or Redo step for "
                + FileLabel
                + (error == null ? "" : " with error " + PatcherLog.Reason(error, useBaseException: true))
                + "; still to save: "
                + Outstanding()
                + (Session.IncompleteOperation == null ? "" : "; incomplete: " + Session.IncompleteOperation)
            );
        }
        catch (Exception e)
        {
            Fault.Fail(EditingFailure.HistoryCheck, PatcherLog.Cause(e, useBaseException: true));
        }
    }

    void IMapEditorEvents.ObjectRenamed(string from, string to) => Session.FollowRename(from, to);

    bool IMapEditorEvents.AllowLeave(Action leave) => AllowLeave(leave);

    bool AllowLeave(Action leave)
    {
        if (pendingExit.Open || !LandEnteredBefore(LeaveNow))
            return false;
        try
        {
            Session.CheckFileVersion();
            var exit = Session.CheckExit(NativeDirty);
            if (!exit.Confirms)
                return true;
            var question = pendingExit.Ask(leave);
            dismissExit = MapEditorAccess.AskToExit(exit.Prompt, choice => AnswerExit(question, choice));
            return false;
        }
        catch (Exception e)
        {
            WithdrawExit();
            Fault.Fail(EditingFailure.ExitCancelled, PatcherLog.Cause(e, useBaseException: true));
            return false;
        }

        void LeaveNow()
        {
            if (AllowLeave(leave))
                leave();
        }
    }

    void AnswerExit(int question, bool exit)
    {
        dismissExit = null;
        try
        {
            pendingExit.Answer(question, exit);
        }
        catch (Exception e)
        {
            PatcherLog.Error("The game couldn't leave the Map Editor.", ReportTo.PatcherAuthor, e);
        }
    }

    void WithdrawExit()
    {
        pendingExit.Withdraw();
        var dismiss = dismissExit;
        dismissExit = null;
        dismiss?.Invoke();
    }

    bool IMapEditorEvents.AllowRelaunch(string mapIdentifier)
    {
        void Request() => MapEditorReload.Request(this, mapIdentifier);
        if (LandEnteredBefore(Request))
            Request();
        return false;
    }

    public void Dispose()
    {
        Manager.DidChange -= handler;
        FeatureView?.Dispose();
        WithdrawExit();
    }
}
