using System;
using System.Collections.Generic;
using System.Reflection;
using Aquiris.HorizonChase.Data;
using Aquiris.HorizonChase.Model.Game;
using Aquiris.HorizonChase.NewUI;
using Aquiris.HorizonChase.NewUI.Component;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    internal static class CustomRaceState
    {
        /// <summary>Settings waiting for StaticData.StartSelectedGameMode to build the game mode.</summary>
        internal static CustomRaceSettings Pending;

        internal static CustomRaceGameModeData Current
        {
            get { return StaticData.GameModeData as CustomRaceGameModeData; }
        }
    }

    // --- Create our game mode instead of a normal Tournament when the Custom Race menu asks for it ---

    [HarmonyPatch(typeof(GameModeDataFactory), "GetGameModeData", new Type[] { typeof(EGameMode) })]
    internal static class Patch_Factory_New
    {
        private static bool Prefix(EGameMode gameMode, ref GameModeData __result)
        {
            if (gameMode != EGameMode.Tournament || CustomRaceState.Pending == null)
            {
                return true;
            }
            CustomRaceSettings s = CustomRaceState.Pending;
            CustomRaceState.Pending = null;
            __result = new CustomRaceGameModeData(s);
            return false;
        }
    }

    [HarmonyPatch(typeof(GameModeDataFactory), "GetGameModeData", new Type[] { typeof(GameModeData) })]
    internal static class Patch_Factory_Reset
    {
        private static bool Prefix(GameModeData oldGameModeData, ref GameModeData __result)
        {
            CustomRaceGameModeData old = oldGameModeData as CustomRaceGameModeData;
            if (old == null)
            {
                return true;
            }
            __result = new CustomRaceGameModeData(old.Settings);
            return false;
        }
    }

    // --- Opponent count and lap count, applied once the track is loaded ---

    [HarmonyPatch(typeof(EnemyCarManager), "InitSplineCars")]
    internal static class Patch_InitSplineCars
    {
        private static readonly FieldInfo EnemyCarsField = AccessTools.Field(typeof(EnemyCarManager), "m_enemyCars");

        private static void Postfix(EnemyCarManager __instance)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null)
            {
                return;
            }
            try
            {
                if (RRApplication.Instance != null && RRApplication.Instance.RaceDataManager != null)
                {
                    mode.ApplyToRaceData(RRApplication.Instance.RaceDataManager.Data);
                }

                List<EnemyCarSplineController> cars = EnemyCarsField.GetValue(__instance) as List<EnemyCarSplineController>;
                if (cars == null)
                {
                    return;
                }
                int keep = Mathf.Clamp(mode.Settings.Opponents, 0, cars.Count);
                for (int i = cars.Count - 1; i >= keep; i--)
                {
                    if (cars[i] != null)
                    {
                        UnityEngine.Object.Destroy(cars[i].gameObject);
                    }
                    cars.RemoveAt(i);
                }
                Plugin.Log.LogInfo("Opponents on the grid: " + cars.Count);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("InitSplineCars patch failed: " + e);
            }
        }
    }

    // --- Time of day / weather: swap the track's sky animation for one from the game's catalogue ---

    [HarmonyPatch(typeof(EnvironmentManager), "SetAnimation")]
    internal static class Patch_SetAnimation
    {
        private static void Prefix(ref AnimationClip p_animation)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null || !mode.RaceActive || p_animation == null || mode.Settings.SkyClip == null)
            {
                return;
            }
            p_animation = mode.Settings.SkyClip;
        }
    }

    // --- Senna Forever tracks live in a separate item database, and with the Senna roster the game
    //     looks everything up there. During a custom race, look up anything missing from one
    //     database in the other. ---

    [HarmonyPatch(typeof(GameItemContainer), "GetGameItem", new Type[] { typeof(string) })]
    internal static class Patch_GetGameItem
    {
        [ThreadStatic] private static bool _inside;

        private static void Postfix(GameItemContainer __instance, string itemId, ref com.aquiris.retroracers.model.item.game.GameItem __result)
        {
            if (__result != null || _inside || string.IsNullOrEmpty(itemId))
            {
                return;
            }
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null || !(mode.Settings.IsSenna || mode.Settings.SennaRoster))
            {
                return;
            }
            _inside = true;
            try
            {
                GameItemContainer ayrton = GameItemContainer.AyrtonInstance;
                GameItemContainer original = GameItemContainer.Instance(GameItemContainer.ContainerType.Original);
                GameItemContainer other = __instance == ayrton ? original : ayrton;
                if (other != null && other != __instance)
                {
                    __result = other.GetGameItem(itemId);
                }
            }
            finally
            {
                _inside = false;
            }
        }
    }

    // --- Menu navigation ---

    [HarmonyPatch(typeof(UIStateManager), "ShowPrevious")]
    internal static class Patch_ShowPrevious
    {
        private static bool Prefix()
        {
            if (NativeMenu.IsActive)
            {
                NativeMenu.Back();
                return false;
            }
            if (CustomRaceMenu.BlocksGameInput)
            {
                return false;
            }
            // "Back" on the car selection screen returns to our menu instead of the Tournament screens.
            if (SennaPicker.Current != null && UIStateManager.IsStateActive("CAR_SELECTION_AYRTON_CHAMPIONSHIP") &&
                AyrtonChampionshipCarSelectionManager.Instance != null)
            {
                AyrtonChampionshipCarSelectionManager.Instance.OnBackFromCarSelection();
                return false;
            }
            if (CustomRaceState.Current != null && UIStateManager.IsStateActive("CAR_SELECTION"))
            {
                CustomRaceMenu.ReturnToMenu();
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(UIStateManager), "ShowNext")]
    internal static class Patch_ShowNext
    {
        private static bool Prefix()
        {
            return !CustomRaceMenu.BlocksGameInput;
        }
    }

    [HarmonyPatch(typeof(ModeSelectionViewModel), "OnEnable")]
    internal static class Patch_ModeSelectionEnable
    {
        private static void Postfix(ModeSelectionViewModel __instance)
        {
            CustomRaceMenu.OnModeSelectionEnabled(__instance);
        }
    }

    [HarmonyPatch(typeof(ModeSelectionViewModel), "StartGameMode")]
    internal static class Patch_StartGameMode
    {
        private static bool Prefix()
        {
            if (CustomRaceMenu.BlocksGameInput)
            {
                return false;
            }
            if (CustomRaceMenu.IsOurButtonSelected())
            {
                CustomRaceMenu.Open();
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(ModeSelectionViewModel), "ShowOptions")]
    internal static class Patch_ShowOptions
    {
        private static bool Prefix() { return !CustomRaceMenu.BlocksGameInput; }
    }

    [HarmonyPatch(typeof(ModeSelectionViewModel), "QuitApplication")]
    internal static class Patch_Quit
    {
        private static bool Prefix() { return !CustomRaceMenu.BlocksGameInput; }
    }
}

namespace HCTCustomRace
{
    // --- Music: the game picks a track's music by its position in the main track list, which
    //     Senna tracks aren't in (index -1 -> crash that stops the loading screen). ---

    [HarmonyLib.HarmonyPatch(typeof(AudioManager), "GetMusicByRaceIndex")]
    internal static class Patch_MusicByRaceIndex
    {
        private static bool Prefix(AudioManager __instance, ref UnityEngine.AudioClip __result)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null || !(mode.Settings.IsSenna || mode.Settings.SennaRoster))
            {
                return true;
            }
            __result = mode.Settings.IsSenna ? SennaMusic.Find(mode.Settings.Race.ItemId) : null;
            if (__result == null && __instance.Music != null && __instance.Music.Count > 0)
            {
                int index = -1;
                try
                {
                    GameItemContainer container = mode.Settings.IsSenna
                        ? GameItemContainer.AyrtonInstance
                        : GameItemContainer.Instance(GameItemContainer.ContainerType.Original);
                    index = container.GetIndexOfRace(mode.Settings.Race);
                }
                catch (System.Exception) { }
                __result = __instance.Music[System.Math.Max(0, index) % __instance.Music.Count];
            }
            return false;
        }
    }

    // Safety net: never let a music problem stop a custom race from loading.
    [HarmonyLib.HarmonyPatch(typeof(AudioManager), "StartSceneMusic")]
    internal static class Patch_StartSceneMusic
    {
        private static System.Exception Finalizer(System.Exception __exception)
        {
            if (__exception != null && CustomRaceState.Current != null)
            {
                Plugin.Log.LogWarning("Music for this track failed to start: " + __exception.Message);
                return null;
            }
            return __exception;
        }
    }

    internal static class SennaMusic
    {
        /// <summary>The music Senna Forever plays on this track (from the career events).</summary>
        internal static UnityEngine.AudioClip Find(string raceId)
        {
            try
            {
                foreach (AyrtonCareerTimeline timeline in AyrtonReferences.Instance.CarrerTimelines)
                {
                    foreach (RaceTimelineEvent ev in timeline.GetAllRacesEvent())
                    {
                        if (ev != null && ev.MusicToPlay != null &&
                            string.Equals(ev.RaceName, raceId, System.StringComparison.OrdinalIgnoreCase))
                        {
                            return ev.MusicToPlay;
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not look up Senna music: " + e.Message);
            }
            return null;
        }
    }
}

namespace HCTCustomRace
{
    // The "<cup> TOURNAMENT / RACE 1/1" banner at the start: Senna tracks belong to a Senna Forever
    // "cup" with no display name (shown as *ayrton_story*), and with the Senna cars the game shows
    // the Senna championship difficulty instead of the city.
    [HarmonyLib.HarmonyPatch(typeof(Aquiris.HorizonChase.NewUI.ViewModel.TrackNameViewModel), "OnEnable")]
    internal static class Patch_TrackNameBanner
    {
        private static void Postfix(Aquiris.HorizonChase.NewUI.ViewModel.TrackNameViewModel __instance)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null)
            {
                return;
            }
            try
            {
                string summer = SummerVibes.RaceName(mode.Settings.Extra);
                if (summer != null)
                {
                    __instance.TrackName.Value = summer.ToUpper();
                }
                if (mode.Settings.IsSenna)
                {
                    __instance.CupName.Value = string.Format(TextLocalization.Localize("compound_cup_name"), "SENNA FOREVER").ToUpper();
                }
                if (mode.SennaRaceRunning)
                {
                    string city = "SENNA FOREVER";
                    if (!mode.Settings.IsSenna)
                    {
                        com.aquiris.retroracers.model.item.game.city.City c = GameItemContainer
                            .Instance(GameItemContainer.ContainerType.Original)
                            .GetGameItem<com.aquiris.retroracers.model.item.game.city.City>(mode.Settings.Race.CityId);
                        if (c != null)
                        {
                            city = LocalizationManager.GetCityName(c);
                        }
                    }
                    __instance.CityName.Value = city.ToUpper();
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not set the race banner: " + e.Message);
            }
        }
    }

    // Results screen title: "City - Track" with the Summer Vibes track name.
    [HarmonyLib.HarmonyPatch(typeof(Aquiris.HorizonChase.NewUI.ViewModel.ResultsTitleViewModel), "OnEnable")]
    internal static class Patch_ResultsTitle
    {
        private static void Postfix(Aquiris.HorizonChase.NewUI.ViewModel.ResultsTitleViewModel __instance)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null || mode.Settings == null || mode.Settings.Extra == null)
            {
                return;
            }
            try
            {
                string summer = SummerVibes.RaceName(mode.Settings.Extra);
                string current = __instance.CityAndTrackName.Value ?? "";
                int dash = current.LastIndexOf(" - ", System.StringComparison.Ordinal);
                if (summer != null)
                {
                    __instance.CityAndTrackName.Value = dash >= 0 ? current.Substring(0, dash + 3) + summer : summer;
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not set the results title: " + e.Message);
            }
        }
    }
}
