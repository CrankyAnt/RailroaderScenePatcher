// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Audio;
using HarmonyLib;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class CrossingMastBells
{
    const string HookId = "CrankyAnt.RailroaderScenePatcher.CrossingMastBells";
    const float NativeMinDistance = 5f,
        NativeMaxDistance = 200f;
    static readonly Dictionary<Transform, List<Location>> locations = new Dictionary<Transform, List<Location>>();
    static readonly Dictionary<IAudioSource, List<Mirror>> mirrors = new Dictionary<IAudioSource, List<Mirror>>();
    static HarmonyScope? hooks;
    static Func<Transform, string> pathOf = transform => transform.name;
    static bool active;

    internal static void Register(GameObject mast, GameObject controllerObject)
    {
        if (hooks == null)
            return;
        var controller = controllerObject.GetComponent<GradeCrossingController>();
        if (!locations.TryGetValue(controller.transform, out var group))
            locations.Add(controller.transform, group = new List<Location>());
        group.Add(new Location(mast, controller));
    }

    internal static void Unregister(GameObject mast, GameObject controller)
    {
        if (controller == null || !locations.TryGetValue(controller.transform, out var group))
            return;
        var location = group.Find(item => item.Mast == mast);
        if (location == null)
            return;
        location.Release();
        group.Remove(location);
        if (group.Count == 0)
            locations.Remove(controller.transform);
    }

    internal static void Resume() => active = true;

    internal static void Suspend()
    {
        active = false;
        foreach (var group in locations.Values)
        foreach (var location in group)
            location.Release();
        Prune();
    }

    internal static void Remove()
    {
        Suspend();
        locations.Clear();
        hooks?.Dispose();
        hooks = null;
    }

    internal static void Update()
    {
        if (active)
            Prune();
    }

    static void Prune()
    {
        List<Transform>? empty = null;
        foreach (var pair in locations)
        {
            var group = pair.Value;
            for (var i = group.Count - 1; i >= 0; i--)
            {
                var location = group[i];
                location.Refresh();
                if (location.Mast == null || location.Controller == null)
                    group.RemoveAt(i);
            }
            if (group.Count == 0)
                (empty ??= new List<Transform>()).Add(pair.Key);
        }
        if (empty != null)
            foreach (var key in empty)
                locations.Remove(key);
    }

    internal static void Install(Func<Transform, string> scenePath)
    {
        if (hooks != null)
            return;
        pathOf = scenePath;
        HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(CrossingMastBells), name);
        try
        {
            hooks = HarmonyHost.Install(HookId, patcher =>
            {
                if (!CrossingAccess.HasBellPlayer)
                    throw new MissingFieldException(typeof(GradeCrossingController).FullName, "_bellPlayer");
                var player = typeof(IntegerLoopingPlayer);
                patcher.Patch(
                    HarmonyHost.Method(player, "PlayNow", typeof(AudioClip)),
                    transpiler: Hook(nameof(RouteSchedule))
                );
                patcher.Patch(
                    HarmonyHost.Method(player, "PlayNext", typeof(AudioClip)),
                    transpiler: Hook(nameof(RouteSchedule))
                );
                patcher.Patch(HarmonyHost.Method(player, "ClearSources"), prefix: Hook(nameof(BeforeClearSources)));
                patcher.Patch(CrossingAccess.VirtualAudioSourceStopMethod(), postfix: Hook(nameof(AfterStop)));
            });
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't set up bell playback at crossing masts.", e);
        }
    }

    static IEnumerable<CodeInstruction> RouteSchedule(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var schedule = HarmonyHost.Method(typeof(IAudioSource), nameof(IAudioSource.PlayScheduled), typeof(double));
        var calls = code.Where(instruction => instruction.Calls(schedule)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("The game's call to schedule the crossing bell has changed.");
        var call = calls[0];
        code.Insert(code.IndexOf(call), new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(call));
        call.opcode = OpCodes.Call;
        call.operand = HarmonyHost.Method(
            typeof(CrossingMastBells),
            nameof(Schedule),
            typeof(IAudioSource),
            typeof(double),
            typeof(IntegerLoopingPlayer)
        );
        return code.AsEnumerable();
    }

    static void Schedule(IAudioSource source, double start, IntegerLoopingPlayer player)
    {
        source.PlayScheduled(start);
        if (
            !active
            || locations.Count == 0
            || player.transform.parent == null
            || !locations.TryGetValue(player.transform.parent, out var group)
        )
            return;
        var playback = CrossingMastBell.Playback(source.clip, source.volume, start);
        if (!playback.HasValue || source.clip == null)
            return;
        foreach (var location in group)
        {
            if (!location.IsFar)
                continue;
            try
            {
                if (ReferenceEquals(CrossingAccess.BellPlayer(location.Controller), player))
                    location.Play(source, player, playback.Value);
            }
            catch (Exception e)
            {
                location.Failed(e);
            }
        }
    }

    static void AfterStop(IAudioSource __instance)
    {
        if (mirrors.TryGetValue(__instance, out var group))
            foreach (var mirror in group)
                mirror.Stop();
    }

    static void BeforeClearSources(List<IAudioSource> ____sources)
    {
        foreach (var source in ____sources)
            if (mirrors.TryGetValue(source, out var group))
                while (group.Count != 0)
                    group[group.Count - 1].Release();
    }

    sealed class Location
    {
        internal readonly GameObject Mast;
        internal readonly GradeCrossingController Controller;
        internal readonly List<Mirror> Audio = new List<Mirror>();
        bool failureLogged;

        internal Location(GameObject mast, GradeCrossingController controller)
        {
            Mast = mast;
            Controller = controller;
        }

        internal bool IsFar =>
            Mast != null
            && Controller != null
            && Controller.isActiveAndEnabled
            && CrossingMastBell.IsFarFromController(
                (Mast.transform.position - Controller.transform.position).sqrMagnitude
            );

        internal void Refresh()
        {
            if (Audio.Count == 0)
                return;
            if (!IsFar)
            {
                Release();
                return;
            }
            try
            {
                foreach (var mirror in Audio)
                    mirror.FollowMast();
            }
            catch (Exception e)
            {
                Failed(e);
            }
        }

        internal void Play(
            IAudioSource native,
            IntegerLoopingPlayer player,
            (AudioClip Clip, float Volume, double Start) playback
        )
        {
            var mirror = Audio.Find(item => ReferenceEquals(item.Native, native));
            if (mirror == null)
            {
                var anchor = player.transform;
                var offset = anchor.InverseTransformPoint(Mast.transform.position);
                var source = VirtualAudioSourcePool.Checkout(
                    "Crossing Bell at Mast",
                    null,
                    false,
                    native.outputAudioMixerGroup,
                    player.priority,
                    anchor,
                    player.audioDistance,
                    offset,
                    resolveParent: false
                );
                if (source == null)
                    return;
                mirror = new Mirror(this, native, source, anchor, offset);
                source.rolloffMode = native.rolloffMode;
                source.rolloffCurve = native.rolloffCurve;
                source.minDistance = NativeMinDistance;
                source.maxDistance = NativeMaxDistance;
                source.spatialBlend = native.spatialBlend;
                source.dopplerLevel = native.dopplerLevel;
            }
            mirror.FollowMast();
            mirror.Source.clip = playback.Clip;
            mirror.Source.time = 0f;
            mirror.Source.volume = playback.Volume;
            mirror.Source.pitch = native.pitch;
            mirror.Source.PlayScheduled(playback.Start);
            failureLogged = false;
        }

        internal void Release()
        {
            while (Audio.Count != 0)
                Audio[Audio.Count - 1].Release();
        }

        internal void Failed(Exception error)
        {
            Release();
            if (failureLogged)
                return;
            failureLogged = true;
            var path = Mast == null ? "a removed crossing mast" : pathOf(Mast.transform);
            PatcherLog.Warning("The patcher couldn't play the crossing bell at " + path + ".", error);
        }
    }

    sealed class Mirror
    {
        internal readonly IAudioSource Native,
            Source;
        readonly Location location;
        readonly Transform anchor;
        Vector3 offset;

        internal Mirror(Location location, IAudioSource native, IAudioSource source, Transform anchor, Vector3 offset)
        {
            this.location = location;
            Native = native;
            Source = source;
            this.anchor = anchor;
            this.offset = offset;
            if (!mirrors.TryGetValue(native, out var group))
                mirrors.Add(native, group = new List<Mirror>());
            group.Add(this);
            location.Audio.Add(this);
        }

        internal void FollowMast()
        {
            var next = anchor.InverseTransformPoint(location.Mast.transform.position);
            if (next == offset)
                return;
            Source.Retarget(anchor, next, resolveParent: false);
            offset = next;
        }

        internal void Release()
        {
            location.Audio.Remove(this);
            var group = mirrors[Native];
            group.Remove(this);
            if (group.Count == 0)
                mirrors.Remove(Native);
            Stop();
            try
            {
                VirtualAudioSourcePool.Return(Source);
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    "The patcher couldn't return a crossing mast's bell audio source to the audio pool.",
                    e
                );
            }
        }

        internal void Stop()
        {
            try
            {
                Source.Stop();
            }
            catch (Exception e)
            {
                PatcherLog.Warning("The patcher couldn't stop a crossing mast's bell audio source.", e);
            }
        }
    }
}
