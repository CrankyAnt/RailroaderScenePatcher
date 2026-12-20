// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public sealed class MilepostOrigin(object milepost, string name)
{
    public object Milepost { get; } = milepost ?? throw new ArgumentNullException(nameof(milepost));
    public string Name { get; } = name;

    internal static bool Same(MilepostOrigin? a, MilepostOrigin? b) => ReferenceEquals(a?.Milepost, b?.Milepost);
}

public sealed class MilepostState
{
    public MilepostState(
        string? prefix,
        bool origin,
        double mileage,
        string? text,
        string renderedText,
        string model,
        bool originCached,
        MilepostOrigin? cachedOrigin,
        bool activeInHierarchy
    )
    {
        Prefix = prefix;
        Origin = origin;
        Mileage = mileage;
        Text = text;
        RenderedText = renderedText;
        Model = model;
        OriginCached = originCached;
        CachedOrigin = cachedOrigin;
        ActiveInHierarchy = activeInHierarchy;
    }

    public string? Prefix { get; }
    public bool Origin { get; }
    public double Mileage { get; }
    public string? Text { get; }
    public string RenderedText { get; }
    public string Model { get; }
    public bool OriginCached { get; }
    public MilepostOrigin? CachedOrigin { get; }
    public bool ActiveInHierarchy { get; }

    public string? Difference(MilepostState? before)
    {
        if (before == null)
            return null;
        if (Prefix != before.Prefix)
            return "prefix " + before.Prefix + " -> " + Prefix;
        if (Origin != before.Origin)
            return "origin flag changed";
        if (Mileage != before.Mileage)
            return "mile value " + DisplayText.Number(before.Mileage) + " -> " + DisplayText.Number(Mileage);
        if (Text != before.Text)
            return "display text " + before.Text + " -> " + Text;
        if (before.ActiveInHierarchy && RenderedText != before.RenderedText)
            return "rendered text " + before.RenderedText + " -> " + RenderedText;
        if (Model != before.Model)
            return "model changed";
        if (OriginCached != before.OriginCached || !MilepostOrigin.Same(CachedOrigin, before.CachedOrigin))
            return "origin cache for " + Prefix + " " + before.CacheText + " -> " + CacheText;
        return null;
    }

    string CacheText => OriginCached ? "cached as " + (CachedOrigin?.Name ?? "no origin milepost") : "not cached";
}

public sealed class MilepostScene : MarkerTargetHandler
{
    public const string Structure = "milepost-v1",
        RequiredVersion = VersionRequirement.Delivery,
        Component = "Helpers.MilePost";
    public const string ModObjectOrigin = "A mod object made from a milepost can't be the origin for its prefix.";

    readonly Func<object, MilepostState> readMilepost;

    public MilepostScene(
        ITrackMarkerWorld world,
        Func<object, MilepostState> readMilepost,
        Capability capability,
        GroundMasks? masks = null
    )
        : base(
            world,
            Structure,
            new Preserved(readMilepost ?? throw new ArgumentNullException(nameof(readMilepost))),
            capability,
            masks
        )
    {
        this.readMilepost = readMilepost;
    }

    public override FamilyId FamilyId => FamilyId.Milepost;

    public override void Preflight(object target) => Preflight(target, null);

    internal override void PreflightMarkerId(object target, string id) => Preflight(target, id);

    void Preflight(object target, string? id)
    {
        StateEditor.Preflight(target, id);
        if (World.IsModObject(target) && readMilepost(target).Origin)
            throw new InvalidOperationException(ModObjectOrigin);
    }

    public override void Apply(object target, ObjectState state) =>
        Checked(target, () => StateEditor.Apply(target, state));

    public override void ApplyFollowUpdate(object target, ObjectState state) =>
        Checked(target, () => StateEditor.Apply(target, state, true));

    void Checked(object target, Action write)
    {
        var before = readMilepost(target);
        Masks.Write(target, write);
        var difference = readMilepost(target).Difference(before);
        if (difference != null)
            throw new InvalidOperationException(
                "The milepost edit changed a value that must stay unchanged: " + difference
            );
    }

    sealed class Preserved : MarkerConsumer
    {
        readonly Func<object, MilepostState> readMilepost;

        internal Preserved(Func<object, MilepostState> readMilepost)
        {
            this.readMilepost = readMilepost;
        }

        public override object Capture(object target) => readMilepost(target);

        public override void Refresh(object target, bool resolvable, bool following, bool explicitApply) { }

        public override ConsumerProblem? Problem(object target, bool resolvable, bool following, bool explicitApply) =>
            null;

        public override string? Restored(object target, object captured) =>
            readMilepost(target).Difference((MilepostState)captured);
    }
}
