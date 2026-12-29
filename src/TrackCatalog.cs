using System;
using System.Collections.Generic;
using System.Linq;
using com.aquiris.retroracers.model.item.game.city;
using com.aquiris.retroracers.model.item.game.cup;
using com.aquiris.retroracers.model.item.game.race;
using HarmonyLib;
using UnityEngine;

namespace HCTCustomRace
{
    internal class TrackEntry
    {
        public Race Race;
        public string Name;      // track name
        public string City;      // city / location name
        public int DefaultLaps;
        public bool IsSenna;
        public Aquiris.HorizonChase.LiveTrials.LiveTrialsRace Extra;   // Summer Vibes version of the track

        /// <summary>Remembered between sessions; Summer Vibes shares race ids with World Tour.</summary>
        public string Key
        {
            get { return (Extra != null ? "summer:" : "") + Race.ItemId; }
        }
    }

    internal class TrackGroup
    {
        public string Name;
        public List<TrackEntry> Tracks = new List<TrackEntry>();
    }

    internal class ConditionOption
    {
        public string Key;              // "" = track default, else "Night|None"
        public string Label;
        public ETimeOfDay Time;
        public EWeather Weather;
        public List<AnimationClip> Clips = new List<AnimationClip>();
    }

    /// <summary>Builds the list of tracks and sky conditions from the game's own data.</summary>
    internal static class TrackCatalog
    {
        public static List<TrackGroup> Groups;
        public static List<ConditionOption> Conditions;
        public static bool SennaOwned;

        public static void Build()
        {
            if (Groups == null || Groups.Count == 0)
            {
                Groups = BuildGroups();
                int total = Groups.Sum(g => g.Tracks.Count);
                Plugin.Log.LogInfo(string.Format("Track catalogue: {0} groups, {1} track entries.", Groups.Count, total));
            }
            if (Conditions == null)
            {
                Conditions = BuildConditions();
            }
        }

        // ---- Tracks ------------------------------------------------------------------------

