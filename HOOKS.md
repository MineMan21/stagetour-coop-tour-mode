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
| 16 | `RebirthClient.Common.Players.Profile` (RebirthClient.Common) | `Instrument Instrument { set; }` | 0 | Prefix, logs only changes | `profile_changed` | Per-player instrument. Fired once at startup; menu and Tour writes bypass it (BAND_MODEL §1) |
| 17 | same | `Difficulty Difficulty { set; }` | 1 | Prefix, logs only changes | `profile_changed` | Per-player difficulty. Finds where the Tour pushes its difficulty (TOUR_MODEL §3) |
| 18 | same | `NoteModifier Modifiers { set; }` | 9 | Prefix, logs only changes | `profile_changed` | Per-player modifiers, including the boss mod push |
| 19 | `RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu` (RebirthClient.Scenes) | `void OnInstrumentSelected(Instrument instrument)` | 1 | Prefix | `tour_instrument_picked` | Tour's per-song instrument pick (one choice for the whole gig) |
| 20 | `RebirthClient.Menu.DifficultySelect.DifficultySelect` (RebirthClient.Scenes) | `void StartGame()` | 0 | Prefix | `band_launch_requested` | Quickplay band launch: all players' settings at the moment of launch |
| 21 | `RebirthClient.Gameplay.GameplayManager` (RebirthClient.Scenes) | `void DespawnPlayer(Player player, int playerIndex)` | 3 | Prefix | `gameplay_player_despawned` | A highway removed mid-song |
| 22 | same | `void OnPlayerFailed(PlayerController controller)` | 2 | Postfix | `gameplay_player_failed` | Per-player fail, with band health and fail counters |
| 23 | same | `void OnPlayerRecovered(PlayerController controller)` | 2 | Postfix | `gameplay_player_recovered` | Per-player recovery (band save) |
| 24 | same | `void FailOut(LocalPlayer localPlayer)` | 0 | Prefix | `gameplay_fail_out_player` | Fail-out of one local player |
| 25 | same | `void FailOut()` | 3 | Prefix | `gameplay_fail_out` | Fail-out of the song/band |
| 26 | ~~same~~ | ~~`void SaveReplayAndStats(ResultStats resultStats)`~~ | 1 | — | — | **Removed in 0.2.1.** Its reflection dump of `ResultStats` crashed the game at song end in 0.2.0 (PROGRESS Phase 2 steps 2–3) |

