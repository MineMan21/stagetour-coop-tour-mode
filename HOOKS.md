# HOOKS.md

Every method the mod patches. Keep this in sync with `src/StageTourCoop/Patches/`.
Signatures are from the BepInEx interop assemblies of the game build installed on 2026-12-14.
Each hook is applied on its own at startup. If one fails to apply (for example a method was renamed in an update), the BepInEx log says so and only that hook is skipped.

## Phase 1: Tour logger (read-only)

All of these are read-only. Prefixes never skip the original, and nothing writes game state. They're only applied when `[Logging] TourLogger = true`.

Each hook also has its own switch in the plugin config, `[Hooks] <PatchClassName> = true`, so a hook that crashes the game can be turned off without rebuilding. With `[Logging] TraceHooks = true`, every hook writes a short `{"trace": ...}` line to the JSON log, flushed to disk before it reads any game state. After a native crash, the last trace line shows which hook was running.

**`run_start`** is not tied to a hook of its own. The first time `Tour.NextGameState`, `Tour.SetCurrentSong` or `TourTimelineMenu.StartSong` sees a new Tour (new object or new seed), the plugin emits `run_start` (field `detected_by`) before that hook's own event.

| # | Class | Method (interop signature) | Patch | Event | Why |
|---|---|---|---|---|---|
| 1 | `RebirthClient.Common.Campaign.Tour` (RebirthClient.Common) | `void SetCurrentSong(SongEntry song, CampaignTrackData campaignTrackData, IEnumerable<CrowdDesire> crowdDesires, BossMod bossMod)` | Postfix | `song_selected` | Node or song choice, with its crowd desires and boss mod |
| 2 | same | `void SetCurrentInstrument(Instrument instrument)` | Postfix | `instrument_selected` | Tour's single per-gig instrument. *May be inlined by IL2CPP and never fire;* `gig_launch_requested` also records it |
| 3 | same | `void NextGameState()` | Prefix + Postfix | `tour_state_changed` | State machine (Lounge → SongSelect → PostSong → Win/Fail). A full state dump each step shows rewards and shop purchases as differences between dumps |
| 4 | same | `void FinishSong(SongEntry entry, TourSongResult songResults)` | Postfix | `tour_song_finished` | How the gig result comes back into the Tour |
| 5 | same | `void FinishTour()` | Postfix | `run_end` | Run end and final score |
| 6 | `RebirthClient.Campaign.TourTimeline.TourTimelineMenu` (RebirthClient.Scenes) | `void StartSong()` | Prefix | `gig_launch_requested` | Suspected gig launch from the Tour timeline |
| 7 | same | `static void EnterSong()` | Prefix | `gig_enter_song` | Static launch helper. Shows whether it runs and in what order relative to #6 |
| 8 | `RebirthClient.Campaign.CampaignMenuManager` (RebirthClient.Scenes) | `void RemoveNewPlayer(Player player, int slot)` | Prefix | `campaign_remove_new_player` | Suspected single-player enforcement in Tour (RECON question 1) |
| 9 | `RebirthClient.Gameplay.GameplayManager` (RebirthClient.Scenes) | `void SpawnPlayers()` | Postfix | `gameplay_players_spawned` | Highways spawned. Runs in every mode, so Tour vs Quickplay band can be compared: gameplay type, controllers, per-player `GetInstrumentSelection`, band engine count |
| 10 | same | `void FinishSong()` | Prefix | `gameplay_song_end` | Song end: band totals, per-controller selection, whether the score-upload stream was active (`_performanceServerJson != null`) |

## Phase 2: band logger (read-only research hooks, plugin 0.2.0)

Same rules as Phase 1: read-only, applied one by one, each with its own `[Hooks] <PatchClassName>` switch and a trace line. They're only applied when both `[Logging] TourLogger = true` and `[Logging] BandLogger = true`. These are **research hooks**. Phase 3 should keep only the ones its design needs, so they don't add to the long-term maintenance list.

`CallerCount` is from the interop scan. A count of 0 means no direct native call site was found. That's normal for methods that only run through delegates or UI events, but it can also mean the method never fires; the logs will show which.

