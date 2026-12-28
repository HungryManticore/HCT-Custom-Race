using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Aquiris.UI.Base;
using Aquiris.UI.Base.Config;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HCTCustomRace
{
    /// <summary>
    /// Debug aid for building the native Custom Race screen: the first time each interesting menu
    /// screen opens, writes the menu's screens/layers, every view and the full layout of the panels
    /// to reuse (Options rows, track selection map, title, prompts, world map) to
    /// BepInEx\HCTCustomRace-ui-dump\&lt;STATE&gt;.txt. F9 writes a dump of the current screen at any time.
    /// </summary>
    internal class UiDump : MonoBehaviour
    {
        private static readonly string[] AutoStates =
        {
            "MODE_SELECTION", "OPTIONS_GENERAL", "TRACK_SELECTION", "CAMPAIGN_CUP", "CAR_SELECTION", "TOURNAMENT_SELECTION"
        };

        // Panels dumped in full (by component type name).
        private static readonly string[] DetailTypes =
        {
            "GeneralOptionsViewModel", "OptionsMenuViewModel", "TrackSelectionViewModel", "GameModeTitleViewModel",
            "ScreenMapViewModel", "ModeSelectionViewModel", "CustomRaceViewModel"
        };

        private const int MaxLinesPerPanel = 6000;

        private readonly HashSet<string> _done = new HashSet<string>();
        private bool _subscribed;
        private string _folder;

        private void Start()
        {
            _folder = Path.Combine(Paths.BepInExRootPath, "HCTCustomRace-ui-dump");
        }

        private void Update()
        {
            if (!_subscribed && UIManager.Instance != null && UIManager.Instance.PossibleStateMap != null)
            {
                UIManager.Instance.OnAfterViewStateChange += OnStateChanged;
                _subscribed = true;
            }
            if (Plugin.DumpNativeUi.Value && Input.GetKeyDown(KeyCode.F9))
            {
                StartCoroutine(DumpLater("F9_" + DateTime.Now.ToString("HHmmss"), 0f));
            }
        }

        private void OnStateChanged(string previous, string state, int layer, object context)
        {
            if (!Plugin.DumpNativeUi.Value || state == null || _done.Contains(state) || Array.IndexOf(AutoStates, state) < 0)
            {
                return;
            }
            _done.Add(state);
            StartCoroutine(DumpLater(state, 2f));
        }

        private IEnumerator DumpLater(string name, float delay)
        {
            // Let intro animations and list population finish.
            yield return new WaitForSecondsRealtime(delay);
            try
            {
                Directory.CreateDirectory(_folder);
                string file = Path.Combine(_folder, name + ".txt");
                File.WriteAllText(file, BuildDump(name));
                Plugin.Log.LogInfo("UI dump written: " + file);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("UI dump failed: " + e);
            }
        }

        private static string BuildDump(string name)
        {
            var sb = new StringBuilder();
            sb.AppendLine("HCTCustomRace UI dump: " + name + "  (" + Screen.width + "x" + Screen.height + ")");
            Section(sb, "States", () => DumpStates(sb));
            Section(sb, "Cameras", () => DumpCameras(sb));
            Section(sb, "Root canvases", () => DumpCanvases(sb));
            Section(sb, "Views", () => DumpViews(sb));

            List<MonoBehaviour> all = Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(m => m != null).ToList();
            foreach (string type in DetailTypes)
            {
                foreach (MonoBehaviour m in all.Where(x => x.GetType().Name == type))
                {
                    string where = m.gameObject.scene.IsValid() ? "scene " + m.gameObject.scene.name : "PREFAB/ASSET";
                    Section(sb, "Panel " + type + " @ " + PathOf(m.transform) + " [" + where + "]", () =>
                    {
                        int lines = 0;
                        DumpTree(sb, m.transform, 0, ref lines);
                    });
                }
            }

            // Row templates used by the options lists, wherever they live (often prefabs).
            Section(sb, "Collection bindings", () =>
            {
                foreach (MonoBehaviour m in all.Where(x => x.GetType().Name == "CollectionBinding"))
                {
                    sb.AppendLine(PathOf(m.transform) + (m.gameObject.scene.IsValid() ? "" : "  [PREFAB]"));
                    DumpFields(sb, m, "    ");
                }
            });
            return sb.ToString();
        }

        private static void Section(StringBuilder sb, string title, Action body)
        {
            sb.AppendLine();
            sb.AppendLine("==== " + title);
            try
            {
                body();
            }
            catch (Exception e)
            {
                sb.AppendLine("!! " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void DumpStates(StringBuilder sb)
        {
            UIManager ui = UIManager.Instance;
            sb.AppendLine("Current: " + string.Join(" | ", ui.OrderedStates.Select((s, i) => i + ":" + (s ?? "-")).ToArray()));
            foreach (var g in ui.PossibleStateMap.GroupBy(kv => kv.Value).OrderBy(g => g.Key))
            {
                sb.AppendLine("Layer " + g.Key + ": " + string.Join(", ", g.Select(kv => kv.Key).OrderBy(s => s).ToArray()));
            }
            foreach (UIConfiguration cfg in Resources.FindObjectsOfTypeAll<UIConfiguration>())
            {
                sb.AppendLine("UIConfiguration @ " + PathOf(cfg.transform) + " forceActive=" + cfg.ForceActiveViews +
                              " cooldown=" + cfg.StateChangeCooldown + " blockDuringTransitions=" + cfg.BlockStateChangeDuringTransitions);
                foreach (DefaultStateEntry d in cfg.DefaultState)
                {
                    sb.AppendLine("  default: " + d.State);
                }
            }
        }

        private static void DumpCameras(StringBuilder sb)
        {
            foreach (Camera c in Camera.allCameras)
            {
                sb.AppendLine(PathOf(c.transform) + " depth=" + c.depth + " ortho=" + c.orthographic + " size=" + c.orthographicSize +
                              " mask=" + MaskNames(c.cullingMask) + " clear=" + c.clearFlags + " pos=" + c.transform.position +
                              " target=" + (c.targetTexture != null ? c.targetTexture.name : "screen"));
            }
        }

        private static void DumpCanvases(StringBuilder sb)
        {
            foreach (Canvas c in Resources.FindObjectsOfTypeAll<Canvas>().Where(c => c.isRootCanvas && c.gameObject.scene.IsValid()))
            {
                CanvasScaler sc = c.GetComponent<CanvasScaler>();
                sb.AppendLine(PathOf(c.transform) + " active=" + c.gameObject.activeInHierarchy + " mode=" + c.renderMode +
                              " cam=" + (c.worldCamera != null ? c.worldCamera.name : "-") + " planeDist=" + c.planeDistance +
                              " sort=" + c.sortingLayerName + "/" + c.sortingOrder + " layer=" + LayerMask.LayerToName(c.gameObject.layer) +
                              (sc != null ? " scaler=" + sc.uiScaleMode + " ref=" + sc.referenceResolution + " match=" + sc.matchWidthOrHeight : ""));
            }
        }

        private static void DumpViews(StringBuilder sb)
        {
            foreach (AbstractView v in Resources.FindObjectsOfTypeAll<AbstractView>().Where(v => v.gameObject.scene.IsValid())
                                                                                       .OrderBy(v => PathOf(v.transform)))
            {
                ViewConfiguration cfg = v.GetComponent<ViewConfiguration>();
                object state = HarmonyLib.Traverse.Create(v).Field("_lastViewState").GetValue();
                sb.Append(PathOf(v.transform)).Append("  <").Append(v.GetType().Name).Append(">")
                  .Append(" active=").Append(v.gameObject.activeInHierarchy).Append(" state=").Append(state);
                if (cfg != null)
                {
                    sb.Append(" disable=").Append(cfg.DisableMode).Append(" exit=").Append(cfg.ExitState)
                      .Append(" intro=").Append(cfg.IntroDelay).Append(" outro=").Append(cfg.OutroDelay)
                      .Append(" anim=").Append(cfg.ContainsAnimation)
                      .Append(" showOn=[").Append(string.Join(", ", (cfg.ShowOnStateList ?? new List<string>()).ToArray())).Append("]");
                }
                sb.AppendLine();
            }
        }

        private static void DumpTree(StringBuilder sb, Transform t, int depth, ref int lines)
        {
            if (lines > MaxLinesPerPanel)
            {
                return;
            }
            string ind = new string(' ', depth * 2);
            sb.Append(ind).Append("+ ").Append(t.name).Append(t.gameObject.activeSelf ? "" : " (inactive)")
              .Append(" layer=").Append(LayerMask.LayerToName(t.gameObject.layer));
            RectTransform rt = t as RectTransform;
            if (rt != null)
            {
                sb.Append(" aMin=").Append(V(rt.anchorMin)).Append(" aMax=").Append(V(rt.anchorMax)).Append(" pivot=").Append(V(rt.pivot))
                  .Append(" pos=").Append(V(rt.anchoredPosition)).Append(" size=").Append(V(rt.sizeDelta));
            }
            else
            {
                sb.Append(" localPos=").Append(t.localPosition.ToString("F3"));
            }
            sb.Append(" world=").Append(t.position.ToString("F3")).Append(" lossy=").Append(t.lossyScale.ToString("F5"))
              .Append(" localScale=").Append(t.localScale.ToString("F3")).Append(" worldRot=").Append(t.eulerAngles.ToString("F1"));

            if (t.localEulerAngles != Vector3.zero)
            {
                sb.Append(" rot=").Append(t.localEulerAngles);
            }
            sb.AppendLine();
            lines++;
            foreach (Component c in t.GetComponents<Component>())
            {
                if (c == null || c is Transform)
                {
                    continue;
                }
                sb.Append(ind).Append("    [").Append(c.GetType().Name).Append("] ").AppendLine(Describe(c));
                lines++;
                if (IsGameComponent(c))
                {
                    lines += DumpFields(sb, c, ind + "        ");
                }
            }
            for (int i = 0; i < t.childCount; i++)
            {
                DumpTree(sb, t.GetChild(i), depth + 1, ref lines);
            }
        }

        private static string Describe(Component c)
        {
            Behaviour b = c as Behaviour;
            string en = b != null && !b.enabled ? "(disabled) " : "";
            Text text = c as Text;
            if (text != null)
            {
                return en + "\"" + Short(text.text) + "\" font=" + (text.font != null ? text.font.name : "-") + " size=" + text.fontSize +
                       " color=" + text.color + " align=" + text.alignment + " best=" + text.resizeTextForBestFit + " raycast=" + text.raycastTarget;
            }
            Image img = c as Image;
            if (img != null)
            {
                return en + "sprite=" + (img.sprite != null ? img.sprite.name : "-") + " color=" + img.color + " type=" + img.type +
                       " mat=" + (img.material != null ? img.material.name : "-") + " raycast=" + img.raycastTarget;
            }
            RawImage raw = c as RawImage;
            if (raw != null)
            {
                return en + "tex=" + (raw.texture != null ? raw.texture.name : "-") + " color=" + raw.color;
            }
            Shadow sh = c as Shadow;
            if (sh != null)
            {
                return en + "dist=" + V(sh.effectDistance) + " color=" + sh.effectColor;
            }
            Camera cam = c as Camera;
            if (cam != null)
            {
                return en + "ortho=" + cam.orthographic + " fov=" + cam.fieldOfView + " size=" + cam.orthographicSize + " near=" + cam.nearClipPlane +
                       " far=" + cam.farClipPlane + " clear=" + cam.clearFlags + " bg=" + cam.backgroundColor + " mask=" + MaskNames(cam.cullingMask) +
                       " depth=" + cam.depth + " aspect=" + cam.aspect + " rect=" + cam.rect +
                       " target=" + (cam.targetTexture != null ? cam.targetTexture.name + " " + cam.targetTexture.width + "x" + cam.targetTexture.height : "screen");
            }
            LineRenderer lr = c as LineRenderer;
            if (lr != null)
            {
                string props = "";
                Material m = lr.sharedMaterial;
                if (m != null)
                {
                    foreach (string p in new[] { "_Offset", "_Alpha", "_Scale", "_Progress", "_Fill", "_Amount", "_Cutoff", "_Length", "_Speed", "_Tiling" })
                    {
                        if (m.HasProperty(p))
                        {
                            props += " " + p + "=" + m.GetFloat(p);
                        }
                    }
                    if (m.HasProperty("_Color"))
                    {
                        props += " _Color=" + m.GetColor("_Color");
                    }
                    props += " queue=" + m.renderQueue + " tex=" + (m.mainTexture != null ? m.mainTexture.name : "-") + " texScale=" + m.mainTextureScale;
                }
                string pts = "";
                for (int i = 0; i < Math.Min(3, lr.positionCount); i++)
                {
                    pts += lr.GetPosition(i).ToString("F2");
                }
                return en + "points=" + lr.positionCount + " first=" + pts + " world=" + lr.useWorldSpace + " width=" + lr.widthMultiplier +
                       " start/end=" + lr.startWidth + "/" + lr.endWidth + " align=" + lr.alignment + " bounds=" + lr.bounds +
                       " mat=" + (lr.sharedMaterial != null ? lr.sharedMaterial.name + "/" + lr.sharedMaterial.shader.name : "-") +
                       " sort=" + lr.sortingLayerName + "/" + lr.sortingOrder + " color=" + lr.startColor + " loop=" + lr.loop + props;
            }
            if (false)
            {
                return en + "points=" + lr.positionCount + " world=" + lr.useWorldSpace + " width=" + lr.widthMultiplier +
                       " mat=" + (lr.sharedMaterial != null ? lr.sharedMaterial.name + "/" + lr.sharedMaterial.shader.name : "-") +
                       " sort=" + lr.sortingLayerName + "/" + lr.sortingOrder + " color=" + lr.startColor + " loop=" + lr.loop;
            }
            Renderer r = c as Renderer;
            if (r != null)
            {
                return en + "mat=" + (r.sharedMaterial != null ? r.sharedMaterial.name : "-") + " sort=" + r.sortingLayerName + "/" + r.sortingOrder;
            }
            Canvas cv = c as Canvas;
            if (cv != null)
            {
                return en + "root=" + cv.isRootCanvas + " override=" + cv.overrideSorting + " sort=" + cv.sortingOrder + " mode=" + cv.renderMode;
            }
            CanvasGroup cg = c as CanvasGroup;
            if (cg != null)
            {
                return "alpha=" + cg.alpha + " interactable=" + cg.interactable + " blocks=" + cg.blocksRaycasts;
            }
            Animator an = c as Animator;
            if (an != null)
            {
                string ps = "";
                try
                {
                    if (an.isActiveAndEnabled && an.runtimeAnimatorController != null)
                    {
                        ps = " params=" + string.Join(",", an.parameters.Select(p => p.name + ":" + p.type).ToArray());
                    }
                }
                catch
                {
                }
                return en + "controller=" + (an.runtimeAnimatorController != null ? an.runtimeAnimatorController.name : "-") +
                       " clips=" + (an.runtimeAnimatorController != null
                           ? string.Join(",", an.runtimeAnimatorController.animationClips.Select(a => a.name).Distinct().ToArray()) : "") + ps;
            }
            Selectable s = c as Selectable;
            if (s != null)
            {
                Navigation n = s.navigation;
                return en + "interactable=" + s.interactable + " nav=" + n.mode + " transition=" + s.transition +
                       (n.mode == Navigation.Mode.Explicit
                           ? " up=" + N(n.selectOnUp) + " down=" + N(n.selectOnDown) + " left=" + N(n.selectOnLeft) + " right=" + N(n.selectOnRight)
                           : "");
            }
            LayoutGroup lg = c as LayoutGroup;
            if (lg != null)
            {
                HorizontalOrVerticalLayoutGroup hv = lg as HorizontalOrVerticalLayoutGroup;
                return en + "padding=" + lg.padding + " align=" + lg.childAlignment +
                       (hv != null ? " spacing=" + hv.spacing + " ctrlW=" + hv.childControlWidth + " ctrlH=" + hv.childControlHeight +
                                     " expandW=" + hv.childForceExpandWidth + " expandH=" + hv.childForceExpandHeight : "");
            }
            LayoutElement le = c as LayoutElement;
            if (le != null)
            {
                return en + "min=" + le.minWidth + "x" + le.minHeight + " pref=" + le.preferredWidth + "x" + le.preferredHeight +
                       " flex=" + le.flexibleWidth + "x" + le.flexibleHeight + " ignore=" + le.ignoreLayout;
            }
            ContentSizeFitter f = c as ContentSizeFitter;
            if (f != null)
            {
                return en + "h=" + f.horizontalFit + " v=" + f.verticalFit;
            }
            return en.TrimEnd();
        }

        private static bool IsGameComponent(Component c)
        {
            string asm = c.GetType().Assembly.GetName().Name;
            return asm == "Assembly-CSharp" || asm.StartsWith("aq-");
        }

        /// <summary>All instance fields of a game script (serialized settings, binding names, references).</summary>
        private static int DumpFields(StringBuilder sb, object o, string ind)
        {
            int lines = 0;
            for (Type t = o.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(Behaviour); t = t.BaseType)
            {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.Name.Contains("k__BackingField") && !f.FieldType.IsPrimitive && f.FieldType != typeof(string))
                    {
                        continue;
                    }
                    string value;
                    try
                    {
                        value = Value(f.GetValue(o), 0);
                    }
                    catch (Exception e)
                    {
                        value = "!" + e.GetType().Name;
                    }
                    if (value == null)
                    {
                        continue;
                    }
                    sb.Append(ind).Append(f.Name).Append(" = ").AppendLine(value);
                    lines++;
                }
            }
            return lines;
        }

        private static string Value(object v, int depth)
        {
            if (v == null)
            {
                return "null";
            }
            UnityEngine.Object uo = v as UnityEngine.Object;
            if (uo != null || v is UnityEngine.Object)
            {
                if (uo == null)
                {
                    return "missing";
                }
                Component comp = uo as Component;
                if (comp != null)
                {
                    return comp.GetType().Name + "@" + PathOf(comp.transform) + (comp.gameObject.scene.IsValid() ? "" : " [PREFAB]");
                }
                GameObject go = uo as GameObject;
                if (go != null)
                {
                    return "GameObject@" + PathOf(go.transform) + (go.scene.IsValid() ? "" : " [PREFAB]");
                }
                return uo.GetType().Name + ":" + uo.name;
            }
            Type type = v.GetType();
            if (v is string)
            {
                return "\"" + Short((string)v) + "\"";
            }
            if (type.IsPrimitive || type.IsEnum || v is Vector2 || v is Vector3 || v is Color || v is Rect)
            {
                return v.ToString();
            }
            if (v is Delegate)
            {
                Delegate d = (Delegate)v;
                return "delegate " + string.Join(",", d.GetInvocationList().Select(x => x.Method.DeclaringType.Name + "." + x.Method.Name).ToArray());
            }
            if (depth >= 2)
            {
                return type.Name;
            }
            IEnumerable list = v as IEnumerable;
            if (list != null)
            {
                var items = new List<string>();
                int n = 0;
                foreach (object item in list)
                {
                    if (n++ < 12)
                    {
                        items.Add(Value(item, depth + 1));
                    }
                }
                return type.Name + "(" + n + ")[" + string.Join("; ", items.ToArray()) + (n > 12 ? "; ..." : "") + "]";
            }
            // Small serializable classes (property bindings, config entries): their fields, one level.
            if (type.Assembly.GetName().Name == "Assembly-CSharp" || type.Assembly.GetName().Name.StartsWith("aq-"))
            {
                var parts = new List<string>();
                foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (parts.Count >= 10)
                    {
                        break;
                    }
                    object fv;
                    try
                    {
                        fv = f.GetValue(v);
                    }
                    catch
                    {
                        continue;
                    }
                    parts.Add(f.Name.Replace("k__BackingField", "").Trim('<', '>') + "=" + Value(fv, depth + 1));
                }
                return type.Name + "{" + string.Join(", ", parts.ToArray()) + "}";
            }
            return Short(v.ToString());
        }

        private static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent)
            {
                names.Add(t.name);
            }
            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        private static string MaskNames(int mask)
        {
            var names = new List<string>();
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    string n = LayerMask.LayerToName(i);
                    names.Add(string.IsNullOrEmpty(n) ? i.ToString() : n);
                }
            }
            return string.Join(",", names.ToArray());
        }

        private static string N(Selectable s)
        {
            return s != null ? s.name : "-";
        }

        private static string V(Vector2 v)
        {
            return "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + ")";
        }

        private static string Short(string s)
        {
            if (s == null)
            {
                return "";
            }
            s = s.Replace("\n", "\\n").Replace("\r", "");
            return s.Length > 80 ? s.Substring(0, 80) + "..." : s;
        }
    }
}
