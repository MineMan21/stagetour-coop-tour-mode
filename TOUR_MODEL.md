# TOUR_MODEL.md

How Tour Mode (`Campaign` in code) keeps its state and moves through a run. This is based on real Tour logger output (plugin 0.1.1, native Linux build, 2026-12-15). Static facts come from RECON.md. Each point is marked:

- **[seen]**: observed in the logs.
- **[static]**: read from the interop signatures only.
- **[inferred]**: a reasonable reading that isn't confirmed.
- **[open]**: not known yet.

Source session: `tour-20261215-003957.jsonl`. It covers one new Tour (Shred, Hard, Debut) with one gig played to the end, then the Tour abandoned from the menu, then one 2-player Quickplay song.

## 1. Where the state lives

| Object | Access | What it holds |
|---|---|---|
| `RebirthClient.Common.Campaign.Tour` | `GlobalVariables.Tour` | The run. `GameState`, `CampaignType`, `Difficulty`, `TourLevel`, `_startingSeed`, `_currentInstrument`, `CurrentSong` (+ `CurrentSongCampaignData`), `CurrentBossMod`, lists of `Inspirations` / `Consumables` / `CrowdDesires`, `OfferedSongsId`, `SongResults`, `Stats`, the shops (`InspirationShop`, `ConsumableShop`), RNG indices per venue and per song. **[static + seen]** |
| `TourStats` | `Tour.Stats` | Running totals: `TotalScore`, `Currency`, `CurrencyEarned`, `Round`, `SongIndex`, `HighestStreak`, `CurrentBaseScore`, `SongChoiceCount`, `CrowdDesireCount`, `GoalPercentageModifier`, `Venue`, `TourSize`. **[seen]** |
| `CampaignState` | `GlobalVariables.Campaign` | Save slots and the run's lifecycle, as loading routines: `LoadSaveSlotRoutine`, `NewTourRoutine`, `UnloadTourRoutine`, `UnloadSaveSlotRoutine`. **[seen in Player.log]** |
| `PlayerContainer` | `GlobalVariables.Players` | The local players. `PLAYER_SLOTS = 4`. In Tour, `ActivePlayerCount = 1`. **Tour doesn't store players itself.** **[seen]** |
| `GameplayManager` | live scene object | The gig. `_gameplayParameters.Type = Campaign`, `IsCampaignMode = true`. It spawns a highway, controller and band engine for every active player in `PlayerContainer`. **[seen]** |

### Example values at run start [seen]

- `campaign_type = Shred`, `difficulty = Hard`, `tour_level = Debut`, `seed = 3418927306`.
- `current_instrument = FiveFretGuitar`.
- Starting inspiration: `Inspiration.Bless` (`InspireBless`).
- 3 crowd desires: `StagePowerNoteHit`, `ScoreWithoutStagePower`, `TotalNotesHitSuccessfully`.
- `difficulty_score_multiplier = 2`, `size_score_multiplier = 1`, `song_choice_count = 3`.
- The game logs `[TourSongs] Song 1/15`, so a Debut tour has 15 songs. `TourStats.TourSize` still reads 0, so that field means something else. **[open]**

## 2. Run lifecycle

```
Menu: difficulty and act chosen, then start
  CampaignState.NewTourRoutine            (Tour.Initialize runs in here; not hooked, see HOOKS.md)
  Tour.GameState = SongSelect             first state seen; no NextGameState into it
  [TourSongs] offers 3 songs              (Player.log)
  Tour.SetCurrentSong(song, ...)          player picks a node/song
  Tour.NextGameState: SongSelect → Lounge "Lounge" = the pre-gig timeline with the chosen song
  TourTimelineMenu.StartSong()            player starts the gig
  TourTimelineMenu.EnterSong() (static)   same millisecond, right after StartSong
  ... loading (LoadGameplayParametersRoutine, chart, audio, venue) ...
  GameplayManager.SpawnPlayers()          about 1.5 s later; Type = Campaign
  ... gig ...
  GameplayManager.FinishSong()
  Tour.NextGameState: Lounge → PostSong
  Tour.FinishSong(entry, songResults)     result handed to the Tour
  Tour.NextGameState: PostSong → SongSelect   0.7 s later; Round 0 → 1, SongIndex 0 → 1
  ... next node ...
Abandon from menu:
  CampaignState.UnloadTourRoutine         "EndActivity DebutTour (Abandoned)"; Tour.FinishTour NOT called
```

- **run_start:** no hook fires at run start any more. The logger's `run_start` is emitted by the first `Tour.SetCurrentSong`. **[seen]**
- **Gig end ordering:** the two hooks fired 1 ms apart. Their postfixes show `NextGameState(Lounge → PostSong)` completing before `Tour.FinishSong`'s postfix. So either `FinishSong` calls `NextGameState` internally, or the caller calls `NextGameState` first. **[open]**
- **Tour states seen:** `SongSelect`, `Lounge`, `PostSong`. The `Win` and `Fail` states and the shop/reward screens weren't reached in this session. **[open]**
- **`Tour.FinishTour`** (logger event `run_end`) isn't called when a Tour is abandoned. It's still unknown whether it fires on a win or a fail. **[open]**
- **`Tour.SetCurrentInstrument`** didn't fire. The instrument was already `FiveFretGuitar` at run start. It's unknown whether it's set elsewhere or inlined. **[open]**
- **`OfferedSongsId`** was empty at every hook. The offers are logged by the game, but they may be held elsewhere or cleared before our hooks run. **[open]**

