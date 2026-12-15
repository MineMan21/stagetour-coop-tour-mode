# BAND_MODEL.md

Phase 2 deliverable: how local band play works, and where co-op can plug into a Tour gig.

**Status: reviewed 2026-12-15. The human chose approach A; the decisions are at the end of §8.**

Sources:
- The interop signatures.
- Two plugin 0.2.0 sessions:
  - `tour-20261215-013601.jsonl`: 2-player Quickplay. The game crashed at song end; see PROGRESS Phase 2 step 2.
  - `tour-20261215-014733.jsonl`, which contains:
    - a 2-player Quickplay with per-player fails and a band save
    - a new solo Tour, lost on the first gig
    - a second-guitar join attempt in Tour

Tags, as in TOUR_MODEL.md:
- **[seen]**: in a log
- **[static]**: from interop signatures
- **[inferred]**: reasoned from the above, not checked
- **[open]**: not known yet

## 1. Player and device lifecycle

- `PlayerContainer` (`GlobalVariables.Players`) holds up to 4 players. **[seen]** Each `LocalPlayer` has its own `Profile` (name, instrument, difficulty, modifiers) and its own device.
- **Join [seen]:**
  1. `InputManager.JoinPlayer(device)` runs when an unassigned device presses a button.
  2. `InputManager.RegisterPlayer(index, player, device)`, with a fresh `Guest` profile.
  3. For the first player only, `PlayerContainer.SwapPlayerProfile` puts in the saved profile (`Porpus`).

  Later players stay `Guest`. Slots go in join order, so whoever presses first gets the saved profile and slot 0. This happened in all sessions.
- **Leave [seen]:** `PlayerContainer.RemoveLocalPlayer(player)`, then `InputManager.UnregisterPlayer(index)`.
  - After the 2-player Quickplay, the guest was removed about 30 s after song end, before the Tour menus were opened. No `campaign_remove_new_player` event fired then.
  - What removed them is **[open]**: the human dropping out, the results screen, or leaving Quickplay.
- **Tour join attempt [seen]:**
  1. `JoinPlayer` → `RegisterPlayer` (slot 1, `Guest`).
  2. `CampaignMenuManager.RemoveNewPlayer` in the same millisecond, which shows the "single player only" dialog.
  3. About 1 s later, when the dialog closed: `RemoveLocalPlayer` → `UnregisterPlayer`.

  This confirms that the Tour lets the player in and then removes them when the dialog closes (TOUR_MODEL §3).
- **Per-player settings live on each player's own `Profile` object.** **[seen]** Quickplay difficulty select writes the chosen instrument and difficulty into it (same `profile_ptr`, new values).
- The `Profile` setter hooks almost never fire. Only one `profile_changed` event appeared, at startup, before anyone joined. Menu and Tour writes bypass them, most likely because the setters are inlined. **[inferred]**

## 2. Song launch and the config object

- **One launch path for every mode.**
  - Quickplay: `DifficultySelect.StartGame()`. Tour: `TourTimelineMenu.StartSong()` → `EnterSong()`.
  - Both enqueue `LoadGameplayParametersRoutine` with a `GameplayParameters` struct. **[static, seen in Player.log]**
- **`GameplayParameters`** **[seen]**:

  | Field | Quickplay | Tour |
  |---|---|---|
  | `Type` | `Quickplay` | `Campaign` |
  | `Mode` | `Standard` | `Standard` |
  | `Venue` | chosen venue | Tour venue (`Skatepark`) |
  | `Song` / `SongSelection` | the song, not a playlist | the gig song |
  | `SpeedPercentage` | 100 | 100 |
  | `GlobalModifiers` | `None` | `None` |

- **It holds no player list.** `GameplayManager.SpawnPlayers()` makes one `PlayerController`, highway and band engine for each player in `PlayerContainer`: 2 in the Quickplay runs, 1 in Tour. **[seen]**
- So there's no separate "band launch" API. A Tour gig launch and a band launch differ only in `Type` and in how many players are joined. **[seen]**

## 3. Per-player gameplay

- Each controller builds its own engine with its own `Player`, `InstrumentSelection`, an `isMultiplayer` flag and the `Tour`. **[static]** That's `FiveFretController.CreateEngine(...)`; the other instruments have the same shape.
- **[seen]** In the 2-player Quickplay (Porpus FiveFretRhythm Expert, Guest FiveFretGuitar Easy):
  - Each controller's `Part` came from that player's profile.
  - Each engine has its own note count (497 / 306), score, accuracy, judgement score and stage power.
