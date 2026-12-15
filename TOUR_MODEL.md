# TOUR_MODEL.md

How Tour Mode (`Campaign` in code) keeps its state and moves through a run. This is based on real Tour logger output (plugin 0.1.1, native Linux build, 2026-12-15). Static facts come from RECON.md. Each point is marked:

- **[seen]**: observed in the logs.
- **[static]**: read from the interop signatures only.
- **[inferred]**: a reasonable reading that isn't confirmed.
- **[open]**: not known yet.

Source sessions:

| Log | What it covers |
|---|---|
| `tour-20261215-003957.jsonl` | New Tour (Shred, Hard, Debut, seed 3418927306). Gig 1 passed, then left to the menu. Then one 2-player Quickplay song |
| `tour-20261215-005812.jsonl` | **Same Tour resumed** from the save. Shop purchases, gig 2 passed, gig 3 (boss) passed, gig 4 (first song of venue 2) failed. The run ended in `Fail` |
| `tour-20261215-011644.jsonl` | Second guitar pressed in the Tour menu; the game refused it |

## 1. Where the state lives

| Object | Access | What it holds |
|---|---|---|
| `RebirthClient.Common.Campaign.Tour` | `GlobalVariables.Tour` | The run. `GameState`, `CampaignType`, `Difficulty`, `TourLevel`, `_startingSeed`, `_currentInstrument`, `CurrentSong` (+ `CurrentSongCampaignData`), `CurrentBossMod`, lists of `Inspirations` / `Consumables` / `CrowdDesires`, `OfferedSongsId`, `SongResults`, `Stats`, `FinalScore`, the shops (`InspirationShop`, `ConsumableShop`), RNG indices per venue and per song. **[static + seen]** |
| `TourStats` | `Tour.Stats` | Running totals: `TotalScore`, `Currency`, `CurrencyEarned`, `Venue`, `Round`, `SongIndex`, `HighestStreak`, `CurrentBaseScore`, `SongChoiceCount`, `CrowdDesireCount`, `GoalPercentageModifier`, `TourSize`. **[seen]** |
| `CampaignState` | `GlobalVariables.Campaign` | Save slots and the run's lifecycle, as loading routines: `LoadSaveSlotRoutine`, `NewTourRoutine`, `LoadTourRoutine` (resume), `UnloadTourRoutine`, `UnloadSaveSlotRoutine`. **[seen in Player.log]** |
| `PlayerContainer` | `GlobalVariables.Players` | The local players. `PLAYER_SLOTS = 4`. In Tour, `ActivePlayerCount = 1`. **Tour doesn't store players itself.** **[seen]** |
| `GameplayManager` | live scene object | The gig. `_gameplayParameters.Type = Campaign`, `IsCampaignMode = true`. It spawns a highway, controller and band engine for every active player in `PlayerContainer`. **[seen]** |

### Tour structure [seen]

- **Debut = 15 songs** (`[TourSongs] Song n/15`). Each pick offers 3 songs (`SongChoiceCount = 3`).
- Songs are grouped by **venue**. Venue 0 (Skatepark) had rounds 0, 1, 2, and round 2 was the **boss** song (`Song 3/15 ... boss True`, `CurrentBossMod = BossMod.ShitUp`).
- After the boss: `Venue` 0 → 1, `Round` → 0, crowd desires cleared and re-rolled, and the gig venue changed (Skatepark → DiveBar). So it's **5 venues × 3 songs** **[inferred from 15 songs and 3 per venue]**.
- `SongIndex` counts songs across the whole Tour (0, 1, 2, 3...).
- `TourStats.TourSize` stays 0, so it isn't the song count. **[open]**
- XP: `[TourXp] Added 240 XP (3 min, passed True, boss False)`; a boss song gave 400 XP; a failed song gave 0.

### Values at run start [seen]

- `CampaignType = Shred`, `Difficulty = Hard`, `TourLevel = Debut`.
- Starting inspiration: `Inspiration.Bless`.
- 3 crowd desires per venue.
- `DifficultyScoreMultiplier = 2`, `SizeScoreMultiplier = 1`.

## 2. Run lifecycle

```
New run: menu → difficulty and act → start
  CampaignState.NewTourRoutine            Tour.Initialize runs here (not hooked, see HOOKS.md)
Resume: menu → Tour
  CampaignState.LoadSaveSlotRoutine → LoadTourRoutine     "StartActivity DebutTour"

  Tour.GameState = SongSelect             [TourSongs] offers 3 songs
  Tour.SetCurrentSong(song, ...)          the pick; also sets _currentInstrument, CurrentBossMod, crowd desires
  Tour.NextGameState: SongSelect → Lounge "Lounge" = timeline with the chosen song; the SHOP is used here
  (shop purchases: no hook fires and no state change; currency drops, inspirations/consumables appear)
  TourTimelineMenu.StartSong()            player starts the gig
  TourTimelineMenu.EnterSong() (static)   same millisecond
  ... loading ...                         "Set current streak from tour. Value: N"
  GameplayManager.SpawnPlayers()          about 1.4 s later; Type = Campaign
  ... gig ...
  GameplayManager.FinishSong()
  PASS: Tour.NextGameState Lounge → PostSong, then Tour.FinishSong completes
        Tour.NextGameState PostSong → SongSelect   about 0.7 s later; Round/SongIndex +1 (or Venue +1 after a boss)
  FAIL: Tour.FinishSong completes with GameState = Fail and NO NextGameState call
        Tour.FinishTour()                  about 7 s later (logger: run_end); "EndActivity DebutTour (Failed)"
        CampaignState.UnloadTourRoutine, UnloadSaveSlotRoutine
Leave to menu mid-run:
  CampaignState.UnloadTourRoutine         "EndActivity DebutTour (Abandoned)"; FinishTour NOT called; the run stays in the save
```