        private static List<TrackGroup> BuildGroups()
        {
            List<TrackGroup> groups = new List<TrackGroup>();
            GameItemContainer gic = GameItemContainer.Instance(GameItemContainer.ContainerType.Original);
            if (gic == null)
            {
                Plugin.Log.LogError("GameItemContainer not available yet.");
                return groups;
            }

            HashSet<string> listed = new HashSet<string>();

            // The game only refreshes DLC ownership when the Campaigns screen opens; do it here too.
            try
            {
                if (ExtraContentManager.Instance != null)
                {
                    ExtraContentManager.Instance.RefreshPurchasesSync(null);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not refresh DLC ownership: " + e.Message);
            }

            // 1. World Tour cups, in the game's order.
            foreach (Cup cup in gic.GetCupsList())
            {
                if (cup == null || cup.CityIds == null)
                {
                    continue;
                }
                TrackGroup g = new TrackGroup { Name = SafeLocalize(LocalizationManager.GetCupName(cup), cup.ItemId) };
                foreach (string cityId in cup.CityIds)
                {
                    City city = gic.GetGameItem<City>(cityId);
                    if (city == null || city.RacesIds == null)
                    {
                        continue;
                    }
                    foreach (string raceId in city.RacesIds)
                    {
                        AddRace(gic, g, raceId, listed);
                    }
                }
                if (g.Tracks.Count > 0)
                {
                    groups.Add(g);
                }
            }

            // 2. Summer Vibes (World Tour layouts with their own look).
            try
            {
                if (IsOwned(ExtraContentManager.ContentId.Ext01SummerVibes))
                {
                    TrackGroup summer = SummerVibes.BuildGroup(gic);
                    if (summer != null)
                    {
                        groups.Add(summer);
                        Plugin.Log.LogInfo("Summer Vibes tracks: " + summer.Tracks.Count);
                    }
                }
                else
                {
                    Plugin.Log.LogInfo("Summer Vibes not owned (or ownership unknown); its tracks are hidden.");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not read Summer Vibes tracks: " + e);
            }

            // 3. Senna Forever (separate item database).
            try
            {
                SennaOwned = IsSennaOwned();
                if (SennaOwned)
                {
                    GameItemContainer ayrton = GameItemContainer.AyrtonInstance;
                    TrackGroup senna = new TrackGroup { Name = "SENNA FOREVER" };
                    HashSet<string> sennaListed = new HashSet<string>();
                    if (ayrton != null)
                    {
                        foreach (Race race in ayrton.GetRacesList())
                        {
                            if (race != null && !sennaListed.Contains(race.ItemId))
                            {
                                AddRace(ayrton, senna, race.ItemId, sennaListed);
                            }
                        }
                    }
                    // Senna "cities" are career chapters ("Chapter 1: Debut"); show just the track name,
                    // plus the circuit when two tracks share a name (e.g. two in Brazil).
                    foreach (TrackEntry t in senna.Tracks)
                    {
                        t.IsSenna = true;
                        t.City = "";
                    }
                    foreach (TrackEntry t in senna.Tracks)
                    {
                        string n = t.Name;
                        if (senna.Tracks.Count(o => string.Equals(o.Name, n, StringComparison.OrdinalIgnoreCase)) > 1)
                        {
                            t.City = CircuitFromId(t.Race.ItemId);
                        }
                    }
                    Plugin.Log.LogInfo("Senna Forever tracks: " + senna.Tracks.Count);
                    if (senna.Tracks.Count > 0)
                    {
                        groups.Add(senna);
                    }
                }
                else
                {
                    Plugin.Log.LogInfo("Senna Forever not owned (or ownership unknown); its tracks are hidden.");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not read Senna Forever tracks: " + e);
            }

            // 4. Anything else that exists as a loadable track.
            TrackGroup other = new TrackGroup { Name = "Other tracks" };
            foreach (Race race in gic.GetRacesList())
            {
                if (race == null || listed.Contains(race.ItemId))
                {
                    continue;
                }
                AddRace(gic, other, race.ItemId, listed);
            }
            if (other.Tracks.Count > 0)
            {
                groups.Add(other);
            }
            return groups;
        }

        private static void AddRace(GameItemContainer gic, TrackGroup g, string raceId, HashSet<string> listed)
        {
            Race race = gic.GetGameItem<Race>(raceId);
            if (race == null)
            {
                Plugin.Log.LogInfo("Skipped track '" + raceId + "': not in the item database.");
                return;
            }
            if (!Application.CanStreamedLevelBeLoaded(race.ItemId))
            {
                Plugin.Log.LogInfo("Skipped track '" + raceId + "': no scene with that name.");
                return;
            }
            City city = gic.GetGameItem<City>(race.CityId);
            g.Tracks.Add(new TrackEntry
            {
                Race = race,
                Name = SafeLocalize(LocalizationManager.GetRaceName(race), race.ItemId),
                City = city != null ? SafeLocalize(LocalizationManager.GetCityName(city), city.ItemId) : "",
                DefaultLaps = race.NumberOfLaps
            });
            listed.Add(race.ItemId);
        }

        /// <summary>"season1_gilles_villeneuve" -> "Gilles Villeneuve".</summary>
        private static string CircuitFromId(string id)
        {
            string[] parts = (id ?? "").Split('_');
            List<string> words = new List<string>();
            foreach (string p in parts)
            {
                if (p.Length == 0 || p.StartsWith("season", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                words.Add(char.ToUpperInvariant(p[0]) + p.Substring(1));
            }
            return string.Join(" ", words.ToArray());
        }

        private static bool IsSennaOwned()
        {
            return IsOwned(ExtraContentManager.ContentId.Ext03AyrtonSenna);
        }

        private static bool IsOwned(ExtraContentManager.ContentId id)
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

        private static string SafeLocalize(string localized, string fallback)
        {
            if (string.IsNullOrEmpty(localized) || localized.Trim().Length == 0)
            {
                return fallback;
            }
            return localized;
        }

        public static TrackEntry FindTrack(string raceId, out int groupIndex, out int trackIndex)
        {
            groupIndex = 0;
            trackIndex = 0;
            if (Groups == null || string.IsNullOrEmpty(raceId))
            {
                return null;
            }
            for (int g = 0; g < Groups.Count; g++)
            {
                for (int t = 0; t < Groups[g].Tracks.Count; t++)
                {
                    if (Groups[g].Tracks[t].Key == raceId)
                    {
                        groupIndex = g;
                        trackIndex = t;
                        return Groups[g].Tracks[t];
                    }
                }
            }
            return null;
        }

        // ---- Time of day / weather -----------------------------------------------------------

        private static List<ConditionOption> BuildConditions()
        {
            List<ConditionOption> list = new List<ConditionOption>();
            list.Add(new ConditionOption { Key = "", Label = "Track default" });
            try
            {
                RaceConditionsMapping mapping = RaceConditionsMapping.PreloadInstance();
                Dictionary<AnimationClip, RaceConditions> dict =
                    AccessTools.Field(typeof(RaceConditionsMapping), "m_mapping").GetValue(mapping) as Dictionary<AnimationClip, RaceConditions>;
                if (dict == null)
                {
                    Plugin.Log.LogWarning("Sky catalogue is empty; only 'Track default' is available.");
                    return list;
                }
                Dictionary<string, ConditionOption> byKey = new Dictionary<string, ConditionOption>();
                foreach (KeyValuePair<AnimationClip, RaceConditions> kv in dict)
                {
                    if (kv.Key == null || kv.Value == null)
                    {
                        continue;
                    }
                    string key = kv.Value.TimeOfDay + "|" + kv.Value.Weather;
                    ConditionOption opt;
                    if (!byKey.TryGetValue(key, out opt))
                    {
                        opt = new ConditionOption
                        {
                            Key = key,
                            Time = kv.Value.TimeOfDay,
                            Weather = kv.Value.Weather,
                            Label = kv.Value.Weather == EWeather.None
                                ? kv.Value.TimeOfDay.ToString()
                                : kv.Value.TimeOfDay + ", " + WeatherName(kv.Value.TimeOfDay, kv.Value.Weather)
                        };
                        byKey[key] = opt;
                    }
                    opt.Clips.Add(kv.Key);
                }
                foreach (ConditionOption opt in byKey.Values
                    .OrderBy(o => (int)o.Time).ThenBy(o => (int)o.Weather))
                {
                    opt.Clips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
                    list.Add(opt);
                    Plugin.Log.LogInfo(string.Format("Sky option '{0}': {1}", opt.Label,
                        string.Join(", ", opt.Clips.Select(c => c.name).ToArray())));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not read the sky catalogue: " + e.Message);
            }
            return list;
        }

        /// <summary>"Day, Raining" rather than "Day + Rain".</summary>
        private static string WeatherName(ETimeOfDay time, EWeather w)
        {
            switch (w)
            {
                // The night rain sky is a thunderstorm (lightning).
                case EWeather.Rain: return time == ETimeOfDay.Night ? "Thunderstorm" : "Raining";
                case EWeather.Snow: return "Snowing";
                default: return w.ToString();
            }
        }

        /// <summary>Picks the sky animation for a condition, preferring one made for the same city.</summary>
        public static AnimationClip PickClip(ConditionOption opt, Race race)
        {
            if (opt == null || opt.Clips.Count == 0)
            {
                return null;
            }
            string city = Normalize(race != null ? StripTrailingNumber(race.ItemId) : "");
            if (city.Length > 0)
            {
                foreach (AnimationClip c in opt.Clips)
                {
                    if (Normalize(c.name).Contains(city))
                    {
                        return c;
                    }
                }
            }
            // Otherwise any city's sky, but not the tutorial's.
            foreach (AnimationClip c in opt.Clips)
            {
                if (!c.name.StartsWith("00_"))
                {
                    return c;
                }
            }
            return opt.Clips[0];
        }

        private static string StripTrailingNumber(string id)
        {
            int i = id.LastIndexOf('_');
            if (i > 0)
            {
                string tail = id.Substring(i + 1);
                int n;
                if (int.TryParse(tail, out n))
                {
                    return id.Substring(0, i);
                }
            }
            return id;
        }

        private static string Normalize(string s)
        {
            return (s ?? "").Replace("_", "").Replace(" ", "").ToLowerInvariant();
        }
    }
}
