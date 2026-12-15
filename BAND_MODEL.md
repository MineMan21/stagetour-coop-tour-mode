# BAND_MODEL.md

Phase 2 deliverable: how local band play works, and where co-op can plug into a Tour gig.

**Status: draft.** This version is built from the interop signatures only. The runtime sections are filled in from the plugin 0.2.0 logs (a 2-player Quickplay song and a solo Tour gig). Until then the recommendation at the end is provisional, and **the human picks the integration approach.**

Tags, as in TOUR_MODEL.md:
- **[seen]**: in a log
- **[static]**: from interop signatures
- **[inferred]**: reasoned from the above, not checked
- **[open]**: not known yet

## 1. Players and devices

- `PlayerContainer` (in `GlobalVariables.Players`) holds up to `PLAYER_SLOTS = 4` players. **[seen]** Each `LocalPlayer` has a `Profile` (name, instrument, difficulty, modifiers). **[static]**
- Join path **[static]**:
  1. `InputManager.JoinPlayer(InputDevice)` runs when an unassigned device presses a button.
  2. `PlayerContainer.AddLocalPlayer(Profile, InputDevice)` adds the player.
  3. `InputManager.RegisterPlayer(int, Player, InputDevice)` pairs the device with the slot.
  4. `PlayerContainer` raises `OnPlayerAdded`. Screens that care subscribe to it:
     - `DifficultySelect` in Quickplay
     - `CampaignMenuManager` in Tour, which kicks the player (TOUR_MODEL §3)
     - `GameplayManager` during a song
- Leave path **[static]**: `PlayerContainer.RemoveLocalPlayer(LocalPlayer)` → `InputManager.UnregisterPlayer(int)` → `OnPlayerRemoved`.
- Profiles can be swapped whole (`PlayerContainer.SwapPlayerProfile`), or edited field by field (`Profile` setters). **[static]**
- **Join order [seen]**, from a 2-player Quickplay (0.2.0):
  1. `JoinPlayer(device)`
  2. `RegisterPlayer(index, player, device)`, where the player is a fresh `Guest` profile. `ActivePlayerCount` was still 0 for the first player at that point.
  3. For the first player only, `SwapPlayerProfile` replaced `Guest` with the saved profile (`Porpus`).

  The second player stayed `Guest`. Slots are given in join order: whoever joins first gets the saved profile.
- **Quickplay instrument and difficulty choices are written to the player's own `Profile` object**, without going through the hooked setters. **[seen]**
  - `Porpus` went from FiveFretGuitar/Hard to FiveFretRhythm/Expert. The `profile_ptr` stayed the same and no `profile_changed` event fired.
  - So the `Profile` setter hooks don't catch menu changes. They are probably inlined, or the menu writes the fields another way.
- Leave path and the Tour join attempt: still **[open]**.

## 2. Song launch and the config object

- **Every launch goes through one config struct, `GameplayParameters`**: `Type`, `Mode`, `Venue`, `SongSelection`, `SpeedPercentage`, `GlobalModifiers`, `Song`. It's queued with `LoadingRoutineHelpers.EnqueueGameplayScene(routines, GameplayParameters)` and loaded by `LoadGameplayParametersRoutine`. **[static]**
- **`GameplayParameters` has no player list.** **[static]** Which players play comes from `PlayerContainer` when `GameplayManager.SpawnPlayers()` runs. **[seen]** In Phase 1 the same `SpawnPlayers` made 1 controller in Tour and 2 in a 2-player Quickplay.
- Launch points:
  - Quickplay: `DifficultySelect.StartGame()`, once everyone is ready. **[static]** Event `band_launch_requested`.
  - Tour: `TourTimelineMenu.StartSong()`. **[seen]** Event `gig_launch_requested`.
- So the Tour's solo launch and the band launch differ only in `GameplayParameters.Type`/`Mode` and in how many players are in `PlayerContainer`. There's no separate "band launch" API to switch to. **[inferred]** The 0.2.0 log of `parameters` in both modes will confirm this.

## 3. Per-player gameplay objects

- Each player gets a `PlayerController` (one highway). Each controller builds its own engine **[static]**:
  ```
  FiveFretController.CreateEngine(Player player, Chart chart, InstrumentSelection instrumentSelection,
      GameplayType gameplayType, GameplayMode gameplayMode, GuitarTrack noteTrack,
      bool isMultiplayer, bool isReplay, NativeList<GameInput> trackerInputs, Tour tour, ILogger logger)
  ```
  Drums, vocals and gamepad controllers have the same shape.
- **The Tour is handed to every engine, not to the session.** **[static]** Its meters are built with it too:
  - `StarPowerProvider(..., ITour tour, ...)`
  - `HealthBar(bool isMultiplayer, Difficulty, ITour tour, ...)`
- **[seen]** in a 2-player Quickplay, one player on FiveFretRhythm Expert and one on FiveFretGuitar Easy:
  - Each controller's `Part` and `GetInstrumentSelection` matched that player's own profile.
  - Each engine had its own note count (497 / 306), base score, accuracy and judgement score.
  - The band totals (score 90498, stars 3.61, health 0.935, notes 758/803) are across both players.
- **[seen]** Even in Quickplay, `Player.log` prints `Set current streak from tour. Value: 0` and `Set SP Bonus Stats ...` **once per player** during gameplay setup. So the Tour-specific setup runs per engine, not once per session.
- `Band` (`GameplayManager._band`) collects the engines (`_engines`) and computes band totals: score, streak, stars, health, and `_playersFailing`. **[static]** In Phase 1 it held 1 engine in Tour and 2 in a 2-player Quickplay. **[seen]**
- `HealthBar` takes `isMultiplayer`, so health and fail rules differ between solo and band. **[static]** What the difference is: **[open]**.

