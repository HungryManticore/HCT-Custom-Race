using System;
using System.Collections.Generic;
using Aquiris.HorizonChase.Data;
using Aquiris.HorizonChase.Model.Game;
using Aquiris.HorizonChase.NewUI;
using Aquiris.HorizonChase.NewUI.Component;
using InControl;
using UnityEngine;
using UnityEngine.EventSystems;

namespace HCTCustomRace
{
    /// <summary>
    /// The Custom Race screen: a column of "&lt; option &gt;" rows on the left, the track map on the right.
    /// Drawn on top of the mode-selection menu; works with keyboard, controller and mouse.
    /// </summary>
    public class CustomRaceMenu : MonoBehaviour
    {
        private static CustomRaceMenu _instance;

        internal static bool ReopenOnModeSelection;

        private static bool _open;
        private static int _openedFrame = -100;
        private static int _closedFrame = -100;

        /// <summary>While true the game's own menu input is ignored.</summary>
        internal static bool BlocksGameInput
        {
            get { return _open || Time.frameCount - _closedFrame <= 3; }
        }

        private int _groupIndex;
        private int _trackIndex;
        private int _row;           // index into VisibleRows

        // Option values
        private int _laps;          // 0 = default
        private int _opponents = 19;
        private int _difficulty;    // 0 Easy, 1 Medium, 2 Hard
        private int _conditionIndex;

        private const int RowLocation = 0, RowTrack = 1, RowConditions = 2, RowLaps = 3, RowOpponents = 4,
                          RowDifficulty = 5, RowCars = 6, RowStart = 8;
        private bool _sennaRoster;

        /// <summary>The Senna Forever roster needs the DLC, at least one car and a single player.</summary>
        private static bool SennaRosterAvailable
        {
            get
            {
                return StaticData.NumPlayers <= 1 && TrackCatalog.SennaOwned;
            }
        }

        private bool UseSennaRoster
        {
            get { return _sennaRoster && SennaRosterAvailable; }
        }

        private List<int> VisibleRows
        {
            get
            {
                List<int> rows = new List<int> { RowLocation, RowTrack, RowConditions, RowLaps, RowOpponents, RowDifficulty, RowCars };
                rows.Add(RowStart);
                return rows;
            }
        }

        private int CurrentRowId
        {
            get
            {
                List<int> rows = VisibleRows;
                return rows[Mathf.Clamp(_row, 0, rows.Count - 1)];
            }
        }
        private static readonly UserProfile.ETournamentMode[] Difficulties =
        {
            UserProfile.ETournamentMode.Easy, UserProfile.ETournamentMode.Medium, UserProfile.ETournamentMode.Hard
        };

        private EventSystem _disabledEventSystem;

        private ModeSelectionViewModel _modeSelection;

        // Key repeat
        private float _repeatTimer;
        private int _lastDir;

        private void Awake()
        {
            _instance = this;
        }

        // ---- Static entry points -------------------------------------------------------------

        internal static void OnModeSelectionEnabled(ModeSelectionViewModel vm)
        {
            if (_instance == null)
            {
                return;
            }
            _instance._modeSelection = vm;
            if (Plugin.InjectMenuButton.Value)
            {
                MenuButtonInjector.TryInject(vm);
            }
            GameFonts.Capture(vm);
            _instance._title = null; // rebuild styles with the captured fonts
            _instance._ribbonText = null;
            _instance._pillStyle = null;
            if (ReopenOnModeSelection)
            {
                ReopenOnModeSelection = false;
                _instance.StartCoroutine(_instance.OpenAfterDelay());
            }
        }

        private System.Collections.IEnumerator OpenAfterDelay()
        {
            // Let the menu finish its enter animation and focus logic first (it selects an entry).
            float waited = 0f;
            while (waited < 3f)
            {
                yield return null;
                waited += Time.unscaledDeltaTime;
                EventSystem es = EventSystem.current;
                if (waited > 0.5f && es != null && es.currentSelectedGameObject != null)
                {
                    break;
                }
            }
            yield return new WaitForSecondsRealtime(0.2f);
            if (UIStateManager.IsStateActive("MODE_SELECTION"))
            {
                Open();
            }
        }

        internal static bool IsOurButtonSelected()
        {
            EventSystem es = EventSystem.current;
            return es != null && MenuButtonInjector.Button != null &&
                   es.currentSelectedGameObject == MenuButtonInjector.Button;
        }

        internal static void Open()
        {
            if (_instance == null || _open || NativeMenu.IsActive)
            {
                return;
            }
            if (NativeMenu.TryOpen(_instance))
            {
                return;
            }
            _instance.DoOpen();
        }

        /// <summary>Back from the car selection screens: straight to the Custom Race screen.</summary>
        internal static void ReturnToMenu()
        {
            if (_instance != null && NativeMenu.TryOpen(_instance))
            {
                return;
            }
            ReopenOnModeSelection = true;
            UIStateManager.ChangeState("MODE_SELECTION");
        }

