// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Reflection;
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Typed classification of every fixed refusal reason shown by the window and editing feedback.
    public enum RefusalCode {
        None = 0,
        Other,
        Structure,
        State,
        Scene,
        Members,
        References,
        Family,
        Fixed,
        Crossing,
        Starter,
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
        ControllerNoPlacement,
        ControllerNoActivity,
        BellNoRotation,
        GroupEnable,
        SharedPath,
        NoTrackBinding,
    }

    // Immutable refusal carrying its typed code and diagnostic detail; ShortText maps strictly via EditReasons.Text.
    public sealed class Refusal {
        public static readonly Refusal None = new Refusal(RefusalCode.None, null);

        public Refusal(RefusalCode code, string detail = null) {
            Code = code;
            Detail = detail;
        }

        public RefusalCode Code { get; }
        public string Detail { get; }
        public bool HasValue => Code != RefusalCode.None;
        public string ShortText => Code == RefusalCode.None ? null : EditReasons.Text(Code) ?? Detail;

        public static Refusal Of(RefusalCode code, string detail = null) =>
            code == RefusalCode.None ? null : new Refusal(code, detail);

        public static Refusal Custom(string detail) =>
            detail == null ? null : new Refusal(RefusalCode.Other, detail);

        public static RefusalCode CodeOf(Exception exception) {
            for (var cause = exception; cause != null; cause = cause.InnerException) {
                if (cause is RefusalException refusal) return refusal.Code;
                if (cause is InvalidPatchDefinitionException definition && definition.RefusalCode != RefusalCode.None) return definition.RefusalCode;
                if (!(cause is TargetInvocationException)) break;
            }
            return RefusalCode.None;
        }

        public override string ToString() => Detail ?? ShortText ?? "";
    }

    // Typed runtime refusal thrown before mutation so EditReasons resolves ShortText without parsing prose.
    public sealed class RefusalException : InvalidOperationException {
        public RefusalException(Refusal refusal, string windowMessage = null)
            : base(refusal?.Detail ?? refusal?.ShortText) {
            Refusal = refusal ?? Refusal.None;
            WindowMessage = windowMessage;
        }

        public RefusalException(RefusalCode code, string message, string windowMessage = null)
            : this(new Refusal(code, message), windowMessage) { }

        public Refusal Refusal { get; }
        public RefusalCode Code => Refusal.Code;
        public string WindowMessage { get; }
    }
}
