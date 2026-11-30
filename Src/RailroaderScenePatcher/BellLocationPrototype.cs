// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Audio;
using HarmonyLib;
using TMPro;
using Track.Crossings;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Throwaway listening test. One native scheduler feeds both locations.
    internal sealed class BellLocationPrototype {
        const string HookId = "CrankyAnt.RailroaderScenePatcher.BellLocationPrototype";
        static readonly System.Reflection.FieldInfo BellPlayer = AccessTools.Field(typeof(GradeCrossingController), "_bellPlayer");
        static readonly System.Reflection.FieldInfo Sources = AccessTools.Field(typeof(IntegerLoopingPlayer), "_sources");
        static Harmony hooks;
        internal static BellLocationPrototype Active { get; private set; }

        internal IntegerLoopingPlayer Player { get; }
        internal bool Ringing { get; private set; }
        internal int Distance { get; private set; }
        Vector3 offset;
        bool controllerPlay;
        readonly Dictionary<IAudioSource, IAudioSource> mirrors = new Dictionary<IAudioSource, IAudioSource>();

        BellLocationPrototype(IntegerLoopingPlayer player) {
            Player = player;
            controllerPlay = player.play;
        }

        internal static IntegerLoopingPlayer PlayerFor(GameObject crossing) {
            var controller = crossing == null ? null : crossing.GetComponent<GradeCrossingController>();
            return controller != null && controller.isActiveAndEnabled ? BellPlayer?.GetValue(controller) as IntegerLoopingPlayer : null;
        }

        internal static BellLocationPrototype For(IntegerLoopingPlayer player) {
            if (Active?.Player == player) return Active;
            Install();
            End();
            return Active = new BellLocationPrototype(player);
        }

        internal void SetRinging(bool ring) {
            if (!Ringing) controllerPlay = Player.play;
            Ringing = ring;
            Player.play = ring || controllerPlay;
        }

        internal void Place(int metres) {
            if (metres == 0) { ClearMirrors(); return; }
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("The game camera is unavailable.");
            var bearing = Vector3.ProjectOnPlane(camera.transform.position - Player.transform.position, Vector3.up);
            if (bearing.sqrMagnitude < 1f) throw new InvalidOperationException("Move the camera away from the crossing along the road.");
            var sources = (List<IAudioSource>)Sources.GetValue(Player);
            if (sources.Count != 2) throw new InvalidOperationException("The native bell sources are unavailable.");

            ClearMirrors();
            offset = Player.transform.InverseTransformPoint(Player.transform.position + bearing.normalized * metres);
            try {
                foreach (var source in sources) {
                    var mirror = VirtualAudioSourcePool.Checkout("Prototype Crossing Bell", null, false, source.outputAudioMixerGroup,
                        Player.priority, Player.transform, Player.audioDistance, offset, resolveParent: false);
                    if (mirror == null) throw new InvalidOperationException("The game audio pool is unavailable.");
                    mirrors.Add(source, mirror);
                    mirror.rolloffMode = source.rolloffMode;
                    mirror.rolloffCurve = source.rolloffCurve;
                    mirror.minDistance = 5f;
                    mirror.maxDistance = 200f;
                    mirror.spatialBlend = source.spatialBlend;
                    mirror.dopplerLevel = source.dopplerLevel;
                }
                Distance = metres;
            } catch {
                ClearMirrors();
                throw;
            }
        }

        internal Vector3 SecondPosition => Player.transform.TransformPoint(offset);

        void ClearMirrors() {
            foreach (var mirror in mirrors.Values) VirtualAudioSourcePool.Return(mirror);
            mirrors.Clear();
            Distance = 0;
        }

        static void End() {
            var previous = Active;
            Active = null;
            if (previous == null) return;
            if (previous.Ringing && previous.Player != null) previous.SetRinging(false);
            previous.ClearMirrors();
        }

        internal static void Remove() {
            End();
            hooks?.UnpatchAll(HookId);
            hooks = null;
        }

        static void Install() {
            if (hooks != null) return;
            var virtualSource = AccessTools.TypeByName("Audio.VirtualAudioSource");
            var patcher = new Harmony(HookId);
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(BellLocationPrototype), name);
            try {
                patcher.Patch(AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(GradeCrossingController), "LoopCoroutine")),
                    transpiler: Hook(nameof(RouteControllerPlay)));
                patcher.Patch(AccessTools.Method(virtualSource, nameof(IAudioSource.PlayScheduled)), postfix: Hook(nameof(MirrorSchedule)));
                patcher.Patch(AccessTools.Method(virtualSource, nameof(IAudioSource.Stop)), postfix: Hook(nameof(MirrorStop)));
                patcher.Patch(AccessTools.Method(typeof(IntegerLoopingPlayer), "ClearSources"), prefix: Hook(nameof(BeforeClearSources)));
                hooks = patcher;
            } catch {
                patcher.UnpatchAll(HookId);
                throw;
            }
        }

        static IEnumerable<CodeInstruction> RouteControllerPlay(IEnumerable<CodeInstruction> instructions) {
            var play = AccessTools.Field(typeof(IntegerLoopingPlayer), nameof(IntegerLoopingPlayer.play));
            var route = AccessTools.Method(typeof(BellLocationPrototype), nameof(SetControllerPlay));
            var code = instructions.ToList();
            var stores = code.Where(instruction => instruction.opcode == OpCodes.Stfld && Equals(instruction.operand, play)).ToArray();
            if (stores.Length != 1) throw new InvalidOperationException("The crossing controller's bell playback assignment has changed.");
            stores[0].opcode = OpCodes.Call;
            stores[0].operand = route;
            return code;
        }

        static void SetControllerPlay(IntegerLoopingPlayer player, bool play) {
            var test = Active;
            if (test != null && test.Player == player) {
                test.controllerPlay = play;
                play |= test.Ringing;
            }
            player.play = play;
        }

        static void MirrorSchedule(IAudioSource __instance, double __0) {
            if (Active == null || !Active.mirrors.TryGetValue(__instance, out var mirror)) return;
            mirror.clip = __instance.clip;
            mirror.time = 0f;
            mirror.volume = __instance.volume;
            mirror.pitch = __instance.pitch;
            mirror.PlayScheduled(__0);
        }

        static void MirrorStop(IAudioSource __instance) {
            if (Active != null && Active.mirrors.TryGetValue(__instance, out var mirror)) mirror.Stop();
        }

        static void BeforeClearSources(IntegerLoopingPlayer __instance) {
            if (Active?.Player == __instance) End();
        }
    }

    public sealed partial class PatcherBehaviour {
        TMP_Text bellLocationDistances;
        string bellLocationError;

        void DrawBellLocationPrototype(UIPanelBuilder builder) {
            Section(builder, "Prototype: crossing bell listening test");
            var player = BellLocationPrototype.PlayerFor(selected.Handle as GameObject);
            if (player == null || !player.isActiveAndEnabled) {
                PlainLabel(builder, "The crossing bell player is unavailable.");
                return;
            }
            var test = BellLocationPrototype.Active;
            var ringing = test?.Player == player && test.Ringing;
            var distance = test?.Player == player ? test.Distance : 0;
            void Act(Action<BellLocationPrototype> action) {
                bellLocationError = null;
                try {
                    if (player == null || !player.isActiveAndEnabled) throw new InvalidOperationException("The crossing bell player is unavailable.");
                    action(BellLocationPrototype.For(player));
                } catch (Exception e) {
                    bellLocationError = "Bell test unavailable. " + CommandBand.Sentence(e.GetBaseException().Message);
                }
                presentation?.RequestRefresh();
            }

            Button(builder, ringing ? "Stop test bell" : "Ring test bell", () => Act(value => value.SetRinging(!ringing)));
            PlainLabel(builder, distance == 0 ? "Second location off" : "Second location at " + CommandBand.Number(distance) + " m");
            PlainLabel(builder, "Move the camera along the road before placing the second location.");
            builder.HStack(row => {
                foreach (var metres in new[] { 25, 50, 100 })
                    Button(row, CommandBand.Number(metres) + " m", () => Act(value => value.Place(metres)));
                Button(row, "Remove", () => Act(value => value.Place(0))).Inactive(distance == 0);
            }).Height(RowHeight);
            bellLocationDistances = Line(builder, "Camera distances", null, null).GetComponentInChildren<TMP_Text>(true);
            UpdateBellLocationDistances();
            if (bellLocationError != null) PlainLabel(builder, bellLocationError);
        }

        void UpdateBellLocationDistances() {
            if (bellLocationDistances == null) return;
            var camera = Camera.main;
            var player = BellLocationPrototype.PlayerFor(selected?.Handle as GameObject);
            if (camera == null || player == null) return;
            var position = camera.transform.position;
            string Metres(Vector3 point) => CommandBand.Number(Math.Round(Vector3.Distance(position, point), 1)) + " m";
            var text = "Camera to crossing " + Metres(player.transform.position);
            var test = BellLocationPrototype.Active;
            if (test?.Player == player && test.Distance > 0)
                text += " · to second " + Metres(test.SecondPosition);
            if (bellLocationDistances.text != text) bellLocationDistances.text = text;
        }
    }
}
