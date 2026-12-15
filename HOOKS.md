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

### Considered and not hooked

- `GameplayManager.StartPerformanceServer(List<TrackingPlayerMetadata>)` returns a `UniTask` struct. Il2CppInterop detours on methods that return structs are a crash risk, and #10 already reports whether the upload stream ran. It will be revisited in Phase 3 for blocking uploads.
- `CampaignState.StartNewTourInCurrentSave`, `FinishActiveTour` and other `async UniTask` methods: a postfix would run at the first `await`, not at completion. The synchronous `Tour` methods above cover the same moments.
- `LoadingRoutineHelpers.EnqueueGameplayScene(List<ILoadingRoutine>, GameplayParameters)` takes a non-blittable struct by value. The same data is read from `GameplayManager` in #9 instead.
- `Tour.Initialize(ref TourParameters)` **was hook #1 in 0.1.0 and was removed in 0.1.1.** `TourParameters` is a non-blittable struct (it holds object references) passed by ref. That's the same risk class as the item above, and it was missed. On the native Linux build the game crashed natively at `CampaignState.NewTourRoutine`, the routine that calls `Tour.Initialize`. The JSON log contained nothing after `plugin_loaded`, so the postfix never ran. That's strong evidence the hook was the cause, but it isn't confirmed. `run_start` is now detected lazily (see above).
- `OverviewMenu.StartNewTour()` would have been a simple replacement, but its interop scan reports `CallerCount(18656)`. Its native body is shared with thousands of other methods (identical code folding), so a detour there would fire for all of them.

**Rule:** only hook methods whose parameters and return value are object references, primitives or enums. No struct parameters (by value or by ref), no struct returns, and check `CallerCount` for shared bodies before hooking.
