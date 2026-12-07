// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Editing {
    // Game components that toggle object activity: TrackConstructionScenery, ProgressionEntityObjectController, MapFeature.
    [Flags]
    public enum GameSwitch {
        None = 0,
        Construction = 1,
        Progression = 2,
        MapFeature = 4,
    }
    public interface IGameSwitchHost {
        GameSwitch Switches(object node);
        bool Active(object node);
        // Redirects switch list entries to a stand-in starting at choice so writes hit changed instead of node.
        void Divert(object node, bool choice, Action<bool> changed);
        void Restore(object node);
        void SetActive(object node, bool active);
        bool Alive(object node);
    }

    // Refuses active:false before mutating if a game switch would override it.
    public interface IDisableRefusal {
        string DisableRefusal(object target);
    }

    public static class SwitchSlots {
        // Rolls back already-diverted slots on failure so no unrecorded entry stays diverted.
        public static IReadOnlyList<KeyValuePair<IList, int>> Divert(IEnumerable<KeyValuePair<IList, GameSwitch>> lists,
            object node, object standIn, out GameSwitch kinds) {
            var slots = new List<KeyValuePair<IList, int>>();
            kinds = GameSwitch.None;
            try {
                foreach (var list in (lists ?? Enumerable.Empty<KeyValuePair<IList, GameSwitch>>()).ToArray()) {
                    if (list.Key == null) continue;
                    for (var i = 0; i < list.Key.Count; i++)
                        if (ReferenceEquals(list.Key[i], node)) {
                            list.Key[i] = standIn;
                            slots.Add(new KeyValuePair<IList, int>(list.Key, i));
                            kinds |= list.Value;
                        }
                }
            } catch {
                Restore(slots, node, standIn);
                throw;
            }
            return slots;
        }
        public static bool Restore(IEnumerable<KeyValuePair<IList, int>> slots, object node, object standIn) {
            var complete = true;
            foreach (var slot in slots ?? Enumerable.Empty<KeyValuePair<IList, int>>()) {
                try {
                    if (slot.Key != null && slot.Value < slot.Key.Count && ReferenceEquals(slot.Key[slot.Value], standIn))
                        slot.Key[slot.Value] = node;
                }
                catch { complete = false; }
            }
            return complete;
        }
    }

    // Shares activity with game switches: explicit disable holds off; own culling keeps the switch's choice while active.
    public sealed class GameSwitchActivity {
        sealed class Entry { internal bool Choice, Held; }
        readonly Dictionary<object, Entry> diverted = new Dictionary<object, Entry>(ByIdentity.Instance);
        readonly IGameSwitchHost host;
        readonly PartCullingController culling;
        public GameSwitchActivity(IGameSwitchHost host, PartCullingController culling) {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.culling = culling ?? throw new ArgumentNullException(nameof(culling));
        }
        public GameSwitch Switches(object node) => node == null ? GameSwitch.None : host.Switches(node);
        public bool Switched(object node) => Switches(node) != GameSwitch.None;
        public bool? Enabled(object node) => !Switched(node) ? (bool?)null : !(diverted.TryGetValue(node, out var entry) && entry.Held);
        public bool Read(object node, bool own) => Enabled(node) ?? own;
        public const GameSwitch Progressions = GameSwitch.Progression | GameSwitch.MapFeature;
        public bool? ProgressionEnabled(object node) => (Switches(node) & Progressions) != 0 ? Enabled(node) : null;
        public bool SetProgression(object node, bool active) => (Switches(node) & Progressions) != 0 && Set(node, active);
        public bool ReadActivity(object node, bool own, bool follower) => follower ? own : ProgressionEnabled(node) ?? own;
        public bool SetActivity(object node, bool active, bool follower) => !follower && SetProgression(node, active);
        public void HoldFollower(object node, bool hold) => SetProgression(node, !hold);
        public bool Held(object node) => node != null && diverted.TryGetValue(node, out var entry) && entry.Held;
        public GameSwitch HeldAgainst(object node) => Held(node) ? Switches(node) : GameSwitch.None;
        public bool? Effective(object node) =>
            node != null && diverted.TryGetValue(node, out var entry) ? entry.Choice && !entry.Held : (bool?)null;
        public bool Set(object node, bool active) {
            if (!Switched(node)) return false;
            // Skip diverting on active:true if not diverted yet so a failed diversion cannot complicate restore.
            if (active && !diverted.ContainsKey(node)) { Settle(node); return true; }
            var entry = Divert(node);
            entry.Held = !active;
            Write(node, entry);
            Settle(node);
            return true;
        }
        Entry Divert(object node) {
            if (diverted.TryGetValue(node, out var entry)) return entry;
            entry = new Entry();
            var current = host.Active(node);
            // Own-culling-hidden objects keep the switch's choice in culling.Desired.
            entry.Choice = culling.Desired(node) ?? current;
            // Record entry only after host.Divert succeeds so failed hosts leave nothing for Restore.
            host.Divert(node, entry.Choice, choice => Changed(node, choice));
            diverted[node] = entry;
            return entry;
        }
        void Changed(object node, bool choice) {
            if (!diverted.TryGetValue(node, out var entry)) return;
            entry.Choice = choice;
            if (host.Alive(node)) Write(node, entry);
        }
        void Write(object node, Entry entry) {
            var value = entry.Choice && !entry.Held;
            if (!culling.SetDesired(node, value)) host.SetActive(node, value);
        }
        // Keeps diverted while held or culling-owned; otherwise restores switch ownership.
        public void Settle(object node) {
            if (!Switched(node)) return;
            var owned = culling.Desired(node) != null;
            if (diverted.TryGetValue(node, out var entry)) {
                if (entry.Held || owned) return;
                diverted.Remove(node);
                host.Restore(node);
                if (host.Alive(node)) host.SetActive(node, entry.Choice);
            } else if (owned) Write(node, Divert(node));
        }
        public void Settle(IEnumerable<object> nodes) {
            foreach (var node in (nodes ?? Enumerable.Empty<object>()).ToArray()) Settle(node);
        }
        public IReadOnlyList<object> Diverted => diverted.Keys.ToArray();
        public void ReleaseAll() {
            foreach (var pair in diverted.ToArray()) {
                host.Restore(pair.Key);
                if (host.Alive(pair.Key)) host.SetActive(pair.Key, pair.Value.Choice);
            }
            diverted.Clear();
        }
        public void Unload() => diverted.Clear();

        public const string ConstructionHoldWarning =
            "This object stays disabled even when track construction would switch it on. "
            + "Click Enable or Clear activity to let construction progress control it again.";
        public const string ProgressionHoldWarning =
            "This object stays disabled even when progression would switch it on. "
            + "Click Enable or Clear activity to let progression control it again.";
        public const string MapFeatureHoldWarning =
            "This object stays disabled even when unlocking a map feature would switch it on. "
            + "Click Enable or Clear activity to let the map feature control it again.";
        public const string ProgressionOrMapFeatureHoldWarning =
            "This object stays disabled even when progression or a map feature would switch it on. "
            + "Click Enable or Clear activity to let them control it again.";
        public static string HoldWarning(GameSwitch held, bool clearOnly = false) {
            string text;
            if ((held & GameSwitch.Construction) != 0) text = ConstructionHoldWarning;
            else {
                var progression = (held & GameSwitch.Progression) != 0; var feature = (held & GameSwitch.MapFeature) != 0;
                text = progression && feature ? ProgressionOrMapFeatureHoldWarning
                    : progression ? ProgressionHoldWarning : feature ? MapFeatureHoldWarning : null;
            }
            return text != null && clearOnly ? text.Replace("Click Enable or Clear activity", "Click Clear activity") : text;
        }
        public const string UnsharedRefusal =
            "Scene Patcher can't keep this object disabled because progression or a map feature can still switch it on.";
        public const string ProgressionMembersRefusal =
            "Scene Patcher can't keep this object disabled on this game build. Progression could still switch it on.";
        public const string MapFeatureMembersRefusal =
            "Scene Patcher can't keep this object disabled on this game build. The map feature could still switch it on.";
        public static readonly Refusal UnsharedRefusalDetail = new Refusal(RefusalCode.SharedActivity, UnsharedRefusal);
        public static readonly Refusal ProgressionMembersRefusalDetail =
            new Refusal(RefusalCode.ProgressionUnread, ProgressionMembersRefusal);
        public static readonly Refusal MapFeatureMembersRefusalDetail = new Refusal(RefusalCode.MapFeatureUnread, MapFeatureMembersRefusal);
    }
}