        private void DoOpen()
        {
            try
            {
                TrackCatalog.Build();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Could not build the track list: " + e);
                return;
            }
            if (TrackCatalog.Groups == null || TrackCatalog.Groups.Count == 0)
            {
                Plugin.Log.LogError("No tracks found.");
                return;
            }

            LoadRememberedSettings();

            _open = true;
            _openedFrame = Time.frameCount;
            _row = 0;

            // Keep the game's EventSystem running (its menus expect EventSystem.current to exist),
            // but stop it from moving or submitting, and stop clicks reaching the menu underneath.
            EventSystem es = EventSystem.current;
            if (es != null)
            {
                _disabledEventSystem = es;
                _hadNavigation = es.sendNavigationEvents;
                es.sendNavigationEvents = false;
            }
            _disabledRaycasters.Clear();
            foreach (UnityEngine.UI.GraphicRaycaster r in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.GraphicRaycaster>())
            {
                if (r.enabled)
                {
                    r.enabled = false;
                    _disabledRaycasters.Add(r);
                }
            }
        }

        private bool _hadNavigation = true;
        private readonly List<UnityEngine.UI.GraphicRaycaster> _disabledRaycasters = new List<UnityEngine.UI.GraphicRaycaster>();

        private void Close()
        {
            Close(true);
        }

        private void Close(bool reselectButton)
        {
            if (!_open)
            {
                return;
            }
            _open = false;
            _closedFrame = Time.frameCount;
            SaveSettings();
            // Re-enable the game's menu input a few frames later so the key that closed this
            // menu isn't also handled by the screen underneath.
            StartCoroutine(ReenableEventSystem(_disabledEventSystem, reselectButton));
            _disabledEventSystem = null;
        }

        private System.Collections.IEnumerator ReenableEventSystem(EventSystem es, bool reselectButton)
        {
            for (int i = 0; i < 4; i++)
            {
                yield return null;
            }
            foreach (UnityEngine.UI.GraphicRaycaster r in _disabledRaycasters)
            {
                if (r != null) { r.enabled = true; }
            }
            _disabledRaycasters.Clear();
            if (es != null)
            {
                es.enabled = true;
                es.sendNavigationEvents = true;
                if (reselectButton && MenuButtonInjector.Button != null && UIStateManager.IsStateActive("MODE_SELECTION"))
                {
                    // Make sure the mode list accepts input again, then focus our entry.
                    foreach (CanvasGroup g in MenuButtonInjector.Button.GetComponentsInParent<CanvasGroup>(true))
                    {
                        if (!g.interactable || !g.blocksRaycasts)
                        {
                            Plugin.Log.LogInfo("Re-enabled input on '" + g.name + "'.");
                            g.interactable = true;
                            g.blocksRaycasts = true;
                        }
                        if (g.alpha < 1f)
                        {
                            g.alpha = 1f;
                        }
                    }
                    es.SetSelectedGameObject(null);
                    es.SetSelectedGameObject(MenuButtonInjector.Button);
                }
            }
        }

        // ---- Settings ----------------------------------------------------------------------

        private void LoadRememberedSettings()
        {
            int g, t;
            TrackCatalog.FindTrack(Plugin.LastRaceId.Value, out g, out t);
            _groupIndex = Mathf.Clamp(g, 0, TrackCatalog.Groups.Count - 1);
            _trackIndex = Mathf.Clamp(t, 0, Math.Max(0, CurrentGroup.Tracks.Count - 1));
            _laps = Mathf.Clamp(Plugin.LastLaps.Value, 0, 99);
            _opponents = Mathf.Clamp(Plugin.LastOpponents.Value, 0, MaxOpponents);
            _difficulty = Math.Max(0, Array.FindIndex(Difficulties, d => d.ToString() == Plugin.LastDifficulty.Value));
            _conditionIndex = Math.Max(0, TrackCatalog.Conditions.FindIndex(c => c.Key == Plugin.LastCondition.Value));
            SennaRoster.Reset();
            _sennaRoster = Plugin.LastSennaRoster.Value;
        }

        private void SaveSettings()
        {
            TrackEntry t = CurrentTrack;
            if (t != null)
            {
                Plugin.LastRaceId.Value = t.Key;
            }
            Plugin.LastLaps.Value = _laps;
            Plugin.LastOpponents.Value = _opponents;
            Plugin.LastDifficulty.Value = Difficulties[_difficulty].ToString();
            Plugin.LastCondition.Value = TrackCatalog.Conditions[_conditionIndex].Key;
            Plugin.LastSennaRoster.Value = _sennaRoster;
        }

        private static int MaxOpponents
        {
            get { return Math.Max(0, StaticData.NumRacers - StaticData.NumPlayers); }
        }

        private TrackGroup CurrentGroup
        {
            get { return TrackCatalog.Groups[Mathf.Clamp(_groupIndex, 0, TrackCatalog.Groups.Count - 1)]; }
        }

        private TrackEntry CurrentTrack
        {
            get
            {
                TrackGroup g = CurrentGroup;
                if (g.Tracks.Count == 0)
                {
                    return null;
                }
                return g.Tracks[Mathf.Clamp(_trackIndex, 0, g.Tracks.Count - 1)];
            }
        }

        // ---- Start the race ----------------------------------------------------------------

