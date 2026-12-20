// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class FamilyObservationContext
{
    internal FamilyObservationContext(
        Action<Action> read,
        Component[] components,
        Dictionary<UnityEngine.Object, List<HierarchyReference>> incoming,
        FamilyId family
    )
    {
        Read = read;
        Components = components;
        Incoming = incoming;
        Family = family;
    }

    internal Action<Action> Read { get; }
    internal ReferenceScan? MarkerReferrers { get; set; }
    internal string? ReferrerError { get; set; }
    internal HolderIndex? Setups { get; set; }
    internal Func<bool>? LocationSignAvailable { get; set; }
    internal Component[] Components { get; }
    internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Incoming { get; }
    internal GradeCrossingController? Controller { get; set; }
    internal FamilyId Family { get; }
    internal Func<GameObject, Refusal?>? GroupRefusal { get; set; }
}

internal sealed class FamilyObservationDetails
{
    internal string? Structure,
        Operations,
        StorageName,
        GroupMoveRefusal;
    internal SceneCategory? Category;
    internal SceneKind? Kind;
    internal string? PadMarkerId;
    internal string? DisplayName,
        OriginalPadMarkerId,
        HolderPath;
    internal Refusal? Refusal,
        InspectionOnly;
    internal double? PadLength;
    internal BridgeKind Bridge;
    internal MastParts MastParts;
    internal bool HoldsTrackMarkers,
        Crossbuck,
        PatcherOwnedSpan,
        BatchedLake,
        SkipStandardSharedPathCheck;
    internal string[]? ConstructionIds;
    internal List<ObservedBinding> Bindings { get; } = new List<ObservedBinding>();
    internal InteractiveBindings Interactive { get; set; } = InteractiveBindings.None;
    internal IndustryStorage IndustryStorage { get; set; } = IndustryStorage.None;
    internal List<string> Dependencies { get; } = new List<string>();
    internal List<string> RuntimeNotes { get; } = new List<string>();
    internal List<HierarchyReference> RuntimeReferences { get; } = new List<HierarchyReference>();
}

internal sealed class FamilyRegistrationContext
{
    bool crossingEquipmentPrepared;
    string? crossingEquipmentError;
    readonly Dictionary<string, string> unavailableReasons = new Dictionary<string, string>(StringComparer.Ordinal);
    readonly HashSet<string> loggedUnavailable = new HashSet<string>(StringComparer.Ordinal);

    internal FamilyRegistrationContext(SceneCapabilities capabilities, TrackPlacedObjects trackPlaced)
    {
        Capabilities = capabilities;
        TrackPlaced = trackPlaced;
    }

    internal SceneCapabilities Capabilities { get; }
    internal NativeTerrainWorld? TerrainWorld { get; set; }
    internal GroundMaskWorld? GroundMaskWorld { get; set; }
    internal GroundMasks? GroundMasks { get; set; }
    internal List<SceneTargetHandler>? MaskHandlers { get; set; }
    internal Func<ReferenceScan?>? KnownReferrers { get; set; }
    internal TrackPlacedObjects TrackPlaced { get; }
    internal Action<string, string>? Report { get; set; }
    internal Action<string>? SetStatus { get; set; }
    internal LocationSigns? LocationSigns { get; set; }
    internal TrackMarkerFamily? MarkerWorld { get; set; }
    internal TrackMarkerScene? MarkerScene { get; set; }
    internal GroupWorld? GroupWorld { get; set; }
    internal PartHolds? GroupHolds { get; set; }
    internal SceneObjects? SceneObjects { get; set; }
    internal CrossingBellChoiceWorld? BellChoiceWorld { get; set; }
    internal PartHolds CrossingHolds { get; } = new PartHolds();
    internal CrossingEquipmentWorld? MastWorld { get; set; }
    internal CrossingCoverageScene? CrossingCoverageScene { get; set; }
    internal CrossingObjectScene? CrossingObjectScene { get; set; }

    internal string? UnavailableReason(string key) =>
        unavailableReasons.TryGetValue(key, out var reason) ? reason : null;

    internal void RecordUnavailable(string? structure, string key, string reason)
    {
        if (structure != null)
        {
            Capabilities.AddUnavailable(structure, reason);
            unavailableReasons[structure] = reason;
        }
        if (loggedUnavailable.Add(key ?? structure ?? ""))
            PatcherLog.Debug("The patcher couldn't prepare " + (key ?? structure) + ": " + reason);
    }

    internal void EnsureCrossingEquipment()
    {
        if (crossingEquipmentPrepared)
            return;
        crossingEquipmentPrepared = true;
        try
        {
            BellChoiceWorld = new CrossingBellChoiceWorld();
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The patcher couldn't prepare crossing bell sounds: " + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        try
        {
            if (GroupWorld == null)
                throw new InvalidOperationException("the patcher couldn't set up visibility control for moved parts");
            MastWorld = new CrossingEquipmentWorld(GroupWorld, false);
        }
        catch (Exception e)
        {
            crossingEquipmentError = PatcherLog.Reason(e, useBaseException: true);
        }
    }

    internal CrossingEquipmentWorld RequireMastWorld()
    {
        EnsureCrossingEquipment();
        return MastWorld
            ?? throw new InvalidOperationException(crossingEquipmentError ?? "crossing equipment is unavailable");
    }
}

internal abstract class ModFamily
{
    public abstract FamilyId FamilyId { get; }
    public virtual string? Structure => FamilyId.Descriptor()?.Structure;
    protected virtual string UnavailableLogKey => FamilyDescriptors.Of(FamilyId).Name;
    public virtual bool RegisterEarly => false;
    public virtual bool MovesGroundMasks => true;
    public virtual bool IsCrossingPad => false;
    public virtual bool IsTopSceneObject => false;
    public virtual bool IsChildPart => false;
    public virtual bool UsesGroupEnabled => false;
    public virtual bool UsesCulledActivity => false;

    public virtual void OnUnavailable(FamilyRegistrationContext context, string reason) =>
        context.RecordUnavailable(Structure, UnavailableLogKey, reason);

    public abstract void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details);

    public virtual void ObserveAfterSharedPath(
        GameObject target,
        string structure,
        Action<Action> read,
        FamilyObservationDetails details
    ) { }

    public abstract SceneTargetHandler? CreateHandler(FamilyRegistrationContext context);
}