- `Band` adds the engines into band totals: score, streak, stars, health, notes hit. **[seen]** For example, score 90498 and 758/803 notes in the clean run.
- **The game's Tour setup runs once per engine, in every mode.** **[seen]** `Player.log` prints `Set current streak from tour` and `Set SP Bonus Stats` once per player, in Quickplay too.
- `GetTourStarMultiplier()` is per engine. **[seen]** It was 1 in the solo Tour gig.

## 4. Tour powers and modifiers: per player or global?

- **Storage is global.** Inspirations, consumables, crowd desires and the boss mod are single lists on the Tour. **[seen]**
- **Effects are per player.** Engines call each actor with their own `EngineState`, through `BaseMeter.RunActor*` and the hit logic. **[static]** With N engines, every actor runs once per engine, on that player's numbers. **[inferred]**
- What assumes one player:
  - **Instrument, difficulty and modifiers:** the Tour has one `GetInstrumentSelection()` and pushes it onto the player (§5). The boss mod reaches the player as a modifier (TOUR_MODEL §3).
  - **`ITour.IsLaneAvailable`, `IsLeftyFlipEnabled`:** one answer for everyone. **[static]**
  - **Consumables are used up Tour-wide** (`UseActor(id)`, `RemoveConsumed()`). **[static]** So one player's energy drink may be used up for the whole band. **[open]**
  - **Actor-internal state** (counters inside an inspiration) would be shared by all engines. **[open]**, testable only with 2 players in Tour.
- Nothing here assumes a single **highway**: highways, controllers and engines are per player in every mode. **[seen]**

## 5. How the Tour pushes its settings onto the player

- **[seen]** At `TourTimelineMenu.StartSong` the profile held the Quickplay choice (FiveFretRhythm / Expert).
- At `SpawnPlayers` the **same profile object** (same `profile_ptr`) held the Tour's selection (FiveFretGuitar / Hard, equal to `Tour.GetInstrumentSelection()`).
- No `SwapPlayerProfile` and no setter event fired in between. So the Tour writes its selection straight into the player's profile fields during launch.
- The value stays written: the profile was still FiveFretGuitar / Hard after the run ended.
- **[open]** whether it writes into every joined player or only slot 0. That can only be checked once a second player is let into a Tour (Phase 3).
- The Tour's song picker fired `OnInstrumentSelected(FiveFretRhythm)` right after the song was confirmed. The human picked **lead** (FiveFretGuitar), and that's what the gig used (`Tour._currentInstrument`). **So `OnInstrumentSelected`'s argument is not the confirmed choice**; it's probably the highlighted entry when the menu closes. **[seen + human]** Use `Tour._currentInstrument` for the picked part.

## 6. Score and fail flow

- **Quickplay band fail rules [seen]:**
  - When one player runs out of health, `GameplayManager.OnPlayerFailed(controller)` fires. That player can recover (`OnPlayerRecovered`) while the band plays on; this is a band save.
  - When **both** players had failed (band health 0.01), **the song still played to the end** and `FinishSong` ran normally.
  - Once anyone fails, `Band.SaveAllowance` switches from `Allowed` to `PartiallyDisabled` and `WasNearFailure` becomes true.
  - `GameplayManager.FailOut()` and `FailOut(LocalPlayer)` never fired.
- **Tour fail rules [seen]:**
  - The single player's `OnPlayerFailed` already had `is_tour_failing_out = true`. So in a `Campaign` gig, **one player failing starts the Tour fail-out at once**. `FinishSong` followed 3 s later, `Tour.FinishSong` set `Fail`, and `FinishTour` ran 2.6 s after that.
  - Again `FailOut()` didn't fire. The Tour path is `FailOutTourAsync` (an async method, not hookable under our rule).
- **Result into the Tour [seen]:**
  - `Tour.FinishSong(SongEntry, TourSongResult)` gets **one** `PlayerStats`: score 59923, stars 2.01, accuracy 0.42, max streak 25, failed = true.
  - Those match the band totals of the gig, which for a solo gig are that player's numbers.
  - A failed gig still adds its score: `TotalScore` 59923. `FinalScore` 119846 = 59923 × 2 (difficulty) × 1 (size).
  - XP: `[TourXp] Added 80 XP (2 min, passed False, ...)`.
