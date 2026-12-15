# Progress

## Phase status

| Phase | Status |
|---|---|
| 0. Recon | Done. See [RECON.md](RECON.md) |
| 1. Map Tour Mode at runtime | Done, signed off 2026-12-15. Logger 0.1.1 works on the native Linux build. [TOUR_MODEL.md](TOUR_MODEL.md) is built from three real sessions: 4 gigs, the shop, a boss, a venue change, a run lost to a fail, and the single-player enforcement |
| 2. Map local band play | Done, reviewed 2026-12-15. [BAND_MODEL.md](BAND_MODEL.md). The human chose approach A (decisions below) |
| 3. MVP co-op gigs | Done, signed off 2026-12-15 (plugin 0.3.7, step 11). 0.3.1 (with the xref dump off): the first real 2-player Tour gig ran. 0.3.2 fixes the four issues from that test (step 4). Its main-menu Tour entry hook (C10) crashes the game (step 5); C10 and the band logger are off (steps 5–6). 0.3.4 fixes the meter refill, the Tour not advancing after a gig, and the challenges size (step 7), but crashed at boot; 0.3.5 replaces its injected MonoBehaviour (step 8). 0.3.5 works: gigs are awarded, the Tour advances, an out player stays out. 0.3.6 fixes the meter flicker, the results-screen score and the whole-band fail (step 9; all confirmed in step 10). 0.3.7 moves the challenge cards to the top (step 10) |
| 4. Co-op Tour flow | In progress |
| 5. Balance and polish | Not started |

## Phase 0 log

### Step 0: repo scaffold and recon tooling (done)

The coding agent runs in a cloud container that can't see the game folder, so Phase 0 is split in two:

1. The human runs `tools/phase0/` in a distrobox on the game machine. See the README.
2. The human sends back `recon-out.tar.gz`. It contains signatures only, plus the environment scan. The agent writes `RECON.md` from it.

What the scripts produce:
- `recon-out/metadata-check.txt`: magic, metadata version and a string-table check. The dump script **stops** if the metadata looks encrypted, as step 0.1 requires.
- `recon-out/environment.txt`: anti-cheat file scan, native plugins, online and input middleware, the Unity version, and the BepInEx log head and warnings.
- `recon-out/types.tsv`: every type in the decompiled interop assemblies.
- `recon-out/candidates/<area>.md`: types matching each recon area, with member signatures.
- `recon-out/member-hits.md`: members anywhere whose names suggest player index or count, song or gig launch, results, or leaderboard upload.
- `recon-out/obfuscation.txt`: the share of placeholder (obfuscated) names.

The scripts were tested here against a synthetic fake game folder and synthetic interop-style C#. They have **not** been run against the real game yet.

### Step 1: first findings from the game machine (2026-12-15)

- **Metadata:** magic `0xFAB11BAF`, version **39** (0x27). **Not encrypted.** Il2CppDumper can't read v39, so it's out; we use the interop assemblies and a recent Cpp2IL.
- **Anti-cheat:** no EasyAntiCheat, BattlEye or similar folders or files in the game folder. `EOSSDK-Win64-Shipping.dll` is present; EOS *can* host Easy Anti-Cheat, but EAC needs its own `EasyAntiCheat/` folder and launcher, which aren't there. Still to confirm: grep the interop code for `AntiCheat`.
- **Online stack (to avoid, not touch):** Steam (`Facepunch.Steamworks`, `steam_api64`), Epic Online Services (`EOSSDK`), Xbox GDK (`Unity.Microsoft.GDK`, `libHttpClient.GDK`, `XCurl`, `Microsoft.Xbox.Services.GDK.C.Thunks`, `XGameRuntime.Thunks`). There's also an own backend client, **`RebirthApiClient.Core.Package` / `RebirthClient.*` / `RebirthCommon.Package`**, the most likely home of leaderboard upload. Transport: `Cysharp.Net.Http.YetAnotherHttpHandler` (HTTP/2), `quiche` (QUIC), `MessagePack`, `BouncyCastle`. Crash reporting: Sentry.
- **Input stack:** Unity Input System, plus **PlasticBand** (open-source Input System layouts for rhythm-game guitars and drums), **HIDrogen** (extra HID backend), **Minis** + RtMidi (MIDI), `SharpGameInput` (Microsoft GameInput), `libusb`. So instruments are most likely regular Input System devices. Local player and device pairing probably goes through Input System's `InputUser` / `PlayerInput`. Recon should check this.
- **Other:** `Ninjadini.Console` (an in-game debug console, maybe useful at runtime). Async code uses `UniTask` (so expect async state-machine types around song and gig launch).
- **Tooling:** the current ilspycmd release won't install on the .NET 8 SDK. Use ilspycmd 9.x on .NET 8, or install a newer SDK.

### Step 2: interop decompile and RECON.md (2026-12-15)

- The human ran ilspycmd 9.1 by hand, with `DOTNET_ROLL_FORWARD=Major` because the home folder has a .NET 9 runtime in `~/.dotnet`. The result was uploaded as `interop-src.tar.gz` (2.7 MB, 2,776 files).
- **The game code is in `RebirthClient.Common`, `RebirthClient.Scenes`, `RebirthCommon.Package` and `RebirthApiClient.Core.Package`.** Assembly-CSharp holds only third-party art scripts.
- Tour Mode is `Campaign` in code. See RECON.md for the full map and the 10 open questions.
- **Gap:** `RebirthCommon.Package` is missing `ResultStats` and `BaseHitLogic` (decompiler crash). To recover them, decompile per type:
  ```bash
  D="$GAME/BepInEx/interop/RebirthCommon.Package.dll"; for k in c s; do ilspycmd -l $k -r "$GAME/BepInEx/interop" -r "$GAME/BepInEx/core" "$D" 2>/dev/null | awk '{print $2}' | grep -E '\.(ResultStats|BaseHitLogic)$'; done
  ```
  then `ilspycmd -t <FullName> -r ... "$D" > <FullName>.cs` for each name it prints.

## Phase 1 log

### Step 1: plugin project and Tour logger (builds cleanly against the native Linux interop, 2026-12-15)

- `src/StageTourCoop/` is a BepInEx 6 IL2CPP plugin targeting `net6.0`. It references `BepInEx/core` and every `BepInEx/interop/*.dll` **directly from the game folder**, so no BepInEx NuGet feed is needed and the versions always match the install. The StageTourRemapper csproj wasn't available (codeberg is blocked from the agent's session); the project follows the standard BepInEx 6 IL2CPP layout.
- `tools/build.sh` and `tools/deploy.sh` build the plugin and copy it to `BepInEx/plugins/StageTourCoop/`.
- 0.1.0 had 11 read-only hooks; 0.1.1 has 10, listed in [HOOKS.md](HOOKS.md). Each is applied on its own, so a missing method disables only that hook.
- Output: `[tour] {...}` lines in `LogOutput.log`, plus `BepInEx/StageTourCoop/logs/tour-<timestamp>.jsonl`.
- Config (`BepInEx/config/stagetour.coop.tourmode.cfg`): `[General] Enabled`, `[Logging] TourLogger`, `WriteJsonFile`, `LogStateToBepInExLog`, `TraceHooks` (0.1.1), and `[Hooks]` switches (0.1.1).
- **Not compiled by the agent:** the cloud session has neither the game's DLLs nor the .NET SDK. 0.1.0 built cleanly on the game machine on the first try.
- `TOUR_MODEL.md` will be written from the logs once they come back.

