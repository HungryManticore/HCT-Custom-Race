# Custom Race for Horizon Chase Turbo (BepInEx 5 plugin)

Adds a **Custom Race** mode: choose any track (World Tour, Summer Vibes and Senna Forever), number of laps,
number of AI opponents, difficulty, time of day / weather, and standard cars or the Senna Forever
F1 roster, then race.

<img width="1920" height="1080" alt="Screenshot (302)" src="https://github.com/user-attachments/assets/fccb9edf-18eb-4f4d-bac9-b58602ab6264" />


## Install
1. BepInEx 5.4.x **x86** must already be installed in the game folder.
2. Copy `HCTCustomRace.dll` to `Horizon Chase\BepInEx\plugins\HCTCustomRace\`.
3. Start the game. The first run creates `BepInEx\config\hct.customrace.cfg`.

## Use
- Single Player → mode list → **CUSTOM RACE** (added under Endurance).
  If the entry doesn't appear, press **F8** on the mode list (configurable).
- The Custom Race screen is built from the game's own menu parts (Options rows, title ribbon, button prompts) over the main menu background. It is a column of rows on the left with the track map on the right:
  `< LOCATION >`, `< TRACK >`, `< CONDITIONS >`, `< LAPS >`, `< OPPONENTS >`, `< DIFFICULTY >`, `< CARS >`, then **START RACE**.
- Up/Down picks a row, Left/Right changes it. Enter moves to the next row (or starts the race on START RACE).
  Backspace/Esc goes back. Controller: D-pad / left stick, (A), (B). Mouse works on the prompts too.
- After the race (or after quitting it) you return to the Custom Race menu with the same settings.

## Settings
| Setting | How it works |
|---|---|
| Laps | "Track default" or 1–30. |
| Opponents | 0–19 AI cars (fewer in split screen; the game allows 20 cars in total). You start behind the last AI car. |
| Difficulty | Easy / Medium / Hard. Standard cars: Tournament's car upgrades and AI tuning. Senna cars: the Senna championship's AI tuning (on Senna tracks) and its team line-up for that difficulty. |
| Conditions | "Track default" or any time of day and weather in the game's sky catalogue (e.g. "Day, Raining", "Night, Thunderstorm"); the track's sky animation is swapped for one with that condition, preferring one made for the same city. |
| Cars | **Standard** (the normal car selection screen follows) or **Senna Forever** (single player only): Senna Forever's own car selection screen follows, with the teams of the chosen difficulty; cars locked in its Championship stay locked. |

With standard cars the AI grid is drawn from every car the game can race against, DLC cars included,
and each AI car gets a random paint job (skins from special unlocks excluded).

Standard and Senna cars never share a grid: with the Senna roster every AI car is an F1 car
(two per team), driven by named drivers, and nobody has strategy-card upgrades.
Tokens are not spawned. Fuel and nitro pickups stay.

## How it works (for maintainers)
- A Custom Race is a one-race `TournamentGameModeData` subclass (`CustomRaceGameModeData`):
  no tournament progress saved, no podium, back to the menu after the results.
- Senna roster: while the race loads and runs, the mode reports `EGameMode.AyrtonChampionship`
  so the game uses the F1 car list, cockpit, sounds and physics; it switches back to Tournament
  just before the results screen (`UIStateManager.ShowResults` prefix). A throw-away
  `AyrtonChampionshipGameModeData` provides the difficulty that Senna-mode code reads.
  Senna Forever's car selection screen is reused: its car list follows the Custom Race difficulty
  (`GetOrderedAyrtonCarModelTeam`), it ignores a championship in progress (`IsRaceUnlocked`), confirming
  starts the custom race instead of creating a championship (`ToTrackSelection`), and Back returns to
  the Custom Race menu (`OnBackFromCarSelection`).
  Patches stop every read/write of Senna championship progress: player driver
  (`AyrtonF1CarModelComponentHandler.InitializePlayerPilot`, `GetAyrtonChampionshipPlayerData`),
  rival lookup (`GetAyrtonPilotByName`), strategy cards (`AyrtonUpgradeApplier.Initialize`),
  championship weather (`AyrtonChampionshipWeatherRandomizer.Awake`), championship reset on quit
  (`ResetChampionship`, `PlayerHudViewModel.QuitGame`).
- Native screen (`NativeMenu.cs`): registers a `CUSTOM_RACE` UI state, copies the Options → General panel
  (its `CollectionBinding` of `OptionsItemModelBinding` rows, bound to `CustomRaceViewModel.Items`) and the
  `game_mode_title` ribbon, and adds the state to the globe, player display and button-prompt map.
  The track map is a copy of a World Tour track card's map scene (track line, shadow and the camera
  that films them at a 45° tilt into a render texture), drawn with `MinimapManager.SetupTrackRenderer`;
  `TrackMapRenderer.cs` draws a flat map as a fallback.
- Summer Vibes (`SummerVibes.cs`): its races are World Tour tracks with their own sky, palette textures,
  retro filter and lap count (`LiveTrialsRace`); these are applied after loading, as the game does,
  without its gameplay changes. The race banner and results title use the Summer Vibes name.
- AI grid (`AiGrid.cs`): the enemy pool is the whole car list (DLC included), and
  `EnemyCarTrackMultiView.SetColor` picks a random paint.
- Other patches: `GameModeDataFactory.GetGameModeData` (build the mode), `EnemyCarManager.InitSplineCars`
  (trim the AI grid, laps into `RaceData`), `EnvironmentManager.SetAnimation` (sky),
  `GameItemContainer.GetGameItem` (look up items in the other item database during a custom race),
  `AudioManager.GetMusicByRaceIndex/StartSceneMusic` (music for tracks outside the mode's list),
  `UIStateManager.ShowPrevious/ShowNext` and `ModeSelectionViewModel.*` (menu entry and input).

## Config (`BepInEx\config\hct.customrace.cfg`)
- `NativeMenu` (default `true`): the native Custom Race screen. `false` uses the older overlay, which is also used automatically if the native screen can't be built.
- `OpenMenuKey` (default F8): opens Custom Race from the mode list.
- `DumpUiLayout` (default `false`): writes the layout of menu screens to `BepInEx\HCTCustomRace-ui-dump` (F9 dumps the current screen). For development.

## Troubleshooting
- Mod log: `BepInEx\LogOutput.log`. Game log: `%USERPROFILE%\AppData\LocalLow\Aquiris\HorizonChaseTurbo\output_log.txt`.
- If the menu entry is missing or misplaced, set `DumpModeSelectionHierarchy = true` in the
  config, open the mode list once, and look for "Mode selection hierarchy" in the log.

## Build
Game and BepInEx DLLs are not included in this repository. Copy them into a `refs` folder next to the
project folder (or point `REFS` at it): from `Horizon Chase_Data\Managed` — `mscorlib`, `System`, `System.Core`,
`UnityEngine*` (CoreModule, IMGUIModule, UI, UIModule, AnimationModule, TextRenderingModule, AudioModule),
`Unity.TextMeshPro`, `InControl`, `Assembly-CSharp`, `aq-ui-framework`, `aq-framework`, `Unity.Ayrton` —
and from `BepInEx\core` — `BepInEx`, `0Harmony`.

`build.sh` compiles `src/*.cs` with Roslyn against the game's `Managed` DLLs (incl. `Unity.Ayrton.dll`,
`UnityEngine.AudioModule.dll`) plus `BepInEx.dll` and `0Harmony.dll` (set `REFS`). Target: .NET 3.5 / C# 7.3.

## AI disclosure
The project has been built with Claude and tested by myself.
