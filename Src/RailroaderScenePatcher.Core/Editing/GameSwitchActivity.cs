// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Editing;

[Flags]
public enum GameSwitch
{
    None = 0,
    Construction = 1,
    Progression = 2,
    MapFeature = 4,
}

public interface IGameSwitchHost
{
    GameSwitch Switches(object node);
    bool Active(object node);
    void Divert(object node, bool choice, Action<bool> changed);
    void Restore(object node);
    void SetActive(object node, bool active);
    bool Alive(object node);
}

public interface IDisableRefusal
{
    Refusal? DisableRefusal(object target);
}

public static class SwitchSlots
{
    public static IReadOnlyList<KeyValuePair<IList, int>> Divert(
        IEnumerable<KeyValuePair<IList, GameSwitch>> lists,
        object node,
        object standIn,
        out GameSwitch kinds
    )
    {
        var slots = new List<KeyValuePair<IList, int>>();
        kinds = GameSwitch.None;
        try
        {
            foreach (var list in (lists ?? Enumerable.Empty<KeyValuePair<IList, GameSwitch>>()).ToArray())
            {
                if (list.Key == null)
                    continue;
                for (var i = 0; i < list.Key.Count; i++)
                    if (ReferenceEquals(list.Key[i], node))
                    {
                        list.Key[i] = standIn;
                        slots.Add(new KeyValuePair<IList, int>(list.Key, i));
                        kinds |= list.Value;
                    }
            }
        }
        catch
        {
            Restore(slots, node, standIn);
            throw;
        }
        return slots;
    }

    public static bool Restore(IEnumerable<KeyValuePair<IList, int>> slots, object node, object standIn)
    {
        var complete = true;
        foreach (var slot in slots ?? Enumerable.Empty<KeyValuePair<IList, int>>())
        {
            try
            {
                if (slot.Key != null && slot.Value < slot.Key.Count && ReferenceEquals(slot.Key[slot.Value], standIn))
                    slot.Key[slot.Value] = node;
            }
            catch
            {
                complete = false;
            }
        }
        return complete;
    }
}

public sealed class GameSwitchActivity
{
    sealed class Entry
    {
        internal bool Choice,
            Held;
        internal object[] Followed = Array.Empty<object>();
        internal readonly List<object> Followers = new List<object>();
    }

    readonly Dictionary<object, Entry> diverted = new Dictionary<object, Entry>(ByIdentity.Instance);
    readonly IGameSwitchHost host;
    readonly PartCullingController culling;