        private void StartRace()
        {
            CustomRaceSettings s = BuildSettings();
            if (s == null)
            {
                return;
            }
            Close(true);
            StartCoroutine(StartRaceDelayed(s));
        }

        private CustomRaceSettings BuildSettings()
        {
            TrackEntry track = CurrentTrack;
            if (track == null)
            {
                return null;
            }
            ConditionOption cond = TrackCatalog.Conditions[_conditionIndex];
            CustomRaceSettings s = new CustomRaceSettings
            {
                Race = track.Race,
                Laps = _laps > 0 ? _laps : (track.Extra != null && track.Extra.EditNumberOfLaps ? track.Extra.NumberOfLaps : 0),
                Opponents = Mathf.Clamp(_opponents, 0, MaxOpponents),
                Difficulty = Difficulties[_difficulty],
                SkyClip = TrackCatalog.PickClip(cond, track.Race) ?? SummerVibes.Sky(track.Extra),
                Extra = track.Extra,
                ConditionLabel = cond.Label,
                IsSenna = track.IsSenna,
                SennaRoster = UseSennaRoster
            };
            return s;
        }

        // ---- Model for the native screen ---------------------------------------------------

        internal List<int> NativeRowIds()
        {
            return VisibleRows;
        }

        internal static bool IsStartRow(int rowId)
        {
            return rowId == RowStart;
        }

        internal string NativeLabel(int rowId)
        {
            return RowLabel(rowId);
        }

        internal TrackEntry NativeTrack
        {
            get { return CurrentTrack; }
        }

        internal void NativeLoad()
        {
            LoadRememberedSettings();
        }

        internal void NativeSave()
        {
            SaveSettings();
        }

        internal void NativeStart()
        {
            SaveSettings();
            CustomRaceSettings s = BuildSettings();
            if (s != null)
            {
                StartCoroutine(StartRaceDelayed(s));
            }
        }

        /// <summary>Rows whose choices depend on this row.</summary>
        internal List<int> NativeDependentRows(int rowId)
        {
            switch (rowId)
            {
                case RowLocation: return new List<int> { RowTrack, RowLaps };
                case RowTrack: return new List<int> { RowLaps };
                default: return new List<int>();
            }
        }

        internal List<string> NativeOptions(int rowId)
        {
            var list = new List<string>();
            switch (rowId)
            {
                case RowLocation:
                    foreach (TrackGroup g in TrackCatalog.Groups) { list.Add(g.Name.ToUpper()); }
                    break;
                case RowTrack:
                    foreach (TrackEntry t in CurrentGroup.Tracks) { list.Add(TrackLabel(t)); }
                    break;
                case RowConditions:
                    foreach (ConditionOption c in TrackCatalog.Conditions) { list.Add(c.Label.ToUpper()); }
                    break;
                case RowLaps:
                    TrackEntry track = CurrentTrack;
                    list.Add(track != null && track.DefaultLaps > 0 ? "TRACK DEFAULT (" + track.DefaultLaps + ")" : "TRACK DEFAULT");
                    for (int i = 1; i <= 30; i++) { list.Add(i.ToString()); }
                    break;
                case RowOpponents:
                    for (int i = 0; i <= MaxOpponents; i++) { list.Add(i.ToString()); }
                    break;
                case RowDifficulty:
                    foreach (UserProfile.ETournamentMode d in Difficulties) { list.Add(SafeDifficultyName(d).ToUpper()); }
                    break;
                case RowCars:
                    if (SennaRosterAvailable)
                    {
                        list.Add("STANDARD");
                        list.Add("SENNA FOREVER");
                    }
                    else
                    {
                        list.Add(RowValue(RowCars));
                    }
                    break;
            }
            if (list.Count == 0)
            {
                list.Add("-");
            }
            return list;
        }

        internal int NativeIndex(int rowId)
        {
            switch (rowId)
            {
                case RowLocation: return _groupIndex;
                case RowTrack: return _trackIndex;
                case RowConditions: return _conditionIndex;
                case RowLaps: return Mathf.Clamp(_laps, 0, 30);
                case RowOpponents: return Mathf.Clamp(_opponents, 0, MaxOpponents);
                case RowDifficulty: return _difficulty;
                case RowCars: return UseSennaRoster ? 1 : 0;
                default: return 0;
            }
        }

        internal void NativeSet(int rowId, int index)
        {
            switch (rowId)
            {
                case RowLocation:
                    if (index != _groupIndex)
                    {
                        _groupIndex = Mathf.Clamp(index, 0, TrackCatalog.Groups.Count - 1);
                        _trackIndex = 0;
                    }
                    break;
                case RowTrack: _trackIndex = index; break;
                case RowConditions: _conditionIndex = Mathf.Clamp(index, 0, TrackCatalog.Conditions.Count - 1); break;
                case RowLaps: _laps = Mathf.Clamp(index, 0, 30); break;
                case RowOpponents: _opponents = Mathf.Clamp(index, 0, MaxOpponents); break;
                case RowDifficulty: _difficulty = Mathf.Clamp(index, 0, Difficulties.Length - 1); break;
                case RowCars: _sennaRoster = SennaRosterAvailable && index == 1; break;
            }
        }