### Step 2: first in-game test on native Linux, and the 0.1.1 fix (2026-12-15)

- **0.1.0 result:** the plugin loaded and all 11 hooks applied. Starting a new Tour (difficulty and act chosen, then start) **crashed the game natively**. `Player.log` ends at `Starting the CampaignState.NewTourRoutine`, the console shows the game's crash reporter (`[sentry] crash has been captured`), and the JSON log has nothing after `plugin_loaded`.
- **Cause (likely, not confirmed):** hook #1, the `Tour.Initialize(ref TourParameters)` postfix. `TourParameters` is a non-blittable struct passed by ref, which is exactly the kind of signature HOOKS.md already avoids for `EnqueueGameplayScene`. I missed it when writing the hooks. `NewTourRoutine` calls `Tour.Initialize`, and the postfix never ran, so the crash came from the detour itself or from the original call through it.
- **0.1.1 changes:**
  - Removed the `Tour.Initialize` hook. `run_start` is now emitted lazily by the first Tour hook that sees a new Tour.
  - Added `[Logging] TraceHooks`: a flushed trace line in the JSON log on every hook entry.
  - Added `[Hooks] <name>` switches, so a hook can be turned off without a rebuild.
  - Wrote a hook-signature rule into HOOKS.md.
- **How to read the next test:**
  - If a Tour starts fine, the Initialize hook was the cause.
  - If it still crashes, the last `trace` line in the JSON log shows which hook was running. If no trace line appears, any detour may be crashing on Linux; turn hooks off one at a time with the `[Hooks]` switches.
- 0.1.1 isn't compiled by the agent; the human builds it.

### Step 3: first full logs and TOUR_MODEL.md (2026-12-15)

- **0.1.1 works.** A new Tour started and one gig was played to the end, with every hook firing and no crash. This confirms the `Tour.Initialize` hook caused the 0.1.0 crash. After that, a 2-player Quickplay song (PS3 GH guitar + PDP Jaguar, both working natively) was logged.
- [TOUR_MODEL.md](TOUR_MODEL.md) holds the state model and lifecycle so far, with each point marked seen, static, inferred or open.
- **RECON open questions answered by the logs** (numbers as in RECON.md §9):
  - **2:** `PLAYER_SLOTS = 4`, `ActivePlayerCount = 1` on the Tour timeline.
  - **3:** `_currentInstrument = FiveFretGuitar`, `Difficulty = Hard`; states `SongSelect → Lounge → PostSong → SongSelect`.
  - **5:** `Type = Campaign`, `Mode = Standard`, `Venue = Skatepark`, `GlobalModifiers = None`, `IsCampaignMode = true`.
  - **6 (partly):** 1 band engine for 1 player, 2 for 2. Whether actors are per engine is still open.
  - **7 (inconclusive):** `_performanceServerJson` was null in Tour and Quickplay, but the game wasn't logged in.
  - **8:** a 2-player Quickplay has 2 controllers, 2 player-index entries and 2 engines.
  - **10:** two guitars join as separate players (native Linux, not Proton).
- **Still open:**
  - **1:** answered in step 5.
  - **4:** which screen appears after a gig.
  - **9:** what "Signature Sound" refers to in code.
  - Plus the new open items in TOUR_MODEL.md §2–4.
- **Game crashes on quit:** after `Shutting down...`, the game aborts (`SIGABRT`, `terminate called after throwing an instance of 'il2cpp::vm::Thread::NativeThreadAbortException'`). It happens after the autosave and isn't known to lose progress. Unknown whether it happens without BepInEx (could be BepInEx's managed threads at IL2CPP shutdown). The first such session was closed with Alt+F4. **The second was quit from the menu and aborted the same way** (`terminate called recursively`, `NativeThreadAbortException`), so Alt+F4 isn't the cause. **Next:** quit once without BepInEx (`doorstop_config.ini` `enabled = false`) to see whether the vanilla game does it too.
### Step 4: a longer run (2026-12-15)

- Session `tour-20261215-005812.jsonl`:
  - **Resumed** the saved Tour from step 3.
  - Used the shop three times.
  - Passed gig 2 and gig 3; gig 3 was the venue boss, with `BossMod.ShitUp` and the instrument switched to `FiveFretRhythm`.
  - Moved to venue 1 (DiveBar).
  - Failed gig 4, which ended the run: `GameState = Fail`, then `Tour.FinishTour`.
- **New in TOUR_MODEL.md:**
  - Tour structure: 15 songs, 3 per venue, the third is a boss.
  - Resume vs new run.
  - Shopping happens in `Lounge` with no state change.
  - Consumables are used at gig start.
  - The streak carries over between gigs.
  - `TotalScore` is the sum of gig scores; `FinalScore` = `TotalScore` × difficulty multiplier × size multiplier.
  - On a fail, `FinishSong` sets `Fail` without `NextGameState`.
  - **The Tour pushes difficulty, instrument and boss modifiers onto the player at gig launch**: boss mods become per-player modifiers.
  - Analytics are submitted after every gig.
- **Logger gap:** `run_start` also fires on resume. It's told apart by `song_results_count`, so no code change for now.
- The second-controller test wasn't done in this session.

### Step 5: second controller in Tour (2026-12-15)

- Session `tour-20261215-011644.jsonl`. In the Tour menu, a second guitar was refused with a "single player only" message.
- `CampaignMenuManager.RemoveNewPlayer` fired 3 times, for slot 1 (`Guest`). The player was **already in `PlayerContainer`** (`ActivePlayerCount = 2`) when it fired.
- So the join layer accepts the player and the Tour menu kicks them. This answers RECON question 1. Details are in TOUR_MODEL.md §3.
- The quit crash happened again with a normal quit.

- **Online calls in a Tour gig:** the game tried to send gameplay analytics (`accepted=0, rejected=1`). This was rejected because the game wasn't logged in. Phase 3's upload block must also cover analytics, not only the leaderboard stream.

## Phase 2 log

### Step 1: static mapping and band logger 0.2.0 (2026-12-15)

