using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Aquiris.HorizonChase.NewUI.Component;
using Aquiris.UI.MVVM;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HCTCustomRace
{
    /// <summary>Clicking / submitting the injected entry opens the Custom Race menu.</summary>
    public class CustomRaceButtonHandler : MonoBehaviour, ISubmitHandler, IPointerClickHandler
    {
        public void OnSubmit(BaseEventData eventData)
        {
            CustomRaceMenu.Open();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            CustomRaceMenu.Open();
        }
    }

    /// <summary>
    /// Copies the "Endurance" entry of the mode-selection menu, strips the game's bindings from the
    /// copy and places it right below Endurance as "Custom Race".
    /// </summary>
    internal static class MenuButtonInjector
    {
        internal static GameObject Button;

        private static readonly FieldInfo MethodNameField = AccessTools.Field(typeof(CommandBinding), "_methodName");

        internal static void TryInject(ModeSelectionViewModel vm)
        {
            if (Button != null || vm == null)
            {
                return;
            }
            try
            {
                if (Plugin.DumpModeSelectionHierarchy.Value)
                {
                    Plugin.Log.LogInfo("Mode selection hierarchy:\n" + Dump(vm.transform));
                }

                GameObject source = FindEnduranceEntry(vm);
                if (source == null)
                {
                    Plugin.Log.LogWarning("Could not find the Endurance entry; use the hotkey (" +
                                          Plugin.OpenMenuKey.Value + ") on the mode list instead.");
                    return;
                }
                Button = CreateCopy(source);
                Plugin.Log.LogInfo("Custom Race entry added below '" + source.name + "'.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Adding the menu entry failed: " + e);
            }
        }

        private static GameObject FindEnduranceEntry(ModeSelectionViewModel vm)
        {
            foreach (CommandBinding b in vm.GetComponentsInChildren<CommandBinding>(true))
            {
                string method = MethodNameField != null ? MethodNameField.GetValue(b) as string : null;
                if (method != "SelectEndurance")
                {
                    continue;
                }
                Selectable sel = b.GetComponent<Selectable>() ?? b.GetComponentInParent<Selectable>();
                return sel != null ? sel.gameObject : b.gameObject;
            }
            return null;
        }

        private static bool ShouldStrip(Component c)
        {
            if (c == null || c is Transform || c is Graphic || c is Selectable || c is LayoutElement ||
                c is CanvasRenderer || c is ILayoutController || c is Mask || c is RectMask2D)
            {
                return false;
            }
            Type t = c.GetType();
            string ns = t.Namespace ?? "";
            if (c is CommandBinding || ns.StartsWith("Aquiris.UI.MVVM") || t.Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            // Event triggers would call back into the mode-selection view model.
            return c is EventTrigger;
        }

        private static GameObject CreateCopy(GameObject source)
        {
            Transform parent = source.transform.parent;

            // Instantiate under an inactive holder so none of the copied scripts wake up.
            GameObject holder = new GameObject("CustomRaceHolder");
            holder.SetActive(false);
            GameObject copy = UnityEngine.Object.Instantiate(source, holder.transform, false);
            copy.name = "CustomRaceEntry";

            for (int pass = 0; pass < 3; pass++)
            {
                foreach (Component c in copy.GetComponentsInChildren<Component>(true))
                {
                    if (ShouldStrip(c))
                    {
                        try { UnityEngine.Object.DestroyImmediate(c); } catch (Exception) { }
                    }
                }
            }

            UnityEngine.UI.Button uiButton = copy.GetComponent<UnityEngine.UI.Button>();
            if (uiButton != null)
            {
                uiButton.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            }
            Selectable copySel = copy.GetComponent<Selectable>();
            if (copySel == null)
            {
                copySel = copy.AddComponent<UnityEngine.UI.Button>();
            }
            copySel.interactable = true;
            copy.AddComponent<CustomRaceButtonHandler>();

            foreach (TMP_Text t in copy.GetComponentsInChildren<TMP_Text>(true))
            {
                if (!string.IsNullOrEmpty(t.text)) { t.text = Plugin.ButtonLabel.Value; }
            }
            foreach (Text t in copy.GetComponentsInChildren<Text>(true))
            {
                if (!string.IsNullOrEmpty(t.text)) { t.text = Plugin.ButtonLabel.Value; }
            }

            copy.transform.SetParent(parent, false);
            copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
            UnityEngine.Object.Destroy(holder);

            PlaceBelow(source, copy);
            LinkNavigation(source.GetComponent<Selectable>(), copySel);
            return copy;
        }

        /// <summary>If no layout group positions the entries, move the copy (and everything below it) by one row.</summary>
        private static void PlaceBelow(GameObject source, GameObject copy)
        {
            Transform parent = source.transform.parent;
            if (parent != null && parent.GetComponent<LayoutGroup>() != null)
            {
                return;
            }
            RectTransform src = source.transform as RectTransform;
            RectTransform cpy = copy.transform as RectTransform;
            if (src == null || cpy == null)
            {
                return;
            }

            // Row spacing = distance to the entry above (e.g. Tournament), else the entry's own height.
            Vector3 step = Vector3.down * (src.rect.height * src.lossyScale.y);
            Selectable srcSel = source.GetComponent<Selectable>();
            if (srcSel != null && srcSel.navigation.mode == Navigation.Mode.Explicit && srcSel.navigation.selectOnUp != null)
            {
                Vector3 d = srcSel.navigation.selectOnUp.transform.position - src.position;
                if (d.y > 0.01f) { step = new Vector3(0f, -d.y, 0f); }
            }
            else if (parent != null && source.transform.GetSiblingIndex() > 0)
            {
                Transform above = parent.GetChild(source.transform.GetSiblingIndex() - 1);
                float dy = above.position.y - src.position.y;
                if (dy > 0.01f) { step = new Vector3(0f, -dy, 0f); }
            }

            cpy.position = src.position + step;

            // Push down every other menu entry that sits below Endurance in the same column.
            Transform root = parent != null && parent.parent != null ? parent.parent : parent;
            if (root == null) { return; }
            List<Transform> moved = new List<Transform>();
            float colHalfWidth = Mathf.Max(50f, src.rect.width * src.lossyScale.x);
            foreach (Selectable s in root.GetComponentsInChildren<Selectable>(true))
            {
                Transform t = s.transform;
                if (t == src || t == cpy || t.IsChildOf(cpy) || t.IsChildOf(src))
                {
                    continue;
                }
                if (t.position.y >= src.position.y - 0.01f || Mathf.Abs(t.position.x - src.position.x) > colHalfWidth)
                {
                    continue;
                }
                // Move the topmost transform that is not shared with Endurance.
                Transform m = t;
                while (m.parent != null && m.parent != parent && m.parent != root && !src.IsChildOf(m.parent))
                {
                    m = m.parent;
                }
                if (src.IsChildOf(m) || moved.Contains(m))
                {
                    continue;
                }
                moved.Add(m);
            }
            foreach (Transform m in moved)
            {
                m.position += step;
            }
        }

        private static void LinkNavigation(Selectable src, Selectable copy)
        {
            if (src == null || copy == null)
            {
                return;
            }
            Navigation srcNav = src.navigation;
            if (srcNav.mode != Navigation.Mode.Explicit)
            {
                Navigation auto = copy.navigation;
                auto.mode = srcNav.mode;
                copy.navigation = auto;
                return;
            }
            Selectable below = srcNav.selectOnDown;
            srcNav.selectOnDown = copy;
            src.navigation = srcNav;

            Navigation cn = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = src,
                selectOnDown = below,
                selectOnLeft = srcNav.selectOnLeft,
                selectOnRight = srcNav.selectOnRight
            };
            copy.navigation = cn;

            if (below != null)
            {
                Navigation bn = below.navigation;
                if (bn.mode == Navigation.Mode.Explicit && bn.selectOnUp == src)
                {
                    bn.selectOnUp = copy;
                    below.navigation = bn;
                }
            }
        }

        internal static string Dump(Transform t)
        {
            StringBuilder sb = new StringBuilder();
            DumpRec(t, 0, sb);
            return sb.ToString();
        }

        private static void DumpRec(Transform t, int depth, StringBuilder sb)
        {
            sb.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (inactive)").Append(" [");
            foreach (Component c in t.GetComponents<Component>())
            {
                if (c == null || c is Transform) { continue; }
                sb.Append(c.GetType().Name);
                CommandBinding cb = c as CommandBinding;
                if (cb != null && MethodNameField != null)
                {
                    sb.Append("(").Append(MethodNameField.GetValue(cb)).Append(")");
                }
                sb.Append(' ');
            }
            sb.Append("]\n");
            for (int i = 0; i < t.childCount; i++)
            {
                DumpRec(t.GetChild(i), depth + 1, sb);
            }
        }
    }
}