    public GameSwitchActivity(IGameSwitchHost host, PartCullingController culling)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.culling = culling ?? throw new ArgumentNullException(nameof(culling));
    }

    public GameSwitch Switches(object node) =>
        node == null ? GameSwitch.None
        : diverted.TryGetValue(node, out var entry) && entry.Followed.Length != 0
            ? entry.Followed.Aggregate(GameSwitch.None, (kinds, followed) => kinds | host.Switches(followed))
        : host.Switches(node);

    public bool Switched(object node) => Switches(node) != GameSwitch.None;

    public bool? Enabled(object node) =>
        !Switched(node) ? (bool?)null : !(diverted.TryGetValue(node, out var entry) && entry.Held);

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

    public bool Set(object node, bool active)
    {
        if (!Switched(node))
            return false;
        if (active && !diverted.ContainsKey(node))
        {
            Settle(node);
            return true;
        }
        var entry = Divert(node);
        entry.Held = !active;
        Write(node, entry);
        Settle(node);
        return true;
    }

    public void Follow(object node, IEnumerable<object> others, bool held)
    {
        var followed = others.Where(other => (Switches(other) & Progressions) != 0).ToArray();
        if (followed.Length == 0 || diverted.ContainsKey(node))
            return;
        foreach (var other in followed)
            Divert(other).Followers.Add(node);
        var entry = new Entry { Followed = followed, Held = held };
        diverted[node] = entry;
        entry.Choice = Chosen(entry);
        if (!entry.Choice)
            Write(node, entry);
    }

    public void Unfollow(object node)
    {
        if (!diverted.TryGetValue(node, out var entry) || entry.Followed.Length == 0)
            return;
        diverted.Remove(node);
        foreach (var other in entry.Followed)
            if (diverted.TryGetValue(other, out var followed))
            {
                followed.Followers.Remove(node);
                Settle(other);
            }
    }

    bool Chosen(Entry entry) =>
        entry.Followed.All(other => !diverted.TryGetValue(other, out var followed) || followed.Choice);

    Entry Divert(object node)
    {
        if (diverted.TryGetValue(node, out var entry))
            return entry;
        entry = new Entry();
        var current = host.Active(node);
        entry.Choice = culling.Desired(node) ?? current;
        host.Divert(node, entry.Choice, choice => Changed(node, choice));
        diverted[node] = entry;
        return entry;
    }

    void Changed(object node, bool choice)
    {
        if (!diverted.TryGetValue(node, out var entry))
            return;
        entry.Choice = choice;
        if (host.Alive(node))
            Write(node, entry);
        foreach (var follower in entry.Followers.ToArray())
            if (diverted.TryGetValue(follower, out var following))
                Changed(follower, Chosen(following));
    }

    void Write(object node, Entry entry)
    {
        var value = entry.Choice && !entry.Held;
        if (!culling.SetDesired(node, value))
            host.SetActive(node, value);
    }

    public void Settle(object node)
    {
        if (!Switched(node))
            return;
        var owned = culling.Desired(node) != null;
        if (diverted.TryGetValue(node, out var entry))
        {
            if (entry.Held || owned || entry.Followed.Length != 0 || entry.Followers.Count != 0)
                return;
            diverted.Remove(node);
            host.Restore(node);
            if (host.Alive(node))
                host.SetActive(node, entry.Choice);
        }
        else if (owned)
            Write(node, Divert(node));
    }

    public void Settle(IEnumerable<object> nodes)
    {
        foreach (var node in (nodes ?? Enumerable.Empty<object>()).ToArray())
            Settle(node);
    }

    public void ReleaseAll()
    {
        foreach (var pair in diverted.ToArray())
        {
            host.Restore(pair.Key);
            if (host.Alive(pair.Key))
                host.SetActive(pair.Key, pair.Value.Choice);
        }
        diverted.Clear();
    }

    public void Unload() => diverted.Clear();

    internal const string SwitchedOffByGame = "Yes, but currently switched off by the game";
    public const string ConstructionHoldWarning =
        "This object stays disabled even when track construction would switch it on. Click Enable to let construction progress control it again.";
    public const string ProgressionHoldWarning =
        "This object stays disabled even when progression would switch it on. Click Enable to let progression control it again.";
    public const string MapFeatureHoldWarning =
        "This object stays disabled even when unlocking a map feature would switch it on. Click Enable to let the map feature control it again.";
    public const string ProgressionOrMapFeatureHoldWarning =
        "This object stays disabled even when progression or a map feature would switch it on. Click Enable to let them control it again.";

    public static string? HoldWarning(GameSwitch held)
    {
        if ((held & GameSwitch.Construction) != 0)
            return ConstructionHoldWarning;
        var progression = (held & GameSwitch.Progression) != 0;
        var feature = (held & GameSwitch.MapFeature) != 0;
        return progression && feature ? ProgressionOrMapFeatureHoldWarning
            : progression ? ProgressionHoldWarning
            : feature ? MapFeatureHoldWarning
            : null;
    }

    public const string UnsharedRefusal =
        "Scene Patcher can't keep this object disabled because progression or a map feature can still switch it on.";
    public const string ProgressionMembersRefusal =
        "Scene Patcher can't keep this object disabled on this game build. Progression could still switch it on.";
    public static readonly Refusal UnsharedRefusalDetail = new Refusal(RefusalCode.SharedActivity, UnsharedRefusal);
    public static readonly Refusal ProgressionMembersRefusalDetail = new Refusal(
        RefusalCode.ProgressionUnread,
        ProgressionMembersRefusal
    );
}
