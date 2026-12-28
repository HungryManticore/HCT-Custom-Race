using System;
using System.Collections.Generic;
using System.Linq;
using Aquiris.HorizonChase.Data;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>
    /// Patches for races with the Senna Forever roster. While such a race runs the game believes it
    /// is in a Senna championship; these stop it from reading or writing championship progress
    /// and give it the drivers and car picked in the Custom Race menu instead.
    /// </summary>
    internal static class SennaRace
    {
        internal static CustomRaceGameModeData Current
        {
            get
            {
                CustomRaceGameModeData mode = CustomRaceState.Current;
                return mode != null && mode.SennaRaceRunning ? mode : null;
            }
        }

        internal static AyrtonPilot PlayerPilot(int playerId)
        {
            CustomRaceGameModeData mode = Current;
            if (mode == null || mode.PlayerPilots.Count == 0)
            {
                return null;
            }
            return mode.PlayerPilots[Mathf.Clamp(playerId, 0, mode.PlayerPilots.Count - 1)];
        }

        /// <summary>Hooked into RRApplication.OnBeforeInitializeUpgrades (Senna modes skip the normal setup).</summary>
        internal static void OnBeforeInitializeUpgrades()
        {
            if (Current == null)
            {
                return;
            }
            try
            {
                // No strategy cards: every car races without upgrades.
                RRApplication.Instance.Upgrades.Initialize();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not set up upgrades: " + e.Message);
            }
        }
    }

    // The player's F1 car normally takes its driver from the championship save.
    [HarmonyPatch(typeof(AyrtonF1CarModelComponentHandler), "InitializePlayerPilot")]
    internal static class Patch_F1PlayerPilot
    {
        private static bool Prefix(AyrtonF1CarModelComponentHandler __instance, PlayerCar playerCar, GameObject playerCarTrackView)
        {
            AyrtonPilot pilot = SennaRace.PlayerPilot(playerCar != null ? playerCar.PlayerId : 0);
            if (pilot == null)
            {
                return true;
            }
            try
            {
                Traverse t = Traverse.Create(__instance);
                t.Field("_playerCar").SetValue(playerCar);
                t.Field("_playerCarTrackViewGameObject").SetValue(playerCarTrackView);
                t.Method("SetCommonReferences").GetValue();
                t.Method("SetPlayerReferences").GetValue();
                t.Field("AyrtonPilotInCar").SetValue(pilot);
                t.Method("ToggleGameObjects", new Type[] { typeof(bool) }).GetValue(true);
                List<Renderer> renderers = __instance.transform.GetComponentsInChildren<MeshRenderer>(true).Cast<Renderer>().ToList();
                Transform firstPerson = __instance.transform.Find("root/sub_root/first_person");
                if (firstPerson != null)
                {
                    Transform mesh = firstPerson.Find("pilot_animated/pilot_mesh");
                    if (mesh != null && mesh.GetComponent<SkinnedMeshRenderer>() != null)
                    {
                        renderers.Add(mesh.GetComponent<SkinnedMeshRenderer>());
                    }
                }
                t.Field("AllRenderers").SetValue(renderers);
                t.Method("Initialize").GetValue();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Setting up the player's F1 car failed: " + e);
            }
            return false;
        }
    }

    // A second local player's car (split screen) also reads the championship save.
    [HarmonyPatch(typeof(AyrtonChampionshipSaveData), "GetAyrtonChampionshipPlayerData")]
    internal static class Patch_ChampionshipPlayerData
    {
        private static bool Prefix(int playerId, ref AyrtonPilot __result)
        {
            AyrtonPilot pilot = SennaRace.PlayerPilot(playerId);
            if (pilot == null)
            {
                return true;
            }
            __result = pilot;
            return false;
        }
    }

    // Senna tracks name a championship rival; fall back to one of our drivers if the save has none.
    [HarmonyPatch(typeof(AyrtonChampionshipSaveData), "GetAyrtonPilotByName")]
    internal static class Patch_ChampionshipPilotByName
    {
        // A finalizer: the game's lookup throws when the save has no championship drivers.
        private static Exception Finalizer(Exception __exception, ref AyrtonPilot __result)
        {
            CustomRaceGameModeData mode = SennaRace.Current;
            if (mode == null)
            {
                return __exception;
            }
            if (__exception != null || __result == null)
            {
                __result = mode.EnemyPilots.Count > 0 ? mode.EnemyPilots[0] : SennaRace.PlayerPilot(0);
            }
            return null;
        }
    }

    // Strategy cards come from the championship's current event; custom races use none.
    [HarmonyPatch(typeof(AyrtonUpgradeApplier), "Initialize")]
    internal static class Patch_UpgradeApplier
    {
        private static bool Prefix()
        {
            return SennaRace.Current == null;
        }
    }

    // Championship weather is picked from the championship's saved schedule; custom races use
    // the track's own sky or the one chosen in the menu.
    [HarmonyPatch(typeof(AyrtonChampionshipWeatherRandomizer), "Awake")]
    internal static class Patch_WeatherRandomizer
    {
        private static bool Prefix()
        {
            return SennaRace.Current == null;
        }
    }

    [HarmonyPatch(typeof(Aquiris.HorizonChase.NewUI.UIStateManager), "ShowResults")]
    internal static class Patch_ShowResults
    {
        private static void Prefix()
        {
            CustomRaceGameModeData mode = SennaRace.Current;
            if (mode != null)
            {
                mode.OnBeforeResults();
            }
        }
    }

    // "Quit" in a Senna-mode race resets the Senna championship. Never let a custom race do that.
    [HarmonyPatch(typeof(AyrtonChampionshipSaveData), "ResetChampionship")]
    internal static class Patch_ResetChampionship
    {
        private static bool Prefix()
        {
            if (CustomRaceState.Current != null)
            {
                Plugin.Log.LogInfo("Kept your Senna Forever championship progress (custom race quit).");
                return false;
            }
            return true;
        }
    }

    // The pause menu's Quit shows "the current tournament will be cancelled" (or, with Senna cars,
    // the Senna championship warning) in a custom race; show the ordinary quit popup instead.
    [HarmonyPatch(typeof(Aquiris.HorizonChase.NewUI.ViewModel.PlayerHudViewModel), "QuitGame")]
    internal static class Patch_QuitGame
    {
        private static bool Prefix()
        {
            if (CustomRaceState.Current == null)
            {
                return true;
            }
            Aquiris.HorizonChase.NewUI.UIStateManager.ShowGenericPopup(
                Aquiris.HorizonChase.NewUI.ViewModel.EPopupType.QuitGame,
                delegate
                {
                    Traverse.Create(RRApplication.Instance).Method("OnConfirmationClick", new Type[] { typeof(ConfirmationType) }).GetValue(ConfirmationType.Quit);
                    StaticData.ETargetScreenAfterRace = StaticData.ETargetAfterRace.Same;
                }, null, null);
            return false;
        }
    }

    // Senna-mode cameras unsubscribe from the loading screen only while the game is still in Senna
    // mode, but a custom race is back in Tournament mode by then. The leftover subscription from a
    // destroyed camera would then crash the next race's loading (car not responding, camera wrong).
    [HarmonyPatch(typeof(FirstPersonCameraController), "InitializeFirstPersonCamera")]
    internal static class Patch_StaleFirstPersonCamera
    {
        private static bool Prefix(FirstPersonCameraController __instance)
        {
            // Unity's == is true for destroyed objects.
            return __instance != null;
        }
    }

    // The mode list's scrolling description assumes the menu's input (EventSystem) is always on;
    // it is switched off while the Custom Race menu is open.
    [HarmonyPatch(typeof(UIModeDescription), "Update")]
    internal static class Patch_ModeDescription
    {
        private static bool Prefix()
        {
            return UnityEngine.EventSystems.EventSystem.current != null;
        }
    }
}