## 4. Tour powers and modifiers: per player or global?

- Inspirations, consumables, crowd desires and the boss mod are `Actor`s. They live in **one list on the Tour**: `Tour.Inspirations`, `Consumables`, `CrowdDesires`, `CurrentBossMod`. **[seen]**
- Engines call them through `BaseMeter.RunActorEvent` / `RunActorStatFunction` / `RunActorCheck`, passing **the calling engine's own `EngineState`**. Examples: `GetScoreForGuitarNoteHit(ref EngineState, ...)` and `OnStreakBreak(ref EngineState, ...)`. **[static]**
- **So effects are computed per player, by shared actor objects.** **[inferred]** With N engines, every actor runs once per engine with that player's state. Risks for co-op:
  - **Shared actor state.** An actor that keeps its own counter or a "used" flag would mix players. Consumables are "used" Tour-wide (`ITour.UseActor(id)`, `RemoveConsumed()`), so one player's use may use it up for everyone. **[open]**
  - **Single-player questions on `ITour`.** These assume one player:
    - `GetInstrumentSelection()`: one instrument, difficulty and modifiers
    - `IsLaneAvailable(lane)`: lane debuffs
    - `IsLeftyFlipEnabled()`
  - **Boss mods** reached the player as a per-player modifier in Phase 1 (`ShitUp` → `ToTheRight`). **[seen]** Whether a second player would also get it: **[open]**.
- `IEngineControl.GetTourStarMultiplier()` exists per engine **[static]**, so the Tour's star multiplier is computed per player. 0.2.0 logs it per controller in Tour.

## 5. Where the Tour pushes its settings onto the player

- Phase 1 saw the player's difficulty, instrument and modifiers change to the Tour's values between `StartSong` and `SpawnPlayers`. **[seen]**
- Candidates **[static]**:
  - `Profile.set_Difficulty` (1 caller)
  - `Profile.set_Modifiers` (9)
  - `Profile.set_Instrument` (0, probably inlined)
  - `PlayerContainer.SwapPlayerProfile`
  - `GameplayManager.GetInstrumentSelection(Player)` reading the Tour's selection, which would mean no profile write at all
- 0.2.0 logs `profile_changed` with a stack trace, and compares `tour.instrument_selection` against each controller's `selection_*` and `part`. **[open]** until the logs come back.
- For co-op this decides whether each player keeps their own instrument and difficulty, or everyone gets the Tour's.

## 6. Score and fail flow

- During a song:
  - `GameplayManager.OnPlayerFailed(PlayerController)` and `OnPlayerRecovered(PlayerController)` report per-player fail and recovery. `Band.OnPlayerFail` / `OnPlayerRecovered` count them. **[static]**
  - The Tour fails out with `_isTourFailingOut`, `TOUR_FAIL_OUT_SECONDS`, the `TourFailedOut` event and `FailOutTourAsync()`. **[static]**
  - Whether one player failing fails a co-op Tour gig, or only all players: **[open]**.
- At song end:
  - `Band.CreateResultStats()` returns a `ResultStats`, which `GameplayManager.SaveReplayAndStats(ResultStats)` saves. **[static]**
  - `GameplayAnalyticsReporter.TrySubmit(controllers, GameplayParameters, ResultStats)` also takes it. **[static]**
  - `ResultStats` couldn't be decompiled. 0.2.0 reads its properties by reflection (`gameplay_result_stats`).
- Into the Tour: `Tour.FinishSong(SongEntry, TourSongResult)`. **`TourSongResult` holds a single `PlayerStats`.** **[seen]** A co-op gig needs a rule for turning N players' results into one: for example the band score, or the sum. That's a design decision for Phase 3.
- Saving and uploads: `Band.SaveAllowance` (`Allowed`, `PartiallyDisabled`, `CompletelyDisabled`) and `Band.DisableSaves()` **[static]** may be the game's own switch for not saving a run's stats. Whether it covers leaderboard uploads: **[open]**. The upload path itself is `StartPerformanceServer` (RECON, TOUR_MODEL §7).

## 7. Other findings

- The Tour overview has a "band setup" tab:
  - Methods: `OverviewMenu.ShowBandSetupTab`, `OpenBandSetup`, `OpenBandSetupScreen`. **[static]**
  - Data: `CampaignSave.BandMembersData` holds a guitarist, bassist, drummer and vocalist `BandMemberProfile`. **[static]**
  - **[inferred]** These are the band's cosmetic personas, not players. **[open]** until someone opens the tab in-game.
- `TourResultsScreen` (with `ContinueTour()`, `ExitTourAsync(...)`, `CrowdGoalsPanel`) is most likely the screen after a Tour gig (RECON question 4). **[static]**

## 8. Integration approaches (provisional)

**A. Let joined players into the Tour gig (preferred so far).**
1. For a co-op run, skip `CampaignMenuManager.RemoveNewPlayer`.
2. The unchanged Tour launch then spawns one highway per joined player, through the same `SpawnPlayers` Quickplay uses.
3. Then fix up only what assumes one player:
   - the settings push (§5)
   - result merging into the single `TourSongResult` (§6)
   - fail rules
   - shared consumables (§4)

Why: the launch path is already player-count agnostic (§2), and engines already take the Tour per player (§3). This means few hooks.

**B. Launch Tour gigs through the Quickplay band flow** (difficulty select → `StartGame`) and feed the result back.

Why not (so far): `GameplayParameters.Type` would no longer be `Campaign`. Tour actors, boss mods and the Tour result path would likely not apply. It would also need more hooks.

The recommendation will be finalized after the 0.2.0 logs.