- **Who sets the post-song state:** after a pass, `NextGameState(Lounge → PostSong)` finished before `Tour.FinishSong`'s postfix. After a fail, `NextGameState` wasn't called, yet the state was `Fail` by the end of `Tour.FinishSong`. Most likely `Tour.FinishSong` itself either moves to `PostSong` (pass) or sets `Fail` directly. **[inferred]**
- **`run_start`:** no hook fires at run start. The logger emits it on the first `Tour.SetCurrentSong` it sees for a Tour, **so it also fires when a saved run is resumed**. Tell the two apart by `song_results_count`: 0 means a new run. **[seen]**
- **`Tour.FinishTour` / `run_end`** fires on a fail. On a win: **[open]**. Not on leaving to the menu.
- **`FinalScore` = 1103670 = `TotalScore` 551835 × `DifficultyScoreMultiplier` 2 × `SizeScoreMultiplier` 1.** **[inferred: matches exactly, once]**
- **`Win` state** not reached yet. **[open]**
- **`Tour.SetCurrentInstrument`** never fired in 4 gigs, even when the instrument changed. The instrument is set some other way. **[seen]**
- **`OfferedSongsId`** was empty at every hook, even though the offers show in Player.log. **[open]**

## 3. Players in a Tour gig

- On the Tour timeline: `ActivePlayerCount = 1`, slot 0 = the profile player. **[seen]**
- **The Tour pushes its settings onto the player at gig launch.** Between `StartSong` and `SpawnPlayers`, three player fields change. **[seen]** Where exactly this happens is **[open]**, and it matters for co-op, where each player should keep their own settings.
  - **Difficulty** becomes `Tour.Difficulty`: profile `Easy` → `Hard`.
  - **Instrument** becomes `Tour._currentInstrument`. For the boss song "Kiss Me", `SetCurrentSong` set it to `FiveFretRhythm`, and the player switched from `FiveFretGuitar` to `FiveFretRhythm` at launch. Whether the song dictates the part or the player picked it is **[open]**.
  - **Modifiers:** the boss mod `BossMod.ShitUp` showed up as the player's modifier `ToTheRight` (`selection_modifiers`). It was back to `None` at the next launch. **Boss mods are applied per player.**
- `GameplayManager` in Tour had 1 controller, 1 highway, 1 band engine and 1 player-index entry, the same structure Quickplay uses. **[seen]**
- **Single-player enforcement: a second player is let in, then kicked by the Tour menu.**
  - **[seen]** In the Tour menu (save slot loaded, no run started), the human pressed a button on a second guitar. The game said Tour is **single player only** and didn't let it join.
  - **[seen]** `CampaignMenuManager.RemoveNewPlayer(player, slot)` fired 3 times. Each time it was for slot 1, a `Guest` `LocalPlayer` on the PS3 GH guitar, and **`players_before` already showed `ActivePlayerCount = 2`**. So the generic input/join layer adds the player to `PlayerContainer`, and the Tour menu removes them afterwards.
  - **[static]** `RemoveNewPlayer` has a compiler-generated callback `<RemoveNewPlayer>b__0(Dialog)`, and the class holds a `DialogManager`. **[inferred]** So it opens the "single player only" dialog and removes the player when the dialog closes.
  - **[static]** `CampaignMenuManager` owns every Tour page: the new-tour menu, lounge (timeline), post-song, end and shop pages. It also has `OnEnable`/`OnDisable`, which most likely subscribe it to the player-added event. **[inferred]** So the same rule applies on every Tour screen, not only the menu.
  - **[seen]** In this session the PDP Jaguar was slot 0 (Porpus) and the PS3 guitar was the guest. The profile player gets whichever device joined first.
  - **Co-op impact [inferred]:** this is the main seam for letting players 2–4 into a Tour. Phase 3 can skip `RemoveNewPlayer` for co-op runs (a prefix that returns false). But everything after it then sees more than one player: the settings push in this section, results in §4, and the streak and fail rules. Phase 2 maps those.

## 4. Gig result → Tour

