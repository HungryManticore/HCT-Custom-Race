using System;
using System.Collections.Generic;
using Aquiris.HorizonChase.Data;
using Aquiris.HorizonChase.Input.Model;
using Aquiris.HorizonChase.Model.Game;
using Aquiris.HorizonChase.NewUI;
using Aquiris.HorizonChase.NewUI.ViewModel;
using com.aquiris.retroracers.model.item.game.cup;
using com.aquiris.retroracers.model.item.game.race;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>What the player picked in the Custom Race menu.</summary>
    public class CustomRaceSettings
    {
        public Race Race;
        public int Laps;                 // 0 = track default
        public int Opponents;            // AI cars
        public UserProfile.ETournamentMode Difficulty = UserProfile.ETournamentMode.Easy;
        public AnimationClip SkyClip;    // null = track default
        public string ConditionLabel = "";
        public bool IsSenna;             // track comes from the Senna Forever item database
        public bool SennaRoster;         // race with the Senna Forever F1 roster (car picked on its own screen)
        public Aquiris.HorizonChase.LiveTrials.LiveTrialsRace Extra;   // Summer Vibes look, if any
    }

    /// <summary>
    /// A one-race "tournament". It reports itself as EGameMode.Tournament so every screen the game
    /// shows (car selection, track intro, HUD, results) has data of the type it expects, but it
    /// never writes tournament progress, shows no podium and spawns no tokens.
    ///
    /// With the Senna roster it reports EGameMode.AyrtonChampionship while the race is loading and
    /// running, so the game uses its F1 cars, cockpit and sounds, then switches back to Tournament
    /// for the results screen and the way back to the menu (which never touch Senna save data).
    /// </summary>
    public class CustomRaceGameModeData : TournamentGameModeData
    {
        public readonly CustomRaceSettings Settings;

        /// <summary>True from loading the track until the race is over.</summary>
        public bool RaceActive { get; private set; }

        /// <summary>True while a Senna-roster race is loading or running.</summary>
        public bool SennaRaceRunning { get; private set; }

        /// <summary>True while Senna Forever's car selection screen is open for this race.</summary>
        public bool SennaPicking { get; private set; }

        /// <summary>Drivers chosen on Senna Forever's car selection screen (one per player).</summary>
        private List<AyrtonPilot> _pickedPilots;

        internal readonly List<AyrtonPilot> PlayerPilots = new List<AyrtonPilot>();
        internal readonly List<AyrtonPilot> EnemyPilots = new List<AyrtonPilot>();

        private RaceData _patchedRaceData;
        private int _originalLaps;
        private bool _clearedF1Grid;

        public CustomRaceGameModeData(CustomRaceSettings settings)
        {
            Settings = settings;
            Difficulty = settings.Difficulty;
            SelectedCup = GameItemContainer.Instance(GameItemContainer.ContainerType.Original)
                .GetGameItem<Cup>(settings.Race.CupId);
            if (SelectedCup == null && settings.IsSenna)
            {
                SelectedCup = GameItemContainer.AyrtonInstance.GetGameItem<Cup>(settings.Race.CupId);
            }
        }

        // ---- Rules -------------------------------------------------------------------------

        public override EGameMode Mode
        {
            get { return SennaRaceRunning || SennaPicking ? EGameMode.AyrtonChampionship : base.Mode; }
        }

        public override int NumberOfLaps
        {
            get { return Settings.Laps > 0 ? Settings.Laps : base.NumberOfLaps; }
        }

        // Tournament already turns off race tokens; also turn off the replacement "boost coins".
        public override bool HasRaceCoins { get { return false; } }
        public override bool HasBoostCoins { get { return false; } }
        public override bool HasGoldenCoins { get { return false; } }
        // HasRaceFuel / HasRaceNitros keep the base behaviour (fuel and nitro pickups stay).

        public override bool ShouldResetGameModeAfterBackToMenu { get { return false; } }

        /// <summary>The F1 cars race without upgrades, like the AI they race against.</summary>
        public override IEnumerable<string> GetPlayerCarUpgrades(IInputUser user)
        {
            if (Settings.SennaRoster)
            {
                return new List<string>();
            }
            return base.GetPlayerCarUpgrades(user);
        }

        public override string BackToMenuUiState
        {
            get
            {
                // Read once by the title scene when it comes back from the race.
                EndRace();
                WorldAnimationViewModel.ResetToMainMenuState();
                CustomRaceMenu.ReopenOnModeSelection = true;
                return "MODE_SELECTION";
            }
        }

        public override CustomEnemyModel GetCustomEnemyCarModel(int gridPosition)
        {
            CustomEnemyModel model = base.GetCustomEnemyCarModel(gridPosition);
            if (model != null && Settings.SennaRoster && gridPosition < EnemyPilots.Count && model.ModelPrefab != null)
            {
                // Put this driver's helmet and car number on the F1 model before the game copies it.
                try
                {
                    AyrtonF1CarModelComponentHandler f1 = model.ModelPrefab.GetComponent<AyrtonF1CarModelComponentHandler>();
                    if (f1 != null)
                    {
                        f1.InitializeNonPlayablePilot(EnemyPilots[gridPosition]);
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Could not set up the driver of AI car " + gridPosition + ": " + e.Message);
                }
            }
            return model;
        }

        // ---- Race flow ---------------------------------------------------------------------

        public override void LoadNextRace()
        {
            if (_enemyCarModels == null)
            {
                if (Settings.SennaRoster)
                {
                    SennaRaceRunning = true; // from here on the game sees the F1 game mode
                    SetUpSennaRacers();
                }
                else
                {
                    // Random opponents from every car the game can race against, DLC included.
                    List<CarModel> pool = AiGrid.EnemyPool();
                    InitRacerData(new List<string>(), pool.Count > 0 ? pool : null);
                    int keep = Mathf.Clamp(Settings.Opponents, 0, _enemyCarModels.Count);
                    int remove = _enemyCarModels.Count - keep;
                    if (remove > 0)
                    {
                        _enemyCarModels.RemoveRange(keep, remove);
                        // InitRacerData adds the enemies first, then the human players.
                        _racerData.RemoveRange(keep, remove);
                    }
                }

                RaceList.Clear();
                RaceList.Add(Settings.Race);
            }

            // Tracks made for an F1 grid put the player 20th whatever the field size; use the
            // normal grid so the player starts right behind the last AI car.
            if (Settings.Race.UsesFormula1Grid)
            {
                Settings.Race.UsesFormula1Grid = false;
                _clearedF1Grid = true;
            }

            RaceActive = true;
            if (Settings.Extra != null && !_loadingHooked && LoadingManager.Instance != null)
            {
                LoadingManager.Instance.OnRaceLoadingExit += OnRaceLoaded;
                _loadingHooked = true;
            }
            if (Settings.SennaRoster)
            {
                SennaRaceRunning = true;
                StaticData.HasLockedRaceConfig = true;
            }
            Plugin.Log.LogInfo(string.Format("Starting custom race: {0}, laps={1}, opponents={2}, difficulty={3}, sky={4}, cars={5}",
                Settings.Race.ItemId, Settings.Laps > 0 ? Settings.Laps.ToString() : "track default", Settings.Opponents,
                Settings.Difficulty, Settings.SkyClip != null ? Settings.SkyClip.name : "track default",
                (Settings.Extra != null ? "summer vibes, " : "") + (Settings.SennaRoster ? "Senna Forever (" + string.Join(", ", PlayerPilots.ConvertAll(p => p.CarName.ToString()).ToArray()) + ")" : "standard")));

            // TournamentGameModeData.LoadNextRace skips its cup setup because _enemyCarModels is set,
            // then MultiRaceGameModeData.LoadNextRace loads RaceList[0].
            base.LoadNextRace();
        }

        /// <summary>Open Senna Forever's own car selection screen (the game runs it in F1 mode).</summary>
        internal void BeginSennaCarSelection()
        {
            PrepareSennaChampionshipSettings();
            SennaPicking = true;
            UIStateManager.ChangeState("CAR_SELECTION_AYRTON_CHAMPIONSHIP");
        }

        /// <summary>Back from the car selection screen.</summary>
        internal void CancelSennaCarSelection()
        {
            SennaPicking = false;
        }

        /// <summary>The players confirmed their cars: start the race with those drivers.</summary>
        internal void OnSennaCarsPicked(IList<AyrtonPilot> pilots)
        {
            _pickedPilots = new List<AyrtonPilot>();
            foreach (AyrtonPilot p in pilots)
            {
                if (p != null) { _pickedPilots.Add(p); }
            }
            SennaPicking = false;
            LoadNextRace();
        }

        internal AyrtonChampionshipGameModeData.Difficulty SennaDifficulty
        {
            get
            {
                return Settings.Difficulty == UserProfile.ETournamentMode.Hard ? AyrtonChampionshipGameModeData.Difficulty.Hard :
                       Settings.Difficulty == UserProfile.ETournamentMode.Medium ? AyrtonChampionshipGameModeData.Difficulty.Medium :
                       AyrtonChampionshipGameModeData.Difficulty.Easy;
            }
        }

        private void PrepareSennaChampionshipSettings()
        {
            // Senna-mode screens read the championship's difficulty from this object.
            try
            {
                AyrtonChampionshipGameModeData champ = new AyrtonChampionshipGameModeData();
                champ.Dispose(); // only needed as AyrtonChampionshipGameModeData.Instance
                champ.SelectedDifficulty = SennaDifficulty;
                champ.CurrentChampionshipEventIndex = 0;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not prepare Senna championship settings: " + e.Message);
            }
        }

        private void SetUpSennaRacers()
        {
            PrepareSennaChampionshipSettings();

            // Players: everyone drives the chosen car.
            PlayerPilots.Clear();
            List<string> playerNames = new List<string>();
            for (int j = 0; j < StaticData.NumPlayers; j++)
            {
                string name = InputHandler.Instance.Players[j].User.Name;
                playerNames.Add(name);
                AyrtonPilot pilot = _pickedPilots != null && j < _pickedPilots.Count ? _pickedPilots[j] : null;
                if (pilot == null)
                {
                    // Not picked (shouldn't happen): first unlocked car.
                    pilot = SennaRoster.CreatePlayerPilot(name, SennaRoster.Cars[0], j % 2 + 1);
                }
                pilot.Name = name;
                PlayerPilots.Add(pilot);
                while (PlayerCars.Count <= j)
                {
                    AddPlayer();
                }
                PlayerCars[j] = pilot.CarName.ToString();
            }
            StaticData.Ayrton.PilotSelectedList = new List<AyrtonPilot>(PlayerPilots);
            StaticData.Ayrton.SelectedRaceEvent = null;

            // AI drivers with F1 cars.
            EnemyPilots.Clear();
            _enemyCarModels = new List<CustomEnemyModel>();
            int wanted = Mathf.Clamp(Settings.Opponents, 0, StaticData.NumEnemies);
            foreach (AyrtonPilot p in SennaRoster.CreateEnemyPilots(wanted, Settings.Difficulty, playerNames))
            {
                CarModel model = SennaRoster.GetCarModel(p.CarName.ToString());
                if (model == null || model.ModelPrefab == null)
                {
                    Plugin.Log.LogWarning("No model for Senna car " + p.CarName + "; skipping that driver.");
                    continue;
                }
                EnemyPilots.Add(p);
                _enemyCarModels.Add(new CustomEnemyModel(model.ModelPrefab, p.Name));
                _racerData.Add(new GameModeRacerData(p.CarName.ToString()) { EnemyRacerName = p.Name, IsFormerPlayer = true });
            }
            for (int j = 0; j < StaticData.NumPlayers; j++)
            {
                _racerData.Add(new GameModeRacerData(InputHandler.Instance.Players[j].User));
            }
        }

        /// <summary>Called once the track's data is loaded; the AI rubber-banding reads laps from it.</summary>
        internal void ApplyToRaceData(RaceData data)
        {
            if (data == null || Settings.Laps <= 0)
            {
                return;
            }
            if (_patchedRaceData == null)
            {
                _patchedRaceData = data;
                _originalLaps = data.NumberOfLaps;
            }
            data.NumberOfLaps = Settings.Laps;
        }

        private void RestoreRaceData()
        {
            if (_clearedF1Grid)
            {
                Settings.Race.UsesFormula1Grid = true;
                _clearedF1Grid = false;
            }
            if (_patchedRaceData != null)
            {
                _patchedRaceData.NumberOfLaps = _originalLaps;
                _patchedRaceData = null;
            }
        }

        private bool _loadingHooked;

        private void OnRaceLoaded()
        {
            if (RaceActive && Settings.Extra != null)
            {
                try
                {
                    SummerVibes.Apply(Settings.Extra);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Summer Vibes look failed: " + e);
                }
            }
        }

        private void EndRace()
        {
            if (_loadingHooked && LoadingManager.Instance != null)
            {
                LoadingManager.Instance.OnRaceLoadingExit -= OnRaceLoaded;
            }
            _loadingHooked = false;
            SummerVibes.Reset();
            SennaPicking = false;
            RaceActive = false;
            SennaRaceRunning = false;
            RestoreRaceData();
        }

        /// <summary>Just before the results screen: back to Tournament behaviour, so the game shows
        /// the normal results instead of the Senna championship table.</summary>
        internal void OnBeforeResults()
        {
            SennaRaceRunning = false;
        }

        protected override void OnAfterLastRaceResults()
        {
            // No UpdateBestPositionInTournament, no podium: straight back to the menu.
            EndRace();
            CustomRaceMenu.ReopenOnModeSelection = true;
            UIStateManager.BackToMenu();
        }

        public override void OnQuitRace()
        {
            EndRace();
            base.OnQuitRace();
        }

        public override void Dispose()
        {
            EndRace();
            base.Dispose();
        }
    }
}
