// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // What kind of object is inspected, as far as the window treats kinds differently. Every answer is false while
    // nothing is inspected.
    internal sealed class InspectedKind {
        readonly PatcherBehaviour host;

        internal InspectedKind(PatcherBehaviour host) {
            this.host = host;
        }

        string Structure => host.Selected?.Identity.Structure;

        internal bool IsStarter => Structure == StarterPlacementScene.Structure;
        internal bool IsPad => Structure == CrossingPadScene.Structure;
        internal bool IsEquipment => Structure == ExistingEquipmentScene.MastStructure || Structure == ExistingEquipmentScene.BellStructure;

        internal bool IsRefusedEquipment {
            get {
                var selected = host.Selected;
                return selected != null && CommandBand.RefusedEquipment(selected.Family, selected.Operations);
            }
        }

        // True for a loaded object of a structure the patcher can change.
        internal bool Editable {
            get {
                var selected = host.Selected;
                return selected != null && CommandBand.EditableStructure(selected.Identity.Structure) && selected.Handle is GameObject;
            }
        }

        internal bool HoldsConstructionSegments {
            get {
                var selected = host.Selected;
                if (selected == null) return false;
                if (Structure == ConstructionSceneryScene.Structure) return true;
                if (Structure != SceneObjects.Structure || !(selected.Handle is GameObject root)) return false;
                return ConstructionSegmentNative.On(root) != null;
            }
        }

        // True while the row's object still exists in the scene.
        internal static bool Alive(SceneObservation entry) => entry?.Handle is GameObject live && live != null;
    }
}