## 3. Players in a Tour gig

- On the Tour timeline: `ActivePlayerCount = 1`, slot 0 = the profile player (`LocalPlayer`, PS3 Guitar Hero guitar, layout `PS3GuitarHeroGuitar`). **[seen]**
- **Difficulty is overwritten at gig launch.** At `StartSong` the player's difficulty was `Easy` (the profile). At `SpawnPlayers` it was `Hard`, which matches `Tour.Difficulty`. The gameplay selection (`GetInstrumentSelection`) was also `Hard`. So somewhere between `StartSong` and `SpawnPlayers`, the Tour pushes its difficulty onto the player. Where exactly is **[open]**. It matters for co-op: each player keeping their own difficulty would need this step to be per-player.
- The instrument comes from `Tour._currentInstrument` = `FiveFretGuitar` = the player's profile instrument. **[seen]** For a second player, the instrument is **[open]**.
- `GameplayManager` in Tour had 1 controller, 1 highway, 1 band engine and 1 player-index entry, the same structure Quickplay uses. **[seen]**
- **Second controller on the Tour screen:** not tested yet. `CampaignMenuManager.RemoveNewPlayer` didn't fire. **[open]**

## 4. Gig result → Tour

- `GameplayManager.FinishSong`: band score 195153, 6 stars, accuracy 0.966, 456/472 notes. `performance_server_active = false`. **[seen]**
- `Tour.FinishSong` gets a `TourSongResult`:
  - `SongId`, `IsValid() = true`, `CurrencyRewarded = 49`, `StarsMultiplier = 1`.
  - **One** `PlayerStats` (`PlayerResult`) with name, instrument, difficulty, score, stars, accuracy, max streak and failed. Its `slot` is an empty string. **[seen]**
- After `FinishSong`, `TourStats` changed: `TotalScore = 195153` (= the band score), `HighestStreak = 93` (= `max_streak`), `Currency = 64` (= `CurrencyEarned`). **[seen]** `CurrencyRewarded` was only 49, so 15 came from somewhere else (crowd desires? Bless?). **[open]**
- `CurrentBaseScore = 44799` was set when the gig loaded, before play. **[inferred]** It's the score target or goal for the gig.
- The game also logged `[TourXp] Added 240 XP (3 min, passed True, boss False, final boss False)`. **[seen]**
- **Co-op impact:** the result type holds a single player's stats. With a band, Phase 3 must either fold the band's totals into one `PlayerResult`, or find where the Tour reads `PlayerStats` and feed it the band result. **[inferred]**

## 5. Quickplay band, for comparison (2 local players) [seen]

- `Type = Quickplay`, 2 controllers, 2 highways, 2 band engines, `ActivePlayerCount = 2`.
- Slot 0: Porpus, PS3 GH guitar, `FiveFretGuitar` Hard.
- Slot 1: **Guest** (`is_guest = true`), PDP Rock Band guitar (layout `PS4RockBandGuitar`), `FiveFretRhythm` Expert.
- Each player kept their own instrument and difficulty.
- **Mixed instruments and devices work natively on Linux.**
- `GameplayManager` builds its band from `PlayerContainer` in both modes, so Tour is single-player because only one player is in the container, not because the gameplay scene is limited to one. This is consistent with RECON §6. Confirming the launch path is Phase 2. **[inferred]**

## 6. Online calls seen during a Tour gig

- The game wasn't logged in (`[ApiClient.Auth] Authorization failed`, `Player is Not logged in. Cannot gather leaderboard info.`). `_performanceServerJson` stayed null in both Tour and Quickplay. So this session **didn't show** whether Tour uploads scores when logged in. **[open]**
- After the Tour gig, the game tried to send analytics: `[ApiClient:Analytics] Submitted gameplay sessions: accepted=0, rejected=1`. Phase 3 must also cover this analytics submission for co-op runs, not just the leaderboard stream (`GameplayAnalyticsReporter.TrySubmit`, RECON §7). **[seen]**

## 7. Still needed for Phase 1 sign-off

1. A second controller pressed on the Tour timeline. What happens on screen, and does `campaign_remove_new_player` appear in the log?
2. A longer run: 3 or more gigs including a shop or reward pick, ideally through to a win or a fail, so `Win`/`Fail`, the shops and `run_end` are covered.
3. Whether the game crashes on quit without BepInEx too. Plugin 0.1.1 sessions end with a `SIGABRT` while shutting down (`NativeThreadAbortException`, after the save). Progress isn't affected. That session was closed with Alt+F4; quitting from the menu is the next comparison. See PROGRESS.md.
