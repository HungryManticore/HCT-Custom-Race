using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aquiris.HorizonChase.NewUI;
using Aquiris.HorizonChase.NewUI.Component;
using Aquiris.HorizonChase.NewUI.ModelBinding;
using Aquiris.HorizonChase.NewUI.ScreenMappedActions;
using Aquiris.HorizonChase.NewUI.Utilities;
using Aquiris.UI.Base;
using Aquiris.UI.Base.Config;
using Aquiris.UI.MVVM;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HCTCustomRace
{
    /// <summary>Script on the native Custom Race screen; the copied Options rows bind to <see cref="Items"/>.</summary>
    public class CustomRaceViewModel : Aquiris.UI.MVVM.ViewModel
    {
        public PropertyBinding<List<OptionsItemModelBinding>> Items;

        /// <summary>Called by the copied "back" button prompt.</summary>
        public void ShowPrevious()
        {
            NativeMenu.Back();
        }
    }

    /// <summary>
    /// The Custom Race screen built from the game's own UI: a new "CUSTOM_RACE" menu state, a copy of
    /// Options → General's "&lt; option &gt;" rows, a copy of the World Tour title ribbon, the Options
    /// background and the game's button prompts. The settings themselves live in <see cref="CustomRaceMenu"/>.
    /// </summary>
    internal static class NativeMenu
    {
        internal const string State = "CUSTOM_RACE";

        private static GameObject _view;
        private static GameObject _title;
        private static CustomRaceViewModel _vm;
        private static RectTransform _panel;
        private static RawImage _map;
        private static AspectRatioFitter _mapFit;
        private static LineRenderer _mapLine, _mapShadow;
        private static RectTransform _mapRotation;
        private static Vector3 _mapLineOrigin;
        private static RenderTexture _mapTexture;
        private static CustomRaceMenu _menu;
        private static List<int> _rowIds;
        private static List<OptionsItemModelBinding> _items;
        private static int _shownFrame = -100;
        private static int _backFrame = -100;

        private static readonly string[] SharedViews = { "world_animation", "player_display", "_backmenu_sounds_layer1" };

        internal static bool IsActive
        {
            get { return _view != null && UIManager.Instance != null && UIStateManager.IsStateActive(State); }
        }

        // ---- Open / close ------------------------------------------------------------------

        internal static bool TryOpen(CustomRaceMenu menu)
        {
            if (!Plugin.NativeMenu.Value)
            {
                return false;
            }
            try
            {
                TrackCatalog.Build();
                if (TrackCatalog.Groups == null || TrackCatalog.Groups.Count == 0)
                {
                    Plugin.Log.LogError("No tracks found.");
                    return false;
                }
                _menu = menu;
                menu.NativeLoad();
                if (!EnsureBuilt())
                {
                    return false;
                }
                EnsureStateHooks();
                BuildItems();
                UIStateManager.ChangeState(State);
                _shownFrame = Time.frameCount;
                menu.StartCoroutine(AfterShow());
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Native Custom Race screen failed, using the overlay instead: " + e);
                return false;
            }
        }

        internal static void Back()
        {
            if (!IsActive || Time.frameCount - _backFrame < 10 || Time.frameCount - _shownFrame < 10)
            {
                return;
            }
            _backFrame = Time.frameCount;
            if (_menu != null)
            {
                _menu.NativeSave();
            }
            UIStateManager.ChangeState("MODE_SELECTION");
            if (_menu != null)
            {
                _menu.StartCoroutine(ReselectMenuEntry());
            }
        }

        private static IEnumerator ReselectMenuEntry()
        {
            yield return new WaitForSecondsRealtime(0.35f);
            EventSystem es = EventSystem.current;
            if (es != null && MenuButtonInjector.Button != null && MenuButtonInjector.Button.activeInHierarchy &&
                UIStateManager.IsStateActive("MODE_SELECTION"))
            {
                es.SetSelectedGameObject(null);
                es.SetSelectedGameObject(MenuButtonInjector.Button);
            }
        }

        private static IEnumerator AfterShow()
        {
            float waited = 0f;
            List<Button> buttons = null;
            while (waited < 3f)
            {
                yield return null;
                waited += Time.unscaledDeltaTime;
                if (_view == null || !IsActive)
                {
                    yield break;
                }
                if (_view.activeInHierarchy)
                {
                    buttons = RowButtons();
                    if (buttons.Count >= _rowIds.Count)
                    {
                        break;
                    }
                }
            }
            if (buttons == null || buttons.Count < _rowIds.Count)
            {
                Plugin.Log.LogWarning("Custom Race rows did not appear (" + (buttons == null ? 0 : buttons.Count) + " of " + _rowIds.Count + ").");
                yield break;
            }
            WireRows(buttons);
            UpdateMap();
            yield return null;
            SelectionHelper.Select(buttons[0].gameObject);
        }

        // ---- Rows --------------------------------------------------------------------------

        private static void BuildItems()
        {
            _rowIds = _menu.NativeRowIds();
            _items = new List<OptionsItemModelBinding>();
            foreach (int id in _rowIds)
            {
                int rowId = id;
                bool start = CustomRaceMenu.IsStartRow(id);
                List<string> options = start ? new List<string> { "" } : _menu.NativeOptions(id);
                int index = start ? 0 : Mathf.Clamp(_menu.NativeIndex(id), 0, options.Count - 1);
                _items.Add(new OptionsItemModelBinding(start ? "START RACE" : _menu.NativeLabel(id), EOptionsItemType.LeftRight,
                    options, index, i => OnRowChanged(rowId, i), false, false));
            }
            _vm.Items.Value = _items;
        }

        private static void OnRowChanged(int rowId, int index)
        {
            if (CustomRaceMenu.IsStartRow(rowId))
            {
                return;
            }
            _menu.NativeSet(rowId, index);
            foreach (int dependent in _menu.NativeDependentRows(rowId))
            {
                RefreshRow(dependent);
            }
            UpdateMap();
        }

        private static void RefreshRow(int rowId)
        {
            int k = _rowIds.IndexOf(rowId);
            if (k < 0)
            {
                return;
            }
            OptionsItemModelBinding item = _items[k];
            List<string> list = Traverse.Create(item).Field("_originalOptions").GetValue<List<string>>();
            if (list != null)
            {
                list.Clear();
                list.AddRange(_menu.NativeOptions(rowId));
            }
            item.UpdateTexts();
            item.ForceSelection(Mathf.Clamp(_menu.NativeIndex(rowId), 0, Math.Max(0, item.Options.Count - 1)));
        }

        private static List<Button> RowButtons()
        {
            var result = new List<Button>();
            if (_panel == null)
            {
                return result;
            }
            for (int i = 0; i < _panel.childCount; i++)
            {
                Transform row = _panel.GetChild(i);
                if (!row.gameObject.activeSelf || !row.name.Contains("(Clone)"))
                {
                    continue;
                }
                LeftRightOptionsItemBinding lr = row.GetComponentInChildren<LeftRightOptionsItemBinding>(true);
                Button b = lr != null ? lr.GetComponent<Button>() : null;
                if (b != null)
                {
                    result.Add(b);
                }
            }
            return result;
        }

        private static void WireRows(List<Button> buttons)
        {
            for (int i = 0; i < buttons.Count && i < _rowIds.Count; i++)
            {
                int k = i;
                Button b = buttons[i];
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => OnSubmitRow(buttons, k));
                bool start = CustomRaceMenu.IsStartRow(_rowIds[i]);
                Transform lr = b.transform;
                foreach (string part in new[] { "arrow_left", "arrow_right", "text" })
                {
                    Transform t = lr.Find(part);
                    if (t != null)
                    {
                        t.gameObject.SetActive(!start);
                    }
                }
            }
        }

        private static void OnSubmitRow(List<Button> buttons, int k)
        {
            if (!IsActive)
            {
                return;
            }
            bool start = CustomRaceMenu.IsStartRow(_rowIds[k]);
            if (start)
            {
                _menu.NativeStart();
                return;
            }
            // Enter / (A) moves to the next row; a mouse click only selects the row.
            if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))
            {
                return;
            }
            if (k + 1 < buttons.Count)
            {
                SelectionHelper.Select(buttons[k + 1].gameObject);
            }
        }

        private static void UpdateMap()
        {
            if (_map == null)
            {
                return;
            }
            TrackEntry t = _menu.NativeTrack;
            if (t != null && _mapLine != null && DrawGameMap(t.Race))
            {
                _map.texture = _mapTexture;
                _map.enabled = true;
                _mapFit.aspectRatio = (float)_mapTexture.width / _mapTexture.height;
                return;
            }
            Texture2D tex = t != null ? TrackMapRenderer.Get(t.Race) : null;
            _map.texture = tex;
            _map.enabled = tex != null;
            _mapFit.aspectRatio = 1.5f;
        }

        /// <summary>The World Tour track selection map: tilted track line and shadow filmed into a texture.</summary>
        private static bool DrawGameMap(com.aquiris.retroracers.model.item.game.race.Race race)
        {
            try
            {
                if (race == null || race.MinimapPoints == null || race.MinimapPoints.Count < 2)
                {
                    return false;
                }
                Vector2 view = new Vector2(300f, 190f);
                MinimapManager.SetupTrackRenderer(_mapLine, race.MinimapPoints, (float)race.MinimapRotation, race.RaceDistance, view,
                    (float)race.FinishLinePercentage, true, race.MiniMapHeightMultiplier, true);
                MinimapManager.SetupTrackRenderer(_mapShadow, MinimapManager.GetLowestZPoints(race.MinimapPoints), (float)race.MinimapRotation,
                    race.RaceDistance, view, (float)race.FinishLinePercentage, true, race.MiniMapHeightMultiplier, true);
                // As on the World Tour cards (whose animation sets this): the track's rotation sits on the
                // parent and the line itself is drawn at scale 1.
                _mapRotation.localRotation = _mapLine.transform.localRotation;
                foreach (LineRenderer l in new[] { _mapLine, _mapShadow })
                {
                    l.transform.localRotation = Quaternion.identity;
                    l.transform.localScale = Vector3.one;
                }
                MinimapManager.UpdateMiniMapScale(race, _mapRotation, _mapShadow);
                Vector3 pos = _mapLineOrigin + new Vector3(race.XPivotAdjust, race.YPivotAdjust, 0f);
                _mapLine.transform.localPosition = pos;
                _mapShadow.transform.localPosition = pos;
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Game track map failed, drawing it instead: " + e.Message);
                return false;
            }
        }

        // ---- Building the screen -------------------------------------------------------------

        private static bool EnsureBuilt()
        {
            if (_view != null && _title != null)
            {
                return true;
            }
            UIManager.Instance.RegisterState(0, State);

            GameObject options = SceneObjects<Aquiris.HorizonChase.NewUI.ViewModel.GeneralOptionsViewModel>().Select(v => v.gameObject).FirstOrDefault();
            GameObject title = SceneObjects<Aquiris.HorizonChase.NewUI.ViewModel.GameModeTitleViewModel>()
                .Where(v => v.gameObject.name == "game_mode_title").Select(v => v.gameObject).FirstOrDefault();
            GameObject modeSelection = SceneObjects<ModeSelectionViewModel>().Select(v => v.gameObject).FirstOrDefault();
            if (options == null || title == null)
            {
                Plugin.Log.LogWarning("Native screen: Options or title panel not found.");
                return false;
            }
            Transform parent = options.transform.parent;
            var holder = new GameObject("hct_custom_race_holder");
            holder.SetActive(false);
            holder.transform.SetParent(parent, false);
            try
            {
                _view = BuildRowsView(options, holder.transform, modeSelection);
                _title = BuildTitle(title, holder.transform);
                Place(_view, parent, options.transform.GetSiblingIndex() + 1);
                Place(_title, parent, title.transform.GetSiblingIndex() + 1);
            }
            finally
            {
                UnityEngine.Object.Destroy(holder);
            }
            BindView(_view);
            BindView(_title);
            Plugin.Log.LogInfo("Native Custom Race screen built.");
            return true;
        }

        private static GameObject BuildRowsView(GameObject source, Transform holder, GameObject modeSelection)
        {
            GameObject v = UnityEngine.Object.Instantiate(source, holder, false);
            v.name = "custom_race";
            UnityEngine.Object.DestroyImmediate(v.GetComponent<Aquiris.HorizonChase.NewUI.ViewModel.GeneralOptionsViewModel>());
            _vm = v.AddComponent<CustomRaceViewModel>();
            SetShowOn(v, State);

            Transform content = v.transform.Find("content");
            Transform reset = content.Find("Button");
            if (reset != null)
            {
                UnityEngine.Object.DestroyImmediate(reset.gameObject);
            }
            _panel = (RectTransform)content.Find("panel");
            for (int i = _panel.childCount - 1; i >= 0; i--)
            {
                if (_panel.GetChild(i).name.Contains("(Clone)"))
                {
                    UnityEngine.Object.DestroyImmediate(_panel.GetChild(i).gameObject);
                }
            }

            // Full-screen view; rows on the left, map on the right.
            RectTransform root = (RectTransform)v.transform;
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = Vector2.zero;
            root.sizeDelta = Vector2.zero;
            Rect area = ((RectTransform)source.transform.parent).rect;
            float w = area.width > 100 ? area.width : 3840f;
            float h = area.height > 100 ? area.height : 2160f;
            float rowW = Mathf.Round(0.56f * w);

            Transform template = _panel.Find("option_item_template");
            float rowH = ((RectTransform)template).sizeDelta.y;
            VerticalLayoutGroup layout = _panel.GetComponent<VerticalLayoutGroup>();
            float spacing = layout != null ? layout.spacing : 10f;
            if (layout != null)
            {
                layout.childAlignment = TextAnchor.UpperLeft;
            }
            _panel.anchorMin = _panel.anchorMax = new Vector2(0f, 1f);
            _panel.pivot = new Vector2(0f, 1f);
            _panel.anchoredPosition = new Vector2(Mathf.Round(0.04f * w), -Mathf.Round(0.24f * h));
            _panel.sizeDelta = new Vector2(rowW, 8 * (rowH + spacing));
            LayoutRow((RectTransform)template, rowW);

            // Track map (drawn by the mod for now).
            var mapArea = new GameObject("custom_map_area", typeof(RectTransform));
            RectTransform ma = (RectTransform)mapArea.transform;
            ma.SetParent(content, false);
            ma.anchorMin = new Vector2(0.63f, 0.364f);
            ma.anchorMax = new Vector2(0.96f, 0.755f);
            ma.offsetMin = ma.offsetMax = Vector2.zero;
            var mapGo = new GameObject("custom_map", typeof(RectTransform));
            RectTransform mr = (RectTransform)mapGo.transform;
            mr.SetParent(ma, false);
            mr.anchorMin = Vector2.zero;
            mr.anchorMax = Vector2.one;
            mr.offsetMin = mr.offsetMax = Vector2.zero;
            _map = mapGo.AddComponent<RawImage>();
            _map.raycastTarget = false;
            AspectRatioFitter fit = mapGo.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 1.5f;
            _mapFit = fit;
            BuildGameMap(v.transform);

            // Button prompts: the mode list's "back" and "select".
            Transform actions = modeSelection != null ? modeSelection.transform.Find("_actions") : null;
            if (actions != null)
            {
                GameObject a = UnityEngine.Object.Instantiate(actions.gameObject, v.transform, false);
                a.name = "_actions";
                for (int i = a.transform.childCount - 1; i >= 0; i--)
                {
                    Transform c = a.transform.GetChild(i);
                    if (c.name != "back" && c.name != "select")
                    {
                        UnityEngine.Object.DestroyImmediate(c.gameObject);
                    }
                }
            }
            else
            {
                Plugin.Log.LogWarning("Native screen: mode list prompts not found.");
            }

            CollectionBinding rows = _panel.GetComponent<CollectionBinding>();
            if (rows != null)
            {
                rows.PreLoad();
            }
            return v;
        }

        /// <summary>
        /// Copies the hidden map scene of a World Tour track card (track line, shadow and the camera that
        /// films them at an angle) and gives it its own texture.
        /// </summary>
        private static void BuildGameMap(Transform viewRoot)
        {
            _mapLine = null;
            try
            {
                var cards = SceneObjects<Aquiris.HorizonChase.NewUI.ViewModel.TrackSelectionViewModel>().ToList();
                var card = cards.FirstOrDefault(c => c.gameObject.name == "race_normal_template") ?? cards.FirstOrDefault(c => c.MiniMapCamera != null);
                if (card == null || card.MiniMapCamera == null)
                {
                    Plugin.Log.LogWarning("Native screen: no track card map found; drawing the map instead.");
                    return;
                }
                Transform source = card.MiniMapCamera.transform.parent;
                GameObject copy = UnityEngine.Object.Instantiate(source.gameObject, viewRoot, false);
                copy.name = "custom_minimap_rt";
                Camera cam = copy.GetComponentInChildren<Camera>(true);
                Transform rotation = copy.transform.Find("minimap_perspective/minimap_rotation");
                _mapRotation = rotation as RectTransform;
                _mapLine = rotation != null ? rotation.Find("minimap_render").GetComponent<LineRenderer>() : null;
                _mapShadow = rotation != null ? rotation.Find("minimap_shadow").GetComponent<LineRenderer>() : null;
                if (cam == null || _mapLine == null || _mapShadow == null || _mapRotation == null)
                {
                    Plugin.Log.LogWarning("Native screen: track card map has an unexpected layout; drawing the map instead.");
                    UnityEngine.Object.DestroyImmediate(copy);
                    _mapLine = null;
                    return;
                }
                // The cards' animation tilts the map 45° towards the camera.
                RectTransform perspective = copy.transform.Find("minimap_perspective") as RectTransform;
                if (perspective != null)
                {
                    perspective.anchoredPosition = new Vector2(0f, 5f);
                    perspective.localRotation = Quaternion.Euler(45f, 0f, 0f);
                }
                _mapLineOrigin = card.MiniMap != null ? card.MiniMap.transform.localPosition : _mapLine.transform.localPosition;

                Texture like = card.RenderTarget != null ? card.RenderTarget.texture : null;
                RenderTexture likeRt = (like as RenderTexture) ?? cam.targetTexture;
                int w = likeRt != null ? likeRt.width : 1024;
                int h = likeRt != null ? likeRt.height : 512;
                _mapTexture = likeRt != null ? new RenderTexture(w, h, likeRt.depth, likeRt.format) : new RenderTexture(w, h, 24);
                _mapTexture.name = "custom_race_minimap";
                _mapTexture.antiAliasing = likeRt != null ? Math.Max(1, likeRt.antiAliasing) : 1;
                cam.targetTexture = _mapTexture;

                // Park the scene away from everything else the UI camera sees.
                copy.transform.position = new Vector3(40f, -40f, source.position.z);
                Plugin.Log.LogInfo("Track map: using the World Tour map (" + w + "x" + h + ", from '" + card.gameObject.name +
                                   "', clear " + cam.clearFlags + " " + cam.backgroundColor + ").");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Native screen: could not copy the track card map: " + e.Message);
                _mapLine = null;
            }
        }

        /// <summary>Label on the left, wide value area with arrows on the right.</summary>
        private static void LayoutRow(RectTransform template, float rowW)
        {
            template.sizeDelta = new Vector2(rowW, template.sizeDelta.y);
            Transform lr = template.Find("option_left_right_template");
            if (lr == null)
            {
                return;
            }
            // The highlight sprite has a gap at ~54% of its width: keep the "<" just right of it.
            float leftArrow = -Mathf.Round((1f - 0.5385f) * rowW - 50f);
            RectTransform title = lr.Find("title") as RectTransform;
            if (title != null)
            {
                title.sizeDelta = new Vector2(Mathf.Round(0.3f * rowW), title.sizeDelta.y);
            }
            RectTransform arrowLeft = lr.Find("arrow_left") as RectTransform;
            RectTransform arrowRight = lr.Find("arrow_right") as RectTransform;
            float rightArrow = arrowRight != null ? arrowRight.anchoredPosition.x : -42.7f;
            if (arrowLeft != null)
            {
                arrowLeft.anchoredPosition = new Vector2(leftArrow, arrowLeft.anchoredPosition.y);
            }
            RectTransform text = lr.Find("text") as RectTransform;
            if (text != null)
            {
                text.anchoredPosition = new Vector2(Mathf.Round((leftArrow + rightArrow) / 2f), text.anchoredPosition.y);
                RectTransform inner = text.Find("text") as RectTransform;
                if (inner != null)
                {
                    inner.sizeDelta = new Vector2(Mathf.Round(rightArrow - leftArrow - 110f), inner.sizeDelta.y);
                }
            }
        }

        private static GameObject BuildTitle(GameObject source, Transform holder)
        {
            GameObject t = UnityEngine.Object.Instantiate(source, holder, false);
            t.name = "custom_race_title";
            foreach (Component c in t.GetComponentsInChildren<Component>(true))
            {
                string n = c != null ? c.GetType().Name : "";
                if (n == "GameModeTitleViewModel" || n == "GameModeNameBinding" || n == "TextBinding")
                {
                    UnityEngine.Object.DestroyImmediate(c);
                }
            }
            SetShowOn(t, State);
            Transform content = t.transform.Find("content");
            foreach (string hide in new[] { "selection", "completion_rate" })
            {
                Transform x = content != null ? content.Find(hide) : null;
                if (x != null)
                {
                    // Removed rather than hidden: the title's animation would show it again.
                    UnityEngine.Object.DestroyImmediate(x.gameObject);
                }
            }
            Transform label = content != null ? content.Find("title/text") : null;
            Text text = label != null ? label.GetComponent<Text>() : null;
            if (text != null)
            {
                text.text = "CUSTOM RACE";
            }
            return t;
        }

        private static void Place(GameObject go, Transform parent, int sibling)
        {
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.SetSiblingIndex(Mathf.Min(sibling, parent.childCount - 1));
        }

        private static readonly MethodInfo BindManagerMethod = typeof(AbstractView).GetMethod("BindManager",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static void BindView(GameObject go)
        {
            AbstractView view = go.GetComponent<AbstractView>();
            if (view != null && BindManagerMethod != null)
            {
                BindManagerMethod.Invoke(view, null);
            }
        }

        private static void SetShowOn(GameObject go, string state)
        {
            ViewConfiguration cfg = go.GetComponent<ViewConfiguration>();
            if (cfg != null && cfg.ShowOnStateList != null)
            {
                cfg.ShowOnStateList.Clear();
                cfg.ShowOnStateList.Add(state);
            }
        }

        /// <summary>Background, globe, player count and menu sounds also show on our screen; the prompts know it.</summary>
        private static void EnsureStateHooks()
        {
            foreach (AbstractView v in SceneObjects<AbstractView>())
            {
                if (Array.IndexOf(SharedViews, v.gameObject.name) < 0)
                {
                    continue;
                }
                ViewConfiguration cfg = v.GetComponent<ViewConfiguration>();
                if (cfg != null && cfg.ShowOnStateList != null && !cfg.ShowOnStateList.Contains(State))
                {
                    cfg.ShowOnStateList.Add(State);
                }
            }
            foreach (ScreenMappedActionsManager m in SceneObjects<ScreenMappedActionsManager>())
            {
                var map = Traverse.Create(m).Field("_stateMap").GetValue<Dictionary<string, ScreenMappedActionsManager.StateKeyDisplayMapItem>>();
                if (map == null || map.ContainsKey(State))
                {
                    continue;
                }
                map[State] = new ScreenMappedActionsManager.StateKeyDisplayMapItem
                {
                    StateName = State,
                    Commands = new List<string> { "select", "back" }
                };
                foreach (string s in new[] { "MODE_SELECTION", "OPTIONS_GENERAL", "TRACK_SELECTION" })
                {
                    ScreenMappedActionsManager.StateKeyDisplayMapItem item;
                    if (map.TryGetValue(s, out item) && item.Commands != null)
                    {
                        Plugin.Log.LogInfo("Prompts on " + s + ": " + string.Join(", ", item.Commands.ToArray()));
                    }
                }
            }
        }

        private static IEnumerable<T> SceneObjects<T>() where T : Component
        {
            return Resources.FindObjectsOfTypeAll<T>().Where(o => o != null && o.gameObject.scene.IsValid());
        }
    }
}
