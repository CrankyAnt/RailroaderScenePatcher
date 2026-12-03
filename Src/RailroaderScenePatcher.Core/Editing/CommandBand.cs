// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal enum TrackPickPurpose { Other, Snap, Follow, MarkerBinding, ConstructionBinding }

    internal static class CommandBand {
        internal const string Green = "#7FB86B", Amber = "#E8A33D", Red = "#FF8080";
        internal sealed class Lamp {
            internal Lamp(string word, string reserve, bool good) { Word = word; Reserve = reserve; Good = good; }
            internal string Word { get; }
            // Reserves width of longer word so status changes do not shift layout.
            internal string Reserve { get; }
            internal bool Good { get; }
            internal string Color => Good ? Green : Amber;
        }
        internal static Lamp Inventory(bool stale, bool available = true) =>
            new Lamp(!available ? "Paused" : stale ? "Stale" : "Current", "Current", available && !stale);
        internal static Lamp Save(bool unsaved, bool available = true) =>
            new Lamp(unsaved ? "Unsaved" : available ? "Saved" : "Blocked", "Unsaved", available && !unsaved);

        internal static string SaveNotice(IReadOnlyList<string> outstanding, FileVersionState version, bool fileMissing) {
            var reason = version == FileVersionState.Changed ? "The scene patch file changed outside scene patch editing. Choose a file version before saving."
                : version != FileVersionState.Repair ? null
                : fileMissing ? "Restore the scene patch file or click Keep editor version before saving."
                : "The scene patch file needs repair. Resolve the issue before saving.";
            if (outstanding.Count == 0) return reason ?? "There are no changes to save.";
            var writes = PatchEditingSession.OutstandingWriteList(outstanding);
            return reason == null ? "Click Save to write changes to the " + writes + "."
                : "Changes to the " + writes + " still need saving. " + reason;
        }
        // Fixed canvas widths: pre-layout text measurement underestimates widths (Refresh measured 74.15).
        internal const float RefreshWidth = 75, Spacing = 4, Dot = 10, Gap = 3, InventoryWord = 66, SaveWord = 72;
        internal const float InventoryLamp = Dot + Gap + InventoryWord, SaveLamp = Dot + Gap + SaveWord;
        // Minimum width fits Refresh + both lamps + 3 spacings so lamps do not pull toward Refresh.
        internal const float LeftBandWidth = RefreshWidth + InventoryLamp + SaveLamp + 3 * Spacing;
        // Native restore clamps to window min size; keep content >= minWindow - frame.
        internal static float RestoredContent(float saved, float minimumWindow, float frame) => Math.Max(saved, minimumWindow - frame);
        internal static bool WordsFit(float band) => LeftBandWidth <= band + 0.5f;
        internal static (string Title, string Body) LampTooltip(Lamp lamp, string reason) => (lamp.Word, Sentence(reason));
        internal static string SelectInWorld(bool available, bool pending) =>
            !available ? "World selection is unavailable." : pending ? "Confirm or cancel the pending world choice first." : null;
        internal static string Focus(bool inspected, string noTarget = null) => !inspected ? "Inspect an object first." : String.IsNullOrEmpty(noTarget) ? null : noTarget;
        internal static string CopyId(bool inspected, string refusal = null) => inspected ? refusal : "Inspect an object first.";
        internal static string Clear(bool inspected, bool pending) => inspected || pending ? null : "Nothing is inspected and no world choice is pending.";
        internal static string Tooltip(string description, string reason) =>
            String.IsNullOrEmpty(reason) ? description : Sentence(reason);
        static readonly string[] ReasonLabels = { "Not editable: ", "Not yet supported: ", "Not editable as a group: ", "Track binding unavailable: ", "Pad binding unavailable: " };
        // Use FailureKind rather than message text; AwaitingOutput is an amber warning.
        internal static bool RecoveryWarning(FailureKind kind) => kind == FailureKind.AwaitingOutput;
        internal static string ShownPath(string path, string gameFolder) {
            if (String.IsNullOrEmpty(path)) return path;
            var parts = path.Split('\\', '/');
            var game = String.IsNullOrEmpty(gameFolder) ? new string[0] : gameFolder.TrimEnd('\\', '/').Split('\\', '/');
            if (game.Length != 0 && parts.Length > game.Length && game.Select((part, i) => String.Equals(part, parts[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
                return String.Join("/", parts.Skip(game.Length));
            var data = Array.FindLastIndex(parts, part => String.Equals(part, "Data", StringComparison.OrdinalIgnoreCase));
            return String.Join("/", parts.Skip(data > 0 ? data - 1 : parts.Length - 1));
        }
        internal static string Sentence(string reason) {
            var text = (reason ?? "").Trim();
            for (var stripped = true; stripped;) {
                stripped = false;
                foreach (var label in ReasonLabels)
                    if (text.StartsWith(label, StringComparison.Ordinal)) { text = text.Substring(label.Length).TrimStart(); stripped = true; }
            }
            if (text.Length == 0) return text;
            return FullStop(Char.ToUpperInvariant(text[0]) + text.Substring(1));
        }
        static string FullStop(string text) =>
            text.EndsWith(".", StringComparison.Ordinal) || text.EndsWith("?", StringComparison.Ordinal) || text.EndsWith("!", StringComparison.Ordinal) ? text : text + ".";
        internal static string EditingLine(string block) {
            var text = (block ?? "").Trim();
            return text.Length == 0 ? text : FullStop(text);
        }
        const string UnchangedResult = "The object already has this value.";
        internal const string CloseCircuitEditor = "Close editor";
        internal static string DetectionPreviewMessage(string name, bool unchanged, string addition, CircuitKind? kind, bool hasRoutes, bool retainsOtherCircuits = false) {
            if (unchanged) return addition == null && kind == null
                ? "Clear circuit found nothing to clear for " + name + " in this mod's scene patch file."
                : "Preview found no coverage change.";
            var message = kind == null ? (addition == null ? "Clear circuit preview ready. Click Apply to restore coverage."
                : "Delete preview ready. Click Apply to remove this detection addition.")
                : kind == CircuitKind.Detached ? "Detach preview ready. Click Apply to stop detection for " + name + (hasRoutes ? " on the marked tracks." : ".")
                : hasRoutes ? "Preview ready. Check the blue routes, then click Apply." : "Preview ready. Click Apply.";
            return retainsOtherCircuits ? message + "\nOther circuits keep their coverage." : message;
        }
        internal static string CoverageApplyBlock(bool previewed, bool unchanged) => !previewed ? "Click Preview first." : unchanged ? UnchangedResult : null;
        // Native Save stays enabled, so show an alert when the window is closed instead of ignoring clicks silently.
        internal static (string Title, string Message)? SaveRefusalAlert(bool windowOpen, string reason, bool versionChoice = false) =>
            windowOpen ? ((string Title, string Message)?)null : ("Save refused", versionChoice
                ? "Nothing was saved. The scene patch file changed outside the Map Editor. Open Scene Patcher to choose which version to keep."
                : "Nothing was saved. " + Sentence(reason));
        internal const string ClearActivity = "Clear activity", DiscardPrepared = "Discard", RemoveModification = "Remove modification", ClearBinding = "Clear binding", ClearCircuit = "Clear circuit", ClearLocation = "Clear location", ClearSegments = "Clear segments";
        static string NothingToClear(bool hasValue, string subject) => hasValue ? null : "This mod sets no " + subject + ", so there is nothing to clear.";
        internal static string ClearBindingReason(bool hasValue) => NothingToClear(hasValue, "track binding for this object");
        internal static string ClearLocationReason(bool hasValue) => NothingToClear(hasValue, "track location for this marker");
        internal static string WreckAction(bool wreck) => wreck ? "Start derailed: Yes" : "Start derailed: No";
        internal static Refusal WreckRefusal(string setupsError, IReadOnlyList<string> readers) {
            if (setupsError != null) return new Refusal(RefusalCode.Setups, setupsError);
            var count = readers?.Count ?? 0;
            return count == 1 ? null : count == 0 ? new Refusal(RefusalCode.NoReader)
                : new Refusal(RefusalCode.SeveralReaders);
        }
        internal static string WreckReason(string setupsError, IReadOnlyList<string> readers) =>
            WreckRefusal(setupsError, readers)?.ShortText;
        internal static string WreckTaskReason(bool starter, string setupsError, IReadOnlyList<string> readers) =>
            starter ? WreckReason(setupsError, readers) : "This object is not a starter placement marker.";
        internal const string WreckValuesHelp = "To remove this mod's value, choose the setting the starting cars have without this mod.";
        internal const string SameWreck = "The car placement already has the selected Start derailed setting.";
        internal static string ClearActivityReason(bool hasValue) => NothingToClear(hasValue, "activity for this object");
        internal static string CandidateDetailsReason(int offered) => offered == 0 ? "Select a marking or track in the world first." : null;
        internal static string NotEditable(string reason) => NotEditablePrefix + reason;
        const string SharedPathTail = " objects have this hierarchy path. A scene patch file target can't single out this object";
        internal static Refusal SharedPathRefusal(int holders) => holders > 1 ? new Refusal(RefusalCode.SharedPath, holders + SharedPathTail) : null;
        internal const string SharedPathBlock = "This path doesn't identify one object";
        internal const string KeyMarkerIdField = "Target marker ID", KeyPositionField = "Target map position";
        internal const string KeyMarkerIdTooltip = "This object's marker ID in the game. Other objects share its hierarchy path, so the scene patch file uses both the path and this ID to identify it.";
        internal const string KeyPositionTooltip = "The map coordinates (x and z) where the game placed this object. Other objects share its hierarchy path, so the scene patch file uses both the path and these coordinates to identify it.";
        internal static string KeyPosition(double[] at) => "x " + Number(at[0]) + ", z " + Number(at[1]);
        internal static string TrackGroup(bool editable) => editable
            ? "Activity follows the track group. Disable keeps it inactive. Clear activity returns control to the track group."
            : "Activity follows the track group.";
        internal static Refusal ActivityRefusal(bool enable, bool followsGroup) => enable && followsGroup ? new Refusal(RefusalCode.GroupEnable, GroupEnableReason) : null;
        internal const string GroupEnableReason = "Clear activity restores track group control";
        internal static bool ClosesHelp(string openRegion, string tab, IEnumerable<string> tabs) {
            if (openRegion == null || openRegion == tab) return false;
            foreach (var name in tabs) if (name == openRegion) return true;
            return false;
        }
        // All buttons use 6-unit compact padding per side; toggling buttons reserve their widest label.
        // Matches ScrollRectSettingsApplicator per-notch wheel steps (Unity default is 1).
        internal static float WheelStep(bool windows, bool mac) => windows ? 20 : mac ? 2 : 1;
        internal static float WheelOffset(float offset, float notches, float step, float contentHeight, float viewHeight) =>
            Math.Min(Math.Max(0, offset - notches * step), Math.Max(0, contentHeight - viewHeight));
        internal const float ButtonPadding = 6;
        internal static string ProblemButtonLabel(string label, float buttonWidth, Func<string, float> measure) {
            var width = buttonWidth - 2 * ButtonPadding;
            if (measure(label) <= width) return label;

            var starts = StringInfo.ParseCombiningCharacters(label);
            for (var i = starts.Length - 1; i >= 0; i--) {
                var candidate = label.Substring(0, starts[i]).TrimEnd() + "…";
                if (measure(candidate) <= width) return candidate;
            }
            return String.Empty;
        }

        internal static float ButtonWidth(params float[] labelWidths) {
            float widest = 0;
            foreach (var width in labelWidths ?? new float[0]) if (width > widest) widest = width;
            return (float)Math.Ceiling(widest + 2 * ButtonPadding);
        }
        internal const float ActionRowBudget = 340, ActionRowSpacing = 4;
        internal static bool RowFits(IEnumerable<float> buttonWidths) {
            float total = 0; var count = 0;
            foreach (var width in buttonWidths) { total += width; count++; }
            return total + Math.Max(0, count - 1) * ActionRowSpacing <= ActionRowBudget;
        }
        internal static string ShortLabel(string label) => label == RemoveModification ? "Remove" : label == FilePanelState.Copy ? "Copy" : label;
        // Gold=inspected, blue=pick candidate, green=current relation, grey=neutral "+", red=broken.
        internal enum WorldMark { Inspected, Marker, CandidateHover, CandidateSelected, Relation, RelationHover, Broken }
        internal static float[] WorldColor(WorldMark mark) {
            switch (mark) {
                case WorldMark.Inspected: return new[] { 1f, .8f, 0f };
                case WorldMark.CandidateHover: return new[] { .1f, .6f, 1f };
                case WorldMark.CandidateSelected: return new[] { .3f, .8f, 1f };
                case WorldMark.Relation: return new[] { .498f, .722f, .42f };
                case WorldMark.RelationHover: return new[] { .3f, .78f, .2f };
                case WorldMark.Broken: return new[] { 1f, .502f, .502f };
                default: return new[] { .8156863f, .7950737f, .746353f };
            }
        }
        internal const float WorldFill = .22f;
        internal static WorldMark CandidateMark(bool clicked, bool hovered) => clicked ? WorldMark.CandidateSelected : hovered ? WorldMark.CandidateHover : WorldMark.Marker;
        internal static WorldMark RelationMark(bool hovered) => hovered ? WorldMark.RelationHover : WorldMark.Relation;
        internal const double TrackMarkerDistance = 500;
        internal static bool ShowsMarker(bool track, double distance, bool hoveredOrClicked) => hoveredOrClicked || !track || distance <= TrackMarkerDistance;
        internal const int NumericMode = 0, GizmoMode = 1, SnapMode = 2, FollowMode = 3;
        internal static int PlacementMode(bool followsTrack) => followsTrack ? FollowMode : NumericMode;
        internal const string GizmoPlace = "Gizmo";
        // Queued Gizmo request opens the tool; drag commits separately.
        internal static bool ClearsConnectionsPreviewOnQueue(string place) => place != GizmoPlace;
        internal static string PadPlacement(string action) => action + " changed the pad object's physical placement only. The pad's geometry is generated along its track binding and did not move; change the binding on Connections to move the pad.";
        internal static string Terrain(string problem, string error, bool settled, string completed, string outstanding, bool anyCompleted) =>
            problem != null ? "Terrain state unknown: " + problem
            : error != null ? "Terrain update stopped: " + error + ". Updated: " + completed + ". Pending: " + outstanding + ". The edit is kept."
            : !settled ? "Terrain pending: the game is regenerating " + outstanding + ". Updated so far: " + completed + "."
            : anyCompleted ? "Terrain updated: " + completed + "." : "Terrain unchanged.";
        internal static string GroupTerrain(string group, string groupResult, bool retry) =>
            "By the edit of its group " + group + ": " + groupResult + (retry ? " Retry is on the group's Changes tab." : "");
        internal static string WindowLog(string reason, bool open, bool active, float[] bounds) =>
            "Scene Patcher window " + reason + ": " + (open ? "open" : "closed") + ", object " + (active ? "active" : "inactive")
            + ", at " + Number(bounds[0]) + ", " + Number(bounds[1]) + " size " + Number(bounds[2]) + " x " + Number(bounds[3]) + " on a screen of " + Number(bounds[4]) + " x " + Number(bounds[5]) + ".";
        internal static string LogLine(string place, string objectPath, string message) =>
            (String.IsNullOrEmpty(place) ? "" : "[" + place + "] ") + (String.IsNullOrEmpty(objectPath) ? "" : objectPath + ": ") + message;
        static string TrackAction(string prefix, string segment, string end, double distance) =>
            prefix + segment + " / " + (end ?? "").ToLowerInvariant() + " / " + Number(distance);
        internal static string StarterAction(string segment, string end, double distance) => TrackAction("Track location to ", segment, end, distance);
        internal static string BindingAction(string segment, string end, double distance) => TrackAction("Track binding to ", segment, end, distance);
        const string NotEditablePrefix = "Not editable: ";
        static string Refusal(string operations) => operations != null && operations.StartsWith(NotEditablePrefix, StringComparison.Ordinal) ? operations.Substring(NotEditablePrefix.Length) : null;
        internal const string AllFilter = "All", ChangedFilter = "Changed", DisabledFilter = "Disabled", ProblemsFilter = "Problems";
        internal const float OutlinerWidth = 296;
        internal const float OutlinerLeastHeight = 120;
        // Once hidden during a pause, keep tooltip hidden until pause ends.
        internal static bool HidesTooltip(bool paused, bool panelOpen, bool hidden) => paused && (panelOpen || hidden);
        // Suppresses tooltips on the clicked control until the pointer leaves its screen rect.
        internal sealed class ClickedTooltip {
            bool held;
            float left, bottom, right, top;
            internal bool Hides { get; private set; }
            internal void Press(float x, float y, float width, float height) {
                held = true; left = x; bottom = y; right = x + width; top = y + height;
            }
            internal void Frame(float x, float y) {
                if (held && (x < left || x > right || y < bottom || y > top)) held = false;
                Hides = held;
            }
        }
        // Text fields drop focus on Escape before the panel check, so treat focus within FocusFrames as active.
        internal const int FocusFrames = 2;
        internal static bool FieldHasFocus(int frame, int lastFocused) => lastFocused >= 0 && frame - lastFocused <= FocusFrames;
        // Priority order for Escape: text fields consume first; lists close before cancelling interactions.
        internal enum EscapeStep { None, CloseList, CancelDrag, CancelChoice, CancelGizmo, CancelSnap }
        internal static EscapeStep Escape(bool fieldFocused, bool listOpen, bool pending, bool dragging, bool gizmo, bool snap) =>
            fieldFocused ? EscapeStep.None
            : listOpen ? EscapeStep.CloseList
            : dragging ? EscapeStep.CancelDrag
            : pending ? EscapeStep.CancelChoice
            : gizmo ? EscapeStep.CancelGizmo
            : snap ? EscapeStep.CancelSnap
            : EscapeStep.None;

        internal static bool HandleEscapeChoice(EscapeStep step, Action closeList, Action cancelChoice) {
            switch (step) {
                case EscapeStep.CloseList: closeList(); return true;
                case EscapeStep.CancelChoice: cancelChoice(); return true;
                default: return false;
            }
        }
        internal const string GroupOperations = "Move, rotate, enable, or disable the whole group. Its parts move with it.";
        internal const string Decorative = "Decorative. Moving or disabling this group changes no game function.";
        const string MarkerGroupUse = "Moving this group preserves its track markers' bindings and registrations. Disabling the group would remove their registrations.";
        internal const string CrossingObjectOperations = "Move or rotate the whole crossing. Its crossbucks move together, and its crossing pads stay in place.";
        internal const string CrossbuckOperations ="Move, rotate, enable, or disable this crossbuck. The crossing pad, the whistle signs, and the other crossbuck stay in place.";
        internal const string CrossbuckUse = "Decorative. This crossbuck marks the crossing for road users, and the game doesn't read it. The auto engineer sounds the horn at the crossing's pad marker, which stays in place. Moving or disabling the crossbuck doesn't affect game functions.";
        internal const string PartOperations = "Move, rotate, enable, or disable this part on its own. With a fixed placement, the part keeps its position and rotation relative to the group when the group moves or rotates.";
        internal const string PartDecorative = "Decorative. Moving or disabling this part does not affect game functions.";
        internal static string UseInGame(bool part, string category, string storage, bool holdsPiles) {
            if (storage != null) return "This pile shows the " + storage + ". Moving or disabling the pile doesn't change the storage. The industry keeps working on its native track spans.";
            if (!part && category == SceneObjectCategories.GradeCrossing) return CrossbuckUse;
            if (category != SceneObjectCategories.IndustryBuilding && category != SceneObjectCategories.StorageDisplay) return part ? PartDecorative : Decorative;
            return "Decorative. The industry loads and unloads on its native track spans, so moving or disabling this " + (part ? "part" : "group") + " doesn't affect loading or unloading." +
                (holdsPiles ? " Its piles keep showing the industry's storage." : "");
        }
        // Railroader 0.6.3: KeyValuePickableToggle flips nearest ancestor KeyValueObject; GlobalKeyValueObject unregisters when disabled.
        public const string PickableToggle = "RollingStock.Controls.KeyValuePickableToggle", LanternControl = "Effects.LanternController",
            KeyValueObject = "KeyValue.Runtime.KeyValueObject", GlobalKeyValueObject = "RollingStock.Controls.GlobalKeyValueObject", NameTextType = "TMPro.TextMeshPro";
        internal const string LanternSwitch = "Lantern switch", DoorToggle = "Door toggle", PlainToggle = "Toggle";
        internal static string ToggleKind(IEnumerable<string> components) {
            var types = (components ?? Enumerable.Empty<string>()).ToArray();
            return types.Contains(LanternControl) ? LanternSwitch : SceneObjectRules.Animates(types) ? DoorToggle : PlainToggle;
        }
        const string TogglePrefix = "Toggle=", KeySeparator = ", key ";
        internal static string ToggleBinding(string kind, string key) => TogglePrefix + kind + (String.IsNullOrWhiteSpace(key) ? ", no key" : KeySeparator + key);
        const string SavedStatesPrefix = "Saved states=", SavedIdPrefix = "id ", NoSavedId = "no id";
        internal static string KeyObjectBinding(string id) => SavedStatesPrefix + (String.IsNullOrWhiteSpace(id) ? NoSavedId : SavedIdPrefix + id);
        const string SavedStatesBelowPrefix = "Saved states below=";
        internal static string KeyObjectsBelowBinding(int count) => SavedStatesBelowPrefix + count.ToString(CultureInfo.InvariantCulture);
        const string TogglesBelowPrefix = "Toggles below=";
        internal static string TogglesBelowBinding(int count) => TogglesBelowPrefix + count.ToString(CultureInfo.InvariantCulture);
        const string NameTextPrefix = "Name text=";
        internal static string NameTextBinding(string text) => NameTextPrefix + text;
        static string Interactive(bool part, IReadOnlyList<string> lines) {
            var self = part ? "part" : "group";
            var said = new List<string>();
            foreach (var line in lines.Where(line => line.StartsWith(TogglePrefix, StringComparison.Ordinal))) {
                var body = line.Substring(TogglePrefix.Length);
                var at = body.IndexOf(KeySeparator, StringComparison.Ordinal);
                var kind = at < 0 ? body.Split(',')[0] : body.Substring(0, at);
                var key = at < 0 ? null : body.Substring(at + KeySeparator.Length);
                var (action, thing) = kind == LanternSwitch ? ("click the lantern in the game to switch it on or off", "the lantern")
                    : kind == DoorToggle ? ("click the doors in the game to open or close them", "the doors") : ("click it in the game to switch it", "the toggle");
                said.Add(kind + ": " + action + ". " + (key == null ? "It has no key, so the game doesn't keep its state." : "The game keeps its state by its key " + key + ", independently of its position. Moving this " + self + " preserves that state.") +
                    " While this " + self + " is disabled, you can't click " + thing + ".");
            }
            foreach (var line in lines.Where(line => line.StartsWith(SavedStatesPrefix, StringComparison.Ordinal))) {
                var value = line.Substring(SavedStatesPrefix.Length);
                said.Add(value.StartsWith(SavedIdPrefix, StringComparison.Ordinal)
                    ? "This " + self + " stores its toggles' states under the saved ID " + value.Substring(SavedIdPrefix.Length) + ". The game keeps them by this ID, independently of position. Saving the game while this " + self + " is disabled might lose those states."
                    : "This " + self + " keeps its toggles' states. It has no saved ID, so the game doesn't save those states.");
            }
            if (lines.Any(line => line.StartsWith(SavedStatesBelowPrefix, StringComparison.Ordinal)))
                said.Add("Disabling this " + self + " also disables the object that keeps its toggles' states. Saving the game while this " + self + " is disabled might lose those states.");
            foreach (var line in lines.Where(line => line.StartsWith(NameTextPrefix, StringComparison.Ordinal)))
                said.Add("The scene stores the name text \"" + line.Substring(NameTextPrefix.Length) + "\" with this " + self + ", independently of its position. The text moves with it.");
            var below = lines.Where(line => line.StartsWith(TogglesBelowPrefix, StringComparison.Ordinal)).Select(line => line.Substring(TogglesBelowPrefix.Length)).FirstOrDefault();
            if (below == "1") said.Add("Its toggle keeps its state by its key, independently of its position, and works at its new location.");
            else if (below != null) said.Add("Its " + below + " toggles keep their states by their keys, independently of their positions, and work at their new locations.");
            return said.Count == 0 ? null : String.Join(" ", said);
        }
        internal static string UseInGame(SceneObservation selected, SceneObservation group, bool stale = false) {
            var isPart = selected.GroupPath != null;
            var segments = selected.ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment).ToArray();
            var use = segments.Length != 0 ? ConstructionUse(segments, stale) : UseInGame(isPart, isPart ? group?.Category : selected.Category, selected.Storage, selected.Bindings);
            if (selected.HoldsTrackMarkers) use = use == Decorative ? MarkerGroupUse : use + " " + MarkerGroupUse;
            return GroundMaskUse(use, isPart, selected.Dependencies, (isPart ? group?.Bridge : selected.Bridge) == BridgeKind.Road);
        }
        internal static string ConstructionUse(IEnumerable<ObservedReference> segments, bool stale) =>
            "The construction state of " + Prose.Join(segments.Select(segment => ReferenceReadout.Id(ReferenceKind.Segment, segment.Id,
                ReferenceReadout.Current(segment.Status, stale)))) + " decides which parts of this bridge the game shows.";
        internal const string RoadBridgeDecorative = "The bridge is decorative. Its road is native map data that the Map Editor edits.";
        internal const string GroundMaskHolderUse = "Ground mask: it shapes the ground and the vegetation where this part stands. Moving or disabling this part changes the terrain there.";
        internal static string GroundMaskUse(string use, bool part, IEnumerable<string> dependencies, bool roadBridge = false) {
            var line = dependencies?.FirstOrDefault(dependency => dependency != null && dependency.StartsWith(GroundMaskPrefix, StringComparison.Ordinal));
            if (roadBridge && !part && use == Decorative) {
                if (line == null) return RoadBridgeDecorative + " Moving or disabling this group changes no game function.";
                return RoadBridgeDecorative + " The bridge's ground mask shapes the ground and the vegetation where it stands, so moving or disabling this group changes the terrain there.";
            }
            if (line == null) return use;
            if (line.StartsWith(GroundMaskPrefix + "this part", StringComparison.Ordinal)) return GroundMaskHolderUse;
            var shaping = MaskOwner(line) + " so moving or disabling this " + (part ? "part" : "group") + " changes the terrain there.";
            return use == Decorative || use == PartDecorative ? "The building is decorative. " + shaping : use + " " + shaping;
        }
        static string MaskOwner(string line) {
            var who = line.Substring(GroundMaskPrefix.Length);
            const string one = " has the scene ground mask", several = " have scene ground masks";
            var single = who.IndexOf(one, StringComparison.Ordinal);
            var plural = who.IndexOf(several, StringComparison.Ordinal);
            if (!who.StartsWith(TopObjectHolds, StringComparison.Ordinal) && who.StartsWith("the ", StringComparison.Ordinal)) {
                if (plural > 0) return "The ground masks of its " + who.Substring(4, plural - 4) + " shape the ground and the vegetation where they stand,";
                if (single > 0) return "The ground mask of its " + who.Substring(4, single - 4) + " shapes the ground and the vegetation where it stands,";
            }
            return "Its ground mask shapes the ground and the vegetation where it stands,";
        }
        const string StoragePrefix = "Industry storage=";
        internal static string StorageBinding(string industryComponentId, string loadId) => StoragePrefix + industryComponentId + ", load " + loadId;
        const string PilesPrefix = "Storage piles=";
        internal static string PilesBinding(int count) => PilesPrefix + count.ToString(CultureInfo.InvariantCulture);
        internal static bool HoldsPiles(IEnumerable<string> bindings) => bindings?.Any(line => line != null && line.StartsWith(PilesPrefix, StringComparison.Ordinal)) == true;
        // Keep log pond binding lines stable while the scene stays so UI choices do not stale the inventory.
        const string LogPondSelf = "Log pond=this object", LogPondsBelowPrefix = "Log ponds below=";
        internal static IReadOnlyList<string> LogPondBindings(bool self, int below, string storage) {
            var lines = new List<string>();
            if (self) { lines.Add(LogPondSelf); if (storage != null) lines.Add(storage); }
            else if (below > 0) lines.Add(LogPondsBelowPrefix + below.ToString(CultureInfo.InvariantCulture));
            return lines;
        }
        internal static string UseInGame(bool part, string category, string storage, IEnumerable<string> bindings) {
            var lines = (bindings ?? Enumerable.Empty<string>()).Where(line => line != null).ToArray();
            var shown = storage ?? "industry's storage";
            var interactive = Interactive(part, lines);
            if (interactive != null) return interactive;
            if (lines.Contains(LogPondSelf))
                return "This log pond shows the " + shown + ". Moving or disabling the log pond doesn't change the storage. The industry keeps working on its native track spans.";
            if (lines.Any(line => line.StartsWith(LogPondsBelowPrefix, StringComparison.Ordinal)))
                return "Decorative. Its log pond shows the " + shown + ". Moving or disabling this " + (part ? "part" : "group") + " doesn't change the storage. The industry keeps working on its native track spans.";
            return UseInGame(part, category, lines.Any(line => line.StartsWith(StoragePrefix, StringComparison.Ordinal)) ? storage : null, HoldsPiles(lines));
        }
        // TrackConstructionScenery shows/hides bridge parts by track segment construction state; missing segments stay editable on root/controller.
        const string SegmentPrefix = "Construction segment=", MissingSegment = "; no longer exists";
        internal static string SegmentBinding(string id, bool? exists) => SegmentPrefix + (id ?? "") + (exists == false ? MissingSegment : "");
        static string ExtractSegmentValue(string line, string[] prefixes, bool stripSemicolon, bool trim) {
            if (line == null) return null;
            var prefix = prefixes.FirstOrDefault(p => line.StartsWith(p, StringComparison.Ordinal));
            if (prefix == null) return null;
            var value = line.Substring(prefix.Length);
            if (stripSemicolon) { var end = value.IndexOf(';'); if (end >= 0) value = value.Substring(0, end); }
            else if (value.EndsWith(MissingSegment, StringComparison.Ordinal)) value = value.Substring(0, value.Length - MissingSegment.Length);
            return trim ? value.Trim() : value;
        }
        static readonly string[] SegmentPrefixOnly = { SegmentPrefix };
        internal static IReadOnlyList<string> ConstructionSegments(IEnumerable<string> bindings) =>
            (bindings ?? Enumerable.Empty<string>()).Select(line => ExtractSegmentValue(line, SegmentPrefixOnly, stripSemicolon: false, trim: false)).Where(id => id != null).ToArray();
        internal static IReadOnlyList<SelectionIdentity> TrackPickExclusions(
            TrackPickPurpose purpose, Func<IReadOnlyList<string>> constructionSegments, string markerSegment) {
            if (purpose == TrackPickPurpose.ConstructionBinding)
                return constructionSegments().Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id)).ToArray();
            if (purpose == TrackPickPurpose.MarkerBinding && !String.IsNullOrEmpty(markerSegment))
                return new[] { SelectionIdentity.Graph(SelectionKind.TrackSegment, markerSegment) };
            return Array.Empty<SelectionIdentity>();
        }
        static readonly string[] BoundPrefixes = { "Marker segment=", "Lower segment=", "Upper segment=", SegmentPrefix };
        internal static IReadOnlyList<string> BindingSlotSegments(IEnumerable<string> bindings) =>
            BoundSegments((bindings ?? Enumerable.Empty<string>()).Where(line => line != null && line.StartsWith(BoundPrefixes[0], StringComparison.Ordinal)))
                .Where(id => id.Length != 0).ToArray();
        internal static IReadOnlyList<string> BoundSegments(IEnumerable<string> bindings) =>
            (bindings ?? Enumerable.Empty<string>()).Select(line => ExtractSegmentValue(line, BoundPrefixes, stripSemicolon: true, trim: true)).Where(id => id != null).ToList();
        const string ConstructionRecovery = " On the Connections tab, select the segments of the bridge's track and click Set.";
        internal static (IReadOnlyList<InspectionProblem> Problems, string Note) ConstructionSegmentFindings(IEnumerable<string> ids, ICollection<string> known, string graphError) {
            var all = (ids ?? Enumerable.Empty<string>()).ToArray();
            var problems = all.Where(id => String.IsNullOrWhiteSpace(id) || (known != null && !known.Contains(id)))
                .Select(id => (String.IsNullOrWhiteSpace(id) ? "A construction segment has no ID."
                    : "Construction segment " + ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing, captionNamesKind: true) + ".") + ConstructionRecovery)
                .Distinct(StringComparer.Ordinal).Select(text => new InspectionProblem(text, InspectionProblemKind.ConstructionSegments)).ToArray();
            return (problems, all.Length != 0 && known == null ? "Construction segment validity unknown: " + graphError : null);
        }
        internal static (IReadOnlyList<InspectionProblem> Problems, string Note) RepairableConstructionFindings(string structure, IEnumerable<string> ids, ICollection<string> known, string graphError) =>
            structure == SceneObjects.Structure || structure == ConstructionSceneryScene.Structure ? ConstructionSegmentFindings(ids, known, graphError) : (Array.Empty<InspectionProblem>(), null);
        internal const string RepairConstructionSegments = "Repair construction segments";
        internal const string RepairConstructionSegmentsTip = "Open the Connections tab to select the segments of the bridge's track.";
        internal static bool OffersConstructionRepair(IEnumerable<InspectionProblem> problems) => problems.Any(problem => problem.Kind == InspectionProblemKind.ConstructionSegments);
        internal static bool OffersBindingRepair(IEnumerable<InspectionProblem> problems) => problems.Any(problem =>
            problem.Kind == InspectionProblemKind.MarkerBinding || problem.Kind == InspectionProblemKind.SpanBinding);
        internal const string ConstructionDependency = "Construction: the game shows or hides parts of this bridge by the construction state of its track segments.";
        internal static IReadOnlyList<string> ConstructionBindings(IEnumerable<string> ids, ICollection<string> known) =>
            (ids ?? Enumerable.Empty<string>()).Select(id => SegmentBinding(id, known == null ? (bool?)null : !String.IsNullOrWhiteSpace(id) && known.Contains(id))).ToArray();
        internal static IReadOnlyList<string> SegmentIds(string text) => (text ?? "").Split(new[] { ',', ' ', '	' }, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()).Where(id => id.Length != 0).ToArray();
        internal static string SegmentText(IEnumerable<string> ids) => String.Join(", ", (ids ?? Enumerable.Empty<string>()).OrderBy(id => id, StringComparer.Ordinal));
        internal static IReadOnlyList<string> MissingSegments(IEnumerable<string> bindings) =>
            (bindings ?? Enumerable.Empty<string>()).Where(line => line != null && line.EndsWith(MissingSegment, StringComparison.Ordinal))
                .Select(line => ExtractSegmentValue(line, BoundPrefixes, stripSemicolon: false, trim: true))
                .Where(id => !String.IsNullOrEmpty(id)).ToArray();
        // Replaces missing segments with the picked segment while keeping valid existing segments.
        internal static string AddSegment(string text, string id, IEnumerable<string> missing = null) {
            var gone = new HashSet<string>(missing ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var ids = SegmentIds(text).Where(existing => !gone.Contains(existing)).ToList();
            if (!String.IsNullOrWhiteSpace(id) && !ids.Contains(id.Trim(), StringComparer.Ordinal)) ids.Add(id.Trim());
            return String.Join(", ", ids);
        }
        internal static string SegmentsReason(string block, string text, IReadOnlyList<string> current) {
            if (block != null) return block;
            var ids = SegmentIds(text);
            if (ids.Count == 0) return "Enter at least one segment ID.";
            return current != null && new HashSet<string>(ids, StringComparer.Ordinal).SetEquals(current) ? "The field already lists the construction's current segments." : null;
        }
        internal const string SegmentDetachReason = "The construction needs track segments. Select the segments of the bridge's track instead.";
        internal static string ClearSegmentsReason(bool hasValue) => NothingToClear(hasValue, "construction segments for this object");
        internal const string SetMarkerId = "Set replacement ID", ClearMarkerId = "Clear replacement ID", RepairDuplicateId = "Repair duplicate marker ID";
        internal const string GenerateId = "Generate";
        internal const string GenerateMarkerIdTip = "Fill the field with a random, unused ID made of letters and digits. You can edit the ID.";
        internal const string SetIdOnConnections = "Set replacement ID on the Connections tab";
        internal const string SetIdOnConnectionsTip = "Open the Connections tab. In its Replacement marker ID section, enter a replacement ID and click Set replacement ID.";
        internal static bool ShowsDuplicateRepairs(string structure, bool offersRepair, bool hasReplacementId) =>
            SupportsMarkerId(structure) && (offersRepair || hasReplacementId);
        internal static string DuplicateRepairReason(bool offersRepair, string replacementIdReason, string currentId) =>
            offersRepair ? replacementIdReason
            : String.IsNullOrWhiteSpace(currentId) ? "This marker already has a replacement ID." : "This marker already uses " + ReferenceReadout.Id(ReferenceKind.Marker, currentId, ReferenceStatus.Observed) + " as its replacement ID.";
        internal static bool OffersDuplicateRepair(string structure, bool duplicateMarkerId) =>
            SupportsMarkerId(structure) && duplicateMarkerId;
        internal static string NoDetectedProblems(bool offersDuplicateRepair) => offersDuplicateRepair
            ? "None while this marker is inactive. The patcher refuses changes to its activity, binding, and track-following placement until its duplicate marker ID is repaired."
            : "None detected";
        internal static string DisclosureTip(bool longForm) => longForm
            ? "Show the short form, with paths relative to this object and grouped per object."
            : "Show the full lines, with each component's scene and full path.";
        internal const string StaleProblems = "These problems are from the last refresh and might be out of date. Click Refresh to check them again.";
        internal static string ProblemText(InspectionProblem problem, string repairedId, string segment) {
            if (repairedId == null || problem.Kind != InspectionProblemKind.MarkerBinding) return problem.Text;
            return ReferenceReadout.Id(ReferenceKind.Marker, repairedId, ReferenceStatus.Unverified) + " was the duplicate ID before the repair. "
                + (String.IsNullOrWhiteSpace(segment) ? "The marker has no track binding." : "The track binding names " + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Missing) + ".")
                + " Click Repair with guided task, or set an existing track on the Connections tab.";
        }
        internal const string ReplacementIdInstruction = "Click Generate or enter an unused ID. Enter at least one character, with no spaces at either end. The prefixes passengerStop: and flare: are reserved.";
        internal const string ReplacementIdTip = "The game registers this marker's track location under this ID. A replacement ID repairs a duplicate marker ID. The patcher doesn't check Lua scripts or other mods that look up markers by ID.";
        internal static Refusal MarkerIdUnavailableRefusal(string family, bool generic, string underlying, int sharers, bool hasValue) =>
            !generic ? new Refusal(RefusalCode.Replacement)
            : hasValue ? null
            : underlying == null ? new Refusal(RefusalCode.CurrentId)
            : sharers == 0 ? new Refusal(RefusalCode.UniqueId) : null;
        internal static string MarkerIdUnavailable(string family, bool generic, string underlying, int sharers, bool hasValue) =>
            MarkerIdUnavailableRefusal(family, generic, underlying, sharers, hasValue)?.ShortText;
        internal static string MarkerIdSetReason(string block, string text, string current) {
            if (block != null) return block;
            var problem = ReplacementMarkerIds.Problem(text);
            if (problem != null) return Sentence(problem);
            return text == current ? "The field already contains the marker's current ID." : null;
        }
        internal static string ClearMarkerIdReason(bool hasValue) => NothingToClear(hasValue, "replacement ID for this marker");
        internal static string ClearMarkerIdReason(string block, bool hasValue) => block ?? ClearMarkerIdReason(hasValue);
        internal static string SharersCaption(string underlying, string current) =>
            current == underlying ? "Also using " + ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Ambiguous)
                : "Still using " + ReferenceReadout.Id(ReferenceKind.Marker, underlying, ReferenceStatus.Observed) + ", the underlying ID";
        internal const string ConstructionSceneryOperations = "Set this controller's construction segments. Its position has no effect in the game. It stays enabled because it controls which parts of the bridge the game shows.";
        internal const string ControllerNoPlacement = "Its placement has no effect in the game", ControllerNoActivity = "The game needs it to show bridge parts";
        internal const string ConstructionHoldWarning = GameSwitchActivity.ConstructionHoldWarning;
        internal const string SwitchedOffByGame = "Yes, but currently switched off by the game";
        const string TopObjectHolds = "the root of this group has the scene ground mask";
        const string GroundMaskPrefix = "Ground mask: ";
        internal static string GroundMaskDependency(bool self, IEnumerable<string> holders, bool flattens, bool parts = true, bool group = false) {
            var names = (holders ?? Enumerable.Empty<string>()).ToArray();
            var several = !self && names.Length > 1;
            var kind = parts ? "part" : "object";
            var who = self ? (group ? TopObjectHolds : "this " + kind + " has the scene ground mask") : several ? "the " + kind + "s " + Prose.Join(names) + " have scene ground masks" : "the " + kind + " " + names.FirstOrDefault() + " has the scene ground mask";
            if (flattens) who += several ? ". At least one mask also flattens the ground" : ". The mask also flattens the ground";
            return GroundMaskPrefix + who + ". Moving " + (!self ? (group ? "this group" : "this " + kind) + " moves " + (several ? "those " + kind + "s, their masks" : "that " + kind + ", its mask") + ", and the terrain effects" : group ? "the group moves the mask and its effects on the terrain" : "this " + kind + " moves the mask and its effects on the terrain") +
                ". The patcher asks the game to rebuild terrain and vegetation at both positions.";
        }
        internal static string ModeTip(int mode, string description, string modeBlock, string fieldBlock) => Tooltip(description, modeBlock ?? (mode == NumericMode ? fieldBlock : null));
        internal static string BlockedValueTip(string block) => Tooltip(null, block);
        internal static (string Apply, string Read) NumericActionReasons(string block, string fieldReason) => (block ?? fieldReason, block);
        internal const string MarkerOperations = "Set, replace, or detach the marker's track binding. Edit placement and activity separately.";
        static readonly HashSet<string> EditableStructures = new HashSet<string>(StringComparer.Ordinal) {
            LocationSigns.Structure, BridgeScene.Structure, TrackMarkerScene.Structure, MilepostScene.Structure, CrossingCoverageScene.Structure, CrossingPadScene.Structure,
            SceneObjects.Structure, ChildObjects.Structure, StationMapIconRules.Structure, SpawnPoints.Structure,
            ExistingEquipmentScene.MastStructure, ExistingEquipmentScene.BellStructure, ConstructionSceneryScene.Structure, CrossingObjectScene.Structure };
        internal static bool SupportsMarkerId(string structure) => ModObjects.IsSceneMarker(structure) || structure == StarterPlacementScene.Structure;
        internal static bool TakesMarkerId(TargetIdentity identity) => SupportsMarkerId(identity?.Structure);
        internal static bool EditableStructure(string structure) => structure != null && EditableStructures.Contains(structure);
        internal static bool EditsCoverage(TargetIdentity identity) => identity?.Structure == CrossingCoverageScene.Structure;
        internal static bool HoldsGroundMask(IEnumerable<string> dependencies) => dependencies?.Any(line => line != null && line.StartsWith(GroundMaskPrefix, StringComparison.Ordinal)) == true;
        internal static string LakeSurfaceDependency(bool batched) => batched
            ? "The lake surface is part of a static batch, so it can't be moved. Native lake masks and rivers shape and color the terrain. Edit them in the native map editor."
            : "The lake surface moves with this object. Native lake masks and rivers shape and color the terrain. Edit them in the native map editor.";
        internal static string StorageName(string industry, string load, string industryComponentId, string loadId) =>
            !String.IsNullOrWhiteSpace(industry) && !String.IsNullOrWhiteSpace(load) ? Lower(load) + " storage of " + industry : "storage of load " + loadId + " at industry component " + industryComponentId;
        static string Lower(string word) => word.Length > 1 && Char.IsUpper(word[1]) ? word : Char.ToLowerInvariant(word[0]) + word.Substring(1);
        internal static string NotYetSupported(string kind) => NotYetSupportedPrefix + kind + " cannot be edited";
        internal static Refusal GroupInspectionOnlyRefusal(SceneObjectVerdict verdict, string family) {
            if (verdict?.Disposition == GroupDisposition.Group) return null;
            if (verdict?.ReasonIsSentence == true) return new Refusal(verdict.RefusalCode != RefusalCode.None ? verdict.RefusalCode : RefusalCode.Structure, NotEditableAsGroupPrefix + verdict.Reason);
            return new Refusal(RefusalCode.Family, NotYetSupported(verdict?.Reason ?? "this " + family.ToLowerInvariant()));
        }
        internal static string NotEditableAsGroup(string inspectionOnly) =>
            inspectionOnly != null && inspectionOnly.StartsWith(NotEditableAsGroupPrefix, StringComparison.Ordinal) ? inspectionOnly.Substring(NotEditableAsGroupPrefix.Length) : null;
        internal static Refusal InspectionOnlyRefusal(string family, bool supportedKind) =>
            supportedKind || SceneFamilies.Parse(family) == FamilyId.BridgeConstruction ? null : new Refusal(RefusalCode.Family, NotYetSupported("Objects listed under " + family));
        internal static SelectionIdentity Followed(TrackFollowing following) =>
            following == null ? null
            : following.Anchor.Node != null ? SelectionIdentity.Graph(SelectionKind.TrackNode, following.Anchor.Node)
            : SelectionIdentity.Graph(SelectionKind.TrackSegment, following.Anchor.Location.Segment);
        internal static readonly string[] PlacementGroups = { "Position", "Rotation" }, PlacementUnits = { "m", "deg" }, Axes = { "X", "Y", "Z" };
        internal static string GroupCaption(string caption, string unit, bool editable) => editable && unit != null ? caption + " (" + unit + ")" : caption;
        internal static bool HasBoxLabels(IReadOnlyList<string> labels) => labels.Count > 1;
        internal static string RunningLine(IReadOnlyList<string> labels, IReadOnlyList<string> values, string unit) =>
            String.Join("  ", labels.Select((label, i) => (HasBoxLabels(labels) ? label + " " : "") + (i < values.Count && !String.IsNullOrWhiteSpace(values[i]) ? values[i].Trim() : "-"))) + (unit == null ? "" : " (" + unit + ")");
        internal static string EditReason(SceneObservation entry) {
            if (entry == null) return EditReasons.State;
            if (entry.Refusal != null) return EditReasons.Short(entry.Refusal);
            return String.IsNullOrWhiteSpace(entry.Operations) ? EditReasons.State : EditReasons.Structure;
        }
        const string NotYetSupportedPrefix = "Not yet supported: ", NotEditableAsGroupPrefix = "Not editable as a group: ";
        internal static string InspectionOnlyLine(string reason) => "Inspection only: " + Sentence(reason);
        internal static string Number(double value) => ShownNumber.Text(value);
        static bool TryParseNumber(string text, out double value) =>
            Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        // Preserve exact own value when field text matches formatted display so rounding causes no spurious edit.
        internal static bool Entered(string text, double own, out double value, double? shown = null) {
            var entered = (text ?? "").Trim();
            if (entered == Number(shown ?? own)) { value = own; return true; }
            return TryParseNumber(entered, out value);
        }
        internal const string SegmentLengthKey = "segment length";
        // Track ends are lowercase ("a"/"b") to match scene patch file format.
        internal static string Shown(string key, string value) =>
            key == "end" ? (value ?? "").ToLowerInvariant() :
            (key == "distance" || key == "from" || key == "to" || key == SegmentLengthKey) && TryParseNumber(value, out var number) ? Number(number) : value;
        internal static bool MarkerBeforeLabel(bool onShownMarker) => onShownMarker;
        internal static int DrawRank(bool detailed, bool strong) => strong ? 2 : detailed ? 1 : 0;
        internal const float RowFill = .45f;
        internal const float InactiveAlpha = .4f;
        internal static string ChoiceLog(string forObject, string problem, IReadOnlyList<string> offers) =>
            LogLine("World choice", forObject, problem + (offers == null || offers.Count < 2 ? "" : " Candidates: " + String.Join("; ", offers.Select((label, i) => (i + 1) + " " + ChoiceLabel(label, offers, 80)))));
        internal static string ChoiceConfirmedLog(string forObject, string label) =>
            LogLine("World choice", forObject, "Confirmed choice: " + label + ".");
        internal const string PartFamily = "Part";
        internal const string GroupFamily = "Group";
        internal static string ShownFamily(SceneObservation entry) {
            if (entry == null) return null;
            switch (entry.FamilyId) {
                case FamilyId.ChildObject: return PartFamily;
                case FamilyId.SceneObject: return GroupFamily;
                default: return entry.Family;
            }
        }
        // Flag trackside scene objects so users do not mistake them for native track groups.
        internal static bool TrackSide(ComplexKind kind, string category, BridgeKind bridge) =>
            kind == ComplexKind.GradeCrossingSetup || kind == ComplexKind.RailBridgeConstruction
            || (kind == ComplexKind.SceneObject && (category == SceneObjectCategories.GradeCrossing || category == SceneObjectCategories.StationBuilding || (category == SceneObjectCategories.Bridge && bridge == BridgeKind.Rail)));
        internal static string GroupLine(bool trackSide) => "Group of scene objects" + (trackSide ? ", not a track group" : "");
        internal static string GroupMarkerText(string name, bool trackSide) => (String.IsNullOrEmpty(name) ? "" : name + "\n") + GroupLine(trackSide);
        internal const string SelectGroupTip = "Inspect this part's group of scene objects.";
        internal static string CandidateLabel(SceneObservation entry) =>
            ShownFamily(entry) + ": " + entry.Identity.Path + (entry.Active ? "" : " [inactive]");
        // Placement gizmo yields to active native pointer tool; pad binding edit always blocks.
        internal static bool GizmoBlocksWorld(bool gizmoShown, bool padBlocks, bool nativeToolOwnsPointer) =>
            padBlocks || gizmoShown && !nativeToolOwnsPointer;
        internal static bool BlocksPickable(bool gizmoBlocks, bool activation, bool editOpen, bool overlayShielded) =>
            gizmoBlocks || activation && (editOpen || overlayShielded);
        internal static bool BlocksBoxSelect(bool editOpen, bool gizmoDragging, bool padBlocks) =>
            editOpen || gizmoDragging || padBlocks;
        internal static void SetBoxEditLock(ref bool editOpen, bool open, Action cancelDrag) {
            if (editOpen == open) return;
            editOpen = open;
            if (open) cancelDrag();
        }
        // Input can become available frames after the Map Editor opens (e.g. after reload).
        internal static bool BuildsPresentation(bool presentationStands, bool inputAvailable, bool buildFailed) =>
            !presentationStands && inputAvailable && !buildFailed;
        internal static string InventoryRead(bool inspectedGone) =>
            "The last full read included the inventory and the supplied definitions. It made no changes." + (inspectedGone ? " The inspected object is no longer present." : "");
        internal static float RevealOffset(float current, float top, float bottom, float view, float content) {
            var offset = top < current ? top : bottom > current + view ? Math.Min(top, bottom - view) : current;
            return Math.Max(0, Math.Min(offset, Math.Max(0, content - view)));
        }
        internal static string RevealLog(float[] distances) {
            if (distances == null) return "The opened form wasn't scrolled into view: no scroll region holds it.";
            var moved = Math.Abs(distances[1] - distances[0]) > 0.5f;
            return (moved ? "Scrolled the opened form into view: from " + Number(distances[0]) + " to " + Number(distances[1]) : "The opened form is in view already at " + Number(distances[0]))
                + ". Form " + Number(distances[2]) + " to " + Number(distances[3]) + ", view " + Number(distances[4]) + " of " + Number(distances[5]) + ".";
        }
        internal const string CrossingControllerOperations = "Move or rotate the whole grade-crossing setup. Its masts, lights, gates, and bell move together, and its crossing pads and detection spans stay in place. Set which tracks each circuit detects or detach the circuit. Add detection for extra tracks. Choose a bell sound for the crossing.";
        internal const string BellNoRotation = "A bell's sound has no direction";
        internal static Refusal RotationRefusal(string structure) => structure == ExistingEquipmentScene.BellStructure ? new Refusal(RefusalCode.BellNoRotation, BellNoRotation) : null;
        internal static string RotationBlock(string structure) => RotationRefusal(structure)?.ShortText;
        internal static Refusal SpanInspectionOnlyRefusal(bool controllerHolds) => InspectionOnlyRefusal(FamilyId.TrackSpan.ToFamilyName(), controllerHolds);
        internal const string MastOperations = "Move, rotate, enable, or disable this mast. Its light and gate move, rotate, and are enabled or disabled together. They keep the same connection to the crossing controller, which continues to control them.";
        internal const string BellOperations = "Move, enable, or disable this bell. The crossing controller continues to control when it rings. A bell's sound has no direction, so rotation does not apply to it.";
        internal const string DetectionSpanOperations = NotEditablePrefix + "A span's track locations determine its position, so you cannot set its placement. To change which tracks the crossing detects, use its controller's Connections tab.";
        internal const string DetectionSpanNoBinding = EditReasons.Crossing;
        internal const string NoTrackBinding = "Only markers, mileposts and pads use bindings";
        internal static string NoBindingReason(SceneObservation entry) => entry?.HolderPath != null ? DetectionSpanNoBinding : NoTrackBinding;
        internal static readonly string[] EquipmentGuide = { "Why this equipment cannot be edited", "moving-crossing-equipment.md#refusal-reasons" };
        internal static bool RefusedEquipment(FamilyId family, string operations) =>
            (family == FamilyId.CrossingMast || family == FamilyId.CrossingBell) && Refusal(operations) != null;
        internal static bool RefusedEquipment(string family, string operations) => RefusedEquipment(SceneFamilies.Parse(family), operations);
        internal static string InspectorEditBlock(bool editable, SceneObservation entry) => editable ? null : EditReason(entry);
        internal const string EquipmentSwitched = EditReasons.Camera;
        internal static bool ShowsCurrentRelations(bool confirmedShown) => !confirmedShown;
        internal static string SegmentLength(string segment, double? length) =>
            String.IsNullOrWhiteSpace(segment) ? null : length == null ? "Segment not found" : "Segment length " + Number(length.Value) + " m";
        internal const string SegmentLengthTip = "Shows the length of the segment you entered. Distance counts from the End you enter and can range from 0 to the full length.";
        internal static string MarkedEnds(bool fieldEdited, bool dragging, string segment) =>
            (fieldEdited || dragging) && !String.IsNullOrWhiteSpace(segment) ? segment.Trim() : null;
        internal static string EndMark(string end, string segment) =>
            "End " + (end ?? "").ToUpperInvariant() + " of " + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Observed);
        internal static bool ShowsPadGizmo(bool pad, bool connections, bool editable, bool choicePending, bool guided) =>
            pad && connections && editable && !choicePending && !guided;
        internal const string PadGizmoDragging = "Release to bind the pad here. Press Escape to keep its current binding.";
        internal static bool PadGizmoBlocks(bool handleUnderPointer, bool dragging, bool fieldEdited) => handleUnderPointer || dragging || fieldEdited;
        internal static bool ReleasePad(string[] fields, string[] before, TrackLocation start, TrackLocation released, Action bind) {
            if (released == null || PadDistance.Same(released, start) || !EnteredEditValues.FillTrackLocation(fields, released)) {
                if (before != null) Array.Copy(before, fields, fields.Length);
                return false;
            }
            bind();
            return true;
        }
        // Game builds pads from end a, so end-b entries convert to end-a for storage.
        static bool IsPadEndBOnSegment(string end, double distance, double? length) =>
            end == "b" && length != null && distance >= 0 && distance <= length.Value + 0.001;
        internal const string PadStoredFromEndA = "Pad bindings use End a.";
        internal static string PadEndNote(IReadOnlyList<string> fields, double? length) {
            var end = (fields?.Count > 1 ? fields[1] : null)?.Trim().ToLowerInvariant();
            if (fields == null || fields.Count < 3 || !TryParseNumber((fields[2] ?? "").Trim(), out var distance) || !IsPadEndBOnSegment(end, distance, length))
                return PadStoredFromEndA;
            return "Same place, stored as End a, " + Number(PadDistance.FromEndA(new TrackLocation("", "b", distance), length.Value).Distance) + " m.";
        }
        internal static TrackLocation StoredBinding(TrackLocation entered, bool pad, double? length) =>
            pad && entered != null && IsPadEndBOnSegment(entered.End, entered.Distance, length)
                ? PadDistance.FromEndA(entered, length.Value) : entered;
        internal static bool DefaultEnd(string[] fields) {
            if (fields == null || fields.Length < 3 || String.IsNullOrWhiteSpace(fields[0]) || !String.IsNullOrWhiteSpace(fields[1])) return false;
            fields[1] = "a";
            return true;
        }
        internal static string PadGizmoState(bool dragging) => dragging ? PadGizmoDragging : "Drag the gizmo to move the pad along the track.";
        internal const string PadFollowsTrack = "Placed by its track binding";
        internal const string MilepostOperations = "Move, rotate, enable, or disable the milepost. You can also set, replace, or detach its track binding. The model and displayed mile value stay the same.";
        internal const string PadOperations = "The pad moves only when you change its track location. The game rebuilds it along the track. Enable or disable it separately.";
        // Numbers compare numerically; identifiers in exact compare case-sensitively (e.g. segment IDs).
        internal static bool SameFields(IReadOnlyList<string> entered, IReadOnlyList<string> current, params int[] exact) {
            if (entered == null || current == null || entered.Count != current.Count) return false;
            for (var i = 0; i < entered.Count; i++) {
                string a = (entered[i] ?? "").Trim(), b = (current[i] ?? "").Trim();
                if (exact != null && Array.IndexOf(exact, i) >= 0) { if (!String.Equals(a, b, StringComparison.Ordinal)) return false; continue; }
                if (TryParseNumber(a, out var x) && TryParseNumber(b, out var y)) { if (x != y) return false; }
                else if (!String.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        internal static readonly int[] BindingIds = { 0 };
        internal static string FieldReason(string block, IReadOnlyList<string> entered, IReadOnlyList<string> current, string same, params int[] exact) =>
            block ?? (SameFields(entered, current, exact) ? same : null);

        internal static bool NumericEditBlocksWorld(bool focused, IReadOnlyList<string> entered, IReadOnlyList<string> current) =>
            focused || !SameFields(entered, current);
        internal const string SamePlacement = "The fields already show the object's current placement.", SameBinding = "The fields already show the marker's current binding.", AlreadyDetached = "The marker is detached already.",
            SameLocation = "The fields already show the marker's current track location.", SameActivity = "The object already has the selected enabled or disabled state.";
        internal static string EditResult(string action, bool unchanged, bool reverted, string completed) =>
            unchanged ? UnchangedResult
            : reverted ? action + " completed. The value equals the object's value without this mod, so the modification no longer sets it."
            : completed ?? action + " completed.";
        internal const string SelectInstruction = "Select an object in the outliner or click Select in world.";
        internal static (string Caption, string Reason) EntryStatus(bool open, string reloadRequirement) =>
            reloadRequirement != null ? ("Scene Patcher: reload", reloadRequirement) : ("Scene Patcher", open ? "Close the Scene Patcher window." : "Open the Scene Patcher window.");
        internal static string WithoutSource(string source, string text) =>
            source != null && text.StartsWith(source + " ", StringComparison.OrdinalIgnoreCase) ? text.Substring(source.Length + 1) : text;
        internal static string ChoiceTag(string word, int number, int offers) => offers > 1 && number > 0 ? word + " " + number : word;
        internal static string ChoiceLine(string word, int number, int offers, SelectionIdentity identity) =>
            Sentence(ChoiceTag(word, number, offers) + ": " + ReferenceReadout.Selection(identity, ReferenceStatus.Observed));
        internal static bool ClearsInspection(object inspected, object clicked) => inspected != null && ReferenceEquals(inspected, clicked);
        internal static string ChoiceLabel(string label, IEnumerable<string> offered, int? length = 40, SceneObservation observation = null) {
            if (label == null) return "";
            var text = label;
            if (Split(label, out var family, out var segments, out var inactive)) {
                var observedPath = observation?.Identity.Path;
                var visibleName = observation?.DisplayName;
                // Prepending wrapper parents to distinct presentation names would hide them on truncation; list numbers disambiguate.
                if (observedPath != null && visibleName != observedPath.Substring(observedPath.LastIndexOf('/') + 1))
                    text = visibleName + (inactive ? " [inactive]" : "") + " (" + family + ")";
                else {
                    var depth = 1;
                    var others = new List<string[]>();
                    foreach (var other in offered ?? new string[0])
                        if (other != null && other != label && Split(other, out _, out var path, out _)) others.Add(path);
                    while (depth < segments.Length && others.Exists(path => Tail(path, depth) == Tail(segments, depth))) depth++;
                    text = Tail(segments, depth) + (inactive ? " [inactive]" : "") + " (" + family + ")";
                }
            }
            return length is int limit && text.Length > limit ? text.Substring(0, Math.Max(1, limit - 3)) + "..." : text;
        }
        static bool Split(string label, out string family, out string[] segments, out bool inactive) {
            family = null; segments = null; inactive = false;
            var colon = label.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) return false;
            family = label.Substring(0, colon);
            var path = label.Substring(colon + 2);
            const string suffix = " [inactive]";
            if (path.EndsWith(suffix, StringComparison.Ordinal)) { inactive = true; path = path.Substring(0, path.Length - suffix.Length); }
            segments = path.Split('/');
            return segments.Length != 0 && segments[segments.Length - 1].Length != 0;
        }
        static string Tail(string[] segments, int count) => String.Join("/", segments, Math.Max(0, segments.Length - count), Math.Min(count, segments.Length));
        // Row prefix order: "!" problem, "×" failed mod or "*" changed (never unsaved), "+" added.
        internal static string RowMarkers(bool problem, bool changed, bool added, FailureKind? failure = null) => (problem ? "!" : "") + (failure != null ? "×" : ShowsChanged(changed, added) ? "*" : "") + (added ? "+" : "");
        static bool ShowsChanged(bool changed, bool added) => changed && !added;
        internal static FailureKind? ShownFailure(bool changed, FailureKind? failure) => changed ? failure : null;
        internal static string FailureTooltipLine(FailureKind failure) => "This mod's modification of this object is " + (failure == FailureKind.Refused ? "refused" : "not applied") + ". The Changes tab gives the reason.";
        internal sealed class Badge {
            internal Badge(string text, string color) { Text = text; Color = color; }
            internal string Text { get; }
            internal string Color { get; }
            internal string Markup => "<color=" + Color + "><b><size=90%>" + Text + "</size></b></color>";
        }
        internal static readonly Badge Changed = new Badge("* CHANGED", Amber), Added = new Badge("+ ADDED", Green), Refused = new Badge("× REFUSED", Red), NotApplied = new Badge("× NOT APPLIED", Red);
        internal static List<T> StateParts<T>(T family, T inactive, IEnumerable<T> badges, T inspectionOnly, T problems) where T : class {
            var parts = new List<T>(badges ?? Enumerable.Empty<T>());
            foreach (var part in new[] { problems, family, inactive, inspectionOnly }) if (part != null) parts.Add(part);
            return parts;
        }
        internal const string SearchTitle = "Search objects", SearchTip = "Show only the objects whose name, path, family, binding IDs, dependencies, or problems contain the text you type.";
        internal static IReadOnlyList<Badge> Badges(bool changed, bool added, FailureKind? failure = null) {
            var badges = new List<Badge>();
            if (failure != null) badges.Add(failure == FailureKind.Refused ? Refused : NotApplied);
            else if (ShowsChanged(changed, added)) badges.Add(Changed);
            if (added) badges.Add(Added);
            return badges;
        }
    }
    // Screen pixel coords (y down); scale is pixels per canvas unit.
    internal static class PanelPlacement {
        // Canvas units; minimum height plus ~4 field rows.
        internal const float FallbackBelow = 600;
        internal struct Area {
            internal float X, Y, Width, Height;
            internal bool TopRight;
        }
        internal const float HelpWidth = 610;
        internal const float HelpMargin = 8;
        internal static Area HelpSize(Func<float, float> contentHeight, float screenHeight, float frame, float minimumHeight) {
            var most = Math.Max(minimumHeight, screenHeight - frame - 2 * HelpMargin);
            return new Area { Width = HelpWidth, Height = Math.Max(minimumHeight, Math.Min(contentHeight(HelpWidth), most)) };
        }
        internal static Area HelpPlace(float panelLeft, float panelRight, float width, float height, float screenWidth, float screenHeight, float gap, Area? titleBar) =>
            Beside(panelLeft, panelRight, gap, width, height, screenWidth, screenHeight, gap, titleBar);
        internal static Area Beside(float panelLeft, float panelRight, float anchorTop, float width, float height, float screenWidth, float screenHeight, float gap) {
            float x;
            if (panelRight + gap + width <= screenWidth) x = panelRight + gap;
            else if (panelLeft - gap - width >= 0) x = panelLeft - gap - width;
            else x = screenWidth - panelRight >= panelLeft ? Math.Max(0, screenWidth - width) : 0;
            var y = Math.Max(0, Math.Min(anchorTop, screenHeight - height));
            return new Area { X = x, Y = y, Width = width, Height = height };
        }
        internal static Area Beside(float panelLeft, float panelRight, float anchorTop, float width, float height, float screenWidth, float screenHeight, float gap, Area? titleBar) {
            var area = Beside(panelLeft, panelRight, anchorTop, width, height, screenWidth, screenHeight, gap);
            if (!(titleBar is Area bar) || bar.Width <= 0 || bar.Height <= 0) return area;
            var overlaps = area.X < bar.X + bar.Width && area.X + area.Width > bar.X && area.Y < bar.Y + bar.Height && area.Y + area.Height > bar.Y;
            if (!overlaps) return area;
            area.Y = Math.Min(bar.Y + bar.Height + gap, screenHeight);
            area.Height = Math.Max(0, Math.Min(area.Height, screenHeight - area.Y));
            return area;
        }
        // Mirrors Window.ClampToParentBounds with 0.5px rounding slack.
        internal static Area? Within(Area current, float screenWidth, float screenHeight) {
            if (current.Width <= 0 || current.Height <= 0) return null;
            const float slack = 0.5f;
            if (current.X >= -slack && current.Y >= -slack && current.X + current.Width <= screenWidth + slack && current.Y + current.Height <= screenHeight + slack) return current;
            float width = Math.Min(current.Width, screenWidth), height = Math.Min(current.Height, screenHeight);
            return new Area { X = Math.Max(0, Math.Min(current.X, screenWidth - width)), Y = Math.Max(0, Math.Min(current.Y, screenHeight - height)), Width = width, Height = height };
        }
        internal static Area Default(float screenWidth, float screenHeight, float scale, float mapEditorLeft, float mapEditorWidth, float mapEditorBottom, float topRightBottom,
            float defaultWidth, float defaultHeight, float minimumHeight) {
            float width = defaultWidth * scale, x = 0, top = screenHeight - defaultHeight * scale;
            if (mapEditorWidth > 0) { x = mapEditorLeft; width = Math.Max(width, mapEditorWidth); top = mapEditorBottom; }
            width = Math.Min(width, screenWidth);
            var below = screenHeight - top;
            var minimum = minimumHeight * scale;
            // Choose the default side using the Map Editor's height at UI scale 1. Keep the actual window below it
            // only when the scaled minimum fits there.
            var belowAtDefaultScale = screenHeight - mapEditorBottom / scale;
            if (mapEditorWidth > 0 && (belowAtDefaultScale < FallbackBelow || below < minimum)) {
                var remaining = screenHeight - topRightBottom;
                var height = Math.Max(minimum, Math.Min(remaining, Math.Max(defaultHeight * scale, below)));
                height = Math.Min(height, screenHeight);
                return new Area { X = screenWidth - width, Y = Math.Min(topRightBottom, screenHeight - height), Width = width, Height = height, TopRight = true };
            }
            if (below < minimum) { below = Math.Min(minimum, screenHeight); top = screenHeight - below; }
            return new Area { X = Math.Max(0, Math.Min(x, screenWidth - width)), Y = Math.Max(0, top), Width = width, Height = below };
        }
        internal static float OccupiedBelow(float columnLeft, float columnRight, IEnumerable<Area> occupied, float limit) {
            var rectangles = new List<Area>(occupied);
            var edge = 0f;
            for (var moved = true; moved;) {
                moved = false;
                foreach (var r in rectangles) {
                    if (r.Width <= 0 || r.Height <= 0 || r.X >= columnRight || r.X + r.Width <= columnLeft) continue;
                    if (r.Y > edge + 1 || r.Y + r.Height <= edge || r.Y + r.Height > limit) continue;
                    edge = r.Y + r.Height; moved = true;
                }
            }
            return edge;
        }
    }
}