**Extra state read by 0.2.0** (no extra hooks; read inside #9, #10 and the hooks above):
- `GameplayManager._gameplayParameters`: the launch config (type, mode, venue, song, speed, global modifiers). It has **no player list**; players come from `PlayerContainer`.
- Per controller: `Part` (the controller's `InstrumentSelection`), stage power state, and the engine's base score, note index/count, accuracy, FC, judgement score and, in Tour only, `GetTourStarMultiplier()`.
- Band: mode, players failing, near failure, `SaveAllowance`, party/band fail flags.
- Tour: `GetInstrumentSelection()`, the Tour's single selection.
- 0.2.0 also attached an IL2CPP stack trace to `profile_changed`. It only printed its type name, so 0.2.1 removed it along with the `ProfileChangeStacks` option.

### Considered and not hooked

- `GameplayManager.StartPerformanceServer(List<TrackingPlayerMetadata>)` returns a `UniTask` struct. Il2CppInterop detours on methods that return structs are a crash risk, and #10 already reports whether the upload stream ran. Phase 3 blocks uploads with the online gate and C6 instead (see below).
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

## Phase 3: co-op gigs (behaviour-changing, plugin 0.3.0–0.3.2)

These hooks **change game behaviour**. They're applied when `[Coop] Enabled = true`, whether or not the loggers are on, and each one still has its own `[Hooks] <PatchClassName>` switch. Code: `src/StageTourCoop/Patches/CoopPatches.cs`.

**Few new detour targets.** C1–C7 sit on methods the read-only loggers already hook (rows 4, 6, 8, 9, 10, 22, 23), and those hooks have run without trouble in real sessions. C8 and C9 (0.3.1), C10 and C11 (0.3.2) C12 (0.3.4) and C13 (0.3.5) are new targets, added after co-op tests. C10–C13 live in `src/StageTourCoop/Patches/CoopExtras.cs`. All of them follow the signature rule above.

**Fail-safe.** Each hook catches its own exceptions. On an error it runs the game's original code (solo behaviour) and logs a `[coop] ... Falling back to the game's own behaviour` warning. If the gig launch hook fails, the extra players are removed and the gig runs solo.

**Online gate.** Co-op only runs while the game is **not logged in** (`GlobalVariables.GameServer.IsLoggedIn == false`). If the login state can't be read, co-op is refused. While logged in, extra players are kicked as usual, and any that are still joined at gig launch are removed (`coop_fallback_solo`).

| # | Patch class | Method (interop signature) | Patch | Event(s) | What it does |
|---|---|---|---|---|---|
| C1 | `Coop_KeepJoinedPlayers` | `CampaignMenuManager.RemoveNewPlayer(Player player, int slot)` (row 8) | Prefix, **skips the original** when co-op is allowed | `coop_player_kept`, `coop_join_refused` | Players 2–4 stay joined in the Tour instead of being kicked ("single player only") |
| C2 | `Coop_GigLaunch` | `TourTimelineMenu.StartSong()` (row 6) | Prefix | `coop_gig_start`, `coop_fallback_solo` | With more than one player, decides whether the gig is co-op. If not allowed, it removes players 2–4 (`PlayerContainer.RemoveLocalPlayer`). If allowed, it saves players 2–4's parts, because the Tour writes its own selection into profiles before spawn (BAND_MODEL §5) |
| C3 | `Coop_PrepareSpawn` | `GameplayManager.SpawnPlayers()` (row 9) | Prefix | `coop_spawn_prepared` | Sets every player's `Profile.Difficulty` to `Tour.Difficulty` and restores players 2–4's saved part. Uses the game's own property setters |
| C4 | `Coop_PlayerFailed` | `GameplayManager.OnPlayerFailed(PlayerController controller)` (row 22) | Prefix, **skips the original** while some player is still in | `coop_player_out`, `coop_band_failed` | Fail rule (0.3.2, like Quickplay no-fail): a player whose meter hits zero is **out for the rest of the song**. The Tour handler would start the fail-out on the first fail; instead the player is marked out and their meter is locked (see below). When the last player is out, the original runs and the Tour fails out as usual. Off with `[Coop] BandFailRule = false`. In 0.3.1 a failed player could refill their meter by playing, which the human didn't want |
| C5 | `Coop_PlayerRecovered` | `GameplayManager.OnPlayerRecovered(PlayerController controller)` (row 23) | Prefix, **skips the original** for players who are out | `coop_recover_blocked` | A player who is out stays out, even if their meter refills (if the meter lock didn't take) |
| C6 | `Coop_SongEnd` | `GameplayManager.FinishSong()` (row 10) | Prefix | `coop_song_end` | Records how many players played. **Leaderboard backstop:** if a score-upload stream exists (`_performanceServerJson != null`) or the game is logged in during a co-op gig, it logs an error and calls the game's own `CancelPerformanceServer(string)` |
| C8 | `Coop_CampaignPlayerCheck` | `GameplayManager.Awake()` (new, 0.3.1; CallerCount 0 because Unity calls it) | Prefix + Postfix | `coop_band_hidden`, `coop_band_restored` | The game refuses a Tour song with more than one player inside `Awake` (`InvalidOperationException: More than one player (0) was added during a campaign song!`, Player.log of the 0.3.0 test) and drops back to the timeline. In a co-op gig, the prefix hides players 2–4 by nulling their slots in `PlayerContainer._players` (a direct array write: no events, nobody unregistered). C3 puts them back before `SpawnPlayers`, and the postfix does it at the latest when `Awake` returns. **Assumption to verify:** the check reads the player list |
| C9 | `Coop_SkipKickOnDialogClose` | `CampaignMenuManager.<>c__DisplayClass16_0.<RemoveNewPlayer>b__0(Dialog _)` (new, 0.3.1; the dialog-close closure; CallerCount 0, own native body) | Prefix, **skips the original** when co-op is allowed | `coop_kick_skipped`, `coop_kick_allowed` | Second Tour kick path: with 2 players already joined when the Tour menu opens, the game shows "single player only" without calling `RemoveNewPlayer` (#8 / C1 never fired) and removes the player when the dialog closes. Skipping the closure keeps the player; the dialog still shows |
| C7 | `Coop_TourScore` | `Tour.FinishSong(SongEntry entry, TourSongResult songResults)` (row 4) | Prefix + Postfix + Finalizer | `coop_result_check`, `coop_score_applied`, `coop_gig_end`, `coop_tour_finish_error` | **Prefix (0.3.2):** in 0.3.1 the Tour threw `InvalidOperationException: An invalid tour song result was created!` for the 2-player result, so nothing was awarded. If `songResults.IsValid()` is false, the prefix merges the `PlayerResultStats` collection inside `ResultStats` into one entry (player 1's, with the summed score; failed only if everyone failed) and logs the `ResultStats` fields and `IsValid()` before and after. **Assumption to verify:** the result is invalid because it holds more than one player. **Postfix:** divides whatever the game added to `Tour.Stats.TotalScore` by the number of players (`[Coop] ScoreDivideByPlayers`). Ends the co-op gig state. **Finalizer (0.3.4):** if `FinishSong` throws, ends the co-op gig state and logs it; the exception is passed on. **0.3.2 test:** the merge made `IsValid()` pass (2 → 1 players) and the rewards were given, but see C12 |
| C10 | `CoopExtras.Coop_TourEntry` | `MainMenu.IsInSingleMode()` (`RebirthClient.Menu.MainMenu.MainMenu`, RebirthClient.Scenes; new, 0.3.2; private, returns bool, no parameters; CallerCount 2) | Postfix, sets the result to `true` when co-op is allowed | `coop_tour_entry` | The main menu wouldn't open the Tour with more than one player joined (0.3.1 test), so players could only join inside the Tour menu. The Tour entry (`ShowCampaignSubMenu` / `EnterCampaign`) asks this method. The original value is logged, so a wrong guess shows up. **Risk:** a short body like this could share native code with other methods (identical code folding); if the log shows `coop_tour_entry` at odd moments, turn the hook off. **0.3.2 test: crashes the game.** The check is the right one (it returned false with 2 players), but the game crashed natively right after C10 returned true. Keep `[Hooks] Coop_TourEntry = false` (PROGRESS Phase 3 step 5) |
| C11 | `CoopExtras.Coop_ChallengesTopLeft` | `CrowdDesireProgressContainer.GameplayStart()` (`RebirthClient.Gameplay.HUD.Campaign`, RebirthClient.Scenes; new, 0.3.2; public override, own native body) | Postfix, co-op gigs only | `coop_challenges_moved` | The challenges panel covered outer highways in co-op. Moves it to the top-left corner: reparents it to the root canvas and anchors it top-left at `[Coop] ChallengesOffsetX/Y`. Off with `[Coop] ChallengesTopLeft = false`. **0.3.4:** keeps the panel's on-screen size (0.3.2 gave it a negative height: it was stretched to its parent's height, and the corner anchors dropped the stretch). Size with `[Coop] ChallengesScale` |
| C12 | `CoopExtras.Coop_Achievements` | `AchievementManager.ApplyResultStats(SongEntry entry, ResultStats stats, GameplayType type)` (`RebirthClient.Common.Achievements`, RebirthClient.Common; new, 0.3.4; CallerCount 2, own native body) | Prefix + Finalizer, co-op gigs only | `coop_achievements` | 0.3.2 test: `Tour.FinishSong` calls this after the rewards; with the merged one-player result it threw `IndexOutOfRangeException`, which aborted `FinishSong`, so the Tour stayed on the same gig. The prefix puts the band's real per-player stats back for the call; the finalizer restores the merged result and, in a co-op gig, logs and swallows any exception so `FinishSong` completes. `[Coop] Achievements = false` skips the call in co-op gigs |
| C13 | `CoopExtras.Coop_MeterClamp` | `GameplayManager.Update()` (RebirthClient.Scenes; new, 0.3.5; CallerCount 0 because Unity calls it; own native body) | Postfix, every frame | (none; `coop_song_end.meter_clamp_frames`) | Holds the meters of players who are out at zero (fail rule). Does nothing unless a player is out in a co-op gig. Replaces 0.3.4's injected MonoBehaviour |

**Meter lock (C4, called, not hooked):** when a player goes out, C4 finds their `HealthBar` (RebirthCommon.Engine) through `PlayerController.EngineControl.GetConfig()` (an interop field of type `BaseMeter`/`HealthBar` on the engine config). 0.3.2 set `HealthOnNoteHit`/`HealthOnNoteHitSp` to 0; the meter still refilled in the test. **0.3.4** zeroed the bar's `_TickAmount_k__BackingField` and `_bonusUnits` every frame from a plugin-owned MonoBehaviour registered with Il2CppInterop's class injector; the game crashed at boot (PROGRESS Phase 3 step 8). **0.3.5:** the same clamp runs from C13, a postfix on `GameplayManager.Update`. C5 still blocks the recover handler. `coop_song_end.meter_clamp_frames` counts the frames that had to zero a meter. Only interop field wrappers are touched (no native getters through reflection, see the 0.2.0 crash). The result is logged in `coop_player_out`.

**Removed in 0.3.2:** the read-only `[Logging] XrefDump` diagnostic (0.3.1). It crashed the game natively at the first controller join and is gone.

**Removed in 0.3.5:** `CoopTicker`, a MonoBehaviour registered with Il2CppInterop's class injector (0.3.4). The game crashed at boot with it. **Rule:** no injected Il2Cpp types (class injector) and no xref scanning on this Linux build; use hooks on the game's own per-frame methods instead.

**Patch trace (0.3.5):** before each hook is applied, a `{"trace": "apply <PatchClass>"}` line is written to the JSON log, so a crash while patching names the hook.

**Called, not hooked:** `PlayerContainer._players` (array slots written by C8), `PlayerContainer.RemoveLocalPlayer(LocalPlayer)`, `GameplayManager.CancelPerformanceServer(string)`, the `Profile.Instrument` and `Profile.Difficulty` setters, the `TourStats.TotalScore` setter, `TourSongResult.IsValid()`, the `ResultStats` / `PlayerResultStats` field wrappers (C7), `IEngineControl.GetConfig()` and the `HealthBar` health fields (C4), and Unity `RectTransform` properties (C11).

**Phase 2 research hooks:** rows 11–25 stay as optional logging (`[Logging] BandLogger`), **off by default since 0.3.3**: with them on, the game crashed at boot while loading profiles (`PlayerContainer.LoadRoutine`) in the 0.3.2 test, before any hook wrote its trace line. Turning off only the three `Profile_Set*` hooks didn't help; turning off the whole group did. Which row is at fault isn't known. Co-op doesn't depend on them. Phase 5 can drop them from the default install.

**Off by default since 0.3.3:** C10 `Coop_TourEntry` (crashes, see its row). New config files get `false`; existing ones keep their value.

**Still not hooked for upload blocking:** `StartPerformanceServer` / `EndPerformanceServer` and `RebirthApiManager.SubmitGameplayAnalytics` return `UniTask`, and `GameplayAnalyticsReporter.TrySubmit` takes a struct. The online gate covers them instead: co-op never runs while logged in, and while offline the backend rejects every submission (seen in Phase 1 step 5).