- Phase 1 signed off by the human.
- **Static findings** (details in the draft [BAND_MODEL.md](BAND_MODEL.md)):
  - Tour and Quickplay launch through the same `GameplayParameters` config. It has no player list; players come from `PlayerContainer` at `SpawnPlayers`.
  - Every controller builds its own engine, and the Tour is passed to each engine. Tour actors (inspirations, consumables, crowd desires, boss mods) are shared objects that each engine calls with its own state.
  - `ITour` has single-player questions: `GetInstrumentSelection()`, `IsLaneAvailable`, `IsLeftyFlipEnabled`.
  - `Band.SaveAllowance` / `DisableSaves()` may help with the Phase 3 upload block.
  - `TourResultsScreen` is the likely post-gig screen (RECON question 4, static only).
- **Plugin 0.2.0** adds 16 read-only band logger hooks (HOOKS.md #11–26), plus more state in the existing dumps:
  - launch parameters
  - per-controller engine numbers
  - band fail fields
  - the Tour's own selection
  - an IL2CPP stack trace on profile changes
- New config: `[Logging] BandLogger` and `ProfileChangeStacks`. The hook-apply loop is shared by both loggers.
- **Not compiled by the agent** (no SDK or game DLLs here). `ResultStats` is assumed to be in `RebirthCommon.Engine.Stats`, like `PlayerResultStats`. If the build fails on it, that's the first thing to check.
- Next: the human builds, deploys and runs the Phase 2 test sessions (README), then sends the logs.

### Step 2: first 0.2.0 run, crash at song end (2026-12-15)

- Plugin 0.2.0 built cleanly. All 26 hooks applied (`tour-20261215-013601.jsonl`).
- A 2-player Quickplay song was played to the end. Then the game froze and crashed (`[sentry] crash has been captured`).
- **The last line in the JSON log is `{"trace":"GameplayManager.SaveReplayAndStats"}`, with no event after it.** So the crash happened inside hook #26: either in the generic reflection dump of `ResultStats` or in the detour itself.
  - **[inferred]** The reflection dump is the likely cause. It calls every property getter on the interop wrapper. That includes wrappers for native struct, list or span fields, which can read invalid memory.
  - Not confirmed which of the two it was.
- **Workaround, no rebuild needed:** set `[Hooks] GameplayManager_SaveReplayAndStats = false`. Per-player results are already logged by `gameplay_song_end` (engine numbers per controller) and, in Tour, by `tour_song_finished`.
  - If the game still crashes at song end with the hook off, the cause is elsewhere.
  - If `ResultStats` is needed later, the dump will read only properties whose *declared* type is a primitive, enum or string, with a trace line per property.
- What the run showed is recorded in BAND_MODEL.md (§1, §3, §5).

### Step 3: full Phase 2 run and BAND_MODEL.md (2026-12-15)

- Session `tour-20261215-014733.jsonl`, with hook #26 off:
  - 2-player Quickplay with fails and a band save
  - new solo Tour, lost on gig 1
  - Tour join attempt
- **No crash at song end in either mode**, so hook #26 caused the step 2 crash. The game still aborts on quit (the known quit crash).
- Key results (BAND_MODEL.md):
  - The Tour writes its instrument and difficulty straight into the player's profile at launch.
  - In Tour, one player failing starts the fail-out at once. In Quickplay the band plays on even with both players failed.
  - The Tour's song result is one `PlayerStats` that matches the band totals.
  - The Tour join kick happens when the "single player only" dialog closes.
- **Plugin 0.2.1** (not compiled by the agent; nothing new is hooked, so there's no need to rebuild before Phase 3):
  - removes hook #26
  - removes the IL2CPP stack-trace option (`ProfileChangeStacks`), which only printed its type name
- **Phase 2 stops here for review.**
- RECON question 4: `TourResultsScreen` is the likely post-gig screen (static only).

## Phase 3 log

### Step 1: co-op hooks, plugin 0.3.0 (2026-12-15)

- New: `src/StageTourCoop/Patches/CoopPatches.cs`, 7 hooks (HOOKS.md C1–C7), applied when `[Coop] Enabled = true`. All 7 sit on methods the loggers already hook safely, so there are no new detour targets.
- **Joining:** C1 skips the Tour's "single player only" kick (`CampaignMenuManager.RemoveNewPlayer`). This reuses the game's own join (PLAN Phase 3 item 1, no mod screen).
- **Gig launch:** C2 (at `TourTimelineMenu.StartSong`) marks the gig as co-op and saves players 2–4's parts. C3 (at `GameplayManager.SpawnPlayers`) sets every player to the Tour's difficulty and restores players 2–4's parts. The game's own `SpawnPlayers` already builds one highway per joined player (BAND_MODEL §3), so no launch rewrite is needed.
- **Fail rule:** C4/C5 skip the Tour's fail handler while at least one player is still playing, and let it run when the whole band has failed.
- **Score:** C7 divides what `Tour.FinishSong` added to `TotalScore` by the number of players.
- **Leaderboards (ground rule 2):** co-op only runs while the game is not logged in. If it is logged in, extra players are kicked as before and removed at gig launch. Backstop: C6 cancels the game's performance stream if one exists in a co-op gig. Analytics are covered by the same gate (the backend rejects them while offline, Phase 1 step 5).
- **Fail-safe:** every hook falls back to the game's original code on an error. A failed gig launch removes players 2–4 and runs the gig solo (`coop_fallback_solo`).
- New config: `[Coop] Enabled`, `BandFailRule`, `ScoreDivideByPlayers`. Version 0.3.0.
- README: how to play co-op and the Phase 3 test checklist (including guitar + gamepad).

### Step 2: first 0.3.0 test, gigs don't start (2026-12-15)

- Session `tour-20261215-021842.jsonl` plus Player.log, two guitars (PS3 GH3 dongle + PDP Jaguar), offline.
- **Works:** all 7 co-op hooks applied. Joining on the Tour timeline: `RemoveNewPlayer` was skipped (`coop_player_kept`) and player 2 stayed. Every "Let's rock" logged `coop_gig_start` with both players.
- **Bug 1, the gig never starts.** Every launch loads the song and venue, then Player.log shows `GameplayManager: Failed to initialize gameplay` / `System.InvalidOperationException: More than one player (0) was added during a campaign song!` thrown in `GameplayManager.Awake`, and the game returns to the timeline. The human looped this 6 times. `SpawnPlayers` was never reached, so C3–C7 never ran. This is a second single-player guard, inside gameplay itself, which static analysis didn't show (the message is a string literal in native code).
- **Bug 2, a second kick path.** Player 2 joined in the main menu (02:19:02) and was removed at 02:19:11 with the "single player only" dialog, without `RemoveNewPlayer` firing. Most likely `CampaignMenuManager.OnEnable` runs an inlined copy of it for players who are already joined. Both paths remove the player in the same dialog-close closure.
- **0.3.1:**
  - C8 hides players 2–4 from `PlayerContainer._players` while `GameplayManager.Awake` runs, and puts them back before `SpawnPlayers`. This assumes the check reads the player list. The `(0)` in the message fits a loop that remembers the first Tour player (slot 0) and throws on the next one.
  - C9 skips the dialog-close closure, so the kick is skipped on both paths. The dialog may still show.
  - New read-only `xref_dump` (`[Logging] XrefDump`): what `Awake`/`OnEnable` call and who calls `RemoveLocalPlayer`/`SpawnPlayers`. If C8 isn't enough, this shows what the check reads, without guessing.
- Not compiled by the agent.

### Step 3: 0.3.1 crashes when the first player joins at the title screen (2026-12-15)

- Session `tour-20261215-134430.jsonl`: all 25 logger and 9 co-op hooks applied, and the xref dump ran at load. The first button press at the title screen crashed the game natively (Sentry/breakpad "crash has been captured"). This is a different crash from the known quit abort.
- The crash comes **before** `InputManager.JoinPlayer`'s trace line, and Player.log stops where 0.3.0 printed `[MicAssignment] ... assigned to Guest`. So the join itself never reached the mod's hooks.
- Not caused by the logic of C8 or C9: neither runs at the title screen (no gameplay scene, no Tour dialog). Suspects are the three new things in 0.3.1:
  1. the xref dump. Il2CppInterop's xref database seems Windows-oriented: no call target resolved, and the addresses don't match the loaded `GameAssembly.so`;
  2. the native detour on the `RemoveNewPlayer` dialog closure. A lambda's CallerCount is always 0, so the shared-body check can't rule out identical-code folding with another lambda;
  3. the detour on `GameplayManager.Awake`.
- Bisecting with config switches, no rebuild: `[Logging] XrefDump`, then `[Hooks] Coop_SkipKickOnDialogClose`, then `[Hooks] Coop_CampaignPlayerCheck`.
- One useful fact from the dump: `GameplayManager.SpawnPlayers` has exactly one caller, inside `GameplayManager.Awake`. C8 restoring players in the `SpawnPlayers` prefix is the right place. `GameplayManager.OnPlayerAdded` has no direct callers (event handler).

### Step 4: first co-op Tour gig, and the 0.3.2 fixes (2026-12-15)

**Bisect result:** with `[Logging] XrefDump = false`, 0.3.1 no longer crashes at the first join. The xref dump was the cause. **0.3.2 removes it** (file, config entry and call).

**What worked** (0.3.1 session, 2 players):
- C8 got the gig past `GameplayManager.Awake`: 2 highways, `controller_count` 2, `band_engine_count` 2.
- Player 1 got the Tour part (FiveFretRhythm). Player 2 kept their profile part (FiveFretGuitar) and was set to the Tour's difficulty (Hard) by C3.
- Each engine used its own part's chart (note counts 350 and 576). **Open question 3 is answered:** in campaign mode each engine uses its own profile part.
- Leaderboard safety held: `upload_stream_active` false, `login_check` "offline".

**What the human reported, and the 0.3.2 fix for each:**
1. **Fail rule.** A player whose meter hit zero could refill it by playing (fail at 13:53:07, recovered at 13:53:12), because C4 skipped the game's whole fail handler. **New rule from the human:** like Quickplay no-fail, a player at zero is out for the rest of the song and can't be brought back; when every player is out, the Tour fails. 0.3.2: C4 marks the player out and locks their meter (sets the `HealthBar`'s `HealthOnNoteHit` and `HealthOnNoteHitSp` to 0, found through the engine config); C5 blocks any recover for a player who is out. The last player out runs the game's handler, which fails the Tour. The out list resets at every song spawn.
2. **Tour entry with 2+ players.** With more than one player joined, the main menu wouldn't open Tour mode, so players could only join on the Tour timeline (where the Tour's part picker only applies to player 1). In the log, player 2 was removed through `RemoveLocalPlayer` without `RemoveNewPlayer` and without C9 firing, so it's a main-menu path. 0.3.2: C10, a postfix on `MainMenu.IsInSingleMode()` (the check `ShowCampaignSubMenu`/`EnterCampaign` use) that reports single mode while co-op is allowed. The original value is logged (`coop_tour_entry`).
3. **Nothing awarded after the first gig.** `Tour.FinishSong` threw `InvalidOperationException: An invalid tour song result was created!`, so the game returned to the gig's start page. 0.3.2: the C7 prefix checks `TourSongResult.IsValid()`. If it's false, it merges the `PlayerResultStats` collection inside `ResultStats` into one entry (player 1's, with the summed score; failed only if everyone failed) and logs the `ResultStats` field layout and `IsValid()` before and after (`coop_result_check`). The C7 postfix then divides the added score by the player count as before. **Unverified:** that more than one player's stats is what makes the result invalid; `ResultStats` didn't decompile (ilspy gap), so the log shows its fields.
4. **Challenges cover highways.** 0.3.2: C11, a postfix on `CrowdDesireProgressContainer.GameplayStart()`, moves the panel to the top-left corner of the screen in co-op gigs (`[Coop] ChallengesTopLeft`, offsets `ChallengesOffsetX/Y`).

**Open questions for the 0.3.2 test:**
10. **Answered (step 7): no.** Does locking `HealthOnNoteHit`/`HealthOnNoteHitSp` keep the meter at zero? Is there another health source (star power activation, the Tour's crowd items)? `coop_player_out` shows whether the lock took; `coop_recover_blocked` shows a refill anyway.
11. When every player is out, does the game's handler still fail the Tour, given it skipped the earlier players' fails?
12. Is `IsInSingleMode()` the check that blocks the main-menu Tour entry? (`coop_tour_entry`: `single_mode` false and `changed` true when 2 players enter.) If the event never shows, or the Tour still refuses, the block is elsewhere.
13. **Answered (step 7): yes, and the merge makes it valid.** Is the 2-player result invalid because of the player count, and does the merge make it valid? (`coop_result_check`: `valid_before`, `changed`, `valid_after`.) Does the Tour then award the gig and move on?
14. Is there one challenges panel, or one per highway? If there are several, 0.3.2 stacks them in the corner. Does the panel look right after the move (size, scale)?

### Step 5: 0.3.2 crashes when entering Tour mode with 2 players (2026-12-15)

- Session `tour-20261215-141033.jsonl`: all 25 logger and 11 co-op hooks applied. Two guitars joined in the main menu (player 1 Porpus, player 2 Guest).
- Entering Tour mode called `MainMenu.IsInSingleMode()` once. It returned **false** with 2 players, and C10 changed it to true (`coop_tour_entry`: `single_mode` false, `changed` true). So `IsInSingleMode()` *is* the check behind the main-menu refusal (open question 12, first half).
- Right after, the game crashed natively (Sentry "crash has been captured"). No managed exception in Player.log, no scene load, no further hook trace. The code after the check apparently isn't built for more than one player when the check passes. Static analysis can't see what it does (the interop has signatures only; `ShowCampaignSubMenu` and `EnterCampaign` both have dialog closures).
- In 0.3.1 the same entry showed the "single player only" dialog and then removed player 2 through `PlayerContainer.RemoveLocalPlayer` 35 s later.
- **Decision until this is understood:** set `[Hooks] Coop_TourEntry = false`. Players 2–4 join on the Tour timeline (C1 keeps them), as in 0.3.1. The real need behind this request is that players who join in the Tour can't pick their part (Guests default to lead guitar); the per-player part picker (planned for Phase 4) solves that without the main-menu path.
- Next code version: C10 off by default, or replaced.

**Open question 15:** what was on screen just before the crash (did the Tour sub-menu with the Tour types appear; was a button pressed)?

### Step 6: boot crash with the band logger, plugin 0.3.3 (2026-12-15)

- After the step 5 crash, every boot crashed while the game loaded player profiles (Player.log stops at `Starting the PlayerContainer.LoadRoutine`). The JSON log had no trace line after `coop_loaded`.
- Bisect by the human: `[General] Enabled = false` booted. Turning off the three `Profile_Set*` hooks did **not** help. `[Logging] BandLogger = false` fixed it, with every other hook on (including all co-op hooks).
- So one of the Phase 2 research hooks (rows 11–25) crashes at boot in the current game state. It didn't in earlier sessions, so something saved since then (likely at the step 5 crash) changes what runs during profile loading. Which hook isn't known; co-op doesn't need any of them.
- **0.3.3:** `BandLogger` defaults to off, and C10 `Coop_TourEntry` defaults to off (new config files only). No other code change. The human's config already has both off, so 0.3.2 keeps working there without a rebuild.

### Step 7: 0.3.2 Tour gig with players joined on the timeline, and the 0.3.4 fixes (2026-12-15)

Session `tour-20261215-142700.jsonl` (band logger and C10 off). Player 2 joined on the timeline (C1 kept them); a 2-player gig ran.

- **Challenges panel:** moved, but unreadable. Before: parent `Campaign HUD`, anchors (1,0)–(1,1), i.e. stretched to the parent's height minus 305. After the corner anchors, the size became (300, −305): a negative height. **0.3.4:** reparent keeping the world scale, then set the size back to the panel's on-screen size; new `[Coop] ChallengesScale`.
- **Fail rule:** player 1 went out at 14:29:05 (`coop_player_out`, meter lock reported `HealthOnNoteHit` 6 → 0 and `HealthOnNoteHitSp` 18 → 0), but the meter refilled anyway: `coop_recover_blocked` 5 s later, then out again, eight times. So note-hit health doesn't come from those fields alone (`HealthBar` also has a static `JudgementHealthValues` table and sustain gain). C5 kept the player counted as out, but the meter visibly refilled. **0.3.4:** a plugin-owned MonoBehaviour zeroes the out player's meter (`_TickAmount_k__BackingField`, `_bonusUnits`) every frame (moved to a `GameplayManager.Update` postfix in 0.3.5, step 8).
- **Result:** the merge worked: `valid_before` false, `_Players_k__BackingField: 2 -> 1`, `valid_after` true. `ResultStats` fields: BandMode, SongSpeedPercentage, TimeInSong, BandScore, BandAccuracy, BandStars, BandFullCombo, Failed, WasNearFailure, Players (`PlayerResultStats[]`), SaveAllowance. **Open question 13 answered:** the 2-player result is invalid because of the player count. The rewards were given.
- **But the Tour stayed on gig 1, same song:** `Tour.FinishSong` went on to call `AchievementManager.ApplyResultStats`, which threw `IndexOutOfRangeException` with the one-player result. That aborted the rest of `FinishSong` (the game-state advance), and the C7 postfix never ran (so the score wasn't divided, and the co-op gig state was never ended). **0.3.4:** new C12 on `ApplyResultStats` puts the band's real per-player stats back while achievements run, restores the merged result after, and swallows an exception in co-op gigs. C7 gets a finalizer that ends the gig state if `FinishSong` throws.
- The console log ended with `terminate called after throwing an instance of 'il2cpp::vm::Thread::NativeThreadAbortException'` — the known abort at quit.

**Open questions for the 0.3.4/0.3.5 test:**
16. Does the meter now stay at zero for a player who is out? (`coop_song_end.meter_clamp_frames` > 0 and no `coop_recover_blocked`.) Does zeroing it every frame cause flicker or other visual problems?
17. Does `FinishSong` complete and the Tour move to the next gig? Does `coop_achievements` show an error (and was it swallowed)?
18. Does the challenges panel look right now (size, position, readable)?

### Step 8: 0.3.4 crashes at boot; 0.3.5 (2026-12-15)

- Session `tour-20261215-144433.jsonl`: `plugin_loaded` (10 logger hooks applied), then a native crash before `coop_loaded`. The co-op step does two new things in 0.3.4: it applies C12 (`AchievementManager.ApplyResultStats`, with a Harmony finalizer) and registers `CoopTicker`, a MonoBehaviour, through Il2CppInterop's class injector.
- Prime suspect: the class injector. It locates internal IL2CPP functions by scanning native code, like the xref scanner that crashed in 0.3.1, and this is the Linux build. Not confirmed.
- **0.3.5:** no injected type. The per-frame meter clamp runs from C13, a postfix on `GameplayManager.Update`. Each hook now writes a `apply <PatchClass>` trace line before it is patched, so if C12 (or anything else) crashes while patching, the JSON log names it.

### Step 9: 0.3.5 works; the 0.3.6 fixes (2026-12-15)

Session `tour-20261215-144857.jsonl`. Boot fine (all `apply` traces, 12 co-op hooks). Player 2 joined on the timeline; two gigs.

- **Gig 1 (Ballad of a Homeschooled Girl), 2 players:** Guest went out at 14:50:46 (`ticks_at_fail` 0); one `coop_recover_blocked`, one repeat fail; `meter_clamp_frames` 462. The human: the meter stayed down but **flickered back up** between resets. `coop_result_check` valid after the merge; `coop_achievements` ran with no error. The Tour moved to `SongSelect`, round 1, song index 1. **Open questions 16 and 17 answered: yes.**
- **Score:** the Tour added 235,417 (the merged band score), then C7 cut `TotalScore` to 117,708. The results screen showed PERFORMANCE +235,417, TOTAL 117,708 and **PREVIOUS 18,446,744,073,709,433,907**: total − performance below zero, wrapped as a 64-bit unsigned number (2^64 − 117,709). Nothing was really added; it is only the screen's sum. **Open question 4 answered:** the Tour adds the result's player score, which the merge sets.
- **Gig 2 (Parklife), whole band out:** Porpus out at 14:55:25, Guest at 14:55:26 (`coop_band_failed`, the original ran for Guest). The song **played on**; the human quit from the pause menu at 14:55:37, and the Tour went to `Fail` and ended. At song end `_playerFailCount` was 1 and `_isTourFailingOut` false: the game had seen one fail out of two controllers, because C4 skipped its handler for the first player.
- **Challenges:** moved (corner at (40, −40), size 300×775, scale 0.85), readable, but the cards showed middle-left: they seem centred in the tall panel.

**0.3.6:**
1. **Meter flicker:** `[Coop] OutMeterNoGain` (default true) also sets the out player's `HealthBar._HasFailed_k__BackingField` and `_bandFailed` (the Quickplay band-failed flag). The idea: the game's gain check (`CanGainHealth`, body not visible) refuses health for a failed bar. The per-frame reset stays as a backstop.
2. **Score:** the merge now puts band score ÷ players into the result, so the Tour adds the divided score itself and the results screen's sums add up. The postfix only divides if no merge happened.
3. **Whole-band fail:** when the last player goes out, C4 replays the game's fail handler for each earlier out player, then runs it for the last. If the Tour still isn't failing out, its postfix calls `CheckBandFailed()`, then `FailOutTourAsync()`. Logged as `coop_band_failed` and `coop_band_fail_out`.
4. **Challenges position:** if the panel has a `LayoutGroup`, set its child alignment to upper left. The panel's components and children are logged either way.

**Open questions for the 0.3.6 test:**
19. Does setting the failed flags stop the refill? (`meter_clamp_frames` near 0 and no visible flicker.) Does `_bandFailed` on one player's bar have side effects (band fail visuals, the song ending, star power)?
20. Does the whole band going out fail the Tour at once? Which step did it (`coop_band_failed.tour_failing_out_after_replay`, `coop_band_fail_out.action`)?
21. Does the results screen show PERFORMANCE = band ÷ players and a correct PREVIOUS? Does currency change with the divided score?
22. Does the challenges panel have a `LayoutGroup`, and are the cards now at the top left? If not, `coop_challenges_moved.layout` shows the children.

### Step 10: 0.3.6 works; challenges still middle-left; 0.3.7 (2026-12-15)

Session `tour-20261215-150741.jsonl`, one gig (Every Little Crumb), both players went out on purpose. The human: "all is good", except the challenge cards.

19. **Answered: yes.** Guest went out at 15:08:50 (`has_failed_at_fail` true, `band_failed_flag_at_fail` false); `meter_clamp_frames` 0 at song end, so the game itself added no health once the flags were set. No side effects seen.
20. **Answered: yes, by the replay.** Porpus went out at 15:09:00. Replaying Guest's fail took `_playerFailCount` 0 → 1, the last fail took it to 2, and the game started the Tour fail-out itself (`coop_band_fail_out.action`: none needed). `FinishSong` followed 3 s later, the Tour went to `Fail`, `FinishTour` 3 s after that — the same timing as a solo fail.
21. **Answered (log):** band score 6,960 → 3,480 in the result; the Tour added 3,480 (`added_by_game` = `added_after_scaling`). Final score 6,960 = 3,480 × 2 (difficulty).
22. **Answered: no LayoutGroup.** Components: `RectTransform`, `CrowdDesireProgressContainer`, `FlexLayout` (Gilzoide.FlexUi, a Yoga flexbox port). Three `CrowdDesireProgressView` children, 300×150, still unpositioned at `GameplayStart`. **0.3.7:** C11 reads the FlexLayout's direction and alignment and sets the top-to-bottom axis to start at the top (via its public setters, which relayout). Logged as `layout.flex_before` / `flex_after`.

**Open question for the 0.3.7 test:**
23. Are the challenge cards at the top left now? What were `flex_before` and `flex_after`?

### Step 11: 0.3.7 test; Phase 3 signed off (2026-12-15)

Session `tour-20261215-152749.jsonl`. 23. **Answered: yes.** The challenges panel's `FlexLayout` was `direction=Column justify=FlexEnd`: the cards were stacked at the bottom of the tall panel. With `justify=FlexStart` they sit at the top left; the human: "it looks good". The band fail and the divided score worked again (`meter_clamp_frames` 0, the game failed the Tour out after the replay, 2,856 → 1,428).

**Phase 3 signed off by the human** ("Alright it looks good! move on to Phase 4!"). What works: joining on the Tour timeline, 2-player gigs at the Tour's difficulty with per-player parts (players 2–4 on their profile's part), the out-for-the-song fail rule, whole-band fail ending the Tour, the gig result accepted and divided by players, the Tour advancing, achievements, the challenges panel top-left, and co-op refused while logged in. Parked: entering Tour mode from the main menu with 2+ players (C10 crashes).

**Open questions for the 2-player test** (static analysis can't answer these; 1–9 from steps 1–3):
1. Does skipping `OnPlayerFailed`/`OnPlayerRecovered` for a player who is out break anything: fail visuals on that highway, star power, or the fail-out when the whole band fails? (0.3.1: the gig went on and the meter refilled; see step 4.)
2. Does the Tour push its part and difficulty to every player, or only slot 0? (`coop_spawn_prepared` logs before/after per player.)
3. **Answered (step 4):** each engine uses its own profile part and chart. Still open: does player 2 get a chart if the song lacks their part?
4. **Answered (step 9):** the Tour adds the merged result's player score (the band score, now ÷ players). Was: is the score the Tour adds for a 2-player gig the band score, or player 1's? (`coop_score_applied`: `added_by_game` vs `coop_song_end.band_score`.) If it's player 1's only, dividing it is wrong and the rule needs changing.
5. Does anything else remove players 2–4 between gigs (e.g. `CampaignMenuManager.OnEnable`, the shop, the results screen)? A guest was once removed after Quickplay with no known cause.
6. Which part does a Guest profile on a gamepad get by default, and can it be changed before the Tour?
7. Are Tour consumables, inspirations and crowd desires applied per player or to player 1 only? (Actors run per engine, BAND_MODEL §4.)
8. Does setting player 2's profile difficulty persist after the run? For Guests it shouldn't matter; for saved profiles it might.
9. (0.3.1) Does hiding players 2–4 get the gig past `Awake`? Does anything set up in `Awake` between the check and `SpawnPlayers` (HUD panels, band size, Tour player) only know player 1?

## Phase 4 log

### Step 1: decisions and the per-player part picker, plugin 0.4.0 (2026-12-15)

**Decisions (the human, 2026-12-15):**
- **Part picker input:** anyone can press the buttons on each player's turn (no per-device filtering).
- **Menu control:** player 2 can already navigate the Tour menus (timeline, song picker, shop). So "player 1 leads, others can also navigate" (PLAN Phase 4.1's default) is the game's own behaviour; no hook needed. A "player 1 only" option is not built.
- **Voting (PLAN 4.2): skipped for now.**

**0.4.0:** P1–P4 (`CoopPartPicker.cs`, HOOKS.md Phase 4). When the part list opens with 2+ players, its title says "Player 1's part (name)"; each confirm (`OnInstrumentClicked`) stores that player's part and moves on; the last confirm writes players 2–4's parts to their profiles and confirms player 1's part to the Tour. Back to the song list or closing the picker cancels the round.

**Open questions for the 0.4.0 test:**
24. Is `OnInstrumentClicked` really the confirm, and does skipping it keep the part list open and usable for the next player?
25. Does `SetTextDirectly` change the list title, and does the localization put it back (`title_key`)?
26. Does the list offer only parts player 1's device can play? (If so, player 2 with another device type can't pick theirs here.)
27. If a song offers only one part, is the list skipped? (Then players 2–4 keep their profile parts.)
28. How does a player leave between gigs, and does the run go on? Does the next co-op gig after a re-join work?

Still to do in Phase 4: joining and leaving between gigs (PLAN 4.3, test first), showing the band on the Tour map (4.4), the README flow write-up (4.5).

## Decisions and notes

- **Co-op design, Phase 2 review** (2026-12-15, the human):
  - Approach A: let joined players into the Tour's own gig launch.
  - Every player plays at the Tour's difficulty.
  - Quickplay fail rules: the band can save a failed player, and the run is lost only when the whole band fails.
    - **Changed after the first co-op gig** (step 4, the human): like Quickplay no-fail, a player whose meter hits zero is out for the rest of the song and can't be brought back; when every player is out, the Tour fails.
  - The score into the Tour is the band score ÷ number of players (config option).
  - Parts are picked per player in the Tour's song picker ("Player 1's part", "Player 2's part", ...).
    - Planned: the Phase 3 MVP keeps players 2–4 on their profile's part; the per-player picker comes in Phase 4.

- **Target the native Linux build** (2026-12-15). Guitars work there without Proton passthrough. BepInEx needs `[Logging] UnityLogListening = false` (see README). The plugin code stays platform-neutral, so the Windows build can be supported later.
- **Hook signature rule** (2026-12-15, after the `Tour.Initialize` crash): only hook methods whose parameters and return value are object references, primitives or enums; check `CallerCount` for shared native bodies. Recorded in HOOKS.md.
- **Plugin references come from the game folder.** No NuGet BepInEx packages; `GameDir` comes from `GAME_DIR` or `-p:GameDir=`.
- **Phase 1 hooks only use synchronous `void` methods.** No `async`/`UniTask` methods, and no struct-returning methods, to avoid Il2CppInterop detour problems.
- **Tour = `Campaign`.** All Tour code uses the Campaign names (`CampaignState`, `Tour`, `TourTimelineMenu`). The docs use "Tour" for the feature and the code names for hooks.
- **Dev box:** Ubuntu 24.04 distrobox, with .NET 8 and python3 from Ubuntu's own packages. Ubuntu was picked over Fedora because the `ubuntu:24.04` image tag and the `dotnet-sdk-8.0` package name are stable.
- **Dumpers:** Cpp2IL (diffable-cs output) is the primary dumper. Il2CppDumper's last release supports metadata only up to v29, so the script skips it on newer metadata. If Ghidra symbol import (`script.json`) is needed for v31+ metadata, pick a tool then.
- **The interop code holds signatures, not logic.** The decompiled interop assemblies contain wrapper stubs that call into native code. The "13.8k unstripped" count in the BepInEx log most likely refers to Unity engine methods restored by Il2CppInterop, not game logic. So Phase 0 gives types, fields and signatures. Logic will come from runtime logging (Phase 1 and 2), Cpp2IL's analysis output, or Ghidra where needed.
- **Evidence the metadata isn't encrypted:** BepInEx be.793 already generated the interop assemblies (with Cpp2IL), which needs readable metadata. `check_metadata.py` confirms this directly.

## Known issue: guitars show up as plain controllers under Proton (2026-12-15)

Reported by the human while testing. Likely causes, in the order to check:
1. **Steam Input** wraps devices as a virtual Xbox pad, which hides that they're guitars. Turn Steam Input off for the game and retest.
2. **HID guitars** (PS3, Wii and PS4/PS5 Rock Band guitars, and most dongles): Wine/SDL presents them as a generic gamepad. Proton's `PROTON_ENABLE_HIDRAW=0xVID/0xPID` launch option passes the raw HID device through, so PlasticBand could match it by vendor and product ID. This is unverified for guitars and may also need hidraw permissions.
3. **Xbox 360 guitars** are not HID devices (they use the xpad driver). The game identifies them through the XInput device subtype, which Wine may not pass through. This may not be fixable under Proton.
4. **Native Linux build:** the game ships HIDrogen with a Linux hidraw backend (`HIDrogen.Imports.Linux`), so the native build may detect guitars properly. That would mean BepInEx 6 for Linux IL2CPP instead of the Windows build. This is the human's decision.

**The human's guitars:** RedOctane PS3 Guitar Hero guitar (USB dongle), Hyperkin HyperJammer M07636 (PS3/PC guitar with a USB dongle), and PDP Fender Jaguar 051-064 (PS4 Rock Band 4 guitar, Bluetooth). **All three are HID devices**, so cause 2 (hidraw passthrough) is the path to try. There are no Xbox 360 guitars, so cause 3 doesn't apply. Bluetooth devices don't appear in `lsusb`; read the vendor and product IDs from `/sys/class/hidraw/*/device/uevent` instead.

Measured IDs: PS3 GH3 dongle `0003:12BA:0100` (hidraw18), PDP Jaguar over Bluetooth `0005:0E6F:0173` (hidraw19). Both nodes were root-only (`crw-------`), so Proton couldn't open them. Fix attempt: udev `uaccess` rule (`tools/linux/70-stagetour-guitars.rules`) plus `PROTON_ENABLE_HIDRAW=0x12ba/0x0100,0x0e6f/0x0173`. **Result: the PDP Jaguar (Bluetooth) now works as a guitar; the `12BA:0100` dongle still shows as a controller.** The HyperJammer didn't appear separately, so it was probably off, or its dongle may present as `12BA:0100` too. The udev `uaccess` tag worked for the Jaguar (hidraw19 got an ACL) but not for the dongle (hidraw18 stayed `crw-------`), even though `KERNELS=="0003:12BA:0100.0021"` matches. The dongle is bound to the kernel `sony` driver; a later rule probably strips the ACL. Fallback added: `ATTRS{idVendor}=="12ba", MODE:="0660", GROUP:="input"` (the human is in `input`). **This worked: the Hyperkin (12BA dongle) is now a guitar in-game.**

Proton log (Proton 11.0-3, `WINEDEBUG=+hid`):
- Both guitars become raw HID devices (`hidraw_device_create ... is_hidraw 1`): `USB\VID_12BA&PID_0100&MI_00` and `BTHENUM\VID_0E6F&PID_0173`.
- SDL's gamepad copies of both were refused (`failed to create device for SDL bus device`), so there are no duplicate XInput pads.
- The Jaguar delivers input continuously over Bluetooth (report ID 0x01, 78 bytes).

With both guitars on, the Jaguar "doesn't connect at all". Since its input does reach the game, this may be the game's own join rules (e.g. testing inside Tour, where `CampaignMenuManager.RemoveNewPlayer` removes extra players) rather than Proton. Follow-up: the Jaguar fails even alone, but **re-pairing it over Bluetooth makes it work for about one launch**, after which it stops until the next re-pair.

Hypothesis: something switches the guitar's Bluetooth report mode, and the guitar stays in that mode until the Bluetooth connection resets. PlayStation-family Bluetooth devices start in a simple report mode and switch to an "enhanced" mode when a host reads certain feature reports. The failing run shows 78-byte reports with a trailing checksum. A likely trigger is Proton's own SDL: the log shows `sdl_add_device ... vid 0e6f` before Wine refuses the SDL copy. SDL's PS4 HIDAPI driver can switch Bluetooth devices to enhanced mode. Test: add `SDL_JOYSTICK_HIDAPI_PS4=0` to the launch options (then `SDL_JOYSTICK_HIDAPI=0` if that's not enough), re-pair once, and launch several times.
**Result:** with `SDL_JOYSTICK_HIDAPI_PS4=0 SDL_JOYSTICK_ENHANCED_REPORTS=0` *neither* guitar worked (the Hyperkin broke too). Reverted. Current known-good config: `WINEDLLOVERRIDES="winhttp=n,b" PROTON_ENABLE_HIDRAW=0x12ba/0x0100,0x0e6f/0x0173 %command%` + udev rules. The Hyperkin works reliably with it; the Jaguar works for about one launch after each Bluetooth re-pair. **Parked:** the Jaguar is an input-layer issue outside the mod, and Hyperkin + gamepad covers mixed-device testing.

**Update:** after a laptop reboot the Hyperkin stopped working under Proton too, with the same config. The human asked to move to the native Linux build. Steam lists the game as Windows + Linux. One report says forcing "Steam Linux Runtime" in the game's compatibility settings makes Steam download the Linux build, and that the Linux build accepts PS4 guitars (Riffmaster). **Next:** test guitars in the native build with no mods first. If they work, switch the mod to BepInEx 6 Linux IL2CPP (see "Needs human decision" item 3).

The mod's work isn't blocked: gamepads are a supported Tour instrument (`CampaignType.Gamepad`), so Phase 1 and 2 testing can use two gamepads. Once the logger runs, its `device_layout` field shows which Input System layout the game assigned to each player's device.

## Needs human decision

1. **Approve the tool downloads** in `tools/phase0/01-get-tools.sh`:
   - Cpp2IL, newest release from github.com/SamboyCoding/Cpp2IL (Linux build). Set `CPP2IL_TAG` to pin a version.
   - Il2CppDumper, newest release from github.com/Perfare/Il2CppDumper (net6 build). It's optional; skip it with `SKIP_IL2CPPDUMPER=1`.
   - **ilspycmd from NuGet** (`dotnet tool install --global ilspycmd`). This is an exception to the "GitHub releases only" rule: icsharpcode publishes ilspycmd as a dotnet tool on NuGet, not as a GitHub release asset. If you don't approve, set `SKIP_ILSPYCMD=1` and we rely on Cpp2IL's output alone.
   - The `ubuntu:24.04` container image and Ubuntu's `dotnet-sdk-8.0` package.
2. **How to hand over results.** Uploading `recon-out.tar.gz` to the chat is preferred. Committing it to the repo is possible, but it contains game type and member names.
3. **Native Linux build: chosen (2026-12-15).** Guitars work in the native build (Steam Linux Runtime forced, no launch options). The Linux game folder has `StageTour` (executable), `GameAssembly.so`, `UnityPlayer.so`, `StageTour_Data`, plus the old Windows BepInEx files (`BepInEx/`, `dotnet/`, `doorstop_config.ini`, `winhttp.dll`), which are being moved to a backup outside the game folder. The human installs the BepInEx Linux build. If guitars work natively, the mod moves to BepInEx 6 for Linux x64 IL2CPP. Open points:
   - **Download source.** be.793 bleeding-edge builds come from builds.bepinex.dev, not GitHub releases, so this is an exception to ground rule 5, like the existing Windows install. The alternative is the GitHub release `6.0.0-pre.2` Linux IL2CPP zip, which is an older build than be.793.
   - **Install.** Installing BepInEx changes the game folder. That's a human step, as with the Windows install.
   - **Recheck Phase 0.** Interop assemblies are regenerated from the Linux `GameAssembly.so`. Type and method names should match the Windows build, but that's unverified: compare the metadata header and the interop DLL list.
   - **Unknown.** BepInEx IL2CPP on Linux is untested for this game. Find out whether the native game starts with it at all.
   - **First Linux launch (be.793 linux-x64):** BepInEx loaded and generated 198 interop assemblies (Windows had 200), then logged `Chainloader initialized` and the `Class::Init signatures have been exhausted` warning. Then the game exited silently: no further BepInEx lines, and `Player.log` stops at `Disable old input system` with no crash trace. Windows logs the same warning and then reaches `Chainloader startup complete`, so the warning alone isn't the cause. Next: a second launch with stdout/stderr captured, and diff the interop lists.
   - **Second launch (console captured):** the same crash every time. Right after the `Class::Init` warning the game's own crash reporter (Sentry/breakpad) logs `crash has been captured`. The interop diff is platform-only: Linux has `Facepunch.Steamworks.Posix` and `PlasticBand.Linux`; Windows has `Facepunch.Steamworks.Win64`, `SharpGameInput.v0` and `Unity.Microsoft.GDK(.Tools)`. The plugin uses none of these.
   - **Known upstream problem, no fix found (2026-12-15).** BepInEx/BepInEx#474 (open) has several native-Linux reports of this warning followed by a segfault in `GameAssembly.so` (Megabonk, Albion Online), all with the Windows build working under Proton. Fcornaire/megabonk-together#97 is the same pattern on be.752 linux-x64. Il2CppInterop#283 (Unity 6000.3, Windows) was closed by PR #291, but the reporter found no working workaround; PR #277 adds a 2022.3 signature that is "necessary but not sufficient" on 6000.3. Nobody reports Unity 6000.3 working. The only workaround mentioned is `[Logging] UnityLogListening = false` in `BepInEx.cfg`, with mixed results.
   - **Plan:** try `UnityLogListening = false` once. If the game still crashes, go back to the Windows build under Proton (BepInEx reached `Chainloader startup complete` there) and fix guitar passthrough again. Patching Il2CppInterop for Linux ELF is out of scope.
   - **Fixed (2026-12-15):** with `UnityLogListening = false` the native game reaches the menu with BepInEx loaded. Side effect: Unity's own `Debug.Log` output no longer goes into `LogOutput.log`; it's still in `Player.log`. Our Tour logger writes its own lines and doesn't depend on it. **Mod development now targets the native Linux build.** Setup steps are in README.md. Next: confirm `Chainloader startup complete` in the log, then build the plugin.
