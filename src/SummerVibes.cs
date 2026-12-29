using System;
using System.Collections.Generic;
using System.Linq;
using Aquiris.HorizonChase.LiveTrials;
using Aquiris.HorizonChase.NewUI.Component;
using Aquiris.UI.MVVM;
using com.aquiris.retroracers.model.item.game.city;
using com.aquiris.retroracers.model.item.game.race;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>
    /// Summer Vibes: World Tour layouts with their own look. Each of its races names a World Tour
    /// track plus a sky animation, day/night/alpha palette textures and optionally the retro filter
    /// and a lap count; the game applies them when the race has loaded. Custom Race does the same,
    /// leaving out the gameplay changes (fuel, nitro, mirror mode, balance).
    /// </summary>
    internal static class SummerVibes
    {
        internal static TrackGroup BuildGroup(GameItemContainer gic)
        {
            ExtraCampaignData data = ExtraCampaign.SummerVibesCampaign.Data;
            LiveTrialsSeason season = data != null ? data.Configuration : null;
            if (season == null || season.RaceList == null)
            {
                Plugin.Log.LogInfo("Summer Vibes: no race list.");
                return null;
            }
            string title = TextLocalization.Localize(season.SeasonNameKey);
            var group = new TrackGroup { Name = Missing(title, season.SeasonNameKey) ? "SUMMER VIBES" : title };
            foreach (LiveTrialsRace r in season.RaceList)
            {
                if (r == null || string.IsNullOrEmpty(r.RaceItemId))
                {
                    continue;
                }
                Race race = gic.GetGameItem<Race>(r.RaceItemId);
                if (race == null || !Application.CanStreamedLevelBeLoaded(race.ItemId))
                {
                    Plugin.Log.LogInfo("Summer Vibes: skipped '" + r.RaceItemId + "'.");
                    continue;
                }
                City city = gic.GetGameItem<City>(race.CityId);
                string name = TextLocalization.Localize(r.RaceName);
                if (Missing(name, r.RaceName))
                {
                    name = LocalizationManager.GetRaceName(race);
                }
                group.Tracks.Add(new TrackEntry
                {
                    Race = race,
                    Name = string.IsNullOrEmpty(name) ? race.ItemId : name,
                    City = city != null ? LocalizationManager.GetCityName(city) : "",
                    DefaultLaps = r.EditNumberOfLaps && r.NumberOfLaps > 0 ? r.NumberOfLaps : race.NumberOfLaps,
                    Extra = r
                });
                Plugin.Log.LogInfo("Summer Vibes: " + r.RaceItemId + " sky=" + r.EnvironmentId + " day=" + r.DayTextureId +
                                   " night=" + r.NightTextureId + " alpha=" + r.AlphaTextureId + " retro=" + r.RetroMode +
                                   (r.EditNumberOfLaps ? " laps=" + r.NumberOfLaps : ""));
            }
            return group.Tracks.Count > 0 ? group : null;
        }

        /// <summary>The Summer Vibes name of a race ("Summer Rain"), or null to keep the World Tour one.</summary>
        internal static string RaceName(LiveTrialsRace r)
        {
            if (r == null)
            {
                return null;
            }
            string name = TextLocalization.Localize(r.RaceName);
            return Missing(name, r.RaceName) ? null : name;
        }

        /// <summary>The game shows a missing translation as "*KEY*".</summary>
        private static bool Missing(string text, string key)
        {
            return string.IsNullOrEmpty(text) || text == key || (text.StartsWith("*") && text.EndsWith("*"));
        }

        /// <summary>The race's own sky, from the track selection screen's list as the game does.</summary>
        internal static AnimationClip Sky(LiveTrialsRace r)
        {
            if (r == null || string.IsNullOrEmpty(r.EnvironmentId))
            {
                return null;
            }
            TrackSelectionManager tsm = SingletonViewModel<TrackSelectionManager>.Instance;
            if (tsm == null)
            {
                tsm = Resources.FindObjectsOfTypeAll<TrackSelectionManager>().FirstOrDefault(m => m != null && m.EnvData != null);
            }
            AnimationClip clip = tsm != null && tsm.EnvData != null ? tsm.EnvData.FirstOrDefault(c => c != null && c.name == r.EnvironmentId) : null;
            if (clip == null)
            {
                Plugin.Log.LogWarning("Summer Vibes: sky '" + r.EnvironmentId + "' not found.");
            }
            return clip;
        }

        private static Texture LoadTexture(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            try
            {
                LiveTrialsSeason season = ExtraCampaign.SummerVibesCampaign.Data.Configuration;
                // The game's own lookup (texture id -> city folder in Resources).
                Texture t = Traverse.Create(season).Method("SetCurrentRaceEnviromentTexture", new[] { typeof(string) }, new object[] { id }).GetValue<Texture>();
                if (t == null)
                {
                    Plugin.Log.LogWarning("Summer Vibes: texture '" + id + "' not found.");
                }
                return t;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Summer Vibes: texture '" + id + "': " + e.Message);
                return null;
            }
        }

        private static bool _retroOn;

        /// <summary>After the race has loaded: palette textures and the retro filter.</summary>
        internal static void Apply(LiveTrialsRace r)
        {
            if (r == null)
            {
                return;
            }
            Texture day = LoadTexture(r.DayTextureId);
            Texture night = LoadTexture(r.NightTextureId);
            Texture alpha = LoadTexture(r.AlphaTextureId);
            foreach (TrackManager tm in RRApplication.Instance.Tracks)
            {
                if (tm == null || tm.Environment == null)
                {
                    continue;
                }
                Traverse env = Traverse.Create(tm.Environment);
                if (day != null)
                {
                    env.Method("SetDay", new[] { typeof(Texture) }, new object[] { day }).GetValue();
                }
                if (night != null)
                {
                    env.Method("SetNight", new[] { typeof(Texture) }, new object[] { night }).GetValue();
                }
                if (alpha != null)
                {
                    env.Method("SetAlpha", new[] { typeof(Texture) }, new object[] { alpha }).GetValue();
                }
            }
            if (r.RetroMode)
            {
                CameraPostProcessController.ToggleRetroEnabled(true);
                _retroOn = true;
            }
            Plugin.Log.LogInfo("Summer Vibes look applied to " + r.RaceItemId + ".");
        }

        internal static void Reset()
        {
            if (_retroOn)
            {
                CameraPostProcessController.ToggleRetroEnabled(false);
                _retroOn = false;
            }
        }
    }
}
