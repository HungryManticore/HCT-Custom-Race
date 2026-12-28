using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "hct.customrace";
        public const string Name = "Custom Race";
        public const string Version = "0.9.4";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        // Menu / UI
        internal static ConfigEntry<KeyboardShortcut> OpenMenuKey;
        internal static ConfigEntry<bool> InjectMenuButton;
        internal static ConfigEntry<string> ButtonLabel;
        internal static ConfigEntry<bool> DumpModeSelectionHierarchy;
        internal static ConfigEntry<bool> DumpNativeUi;
        internal static ConfigEntry<bool> NativeMenu;
        internal static ConfigEntry<float> MenuScale;
        internal static ConfigEntry<string> FontOverride;

        // Remembered race settings
        internal static ConfigEntry<string> LastRaceId;
        internal static ConfigEntry<int> LastLaps;
        internal static ConfigEntry<int> LastOpponents;
        internal static ConfigEntry<string> LastDifficulty;
        internal static ConfigEntry<string> LastCondition;
        internal static ConfigEntry<bool> LastSennaRoster;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            OpenMenuKey = Config.Bind("Menu", "OpenMenuKey", new KeyboardShortcut(KeyCode.F8),
                "Opens the Custom Race menu while the Single Player mode list (Campaigns / Tournament / Endurance...) is on screen. Fallback in case the injected menu button doesn't appear.");
            InjectMenuButton = Config.Bind("Menu", "InjectMenuButton", true,
                "Add a 'Custom Race' entry under 'Endurance' in the mode list.");
            ButtonLabel = Config.Bind("Menu", "ButtonLabel", "CUSTOM RACE", "Text of the injected menu entry.");
            NativeMenu = Config.Bind("General", "NativeMenu", true,
                "Build the Custom Race screen from the game's own menu parts (false: the older overlay).");
            DumpNativeUi = Config.Bind("Debug", "DumpUiLayout", false,
                "Write the layout of menu screens to BepInEx\\HCTCustomRace-ui-dump (F9 dumps the current screen).");
            DumpModeSelectionHierarchy = Config.Bind("Debug", "DumpModeSelectionHierarchy", false,
                "Write the mode-selection menu's object tree to the BepInEx log (for troubleshooting the injected button).");
            FontOverride = Config.Bind("Menu", "FontOverride", "",
                "Name of a font loaded by the game to use in the Custom Race menu (the log lists them). Empty = the mode menu's font.");
            MenuScale = Config.Bind("Menu", "MenuScale", 1.0f, "Extra scale factor for the Custom Race menu (1 = sized for the screen height).");

            LastRaceId = Config.Bind("LastRace", "RaceId", "", "Last track picked (internal id).");
            LastLaps = Config.Bind("LastRace", "Laps", 0, "0 = track default.");
            LastOpponents = Config.Bind("LastRace", "Opponents", 19, "Number of AI cars (0-19, fewer in split screen).");
            LastDifficulty = Config.Bind("LastRace", "Difficulty", "Easy", "Easy, Medium or Hard (same presets as Tournament).");
            LastCondition = Config.Bind("LastRace", "Condition", "", "Empty = track default, otherwise TimeOfDay|Weather, e.g. Night|None.");

            LastSennaRoster = Config.Bind("LastRace", "SennaRoster", false, "Race with the Senna Forever F1 cars instead of the standard cars.");

            try
            {
                RRApplication.OnBeforeInitializeUpgrades = (Action)Delegate.Combine(
                    RRApplication.OnBeforeInitializeUpgrades, new Action(SennaRace.OnBeforeInitializeUpgrades));
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not hook upgrade setup: " + e.Message);
            }

            try
            {
                new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
                Log.LogInfo("Patches applied.");
            }
            catch (Exception e)
            {
                Log.LogError("Failed to apply patches: " + e);
            }

            gameObject.AddComponent<CustomRaceMenu>();
            if (DumpNativeUi.Value)
            {
                gameObject.AddComponent<UiDump>();
            }
        }
    }
}
