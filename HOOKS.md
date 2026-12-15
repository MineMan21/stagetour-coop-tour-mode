# HOOKS.md

Every method the mod patches. Keep this in sync with `src/StageTourCoop/Patches/`.
Signatures are from the BepInEx interop assemblies of the game build installed on 2026-12-14.
Each hook is applied on its own at startup. If one fails to apply (for example a method was renamed in an update), the BepInEx log says so and only that hook is skipped.

## Phase 1: Tour logger (read-only)

All of these are read-only. Prefixes never skip the original, and nothing writes game state. They're only applied when `[Logging] TourLogger = true`.

| # | Class | Method (interop signature) | Patch | Event | Why |
|---|---|---|---|---|---|
| 1 | `RebirthClient.Common.Campaign.Tour` (RebirthClient.Common) | `void Initialize(ref TourParameters tourParameters)` | Postfix | `run_start` | Run start: seed, difficulty, starting power, plus the player list at that moment |
| 2 | same | `void SetCurrentSong(SongEntry song, CampaignTrackData campaignTrackData, IEnumerable<CrowdDesire> crowdDesires, BossMod bossMod)` | Postfix | `song_selected` | Node or song choice, with its crowd desires and boss mod |
| 3 | same | `void SetCurrentInstrument(Instrument instrument)` | Postfix | `instrument_selected` | Tour's single per-gig instrument. *May be inlined by IL2CPP and never fire;* `gig_launch_requested` also records it |
| 4 | same | `void NextGameState()` | Prefix + Postfix | `tour_state_changed` | State machine (Lounge → SongSelect → PostSong → Win/Fail). A full state dump each step shows rewards and shop purchases as differences between dumps |
| 5 | same | `void FinishSong(SongEntry entry, TourSongResult songResults)` | Postfix | `tour_song_finished` | How the gig result comes back into the Tour |
| 6 | same | `void FinishTour()` | Postfix | `run_end` | Run end and final score |
| 7 | `RebirthClient.Campaign.TourTimeline.TourTimelineMenu` (RebirthClient.Scenes) | `void StartSong()` | Prefix | `gig_launch_requested` | Suspected gig launch from the Tour timeline |
| 8 | same | `static void EnterSong()` | Prefix | `gig_enter_song` | Static launch helper. Shows whether it runs and in what order relative to #7 |
| 9 | `RebirthClient.Campaign.CampaignMenuManager` (RebirthClient.Scenes) | `void RemoveNewPlayer(Player player, int slot)` | Prefix | `campaign_remove_new_player` | Suspected single-player enforcement in Tour (RECON question 1) |
| 10 | `RebirthClient.Gameplay.GameplayManager` (RebirthClient.Scenes) | `void SpawnPlayers()` | Postfix | `gameplay_players_spawned` | Highways spawned. Runs in every mode, so Tour vs Quickplay band can be compared: gameplay type, controllers, per-player `GetInstrumentSelection`, band engine count |
| 11 | same | `void FinishSong()` | Prefix | `gameplay_song_end` | Song end: band totals, per-controller selection, whether the score-upload stream was active (`_performanceServerJson != null`) |

### Considered and not hooked

- `GameplayManager.StartPerformanceServer(List<TrackingPlayerMetadata>)` returns a `UniTask` struct. Il2CppInterop detours on methods that return structs are a crash risk, and #11 already reports whether the upload stream ran. It will be revisited in Phase 3 for blocking uploads.
- `CampaignState.StartNewTourInCurrentSave`, `FinishActiveTour` and other `async UniTask` methods: a postfix would run at the first `await`, not at completion. The synchronous `Tour` methods above cover the same moments.
- `LoadingRoutineHelpers.EnqueueGameplayScene(List<ILoadingRoutine>, GameplayParameters)` takes a non-blittable struct by value. The same data is read from `GameplayManager` in #10 instead.