| # | Class | Method (interop signature) | CallerCount | Patch | Event | Why |
|---|---|---|---|---|---|---|
| 11 | `RebirthClient.Common.Input.InputManager` (RebirthClient.Common) | `void JoinPlayer(InputDevice device)` | 1 | Prefix | `input_join_requested` | A device asks to join. Device name, layout and id; players before |
| 12 | same | `void RegisterPlayer(int playerIndex, Player player, InputDevice device)` | 1 | Postfix | `input_player_registered` | Device-to-player assignment |
| 13 | same | `void UnregisterPlayer(int playerIndex)` | 1 | Prefix | `input_player_unregistered` | Player leaves (or is kicked) |
| 14 | `RebirthClient.Common.Players.PlayerContainer` (RebirthClient.Common) | `void RemoveLocalPlayer(LocalPlayer player)` | 7 | Prefix | `player_removed` | Removal from the container, e.g. after #8 |
| 15 | same | `void SwapPlayerProfile(Player player, Profile newProfile)` | 3 | Prefix | `player_profile_swapped` | Whole-profile replacement. Checks whether the Tour pushes its settings by swapping in a profile |
| 16 | `RebirthClient.Common.Players.Profile` (RebirthClient.Common) | `Instrument Instrument { set; }` | 0 | Prefix, logs only changes | `profile_changed` | Per-player instrument. CallerCount 0: probably inlined, so this may never fire |
| 17 | same | `Difficulty Difficulty { set; }` | 1 | Prefix, logs only changes | `profile_changed` | Per-player difficulty. Finds where the Tour pushes its difficulty (TOUR_MODEL §3) |
| 18 | same | `NoteModifier Modifiers { set; }` | 9 | Prefix, logs only changes | `profile_changed` | Per-player modifiers, including the boss mod push |
| 19 | `RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu` (RebirthClient.Scenes) | `void OnInstrumentSelected(Instrument instrument)` | 1 | Prefix | `tour_instrument_picked` | Tour's per-song instrument pick (one choice for the whole gig) |
| 20 | `RebirthClient.Menu.DifficultySelect.DifficultySelect` (RebirthClient.Scenes) | `void StartGame()` | 0 | Prefix | `band_launch_requested` | Quickplay band launch: all players' settings at the moment of launch |
| 21 | `RebirthClient.Gameplay.GameplayManager` (RebirthClient.Scenes) | `void DespawnPlayer(Player player, int playerIndex)` | 3 | Prefix | `gameplay_player_despawned` | A highway removed mid-song |
| 22 | same | `void OnPlayerFailed(PlayerController controller)` | 2 | Postfix | `gameplay_player_failed` | Per-player fail, with band health and fail counters |
| 23 | same | `void OnPlayerRecovered(PlayerController controller)` | 2 | Postfix | `gameplay_player_recovered` | Per-player recovery (band save) |
| 24 | same | `void FailOut(LocalPlayer localPlayer)` | 0 | Prefix | `gameplay_fail_out_player` | Fail-out of one local player |
| 25 | same | `void FailOut()` | 3 | Prefix | `gameplay_fail_out` | Fail-out of the song/band |
| 26 | same | `void SaveReplayAndStats(ResultStats resultStats)` | 1 | Prefix | `gameplay_result_stats` — **crashed the game in 0.2.0, keep it off** (`[Hooks] GameplayManager_SaveReplayAndStats = false`), see PROGRESS Phase 2 step 2 | The game's own song result with per-player stats. `ResultStats` couldn't be decompiled, so its properties are read by reflection on the interop wrapper, not by guessed names |

**Extra state read by 0.2.0** (no extra hooks; read inside #9, #10 and the hooks above):
- `GameplayManager._gameplayParameters`: the launch config (type, mode, venue, song, speed, global modifiers). It has **no player list**; players come from `PlayerContainer`.
- Per controller: `Part` (the controller's `InstrumentSelection`), stage power state, and the engine's base score, note index/count, accuracy, FC, judgement score and, in Tour only, `GetTourStarMultiplier()`.
- Band: mode, players failing, near failure, `SaveAllowance`, party/band fail flags.
- Tour: `GetInstrumentSelection()`, the Tour's single selection.
- `profile_changed` carries an IL2CPP stack trace when `[Logging] ProfileChangeStacks = true`. A `{"trace":"profile_changed:stack"}` line is written first, so a crash in the stack walk is easy to spot.

### Considered and not hooked

- `GameplayManager.StartPerformanceServer(List<TrackingPlayerMetadata>)` returns a `UniTask` struct. Il2CppInterop detours on methods that return structs are a crash risk, and #10 already reports whether the upload stream ran. It will be revisited in Phase 3 for blocking uploads.
- `CampaignState.StartNewTourInCurrentSave`, `FinishActiveTour` and other `async UniTask` methods: a postfix would run at the first `await`, not at completion. The synchronous `Tour` methods above cover the same moments.
- `LoadingRoutineHelpers.EnqueueGameplayScene(List<ILoadingRoutine>, GameplayParameters)` takes a non-blittable struct by value. The same data is read from `GameplayManager` in #9 instead.
- `Tour.Initialize(ref TourParameters)` **was hook #1 in 0.1.0 and was removed in 0.1.1.** `TourParameters` is a non-blittable struct (it holds object references) passed by ref. That's the same risk class as the item above, and it was missed. On the native Linux build the game crashed natively at `CampaignState.NewTourRoutine`, the routine that calls `Tour.Initialize`. The JSON log contained nothing after `plugin_loaded`, so the postfix never ran. That's strong evidence the hook was the cause, but it isn't confirmed. `run_start` is now detected lazily (see above).
- `LoadGameplayParametersRoutine(GameplayParameters)` constructor and `.Begin()`: the constructor takes the non-blittable struct by value, and `Begin()` returns a `UniTask` struct. Every launch (Tour and Quickplay) goes through them; the parameters are read from `GameplayManager` instead.
- `PlayerController.OnFail(Microseconds)` / `OnRecover(Microseconds)`: struct parameter. #22 and #23 cover the same moments.
- `PlayerContainer.AddLocalPlayer(Profile, InputDevice)` returns a `ValueTuple` struct. #12 covers the join.
- `GameplayManager.CheckBandFailed()`: probably called often during play. The fail events and the band fields cover it.
- `BaseDifficultySelectPanelMenu.SelectInstrument()` / `SelectDifficulty()`: they open sub-menus. The resulting values show up in #16–#18 and #20.
- `OverviewMenu.StartNewTour()` would have been a simple replacement, but its interop scan reports `CallerCount(18656)`. Its native body is shared with thousands of other methods (identical code folding), so a detour there would fire for all of them.

**Rule:** only hook methods whose parameters and return value are object references, primitives or enums. No struct parameters (by value or by ref), no struct returns, and check `CallerCount` for shared bodies before hooking.