- **Song end does not crash when hook #26 is off** (both sessions). The crash in step 2 came from that hook. It's removed in 0.2.1.
- Online: `performance_server_active` was false everywhere, because the game was offline. Analytics were attempted after both Quickplay and Tour songs (`accepted=0, rejected=1`).

## 7. Other findings

- The Tour overview's "band setup" tab and `CampaignSave.BandMembersData` (guitarist, bassist, drummer, vocalist personas) look cosmetic: `Persona Spawn ... PersonaInstrument='Guitarist'` lines in `Player.log`. **[inferred]**
- `TourResultsScreen` is the likely post-gig screen (RECON question 4). **[static]**
- Plugin cleanup in 0.2.1:
  - The IL2CPP stack trace on `profile_changed` only printed its type name (`Il2CppSystem.Diagnostics.StackTrace`), so it was removed.
  - Hook #26 was removed (it crashed the game).

## 8. Integration approach: recommendation and what the human decides

### Recommended: A. Let joined players into the Tour's own gig launch

Phase 3 MVP plan:
1. **Let players 2–4 stay** in a co-op run: a prefix on `CampaignMenuManager.RemoveNewPlayer` that skips the kick. That's one hook (the kick happens in a single method, §1).
2. **Launch unchanged.** `TourTimelineMenu.StartSong` and `SpawnPlayers` already spawn one highway and engine per joined player (§2–3). No launch hook is needed.
3. **Settings:** decide per-player vs. Tour-forced (decision 2 below). Check at the first co-op launch what the push (§5) does to players 2–4.
4. **Fail rule:** decide one-fails-all vs. band rules (decision 3). Today one fail ends the Tour (§6). A band rule needs a hook on the fail path. `OnPlayerFailed(PlayerController)` is hookable; the async fail-out isn't. The exact place is a Phase 3 task.
5. **Result:** the Tour already takes one `PlayerStats` that matches the band totals (§6). Check whether it carries the band score with 2 players; if not, build it from the band totals.
6. **Uploads:** block `StartPerformanceServer` / analytics for co-op runs (ground rule 2). Look at whether `Band.SaveAllowance` / `DisableSaves()` helps.
7. **Fallback:** if anything throws, co-op turns off for that gig. The Tour then behaves as solo with the extra players removed.

Why A:
- The launch path is already player-count agnostic.
- Engines already take the Tour per player.
- The only hard stop for extra players is one menu method.

The cost is a handful of hooks, and Tour gameplay (actors, boss mods, crowd desires, scoring) keeps working because `Type` stays `Campaign`.

### Not recommended: B. Run Tour gigs through the Quickplay band flow

The gig would go through difficulty select and `StartGame`, then the result would be fed back.

Why not:
- `Type` becomes `Quickplay`, so the Tour-specific engine setup, fail-out and `Tour.FinishSong` path don't run as in Tour.
- We'd have to rebuild the result and the Tour state transitions ourselves, which means more hooks and more breakage on updates.
- Its only upside is per-player instrument and difficulty for free. Approach A can get the same with decision 2.

### Decisions for the human

1. **Approach:** A (recommended) or B.
2. **Instrument and difficulty in co-op:** each player picks their own, as in Quickplay, or everyone gets the Tour's selection.
3. **Fail rule in co-op:** the run is lost when *any* player fails (today's Tour rule), or only when the *whole band* fails (Quickplay rule with saves).
4. **Score into the Tour:** the band score as the game computes it (recommended, matches solo), or a scaled score so co-op isn't easier.

### Decided by the human (2026-12-15)

1. **Approach A.**
2. **Difficulty: every player plays at the Tour's difficulty.**
   **Parts: picked one player at a time in the Tour's song picker.** The picker asks for "Player 1's part", then "Player 2's part", and so on.
   Planned split, to confirm:
   - Phase 3 MVP: players 2–4 keep the part already on their profile.
   - Phase 4 (co-op Tour flow): the per-player picker.
3. **Fail rule: Quickplay band rules.** A failed player can be saved by the band. The gig, and so the run, is lost only when the whole band fails.
4. **Score: band score ÷ number of players** goes into the Tour, as a config option.
