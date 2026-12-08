// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The object the window inspects, and what kind of object it is as far as the window treats kinds differently.
    // Every answer about its kind is false while nothing is inspected.
    internal sealed class InspectedObject {
        readonly WorldInput input;
        SceneObservation row;

        internal InspectedObject(WorldInput input) {
            this.input = input;
        }

        // The inventory's row of the inspected object, or the observation of an object the inventory doesn't list;
        // null when nothing is inspected. The world selection marks the object that is set here.
        internal SceneObservation Row {
            get => row;
            set {
                row = value;
                input.Selection?.Inspect(value);
            }
        }

        string Structure => row?.Identity.Structure;

        internal bool IsStarter => Structure == StarterPlacementScene.Structure;
        internal bool IsPad => Structure == CrossingPadScene.Structure;
        internal bool IsEquipment => Structure == ExistingEquipmentScene.MastStructure || Structure == ExistingEquipmentScene.BellStructure;

        // True for the families whose marker the patcher can bind to a track location.
        internal bool HoldsBinding => SupportedEdits.HoldsBinding(row?.Family);

        internal bool IsRefusedEquipment {
            get {
                var selected = row;
                return selected != null && CommandBand.RefusedEquipment(selected.Family, selected.Operations);
            }
        }

        // True for a loaded object of a structure the patcher can change.
        internal bool Editable {
            get {
                var selected = row;
                return selected != null && CommandBand.EditableStructure(selected.Identity.Structure) && selected.Handle is GameObject;
            }
        }

        internal bool HoldsConstructionSegments {
            get {
                var selected = row;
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
