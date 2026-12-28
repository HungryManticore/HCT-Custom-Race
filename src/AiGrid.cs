using System;
using System.Collections.Generic;
using System.Linq;
using Aquiris.HorizonChase.Data;
using Aquiris.Pattern.Singleton;
using com.aquiris.platform;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>
    /// AI cars for standard-roster custom races: every car the game can race against (DLC cars included
    /// when owned), each with a random paint job instead of its default one.
    /// </summary>
    internal static class AiGrid
    {
        private static bool _logged;

        internal static List<CarModel> EnemyPool()
        {
            CarModelDataList list = CarModelDataList.Instance;
            var pool = new List<CarModel>();
            var table = new List<string>();
            int dlc = 0;
            foreach (CarModel m in list.CarModels)
            {
                if (m == null)
                {
                    continue;
                }
                bool ignored = list.IgnoredCarModelIds != null && list.IgnoredCarModelIds.Contains(m.ItemId);
                bool playerOnly = list.PlayerOnlyCars != null && list.PlayerOnlyCars.Contains(m.Name);
                bool isDlc = list.DLCCars != null && (list.DLCCars.Contains(m.ItemId) || list.DLCCars.Contains(m.Name));
                bool owned = false;
                try
                {
                    owned = PlayerItemContainer.Instance.HasPlayerItem(m.Name) || PlayerItemContainer.Instance.HasPlayerItem(m.ItemId);
                }
                catch (Exception)
                {
                }
                string cups = m.ShowAsEnemyOnlyInCups != null && m.ShowAsEnemyOnlyInCups.Count > 0 ? string.Join("/", m.ShowAsEnemyOnlyInCups.ToArray()) : "-";
                table.Add(m.Name + " [" + m.ItemId + "] ignored=" + ignored + " playerOnly=" + playerOnly + " dlc=" + isDlc +
                          " unlocked=" + owned + " enemyCups=" + cups + " prefab=" + (m.ModelPrefab != null));
                // Ignored entries are not real cars (the car selection screen leaves them out too).
                if (ignored || m.ModelPrefab == null)
                {
                    continue;
                }
                if (playerOnly && !isDlc)
                {
                    continue;
                }
                if (isDlc)
                {
                    dlc++;
                }
                pool.Add(m);
            }
            if (!_logged)
            {
                _logged = true;
                Plugin.Log.LogInfo("Car list (" + table.Count + "), DLC ids: " +
                                   (list.DLCCars != null ? string.Join(", ", list.DLCCars.ToArray()) : "-") + ", player-only: " +
                                   (list.PlayerOnlyCars != null ? string.Join(", ", list.PlayerOnlyCars.ToArray()) : "-") + "\n  " +
                                   string.Join("\n  ", table.ToArray()));
            }
            Plugin.Log.LogInfo("AI car pool: " + pool.Count + " cars (" + dlc + " from DLC).");
            return pool;
        }

        private static bool Purchased(ExtraContentManager.ContentId id)
        {
            try
            {
                ExtraContentManager ecm = ExtraContentManager.Instance;
                return ecm != null && ecm.HasPurchasedContent(id);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static int RandomPaint(string carId, int fallback)
        {
            try
            {
                int count = CarColorDataList.Instance.GetColorCount(carId);
                if (count <= 1)
                {
                    return fallback;
                }
                List<UnlockableSkin> special = SingletonResourceScriptableObject<UnlockableSkinsData>.Instance.UnlockableSkins;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    int index = UnityEngine.Random.Range(0, count);
                    string skin = CarColorDataList.Instance.GetSkinName(carId, index);
                    // Skins earned through special unlocks stay special, as in the game's own randomiser.
                    if (special == null || special.Find(s => s.SkinId == skin) == null)
                    {
                        return index;
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("No random paint for " + carId + ": " + e.Message);
            }
            return fallback;
        }
    }

    [HarmonyPatch(typeof(EnemyCarTrackMultiView), "SetColor")]
    internal static class Patch_EnemyPaint
    {
        private static void Prefix(EnemyCarTrackMultiView __instance, ref int colorIndex)
        {
            CustomRaceGameModeData mode = CustomRaceState.Current;
            if (mode == null || mode.Settings == null || mode.Settings.SennaRoster)
            {
                return;
            }
            colorIndex = AiGrid.RandomPaint(__instance.CarModelId, colorIndex);
        }
    }
}