- `Tour.FinishSong` gets a `TourSongResult`: `SongId`, `IsValid()`, `CurrencyRewarded`, `StarsMultiplier`, and **one** `PlayerStats` (`PlayerResult`: name, instrument, difficulty, modifiers, score, stars, accuracy, max streak, failed; `slot` is an empty string). **[seen]**
- **`TotalScore` is the sum of gig scores:** 195153 + 221089 + 135593 = 551835. A failed gig adds 0. **[seen]**
- **Currency:** each gig adds `CurrencyRewarded` plus a bonus. **[seen]** The source of the bonus (crowd desires?) is **[open]**.

  | Gig | `CurrencyRewarded` | Currency gained | Bonus |
  |---|---|---|---|
  | 1 | 49 | +64 | 15 |
  | 2 | 47 | +62 | 15 |
  | 3 | 50 | +55 | 5 |
  | Failed gig | 0 | 0 | — |

  `CurrencyEarned` is the running total (64, 126, 181).
- **The streak carries over between gigs:** each gig loads with `Set current streak from tour. Value: N`, where N is the previous gig's end streak (67, 52, 31). `HighestStreak` keeps the run's best `max_streak`. **[seen]**
- `CurrentBaseScore` is set when each gig loads (44799, 50875, 22098 for the boss, 43353). **[inferred]** It's the gig's score goal.
- **Fail:**
  - `GameplayManager` reported `player_fail_count = 1` and `is_tour_failing_out = true`.
  - `PlayerStats.failed = true`, with score 0 and currency 0.
  - The Tour went to `Fail`, and `FinishTour` followed.
  - That gig ended after about 14 s with 0 notes hit, and Player.log shows about 400 `Pause state was not synchronized to song player properly! Fixing.` warnings. The human confirmed it was **failed in play by hitting no notes**, so a Tour gig can be failed out in about 14 s. Whether the pause warning also appears without mods is **[open]**.
- **Co-op impact [inferred]:**
  - **The result holds one player's stats.** Phase 3 must either fold the band's result into one `PlayerResult`, or find where the Tour reads it and feed it band totals.
  - **The carried streak and `is_tour_failing_out` are single values.** Co-op needs rules for "band streak" and "when does the band fail the Tour". These are Phase 2 questions.

## 5. Shop, inspirations and consumables [seen]

- **Shopping happens in the `Lounge` state** (between `SetCurrentSong` and `StartSong`). It triggers no hooked method and no state change. It shows up only as differences between dumps.
  - Gig 2: −45 currency, +`HelpingHand` inspiration.
  - Gig 3: −80, +`BeyondCapacity`, +`StreakGuard`, +`EnergyDrink` consumable.
  - Gig 4: −45, +`Killswitch`, +`Yellow`/`Orange`/`RedCharm` consumables.
- **Consumables are used at gig start:** `EnergyDrink` was in the list at `StartSong` and gone by `SpawnPlayers`. The three charms were still there after the failed gig. **[seen]** Why is **[open]**.
- Inspirations are kept for the run. Whether they act per player or on the whole band is a Phase 2 question (RECON §3, question 6).

## 6. Quickplay band, for comparison (2 local players) [seen]

- `Type = Quickplay`, 2 controllers, 2 highways, 2 band engines, `ActivePlayerCount = 2`.
- Slot 0: Porpus, PS3 GH guitar, `FiveFretGuitar` Hard.
- Slot 1: **Guest** (`is_guest = true`), PDP Rock Band guitar (layout `PS4RockBandGuitar`), `FiveFretRhythm` Expert.
- Each player kept their own instrument and difficulty. Mixed devices work natively on Linux.
- `GameplayManager` builds its band from `PlayerContainer` in both modes. So Tour is single-player because only one player is in the container, not because the gameplay scene is limited to one. This is consistent with RECON §6. Confirming the launch path is Phase 2. **[inferred]**

## 7. Online calls seen during a Tour run

- The game wasn't logged in (`[ApiClient.Auth] Authorization failed`, `Player is Not logged in`). `_performanceServerJson` stayed null in every gig. Whether Tour streams scores when logged in is **[open]**.
- **After every Tour gig, including the failed one,** the game tried to submit gameplay analytics (`Submitted gameplay sessions: accepted=0, rejected=1`). Phase 3 must block this for co-op runs as well as the leaderboard stream (`GameplayAnalyticsReporter.TrySubmit`, RECON §7). **[seen]**

## 8. Still open after Phase 1

1. ~~Second controller on the Tour screen~~: answered (§3). Still open: whether the dialog appears before or after removal. Phase 2's join/leave logging will show it.
2. **The `Win` path and `run_end` on a win.** That needs a full 15-song run, so it isn't required for Phase 1.
3. **Where the Tour pushes difficulty, instrument and boss modifiers onto the player** (§3).
4. **The currency bonus source** (§4), `TourSize`, and `OfferedSongsId` being empty.
5. **Game crash on quit:** it happens with Alt+F4 **and with a normal menu quit** (`SIGABRT`, `NativeThreadAbortException`, after the save). Next step: one quit without BepInEx to see if the vanilla game does the same.
