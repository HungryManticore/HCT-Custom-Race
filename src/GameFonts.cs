using System;
using System.Linq;
using Aquiris.HorizonChase.NewUI.Component;
using UnityEngine;
using UnityEngine.UI;

namespace HCTCustomRace
{
    /// <summary>
    /// The game's own UI fonts, taken from the mode-selection menu: the outlined display font of
    /// the menu entries, and the font of the scrolling description under them.
    /// </summary>
    internal static class GameFonts
    {
        public static Font Display;
        public static Font Body;
        public static Color OutlineColor = new Color(0f, 0f, 0f, 0.8f);
        public static float OutlineDistance = 2f;
        public static bool HasOutline;

        /// <summary>The text effects of the menu entries (Unity UI Shadow / Outline components).</summary>
        public class Effect
        {
            public bool IsOutline;      // Outline: 4 copies around; Shadow: 1 copy at an offset
            public Vector2 Distance;    // Unity UI units, y up
            public Color Color;
        }

        public static readonly System.Collections.Generic.List<Effect> Effects = new System.Collections.Generic.List<Effect>();
        public static float ReferenceFontSize = 32f;
        private static bool _logged;

        public static void Capture(ModeSelectionViewModel vm)
        {
            try
            {
                Text display = null;
                if (MenuButtonInjector.Button != null)
                {
                    display = MenuButtonInjector.Button.GetComponentInChildren<Text>(true);
                }
                if (display == null && vm != null)
                {
                    // The font most entries of the menu use.
                    display = vm.GetComponentsInChildren<Text>(true)
                        .Where(t => t.font != null)
                        .GroupBy(t => t.font)
                        .OrderByDescending(g => g.Count())
                        .Select(g => g.First())
                        .FirstOrDefault();
                }
                if (display != null && display.font != null)
                {
                    Display = display.font;
                    Effects.Clear();
                    ReferenceFontSize = Mathf.Max(1, display.fontSize);
                    foreach (Shadow sh in display.GetComponents<Shadow>())
                    {
                        if (!sh.enabled) { continue; }
                        Effects.Add(new Effect { IsOutline = sh is Outline, Distance = sh.effectDistance, Color = sh.effectColor });
                    }
                    HasOutline = Effects.Count > 0;
                }

                UIModeDescription desc = vm != null ? vm.GetComponentInChildren<UIModeDescription>(true) : null;
                if (desc == null)
                {
                    desc = UnityEngine.Object.FindObjectOfType<UIModeDescription>();
                }
                Text body = desc != null ? (desc.GetComponent<Text>() ?? desc.GetComponentInChildren<Text>(true)) : null;
                if (body != null && body.font != null)
                {
                    Body = body.font;
                }

                string over = Plugin.FontOverride.Value;
                if (!string.IsNullOrEmpty(over))
                {
                    Font f = Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(x => x.name == over);
                    if (f != null) { Display = f; Body = f; }
                }
                if (Body == null) { Body = Display; }

                if (!_logged)
                {
                    _logged = true;
                    Plugin.Log.LogInfo(string.Format("Fonts: display='{0}'{1}, body='{2}'. Fonts loaded in the game: {3}",
                        Display != null ? Display.name + (Display.dynamic ? "" : " (not dynamic)") : "none",
                        HasOutline ? " with " + string.Join(", ", Effects.Select(e => (e.IsOutline ? "outline " : "shadow ") + e.Distance + " " + e.Color).ToArray()) + ", size " + ReferenceFontSize : "",
                        Body != null ? Body.name : "none",
                        string.Join(", ", Resources.FindObjectsOfTypeAll<Font>().Select(x => x.name).Distinct().ToArray())));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not read the game's fonts: " + e.Message);
            }
        }
    }
}