        private static string TrackLabel(TrackEntry t)
        {
            return (string.IsNullOrEmpty(t.City) || !t.IsSenna ? t.Name : t.Name + " - " + t.City).ToUpper();
        }

        private System.Collections.IEnumerator StartRaceDelayed(CustomRaceSettings s)
        {
            // Let the confirm key press end before the car selection screen appears.
            yield return null;
            yield return null;
            BeginCustomRace(s);
        }

        private static void BeginCustomRace(CustomRaceSettings s)
        {
            try
            {
                CustomRaceState.Pending = s;
                StaticData.SelectGameMode(EGameMode.Tournament);
                StaticData.StartSelectedGameMode();
                CustomRaceState.Pending = null;
                if (!(StaticData.GameModeData is CustomRaceGameModeData))
                {
                    Plugin.Log.LogError("Custom game mode was not created; aborting.");
                    return;
                }
                if (s.SennaRoster)
                {
                    // Senna Forever's own car selection screen, then the race.
                    ((CustomRaceGameModeData)StaticData.GameModeData).BeginSennaCarSelection();
                }
                else
                {
                    UIStateManager.ChangeState("CAR_SELECTION");
                }
            }
            catch (Exception e)
            {
                CustomRaceState.Pending = null;
                Plugin.Log.LogError("Could not start the custom race: " + e);
            }
        }


        // ---- Input -------------------------------------------------------------------------

        private void Update()
        {
            if (!_open)
            {
                if (Plugin.OpenMenuKey.Value.IsDown() && UIStateManager.IsStateActive("MODE_SELECTION") &&
                    UIStateManager.GetTopActiveLayer() == 0)
                {
                    Open();
                }
                return;
            }

            if (!UIStateManager.IsStateActive("MODE_SELECTION"))
            {
                Close();
                return;
            }
            // Ignore the key press that opened the menu.
            if (Time.frameCount - _openedFrame < 2)
            {
                return;
            }

            InputDevice pad = null;
            try { pad = InputManager.ActiveDevice; } catch (Exception) { }

            bool confirm = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                           Input.GetKeyDown(KeyCode.Space) || (pad != null && pad.Action1.WasPressed);
            bool back = Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Escape) ||
                        (pad != null && pad.Action2.WasPressed);

            // Show controller or keyboard prompts, whichever was used last.
            if (Input.anyKeyDown && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1) && !PadAnyPressed(pad))
            {
                _padPrompts = false;
            }
            else if (PadAnyPressed(pad))
            {
                _padPrompts = true;
            }

            if (back)
            {
                Close();
                return;
            }

            // Directions, with repeat while held.
            int dir = HeldDirection(pad);
            bool fire = false;
            if (dir != _lastDir)
            {
                fire = dir >= 0;
                _repeatTimer = 0.4f;
            }
            else if (dir >= 0)
            {
                _repeatTimer -= Time.unscaledDeltaTime;
                if (_repeatTimer <= 0f)
                {
                    _repeatTimer = dir >= 2 ? 0.07f : 0.1f;
                    fire = true;
                }
            }
            _lastDir = dir;

            int rowCount = VisibleRows.Count;
            if (fire)
            {
                switch (dir)
                {
                    case 0: _row = Wrap(_row - 1, rowCount); break;
                    case 1: _row = Wrap(_row + 1, rowCount); break;
                    case 2: ChangeOption(CurrentRowId, -1); break;
                    case 3: ChangeOption(CurrentRowId, +1); break;
                }
            }

