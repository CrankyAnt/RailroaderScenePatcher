// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public enum RefusalCode
{
    None = 0,
    Other,
    Structure,
    State,
    Scene,
    Members,
    References,
    Family,
    Crossing,
    Replacement,
    NoReader,
    SeveralReaders,
    Setups,
    CurrentId,
    UniqueId,
    Camera,
    ParentInactive,
    AttachedOutOfDate,
    ControllerDisabled,
    GameBuild,
    ProgressionUnread,
    MapFeatureUnread,
    SharedActivity,
    TrackGroupActivity,
    CrossingPad,
    SpawnPoints,
    MapIcon,
    StationClickSpots,
    ConstructionController,
    OnMilepost,
    OnCrossingPad,
    OnGroup,
    WholeGroup,
    Parts,
    Groups,
    CrossingNoActivity,
    PadFollowsTrack,
    ControllerNoActivity,
    SharedPath,
    NoTrackBinding,
    CrossingObjectActivity,
    MarkerActivity,
    CrossingObjectEnable,
    MarkerEnable,
    StaleInventory,
    StaticBatch,
    FollowAnchor,
    NoBindingToClear,
    AddedPadBinding,
    AddedMarkerBinding,
    DuplicateMarkerId,
}

internal enum ReasonLabel
{
    None,
    NotEditable,
    NotYetSupported,
    NotEditableAsGroup,
}

public sealed class Refusal
{
    public static readonly Refusal None = new Refusal(RefusalCode.None, null);

    public Refusal(RefusalCode code, string? detail = null)
        : this(code, detail, ReasonLabel.None) { }

    internal Refusal(RefusalCode code, string? detail, ReasonLabel label)
    {
        Code = code;
        Detail = detail;
        Label = label;
    }

    public RefusalCode Code { get; }
    public string? Detail { get; }
    internal ReasonLabel Label { get; }
    internal string? LabeledDetail => Detail == null ? null : EditReasons.Labeled(Label, Detail);
    public bool HasValue => Code != RefusalCode.None;
    public string? ShortText => Code == RefusalCode.None ? null : EditReasons.Text(Code) ?? LabeledDetail;

    public static Refusal? Of(RefusalCode code, string? detail = null) =>
        code == RefusalCode.None ? null : new Refusal(code, detail);

    public static Refusal? Custom(string? detail) => detail == null ? null : new Refusal(RefusalCode.Other, detail);

    public static RefusalCode CodeOf(Exception exception)
    {
        for (var cause = exception; cause != null; cause = cause.InnerException)
        {
            if (cause is RefusalException refusal)
                return refusal.Code;
            if (cause is InvalidPatchDefinitionException definition && definition.RefusalCode != RefusalCode.None)
                return definition.RefusalCode;
            if (!(cause is System.Reflection.TargetInvocationException) && !(cause is EditRefusalException))
                break;
        }
        return RefusalCode.None;
    }

    public override string ToString() => LabeledDetail ?? ShortText ?? "";
}

public enum RefusalKind
{
    Other,
    OutdatedTarget,
    AmbiguousTarget,
    MissingTarget,
    ProtectedFile,
    ReloadRequired,
    InvalidId,
}

public sealed class RefusalKindException : InvalidOperationException
{
    public RefusalKindException(RefusalKind kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    public RefusalKind Kind { get; }

    internal static RefusalKind Of(Exception exception)
    {
        for (var cause = exception; cause != null; cause = cause.InnerException)
        {
            if (cause is RefusalKindException kinded)
                return kinded.Kind;
            if (cause is RefusalException { Code: RefusalCode.StaleInventory })
                return RefusalKind.OutdatedTarget;
            if (cause is InvalidPatchDefinitionException { Kind: not RefusalKind.Other } definition)
                return definition.Kind;
            if (!(cause is System.Reflection.TargetInvocationException) && !(cause is EditRefusalException))
                break;
        }
        return RefusalKind.Other;
    }
}

public sealed class RefusalException : InvalidOperationException
{
    public RefusalException(Refusal refusal)
        : base(refusal?.LabeledDetail ?? refusal?.ShortText)
    {
        Refusal = refusal ?? Refusal.None;
    }

    public RefusalException(RefusalCode code, string message)
        : this(new Refusal(code, message)) { }

    public Refusal Refusal { get; }
    public RefusalCode Code => Refusal.Code;
}
