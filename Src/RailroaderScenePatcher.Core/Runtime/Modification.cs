// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime {
    // One modification of a scene patch file as ModificationParser read it.
    internal sealed class Modification {
        internal string Id;
        internal TargetIdentity Identity;
        internal ObjectState State;
        internal string[] Dependencies;
        // The object a mod object copies; null for a modification of an existing object.
        internal TargetIdentity Source;
        internal TargetIdentity DestinationController;
        internal string SourceBuild;
        internal string[] PartMarkerIds = new string[0];
        internal TrackLocation[] PartTrackLocations;
        // Duplicated spawn point's game object name (teleport name); null uses mark name.
        internal string TeleportName;
    }
}
