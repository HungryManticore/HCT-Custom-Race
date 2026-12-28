using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Aquiris.HorizonChase.Data;
using Aquiris.HorizonChase.NewUI;
using Aquiris.HorizonChase.NewUI.Component;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>
    /// Senna Forever's own car selection screen, reused for custom races. It normally belongs to
    /// the Championship: it shows the cars of the save's championship difficulty, jumps to the
    /// championship's track list when a car is confirmed (creating and saving a new championship)
    /// and goes back to the difficulty screen. These patches keep the screen as it is but point
    /// all three at the custom race.
    /// </summary>
    internal static class SennaPicker
    {
        internal static CustomRaceGameModeData Current
        {
            get
            {
                CustomRaceGameModeData mode = CustomRaceState.Current;
                return mode != null && mode.SennaPicking ? mode : null;
            }
        }
    }

    // Cars of the difficulty chosen in the Custom Race menu (unlocked first, as the game orders them).
    [HarmonyPatch(typeof(AyrtonChampionshipPilotDataList), "GetOrderedAyrtonCarModelTeam")]
    internal static class Patch_PickerCarList
    {
        private static bool Prefix(AyrtonChampionshipPilotDataList __instance, ref List<AyrtonCarModelTeam> __result)
        {
            CustomRaceGameModeData mode = SennaPicker.Current;
            if (mode == null)
            {
                return true;
            }
            List<AyrtonCarModelTeam> teams;
            switch (mode.SennaDifficulty)
            {
                case AyrtonChampionshipGameModeData.Difficulty.Hard: teams = __instance.HardModelTeams; break;
                case AyrtonChampionshipGameModeData.Difficulty.Medium: teams = __instance.MediumModelTeams; break;
                default: teams = __instance.EasyModelTeams; break;
            }
            List<AyrtonCarModelsEnum> unlocked = UserProfilePersistence.Instance.UserProfile.AyrtonChampionshipSaveData.UnlockedCars;
            __result = teams.Where(t => unlocked.Contains(t.TeamCarModel))
                            .Concat(teams.Where(t => !unlocked.Contains(t.TeamCarModel)))
                            .ToList();
            return false;
        }
    }

    // Mid-championship the screen only shows the championship's car; a custom race shows them all.
    [HarmonyPatch(typeof(AyrtonChampionshipSaveData), "IsRaceUnlocked")]
    internal static class Patch_PickerIgnoreChampionship
    {
        private static bool Prefix(ref bool __result)
        {
            if (SennaPicker.Current == null)
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    // Confirmed: no championship is created or saved; the custom race starts with the picked drivers.
    [HarmonyPatch(typeof(AyrtonChampionshipCarSelectionManager), "ToTrackSelection")]
    internal static class Patch_PickerConfirm
    {
        private static bool Prefix(AyrtonChampionshipCarSelectionManager __instance)
        {
            CustomRaceGameModeData mode = SennaPicker.Current;
            if (mode == null)
            {
                return true;
            }
            try
            {
                Traverse t = Traverse.Create(__instance);
                if (StaticData.NumPlayers == 1)
                {
                    Animator title = t.Field("_titleAnimator").GetValue<Animator>();
                    if (title != null)
                    {
                        title.gameObject.SetActive(true);
                        title.SetTrigger("top_out");
                    }
                }
                IEnumerable canvases = t.Field("_createdCanvases").GetValue<IEnumerable>();
                if (canvases != null)
                {
                    foreach (object c in canvases)
                    {
                        ((AyrtonChampionshipCarSelectionViewModel)c).HideAllModelComponents();
                    }
                }
                AyrtonPilot[] pilots = t.Field("_pilotsArray").GetValue<AyrtonPilot[]>();
                Plugin.Log.LogInfo("Senna car picked: " + string.Join(", ", pilots.Where(p => p != null).Select(p => p.CarName + " (" + p.Team + ")").ToArray()));
                mode.OnSennaCarsPicked(pilots);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Starting the race from the Senna car selection failed: " + e);
            }
            return false;
        }
    }

    // Back: return to the Custom Race menu instead of the championship difficulty screen.
    [HarmonyPatch(typeof(AyrtonChampionshipCarSelectionManager), "OnBackFromCarSelection")]
    internal static class Patch_PickerBack
    {
        private static bool Prefix(AyrtonChampionshipCarSelectionManager __instance)
        {
            CustomRaceGameModeData mode = SennaPicker.Current;
            if (mode == null)
            {
                return true;
            }
            try
            {
                Traverse t = Traverse.Create(__instance);
                IEnumerable inputs = t.Field("_inputList").GetValue<IEnumerable>();
                if (inputs != null)
                {
                    foreach (object input in inputs)
                    {
                        Traverse.Create(input).Method("RemoveAllListeners").GetValue();
                    }
                }
                if (StaticData.NumPlayers == 1)
                {
                    Animator title = t.Field("_titleAnimator").GetValue<Animator>();
                    if (title != null && title.gameObject.activeInHierarchy)
                    {
                        title.SetTrigger("top_out");
                    }
                }
                IEnumerable canvases = t.Field("_createdCanvases").GetValue<IEnumerable>();
                if (canvases != null)
                {
                    foreach (object c in canvases)
                    {
                        ((AyrtonChampionshipCarSelectionViewModel)c).HideAllActions();
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Leaving the Senna car selection: " + e.Message);
            }
            mode.CancelSennaCarSelection();
            CustomRaceMenu.ReopenOnModeSelection = true;
            UIStateManager.ChangeState("MODE_SELECTION");
            return false;
        }
    }
}