            if (confirm)
            {
                if (CurrentRowId == RowStart)
                {
                    StartRace();
                }
                else
                {
                    _row = Wrap(_row + 1, rowCount);
                }
            }
        }

        private bool _padPrompts;

        private static bool PadAnyPressed(InputDevice pad)
        {
            if (pad == null) { return false; }
            try
            {
                return pad.AnyButtonWasPressed || pad.DPadUp.WasPressed || pad.DPadDown.WasPressed ||
                       pad.DPadLeft.WasPressed || pad.DPadRight.WasPressed || pad.LeftStick.Vector.sqrMagnitude > 0.25f;
            }
            catch (Exception) { return false; }
        }

        /// <summary>-1 none, 0 up, 1 down, 2 left, 3 right.</summary>
        private static int HeldDirection(InputDevice pad)
        {
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W) || PadHeld(pad, 0)) { return 0; }
            if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S) || PadHeld(pad, 1)) { return 1; }
            if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A) || PadHeld(pad, 2)) { return 2; }
            if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D) || PadHeld(pad, 3)) { return 3; }
            return -1;
        }

        private static bool PadHeld(InputDevice pad, int d)
        {
            if (pad == null) { return false; }
            try
            {
                switch (d)
                {
                    case 0: return pad.DPadUp.IsPressed || pad.LeftStickUp.IsPressed;
                    case 1: return pad.DPadDown.IsPressed || pad.LeftStickDown.IsPressed;
                    case 2: return pad.DPadLeft.IsPressed || pad.LeftStickLeft.IsPressed;
                    default: return pad.DPadRight.IsPressed || pad.LeftStickRight.IsPressed;
                }
            }
            catch (Exception) { return false; }
        }

        private static int Wrap(int v, int n)
        {
            if (n <= 0) { return 0; }
            return ((v % n) + n) % n;
        }

        private void ChangeOption(int rowId, int delta)
        {
            switch (rowId)
            {
                case RowLocation:
                    _groupIndex = Wrap(_groupIndex + delta, TrackCatalog.Groups.Count);
                    _trackIndex = 0;
                    break;
                case RowTrack:
                    _trackIndex = Wrap(_trackIndex + delta, Math.Max(1, CurrentGroup.Tracks.Count));
                    break;
                case RowConditions:
                    _conditionIndex = Wrap(_conditionIndex + delta, TrackCatalog.Conditions.Count);
                    break;
                case RowLaps:
                    _laps = Mathf.Clamp(_laps + delta, 0, 30);
                    break;
                case RowOpponents:
                    _opponents = Mathf.Clamp(_opponents + delta, 0, MaxOpponents);
                    break;
                case RowDifficulty:
                    _difficulty = Wrap(_difficulty + delta, Difficulties.Length);
                    break;
                case RowCars:
                    if (SennaRosterAvailable)
                    {
                        _sennaRoster = !_sennaRoster;
                    }
                    break;
            }
        }

        // ---- Values shown in the rows --------------------------------------------------------

        private string RowLabel(int rowId)
        {
            switch (rowId)
            {
                case RowLocation: return "LOCATION";
                case RowTrack: return "TRACK";
                case RowConditions: return "CONDITIONS";
                case RowLaps: return "LAPS";
                case RowOpponents: return "OPPONENTS";
                case RowDifficulty: return "DIFFICULTY";
                case RowCars: return "CARS";
                default: return "";
            }
        }

        private string RowValue(int rowId)
        {
            TrackEntry t = CurrentTrack;
            switch (rowId)
            {
                case RowLocation:
                    return CurrentGroup.Name.ToUpper();
                case RowTrack:
                    if (t == null) { return "-"; }
                    return TrackLabel(t);
                case RowConditions:
                    return TrackCatalog.Conditions[_conditionIndex].Label.ToUpper();
                case RowLaps:
                    if (_laps > 0) { return _laps.ToString(); }
                    return t != null && t.DefaultLaps > 0 ? "TRACK DEFAULT (" + t.DefaultLaps + ")" : "TRACK DEFAULT";
                case RowOpponents:
                    return Mathf.Clamp(_opponents, 0, MaxOpponents).ToString();
                case RowDifficulty:
                    return SafeDifficultyName(Difficulties[_difficulty]).ToUpper();
                case RowCars:
                    if (UseSennaRoster) { return "SENNA FOREVER"; }
                    return TrackCatalog.SennaOwned && StaticData.NumPlayers > 1 ? "STANDARD (SENNA: 1 PLAYER)" : "STANDARD";
                default:
                    return "";
            }
        }

        private int RowCountOf(int rowId)
        {
            switch (rowId)
            {
                case RowLocation: return TrackCatalog.Groups.Count;
                case RowTrack: return CurrentGroup.Tracks.Count;
                default: return 0;
            }
        }

        private int RowPositionOf(int rowId)
        {
            switch (rowId)
            {
                case RowLocation: return _groupIndex;
                case RowTrack: return _trackIndex;
                default: return 0;
            }
        }

        private static string SafeDifficultyName(UserProfile.ETournamentMode d)
        {
            try
            {
                string s = LocalizationManager.GetDifficultyName(d);
                if (!string.IsNullOrEmpty(s))
                {
                    return s;
                }
            }
            catch (Exception) { }
            return d.ToString();
        }

        // ---- Drawing -----------------------------------------------------------------------

        private static Texture2D _texPanel, _texRow, _texHighlight, _texDim, _texAccent, _texMapBg, _texHeader;
        private GUIStyle _title, _label, _labelSel, _value, _valueSel, _arrow, _arrowSel, _small, _start, _startSel,
                         _mapTitle, _mapInfo, _counter;

        private static Texture2D Tex(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private static GUIStyle Style(int size, FontStyle fs, TextAnchor anchor, Color color)
        {
            GUIStyle s = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = fs, alignment = anchor, clipping = TextClipping.Clip, wordWrap = false };
            s.normal.textColor = color;
            s.padding = new RectOffset(0, 0, 0, 0);
            return s;
        }

        private void EnsureStyles()
        {
            if (_title != null && _texPanel != null)
            {
                return;
            }
            _texPanel = Tex(new Color(0.03f, 0.11f, 0.17f, 0.96f));
            _texRow = Tex(new Color(0.07f, 0.08f, 0.10f, 0.92f));
            _texHighlight = Tex(new Color(0.11f, 0.70f, 0.70f, 1f));
            _texDim = Tex(new Color(0f, 0f, 0f, 0.55f));
            _texAccent = Tex(new Color(0.95f, 0.75f, 0.10f, 1f));
            _texMapBg = Tex(new Color(0.12f, 0.17f, 0.21f, 1f));
            _texHeader = Tex(new Color(0.20f, 0.24f, 0.28f, 1f));

            Color text = new Color(0.9f, 0.92f, 0.94f);
            Color cyan = new Color(0.55f, 0.9f, 0.9f);
            _title = Style(46, FontStyle.BoldAndItalic, TextAnchor.MiddleLeft, Color.white);
            _label = Style(18, FontStyle.BoldAndItalic, TextAnchor.MiddleLeft, cyan);
            _labelSel = Style(18, FontStyle.BoldAndItalic, TextAnchor.MiddleLeft, new Color(0.02f, 0.2f, 0.22f));
            _value = Style(28, FontStyle.Italic, TextAnchor.MiddleCenter, text);
            _valueSel = Style(28, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, Color.white);
            _arrow = Style(34, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.35f));
            _arrowSel = Style(34, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _counter = Style(15, FontStyle.Italic, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.55f));
            _small = Style(18, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.7f, 0.78f, 0.8f));
            _start = Style(32, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, text);
            _startSel = Style(32, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, new Color(0.1f, 0.1f, 0.1f));
            _mapTitle = Style(30, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, Color.white);
            _mapInfo = Style(24, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, text);
            _counterCenteredStyle = Style(18, FontStyle.Italic, TextAnchor.MiddleCenter, cyan);

            // The game's own fonts (already italic, so no synthetic styles on top).
            foreach (GUIStyle st in new[] { _title, _value, _valueSel, _arrow, _arrowSel, _start, _startSel, _mapTitle, _mapInfo })
            {
                UseFont(st, GameFonts.Display);
            }
            foreach (GUIStyle st in new[] { _label, _labelSel, _counter, _small, _counterCenteredStyle })
            {
                UseFont(st, GameFonts.Body);
            }
        }

        private static void UseFont(GUIStyle st, Font f)
        {
            if (f != null && f.dynamic)
            {
                st.font = f;
                st.fontStyle = FontStyle.Normal;
            }
        }

        /// <summary>Text with the same Shadow / Outline effects as the game's menu entries,
        /// scaled from the menu's font size to this style's.</summary>
        private static void Outlined(Rect r, string text, GUIStyle st)
        {
            Color tc = st.normal.textColor;
            bool lightText = tc.r * 0.3f + tc.g * 0.59f + tc.b * 0.11f > 0.45f;
            if (GameFonts.HasOutline && st.font != null && lightText)
            {
                float k = st.fontSize / GameFonts.ReferenceFontSize;
                foreach (GameFonts.Effect e in GameFonts.Effects)
                {
                    Color o = e.Color;
                    o.a *= tc.a;
                    st.normal.textColor = o;
                    // Whole pixels keep the copy as crisp as the game's.
                    float dx = Mathf.Round(e.Distance.x * k);
                    float dy = Mathf.Round(-e.Distance.y * k); // UI y is up, GUI y is down
                    if (dx == 0f && dy == 0f) { continue; }
                    if (e.IsOutline)
                    {
                        GUI.Label(new Rect(r.x - dx, r.y - dy, r.width, r.height), text, st);
                        GUI.Label(new Rect(r.x + dx, r.y - dy, r.width, r.height), text, st);
                        GUI.Label(new Rect(r.x - dx, r.y + dy, r.width, r.height), text, st);
                        GUI.Label(new Rect(r.x + dx, r.y + dy, r.width, r.height), text, st);
                    }
                    else
                    {
                        GUI.Label(new Rect(r.x + dx, r.y + dy, r.width, r.height), text, st);
                    }
                }
                st.normal.textColor = tc;
            }
            GUI.Label(r, text, st);
        }

        private static bool OutlinedButton(Rect r, string text, GUIStyle st)
        {
            Outlined(r, text, st);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private const float RowH = 64f;
        private const float RowGap = 8f;

        private void OnGUI()
        {
            if (!_open || TrackCatalog.Groups == null)
            {
                return;
            }
            EnsureStyles();
            GUI.depth = -1000;

            float scale = Screen.height / 1080f * Mathf.Max(0.5f, Plugin.MenuScale.Value);
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;


            // Full-screen layout like the game's own menus (e.g. World Tour): a solid background
            // over the whole screen (nothing of the menu behind shows through), a title ribbon at
            // the top, the options on the left, the track card on the right and button prompts at
            // the bottom, drawn here because the backdrop covers the game's own.
            DrawBackdrop(w, h);
            DrawTitleRibbon(w, "CUSTOM RACE");
            DrawPrompts(w, h);

            float margin = Mathf.Round(Mathf.Max(60f, w * 0.06f));
            float top = 190f;
            float bottom = h - 120f; // leave room for the prompts
            float colGap = Mathf.Round(w * 0.04f);
            float leftW = Mathf.Round((w - 2 * margin - colGap) * 0.5f);
            Rect left = new Rect(margin, top, leftW, bottom - top);
            Rect right = new Rect(margin + leftW + colGap, top, w - margin - (margin + leftW + colGap), bottom - top);

            DrawRows(left);
            DrawMap(right);

            GUI.matrix = oldMatrix;
        }

        private static Texture2D _texBackdrop, _texPill, _texKey;
        private GUIStyle _pillStyle, _keyStyle, _pillText, _keyText;

        /// <summary>Solid backdrop over the whole screen: the game's dark navy, slightly lighter at the top.</summary>
        private static void DrawBackdrop(float w, float h)
        {
            if (_texBackdrop == null)
            {
                _texBackdrop = new Texture2D(1, 256, TextureFormat.RGBA32, false);
                Color topC = new Color(0.05f, 0.16f, 0.23f, 1f), bottomC = new Color(0.02f, 0.07f, 0.11f, 1f);
                for (int y = 0; y < 256; y++)
                {
                    _texBackdrop.SetPixel(0, y, Color.Lerp(bottomC, topC, y / 255f));
                }
                _texBackdrop.wrapMode = TextureWrapMode.Clamp;
                _texBackdrop.Apply();
                _texBackdrop.hideFlags = HideFlags.HideAndDontSave;
            }
            GUI.DrawTexture(new Rect(0, 0, w, h), _texBackdrop);
        }

        /// <summary>A rounded rectangle texture for 9-sliced pills.</summary>
        private static Texture2D RoundedTex(Color c, int size, float radius)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = size / 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs(x + 0.5f - half) - (half - radius), 0f);
                    float dy = Mathf.Max(Mathf.Abs(y + 0.5f - half) - (half - radius), 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    Color p = c;
                    p.a *= Mathf.Clamp01(radius - d + 0.5f);
                    t.SetPixel(x, y, p);
                }
            }
            t.wrapMode = TextureWrapMode.Clamp;
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        /// <summary>"[BACKSPACE] BACK   [ENTER] SELECT" pills, like the game's own button prompts.</summary>
        private void DrawPrompts(float w, float h)
        {
            if (_texPill == null)
            {
                _texPill = RoundedTex(new Color(0.86f, 0.87f, 0.89f, 1f), 40, 19f);
                _texKey = RoundedTex(new Color(0.13f, 0.14f, 0.16f, 1f), 40, 19f);
            }
            if (_pillStyle == null)
            {
                _pillStyle = new GUIStyle { border = new RectOffset(19, 19, 19, 19) };
                _pillStyle.normal.background = _texPill;
                _keyStyle = new GUIStyle { border = new RectOffset(19, 19, 19, 19) };
                _keyStyle.normal.background = _texKey;
                _pillText = Style(24, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, new Color(0.38f, 0.40f, 0.43f));
                _keyText = Style(20, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, Color.white);
                UseFont(_pillText, GameFonts.Display);
                UseFont(_keyText, GameFonts.Display);
            }
            string backKey = _padPrompts ? "B" : "BACKSPACE";
            string okKey = _padPrompts ? "A" : "ENTER";
            float y = Mathf.Round(h - 88f);
            float gap = 80f;
            float w1 = PromptWidth(backKey, "BACK"), w2 = PromptWidth(okKey, "SELECT");
            float x = Mathf.Round((w - (w1 + gap + w2)) / 2f);
            if (DrawPrompt(new Rect(x, y, w1, 40f), backKey, "BACK"))
            {
                Close();
            }
            if (DrawPrompt(new Rect(x + w1 + gap, y, w2, 40f), okKey, "SELECT"))
            {
                if (CurrentRowId == RowStart) { StartRace(); } else { _row = Wrap(_row + 1, VisibleRows.Count); }
            }
        }

        private float PromptWidth(string key, string action)
        {
            float k = _keyText.CalcSize(new GUIContent(key)).x + 30f;
            float a = _pillText.CalcSize(new GUIContent(action)).x + 36f;
            return Mathf.Round(Mathf.Max(k, 56f) + a + 4f);
        }

        private bool DrawPrompt(Rect r, string key, string action)
        {
            float k = Mathf.Round(Mathf.Max(_keyText.CalcSize(new GUIContent(key)).x + 30f, 56f));
            GUI.Box(r, GUIContent.none, _pillStyle);
            Rect keyRect = new Rect(r.x + 4f, r.y + 4f, k, r.height - 8f);
            GUI.Box(keyRect, GUIContent.none, _keyStyle);
            GUI.Label(keyRect, key, _keyText);
            GUI.Label(new Rect(keyRect.xMax, r.y, r.xMax - keyRect.xMax, r.height), action, _pillText);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private static Texture2D _texRibbon, _texRibbonWing, _texRibbonShade;
        private GUIStyle _ribbonText;

        /// <summary>The game's title ribbon: a light plate with dark lettering and two grey wings.</summary>
        private void DrawTitleRibbon(float screenW, string text)
        {
            if (_texRibbon == null)
            {
                _texRibbon = Tex(new Color(0.92f, 0.93f, 0.94f, 1f));
                _texRibbonWing = Tex(new Color(0.72f, 0.75f, 0.78f, 1f));
                _texRibbonShade = Tex(new Color(0.20f, 0.22f, 0.25f, 0.85f));
            }
            if (_ribbonText == null)
            {
                _ribbonText = Style(40, FontStyle.BoldAndItalic, TextAnchor.MiddleCenter, new Color(0.22f, 0.24f, 0.27f));
                UseFont(_ribbonText, GameFonts.Display);
            }
            float plateW = 440f, plateH = 60f, y = 66f;
            float x = Mathf.Round((screenW - plateW) / 2f);
            // Wings behind the plate, slightly lower, like the World Tour banner.
            GUI.DrawTexture(new Rect(x - 90f, y + 14f, plateW + 180f, plateH - 22f), _texRibbonWing);
            GUI.DrawTexture(new Rect(x - 6f, y + plateH - 4f, plateW + 12f, 10f), _texRibbonShade);
            GUI.DrawTexture(new Rect(x, y, plateW, plateH), _texRibbon);
            GUI.Label(new Rect(x, y, plateW, plateH), text, _ribbonText);
        }

        private void DrawRows(Rect area)
        {
            List<int> rows = VisibleRows;
            float y = area.y;
            for (int i = 0; i < rows.Count; i++)
            {
                int id = rows[i];
                bool sel = i == _row;
                if (id == RowStart)
                {
                    Rect start = new Rect(area.x, area.yMax - 72, area.width, 72);
                    GUI.DrawTexture(start, sel ? _texAccent : _texRow);
                    if (OutlinedButton(start, "START RACE", sel ? _startSel : _start))
                    {
                        _row = i;
                        StartRace();
                    }
                    continue;
                }

                Rect row = new Rect(area.x, y, area.width, RowH);
                GUI.DrawTexture(row, sel ? _texHighlight : _texRow);

                // Label at the top-left, "< value >" across the row.
                GUI.Label(new Rect(row.x + 16, row.y + 4, 200, 20), RowLabel(id), sel ? _labelSel : _label);
                int count = RowCountOf(id);
                if (count > 1)
                {
                    GUI.Label(new Rect(row.xMax - 216, row.y + 4, 200, 20), (RowPositionOf(id) + 1) + " / " + count, _counter);
                }

                bool changeable = id != RowCars || SennaRosterAvailable;
                Rect leftArrow = new Rect(row.x + 8, row.y + 14, 56, RowH - 14);
                Rect rightArrow = new Rect(row.xMax - 64, row.y + 14, 56, RowH - 14);
                Rect valueRect = new Rect(leftArrow.xMax, row.y + 16, rightArrow.x - leftArrow.xMax, RowH - 18);
                Outlined(valueRect, RowValue(id), sel ? _valueSel : _value);
                if (changeable)
                {
                    if (OutlinedButton(leftArrow, "<", sel ? _arrowSel : _arrow)) { _row = i; ChangeOption(id, -1); }
                    if (OutlinedButton(rightArrow, ">", sel ? _arrowSel : _arrow)) { _row = i; ChangeOption(id, +1); }
                }
                if (GUI.Button(valueRect, GUIContent.none, GUIStyle.none)) { _row = i; }

                y += RowH + RowGap;
            }
        }

        private void DrawMap(Rect area)
        {
            TrackEntry t = CurrentTrack;

            // Card like the game's track selection: title bar, map, info line.
            Rect header = new Rect(area.x, area.y, area.width, 56);
            GUI.DrawTexture(header, _texHighlight);
            Outlined(header, t != null ? t.Name.ToUpper() : "", _mapTitle);

            Rect mapRect = new Rect(area.x, header.yMax, area.width, area.height - header.height - 150);
            GUI.DrawTexture(mapRect, _texMapBg);
            Texture2D map = t != null ? TrackMapRenderer.Get(t.Race) : null;
            if (map != null)
            {
                float aspect = (float)map.width / map.height;
                float mw = mapRect.width - 40, mh = mapRect.height - 40;
                if (mw / mh > aspect) { mw = mh * aspect; } else { mh = mw / aspect; }
                GUI.DrawTexture(new Rect(mapRect.center.x - mw / 2f, mapRect.center.y - mh / 2f, mw, mh), map);
            }

            Rect info = new Rect(area.x, mapRect.yMax, area.width, 150);
            GUI.DrawTexture(info, _texHeader);
            if (t != null)
            {
                int laps = _laps > 0 ? _laps : t.DefaultLaps;
                string lapsText = laps > 0 ? laps + (laps == 1 ? " LAP" : " LAPS") : "";
                string km = t.Race.RaceDistance > 0 ? (t.Race.RaceDistance / 1000f).ToString("0.0") + " KM" : "";
                Outlined(new Rect(info.x, info.y + 20, info.width, 40),
                    lapsText + (lapsText.Length > 0 && km.Length > 0 ? "     " : "") + km, _mapInfo);
                string where = t.IsSenna ? "SENNA FOREVER" : (string.IsNullOrEmpty(t.City) ? CurrentGroup.Name : t.City).ToUpper();
                Outlined(new Rect(info.x, info.y + 66, info.width, 32), where, _value);
                GUI.Label(new Rect(info.x, info.y + 104, info.width, 30), TrackCatalog.Conditions[_conditionIndex].Label.ToUpper(), _counterCentered);
            }
        }

        private GUIStyle _counterCentered
        {
            get
            {
                if (_counterCenteredStyle == null)
                {
                    _counterCenteredStyle = Style(18, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.55f, 0.9f, 0.9f));
                }
                return _counterCenteredStyle;
            }
        }
        private GUIStyle _counterCenteredStyle;
    }
}
