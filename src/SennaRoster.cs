using System;
using System.Collections.Generic;
using System.Linq;
using Aquiris.HorizonChase.Model.Game;
using UnityEngine;

namespace HCTCustomRace
{
    public class SennaCarOption
    {
        public AyrtonCarModelsEnum Car;
        public string Team;
        public string Label;
    }

    /// <summary>Senna Forever's F1 cars and drivers, built from the game's championship data.</summary>
    internal static class SennaRoster
    {
        private static List<SennaCarOption> _cars;

        /// <summary>Cars the player can pick: those unlocked in the Senna Forever championship
        /// (or all of them when the AllSennaCars setting is on).</summary>
        public static List<SennaCarOption> Cars
        {
            get
            {
                if (_cars == null)
                {
                    _cars = BuildCars();
                }
                return _cars;
            }
        }

        public static void Reset()
        {
            _cars = null;
        }

        private static List<AyrtonCarModelTeam> AllTeams()
        {
            AyrtonChampionshipPilotDataList data = AyrtonReferences.ChampionshipPilotDataList;
            List<AyrtonCarModelTeam> all = new List<AyrtonCarModelTeam>();
            HashSet<AyrtonCarModelsEnum> seen = new HashSet<AyrtonCarModelsEnum>();
            foreach (List<AyrtonCarModelTeam> list in new[] { data.EasyModelTeams, data.MediumModelTeams, data.HardModelTeams })
            {
                if (list == null) { continue; }
                foreach (AyrtonCarModelTeam t in list)
                {
                    if (seen.Add(t.TeamCarModel)) { all.Add(t); }
                }
            }
            return all;
        }

        private static List<SennaCarOption> BuildCars()
        {
            List<SennaCarOption> result = new List<SennaCarOption>();
            try
            {
                HashSet<AyrtonCarModelsEnum> unlocked = new HashSet<AyrtonCarModelsEnum>();
                try
                {
                    foreach (AyrtonCarModelsEnum c in UserProfilePersistence.Instance.UserProfile.AyrtonChampionshipSaveData.UnlockedCars)
                    {
                        unlocked.Add(c);
                    }
                    foreach (AyrtonCarModelsEnum c in AyrtonReferences.ChampionshipPilotDataList.StartUnlockedCars)
                    {
                        unlocked.Add(c);
                    }
                }
                catch (Exception) { }

                foreach (AyrtonCarModelTeam t in AllTeams())
                {
                    if (unlocked.Count > 0 && !unlocked.Contains(t.TeamCarModel))
                    {
                        continue;
                    }
                    string carName = LocalizationManager.GetCarName(t.TeamCarModel.ToString());
                    if (!IsLocalized(carName, t.TeamCarModel.ToString()))
                    {
                        carName = t.TeamCarModel.ToString();
                    }
                    string team = TeamName(t.PilotTeam);
                    string label = string.IsNullOrEmpty(team) || carName.IndexOf(team, StringComparison.OrdinalIgnoreCase) >= 0
                        ? carName
                        : carName + " (" + team + ")";
                    result.Add(new SennaCarOption { Car = t.TeamCarModel, Team = t.PilotTeam, Label = label });
                }
                Plugin.Log.LogInfo("Senna cars available: " + string.Join(", ", result.Select(c => c.Car + " (" + c.Team + ")").ToArray()));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not read the Senna Forever car list: " + e.Message);
            }
            return result;
        }

        private static bool IsLocalized(string text, string key)
        {
            return !string.IsNullOrEmpty(text) && !text.StartsWith("*") && text.IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>"f1_team_teloman" -> the game's translation, or "Teloman".</summary>
        internal static string TeamName(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return "";
            }
            string localized = null;
            try { localized = TextLocalization.Localize(key); } catch (Exception) { }
            if (IsLocalized(localized, key))
            {
                return localized;
            }
            string bare = key.StartsWith("f1_team_") ? key.Substring(8) : key;
            string[] words = bare.Split('_');
            for (int i = 0; i < words.Length; i++)
            {
                if (words[i].Length > 0)
                {
                    words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
                }
            }
            return string.Join(" ", words);
        }

        internal static CarModel GetCarModel(string carId)
        {
            CarModelDataList list = CarModelDataList.GetInstance(EGameMode.AyrtonChampionship);
            CarModel m = null;
            try { m = list.GetCarModelById(carId); } catch (Exception) { }
            if (m == null)
            {
                try { m = list.GetNamedModel(carId); } catch (Exception) { }
            }
            return m;
        }

        private static List<string> HelmetIds()
        {
            List<string> ids = new List<string>();
            try
            {
                HelmetColor[] meshes = HelmetColorDataList.Instance.HelmetMeshes;
                for (int i = 1; i < meshes.Length; i++)
                {
                    ids.Add(meshes[i].HelmetId);
                }
            }
            catch (Exception) { }
            return ids;
        }

        private static void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        internal static AyrtonPilot CreatePlayerPilot(string playerName, SennaCarOption car, int carNumber)
        {
            string helmet = null;
            CarModel model = GetCarModel(car.Car.ToString());
            try
            {
                if (model != null && model.Helmets != null && model.Helmets.Count > 0)
                {
                    helmet = model.Helmets[0];
                }
            }
            catch (Exception) { }
            if (helmet == null)
            {
                List<string> h = HelmetIds();
                helmet = h.Count > 0 ? h[0] : "";
            }
            AyrtonPilot p = new AyrtonPilot(playerName, car.Team, car.Car.ToString(), helmet, Mathf.Clamp(carNumber, 1, 2));
            p.AyrtonCardId = 0;
            p.InFirstPerson = false;
            return p;
        }

        /// <summary>
        /// AI drivers for a race: two cars per team, teams taken from the championship difficulty
        /// that matches the chosen difficulty, random names and helmets.
        /// </summary>
        internal static List<AyrtonPilot> CreateEnemyPilots(int count, UserProfile.ETournamentMode difficulty, IList<string> playerNames)
        {
            List<AyrtonPilot> pilots = new List<AyrtonPilot>();
            if (count <= 0)
            {
                return pilots;
            }
            AyrtonChampionshipPilotDataList data = AyrtonReferences.ChampionshipPilotDataList;
            List<AyrtonCarModelTeam> teams;
            if (difficulty == UserProfile.ETournamentMode.Hard) { teams = data.HardModelTeams; }
            else if (difficulty == UserProfile.ETournamentMode.Medium) { teams = data.MediumModelTeams; }
            else { teams = data.EasyModelTeams; }
            teams = teams != null && teams.Count > 0 ? new List<AyrtonCarModelTeam>(teams) : AllTeams();
            Shuffle(teams);

            List<string> names = new List<string>();
            foreach (string n in data.RandomPilotNames)
            {
                if (!playerNames.Contains(n)) { names.Add(n); }
            }
            Shuffle(names);
            List<string> helmets = HelmetIds();
            Shuffle(helmets);

            for (int i = 0; i < count; i++)
            {
                AyrtonCarModelTeam team = teams[(i / 2) % teams.Count];
                string name = names.Count > 0 ? names[i % names.Count] : "Driver " + (i + 1);
                if (names.Count > 0 && i >= names.Count)
                {
                    name += " " + (i / names.Count + 1);
                }
                string helmet = helmets.Count > 0 ? helmets[i % helmets.Count] : "";
                pilots.Add(new AyrtonPilot(name, team.PilotTeam, team.TeamCarModel.ToString(), helmet, i % 2 == 0 ? 1 : 2));
            }
            return pilots;
        }
    }
}
